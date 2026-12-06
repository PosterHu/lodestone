Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Crash
Imports Lodestone.Downloads
Imports Lodestone.Installer
Imports Lodestone.Launching
Imports Lodestone.Modpacks
Imports Lodestone.Versioning
' Lodestone.Installer and Lodestone.Instances both declare LoaderKind; alias
' rather than import the namespace and make every use ambiguous.
Imports InstanceService = Lodestone.Instances.InstanceService
Imports InstLoaderKind = Lodestone.Instances.LoaderKind
Imports GameInstance = Lodestone.Instances.GameInstance

Module VerifyExtra

    Private _pass As Integer = 0
    Private _fail As Integer = 0
    Private _root As String = ""

    Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _pass += 1
            Console.WriteLine("  [PASS] " & name & If(detail = "", "", "  -> " & detail))
        Else
            _fail += 1
            Console.WriteLine("  [FAIL] " & name & If(detail = "", "", "  -> " & detail))
        End If
    End Sub

    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        ' Scratch next to the exe instead of %TEMP%: sandboxed hosts may deny
        ' %TEMP% writes to child processes while the exe's own directory works.
        _root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location),
                             "verify_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== Lodestone extra modules verification ===")
        Console.WriteLine("temp root: " & _root)
        Console.WriteLine()

        Try
            TestModpackFormats()
            TestBlockedMods()
            TestJavaRequirement()
            TestJavaMirrors()
            TestOptiFineModern()
            TestLiteLoaderJson()
            TestProcessMonitor()
            TestCrashCapture()
            TestInstanceScan()
            TestInstanceRename()
            TestInstanceSettings()
            TestHttpPostFailure()
        Finally
            Try
                Directory.Delete(_root, True)
            Catch
            End Try
        End Try

        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

    ' ---------------------------------------------------------------
    ' Modpacks: build each format from scratch and confirm detection
    ' ---------------------------------------------------------------

    Sub TestModpackFormats()
        Console.WriteLine("[1] ModpackReader format detection")
        Dim reader As New ModpackReader()

        ' Modrinth
        Dim mrpack = MakeZip("modrinth.mrpack", "modrinth.index.json",
            "{""formatVersion"":1,""name"":""Fabulously Test"",""versionId"":""1.2.3""," &
            """dependencies"":{""minecraft"":""1.20.1"",""fabric-loader"":""0.15.0""}," &
            """files"":[{""path"":""mods/sodium.jar"",""hashes"":{""sha1"":""abc""},""fileSize"":1024," &
            """downloads"":[""https://cdn.modrinth.com/data/x/versions/y/sodium.jar""]}]}")
        Dim p1 = reader.Read(mrpack)
        Check("modrinth detected", p1.Format = ModpackFormat.Modrinth, p1.Format.ToString())
        Check("modrinth name", p1.Name = "Fabulously Test", p1.Name)
        Check("modrinth mc version", p1.MinecraftVersion = "1.20.1", p1.MinecraftVersion)
        Check("modrinth loader", p1.Loader = "fabric" AndAlso p1.LoaderVersion = "0.15.0",
              p1.Loader & " " & p1.LoaderVersion)
        Check("modrinth file parsed", p1.Files.Count = 1 AndAlso p1.Files(0).RelativePath = "mods/sodium.jar",
              "files=" & p1.Files.Count)
        Check("modrinth sha1 kept", p1.Files(0).Sha1 = "abc")

        ' CurseForge
        Dim cf = MakeZip("curse.zip", "manifest.json",
            "{""minecraft"":{""version"":""1.19.2"",""modLoaders"":[{""id"":""forge-43.2.0"",""primary"":true}]}," &
            """manifestType"":""minecraftModpack"",""name"":""CF Pack"",""version"":""2.0"",""author"":""someone""," &
            """files"":[{""projectID"":238222,""fileID"":4567,""required"":true}],""overrides"":""overrides""}")
        Dim p2 = reader.Read(cf)
        Check("curseforge detected", p2.Format = ModpackFormat.CurseForge, p2.Format.ToString())
        Check("curseforge mc version", p2.MinecraftVersion = "1.19.2", p2.MinecraftVersion)
        Check("curseforge loader", p2.Loader = "forge" AndAlso p2.LoaderVersion = "43.2.0",
              p2.Loader & " " & p2.LoaderVersion)
        Check("curseforge ids kept", p2.Files.Count = 1 AndAlso p2.Files(0).ProjectId = "238222" AndAlso
              p2.Files(0).FileId = "4567", p2.Files.Count & " proj=" &
              If(p2.Files.Count > 0, p2.Files(0).ProjectId, "-"))

        ' MultiMC
        Dim mmc = MakeZip("mmc.zip", "mmc-pack.json",
            "{""formatVersion"":1,""components"":[{""uid"":""net.minecraft"",""version"":""1.18.2""}," &
            "{""uid"":""net.fabricmc.fabric-loader"",""version"":""0.14.9""}]}")
        WriteEntry(mmc, "instance.cfg", "InstanceType=OneSix" & Convert.ToChar(10).ToString() & "name=Prism Test" & Convert.ToChar(10).ToString())
        WriteEntry(mmc, "minecraft/mods/example.jar", "fake")
        Dim p3 = reader.Read(mmc)
        Check("multimc detected", p3.Format = ModpackFormat.MultiMc, p3.Format.ToString())
        Check("multimc mc version", p3.MinecraftVersion = "1.18.2", p3.MinecraftVersion)
        Check("multimc display name", p3.Name = "Prism Test", p3.Name)
        Check("multimc bundled files", p3.Files.Count = 1 AndAlso p3.Files(0).RelativePath = "mods/example.jar",
              "files=" & p3.Files.Count)

        ' HMCL
        Dim hmcl = MakeZip("hmcl.zip", "modpack.json",
            "{""name"":""HMCL Pack"",""version"":""1.0"",""minecraft"":{""version"":""1.16.5""}," &
            """files"":[{""path"":""mods/jei.jar"",""url"":""https://example.com/jei.jar"",""sha1"":""ff""}]}")
        Dim p4 = reader.Read(hmcl)
        Check("hmcl detected", p4.Format = ModpackFormat.Hmcl, p4.Format.ToString())
        Check("hmcl mc version", p4.MinecraftVersion = "1.16.5", p4.MinecraftVersion)
        Check("hmcl file url", p4.Files.Count = 1 AndAlso p4.Files(0).Url.Contains("jei.jar"), "files=" & p4.Files.Count)

        ' ATLauncher
        Dim atl = MakeZip("atl.zip", "instance.json",
            "{""name"":""ATL Pack"",""version"":""3.1"",""minecraftVersion"":""1.12.2"",""loader"":""Forge""," &
            """loaderVersion"":""14.23.5.2860""}")
        Dim p5 = reader.Read(atl)
        Check("atlauncher detected", p5.Format = ModpackFormat.AtLauncher, p5.Format.ToString())
        Check("atlauncher loader lowercased", p5.Loader = "forge", p5.Loader)

        ' Technic
        Dim tech = MakeZip("technic.zip", "bin/modpack.jar", "notreallyajar")
        WriteEntry(tech, "mods/foo.jar", "x")
        Dim p6 = reader.Read(tech)
        Check("technic detected", p6.Format = ModpackFormat.Technic, p6.Format.ToString())
        Check("technic bundled mod", p6.Files.Count = 1 AndAlso p6.Files(0).RelativePath = "mods/foo.jar",
              "files=" & p6.Files.Count)

        ' Plain zip
        Dim plain = MakeZip("plain.zip", "mods/bar.jar", "y")
        Dim p7 = reader.Read(plain)
        Check("plain zip detected", p7.Format = ModpackFormat.Zip, p7.Format.ToString())
        Check("plain zip file listed", p7.Files.Count = 1, "files=" & p7.Files.Count)

        ' Missing file
        Dim p8 = reader.Read(Path.Combine(_root, "nope.zip"))
        Check("missing file warns", p8.Warnings.Count > 0, "warnings=" & p8.Warnings.Count)

        ' Installer: extract bundled only (no network)
        Dim target = Path.Combine(_root, "inst")
        Dim inst As New ModpackInstaller()
        inst.ResolveCurseForgeUrls = False
        Dim rep = inst.Install(p7, target, CancellationToken.None)
        Check("installer extracts bundled", rep.Success AndAlso File.Exists(Path.Combine(target, "mods", "bar.jar")),
              rep.Message)
        Check("installer counts bytes", rep.FilesWritten = 1 AndAlso rep.BytesWritten > 0,
              rep.FilesWritten & " files, " & rep.BytesWritten & " bytes")
    End Sub

    ' ---------------------------------------------------------------
    ' Blocked mods: files the launcher cannot fetch become an action list
    ' ---------------------------------------------------------------

    Sub TestBlockedMods()
        Console.WriteLine("[1b] Blocked mods (CurseForge manifest without an API key)")

        ' A real CurseForge manifest carries only projectID/fileID; the filename
        ' and the download URL both need the API, so a keyless install cannot
        ' fetch anything and must say so per file.
        ' Built from a tree rather than a literal: hand-escaped quotes in VB have
        ' broken this project twice already.
        Dim manifest = JsonAccess.Serialize(New Dictionary(Of String, Object) From {
            {"minecraft", New Dictionary(Of String, Object) From {
                {"version", "1.20.1"},
                {"modLoaders", New List(Of Object) From {
                    New Dictionary(Of String, Object) From {{"id", "forge-47.2.0"}, {"primary", True}}
                }}
            }},
            {"name", "Blocked Pack"},
            {"version", "1.2"},
            {"files", New List(Of Object) From {
                New Dictionary(Of String, Object) From {{"projectID", 238222}, {"fileID", 4836489}, {"required", True}},
                New Dictionary(Of String, Object) From {{"projectID", 306612}, {"fileID", 4585470}, {"required", False}}
            }}
        })

        Dim zipPath = MakeZip("blocked.zip", "manifest.json", manifest)
        Dim reader As New ModpackReader()
        Dim plan = reader.Read(zipPath)
        Check("curseforge format", plan.Format = ModpackFormat.CurseForge, plan.Format.ToString())
        Check("two remote files", plan.Files.Count = 2, "files=" & plan.Files.Count)
        Check("required flag kept", plan.Files.Count = 2 AndAlso plan.Files(0).Required AndAlso Not plan.Files(1).Required,
              If(plan.Files.Count < 2, "n/a", plan.Files(0).Required.ToString() & "/" & plan.Files(1).Required.ToString()))

        Dim target = Path.Combine(_root, "blocked_inst")
        Dim inst As New ModpackInstaller()
        inst.ResolveCurseForgeUrls = False
        Dim rep = inst.Install(plan, target, CancellationToken.None)

        Check("no api key -> not success", Not rep.Success, rep.Message)
        Check("two blocked entries", rep.BlockedMods.Count = 2, "blocked=" & rep.BlockedMods.Count)
        Check("blocked are not failures", rep.FailedItems.Count = 0, "failed=" & rep.FailedItems.Count)
        If rep.BlockedMods.Count > 0 Then
            Check("blocked entry has page url", rep.BlockedMods(0).WebsiteUrl.Contains("238222"),
                  rep.BlockedMods(0).WebsiteUrl)
            Check("blocked entry has reason", rep.BlockedMods(0).Reason.Length > 0, rep.BlockedMods(0).Reason)
        End If
        If rep.BlockedMods.Count > 1 Then
            Check("optional entry marked optional", Not rep.BlockedMods(1).Required)
        End If

        Dim listPath = Path.Combine(target, "blockedmods.json")
        Check("blockedmods.json written", File.Exists(listPath), listPath)
        If File.Exists(listPath) Then
            Dim text = File.ReadAllText(listPath)
            Check("list contains project", text.Contains("238222"), text.Length & " chars")
            Check("list is valid json", JsonAccess.Arr(Json.Parse(text)) IsNot Nothing)
        End If

        ' Second pass: the user fetched one jar by hand. Matching by name must
        ' land it in mods/ and drop that entry from the list.
        Dim dropFolder = Path.Combine(_root, "blocked_drop")
        Directory.CreateDirectory(dropFolder)
        Dim wanted = If(rep.BlockedMods.Count > 0, rep.BlockedMods(0).Name, "")
        If wanted <> "" Then File.WriteAllText(Path.Combine(dropFolder, wanted), "notreallyajar")

        Dim imported = ModpackInstaller.ImportBlockedMods(target, dropFolder, rep)
        Check("one file imported", imported = 1, "imported=" & imported)
        Check("imported into mods", wanted <> "" AndAlso File.Exists(Path.Combine(target, "mods", wanted)), wanted)
        If rep.BlockedMods.Count > 0 Then Check("entry marked matched", rep.BlockedMods(0).Matched)

        If File.Exists(listPath) Then
            Dim afterText = File.ReadAllText(listPath)
            Check("list keeps only unmatched", afterText.Contains("306612") AndAlso Not afterText.Contains("238222"),
                  afterText.Length & " chars")
        End If

        ' Nothing blocked -> the stale list is removed rather than left behind.
        rep.BlockedMods.Clear()
        ModpackInstaller.WriteBlockedFile(rep, target)
        Check("empty list removed", Not File.Exists(listPath), listPath)
    End Sub

    ' ---------------------------------------------------------------
    ' Java requirement table: the patch level decides 17 vs 21
    ' ---------------------------------------------------------------

    Sub TestJavaRequirement()
        Console.WriteLine("[1c] JavaSelector.GetRequirement")

        Check("1.7.10 -> 8", JavaSelector.GetRequirement("1.7.10") = 8, JavaSelector.GetRequirement("1.7.10").ToString())
        Check("1.12.2 -> 8", JavaSelector.GetRequirement("1.12.2") = 8, JavaSelector.GetRequirement("1.12.2").ToString())
        Check("1.16.5 -> 8", JavaSelector.GetRequirement("1.16.5") = 8, JavaSelector.GetRequirement("1.16.5").ToString())
        Check("1.17.1 -> 16", JavaSelector.GetRequirement("1.17.1") = 16, JavaSelector.GetRequirement("1.17.1").ToString())
        Check("1.18.2 -> 17", JavaSelector.GetRequirement("1.18.2") = 17, JavaSelector.GetRequirement("1.18.2").ToString())
        Check("1.20.1 -> 17", JavaSelector.GetRequirement("1.20.1") = 17, JavaSelector.GetRequirement("1.20.1").ToString())
        Check("1.20.4 -> 17", JavaSelector.GetRequirement("1.20.4") = 17, JavaSelector.GetRequirement("1.20.4").ToString())
        Check("1.20.6 -> 21", JavaSelector.GetRequirement("1.20.6") = 21, JavaSelector.GetRequirement("1.20.6").ToString())
        Check("1.21.1 -> 21", JavaSelector.GetRequirement("1.21.1") = 21, JavaSelector.GetRequirement("1.21.1").ToString())
        Check("blank -> 8", JavaSelector.GetRequirement("") = 8)

        ' Selection: the smallest major that satisfies, not simply the newest.
        Dim sel As New JavaSelector()
        sel.Register(New JavaRuntime("C:\fake\jdk25", 25))
        sel.Register(New JavaRuntime("C:\fake\jdk21", 21))
        sel.Register(New JavaRuntime("C:\fake\jdk17", 17))

        Dim for121 = sel.SelectRuntime("1.21.1")
        Check("1.21.1 picks 21 not 25", for121 IsNot Nothing AndAlso for121.MajorVersion = 21,
              If(for121 Is Nothing, "nothing", for121.ToString()))

        Dim for120 = sel.SelectRuntime("1.20.1")
        Check("1.20.1 picks 17", for120 IsNot Nothing AndAlso for120.MajorVersion = 17,
              If(for120 Is Nothing, "nothing", for120.ToString()))

        Dim explicit25 = sel.SelectRuntime("1.21.1", 25)
        Check("explicit 25 honoured", explicit25 IsNot Nothing AndAlso explicit25.MajorVersion = 25,
              If(explicit25 Is Nothing, "nothing", explicit25.ToString()))

        Dim selOld As New JavaSelector()
        selOld.Register(New JavaRuntime("C:\fake\jdk8", 8))
        Check("reports nothing when too old", selOld.SelectRuntime("1.21.1") Is Nothing)
    End Sub

    ' ---------------------------------------------------------------
    ' Java mirrors: the official link must stay first, and a mirror may
    ' only take part when it can name the exact same archive.
    ' ---------------------------------------------------------------

    Sub TestJavaMirrors()
        Console.WriteLine("[1d] JavaProvisioner.CandidateUrls")

        Dim p As New JavaProvisioner()
        Check("two mirrors configured", p.Mirrors.Count = 2, p.Mirrors.Count.ToString())

        Dim info As New JavaDownloadInfo With {
            .Major = 21,
            .ImageType = "jre",
            .ReleaseName = "jdk-21.0.12.1+1",
            .Sha256 = "abc123",
            .Url = "https://github.com/adoptium/temurin21-binaries/releases/download/jdk-21.0.12.1%2B1/OpenJDK21U-jre_x64_windows_hotspot_21.0.12.1_1.zip"
        }

        Dim urls = p.CandidateUrls(info)
        Check("official first, then mirrors", urls.Count = 3, urls.Count.ToString())
        Check("first is the official link", urls(0) = info.Url)
        Check("tuna mirror built", urls(1) = "https://mirrors.tuna.tsinghua.edu.cn/Adoptium/21/jre/x64/windows/OpenJDK21U-jre_x64_windows_hotspot_21.0.12.1_1.zip", urls(1))
        Check("huawei mirror built", urls(2) = "https://mirrors.huaweicloud.com/adoptium/21/jre/x64/windows/OpenJDK21U-jre_x64_windows_hotspot_21.0.12.1_1.zip", urls(2))

        ' The percent-encoded +1 in the official URL must not leak into the
        ' mirror path: mirrors carry the decoded file name.
        Check("encoded +1 not inherited", Not urls(1).Contains("%2B"))

        ' A different major must rebuild the path, not reuse a cached one.
        Dim info17 As New JavaDownloadInfo With {
            .Major = 17, .ImageType = "jre",
            .Url = "https://github.com/adoptium/temurin17-binaries/releases/download/jdk-17.0.13%2B11/OpenJDK17U-jre_x64_windows_hotspot_17.0.13_11.zip"
        }
        Dim u17 = p.CandidateUrls(info17)
        Check("17 path uses major 17", u17(1).Contains("/Adoptium/17/"), u17(1))
        Check("17 keeps its own file name", u17(1).EndsWith("OpenJDK17U-jre_x64_windows_hotspot_17.0.13_11.zip"))

        ' No mirrors means official-only: the escape hatch for offline runs.
        p.Mirrors.Clear()
        Check("mirrors can be cleared", p.CandidateUrls(info).Count = 1)

        ' Nothing to try without a URL.
        Check("empty info yields nothing", p.CandidateUrls(Nothing).Count = 0)
        Check("blank url yields nothing", p.CandidateUrls(New JavaDownloadInfo()).Count = 0)
    End Sub

    ' ---------------------------------------------------------------
    ' OptiFine: the modern/legacy split decides which install path runs
    ' ---------------------------------------------------------------

    Sub TestOptiFineModern()
        Console.WriteLine("[2] OptiFineInstaller.IsModern")
        Check("1.20.1 modern", OptiFineInstaller.IsModern("1.20.1"))
        Check("1.14 modern", OptiFineInstaller.IsModern("1.14"))
        Check("1.13.2 legacy", Not OptiFineInstaller.IsModern("1.13.2"))
        Check("1.12.2 legacy", Not OptiFineInstaller.IsModern("1.12.2"))
        Check("1.7.10 legacy", Not OptiFineInstaller.IsModern("1.7.10"))
        Check("snapshot with w modern", OptiFineInstaller.IsModern("23w31a"))
        Check("1.8 legacy", Not OptiFineInstaller.IsModern("1.8"))
        Check("empty is legacy", Not OptiFineInstaller.IsModern(""))
    End Sub

    ' ---------------------------------------------------------------
    ' LiteLoader: composed JSON must inherit vanilla and carry the tweak
    ' ---------------------------------------------------------------

    Sub TestLiteLoaderJson()
        Console.WriteLine("[3] LiteLoaderInstaller writes a valid overlay")

        Dim layout As New GameLayout(Path.Combine(_root, "llgame"))
        ' A vanilla version has to exist first; the installer refuses otherwise.
        Directory.CreateDirectory(layout.VersionDir("1.12.2"))
        File.WriteAllText(layout.VersionJsonPath("1.12.2"),
            "{""id"":""1.12.2"",""mainClass"":""net.minecraft.client.main.Main""}")

        Dim inst As New LiteLoaderInstaller(layout)
        Dim build As New LiteLoaderBuild With {
            .MinecraftVersion = "1.12.2",
            .LoaderVersion = "1.12.2-R0.1",
            .TweakClass = "com.mumfrey.liteloader.launch.LiteLoaderTweaker",
            .LibrariesJson = "[{""name"":""com.mumfrey:liteloader:1.12.2-R0.1""}]"
        }

        Dim rep = inst.Install(build)
        Check("liteloader install ok", rep.Success, rep.Message)
        Check("liteloader version id", rep.VersionId = "1.12.2-LiteLoader", rep.VersionId)

        Dim jsonText = ""
        If File.Exists(rep.VersionJsonPath) Then jsonText = File.ReadAllText(rep.VersionJsonPath)
        Check("liteloader json written", jsonText.Length > 0)
        Check("liteloader inherits vanilla", jsonText.Contains("""inheritsFrom"":""1.12.2"""))
        Check("liteloader tweak class", jsonText.Contains("LiteLoaderTweaker"))
        Check("liteloader launchwrapper main",
              jsonText.Contains("net.minecraft.launchwrapper.Launch"))

        Dim parsed = Json.Parse(jsonText)
        Check("liteloader json parses", parsed IsNot Nothing)
        Check("liteloader id field", JsonAccess.StrPath(parsed, "id") = "1.12.2-LiteLoader",
              JsonAccess.StrPath(parsed, "id"))
        Check("liteloader libs present", JsonAccess.ArrPath(parsed, "libraries") IsNot Nothing,
              "libs null? " & (JsonAccess.ArrPath(parsed, "libraries") Is Nothing).ToString())

        ' Refuses when vanilla is missing.
        Dim build2 As New LiteLoaderBuild With {.MinecraftVersion = "1.20.9", .LoaderVersion = "x"}
        Dim rep2 = inst.Install(build2)
        Check("liteloader requires vanilla", Not rep2.Success, rep2.Message)
    End Sub

    ' ---------------------------------------------------------------
    ' Process monitor: exit detection and log capture
    ' ---------------------------------------------------------------

    Sub TestProcessMonitor()
        Console.WriteLine("[4] GameProcessMonitor exit + log capture")

        Dim work = Path.Combine(_root, "run")
        Directory.CreateDirectory(work)

        Dim monitor As New GameProcessMonitor()
        Dim exitArgs As GameExitEventArgs = Nothing
        Dim lines As New List(Of String)
        Dim gate As New Object()

        AddHandler monitor.OutputLine,
            Sub(s, e)
                SyncLock gate
                    lines.Add(e.Line)
                End SyncLock
            End Sub
        AddHandler monitor.Exited, Sub(s, e) exitArgs = e

        ' cmd exits with 3 immediately: a deterministic nonzero exit.
        Dim started = monitor.Start("cmd.exe", "/c echo hello-from-game & exit 3", work)
        Check("monitor started", started)
        Dim finished = monitor.WaitForExit(20000)
        Check("monitor saw exit", finished)
        Thread.Sleep(600)

        Check("exit event fired", exitArgs IsNot Nothing)
        If exitArgs IsNot Nothing Then
            Check("exit code captured", exitArgs.ExitCode = 3, exitArgs.ExitCode.ToString())
            Check("nonzero flagged", Not exitArgs.LooksNormal)
            Check("duration positive", exitArgs.RanFor.TotalMilliseconds > 0,
                  exitArgs.RanFor.TotalMilliseconds.ToString("F0") & "ms")
            Check("log path exists", File.Exists(exitArgs.LogPath), exitArgs.LogPath)
        End If

        SyncLock gate
            Check("stdout captured", lines.Exists(Function(l) l.Contains("hello-from-game")),
                  "lines=" & lines.Count)
        End SyncLock

        ' Clean exit is not treated as a crash.
        Dim monitor2 As New GameProcessMonitor()
        Dim exit2 As GameExitEventArgs = Nothing
        AddHandler monitor2.Exited, Sub(s, e) exit2 = e
        monitor2.Start("cmd.exe", "/c exit 0", work)
        monitor2.WaitForExit(20000)
        Thread.Sleep(600)
        Check("clean exit recognized", exit2 IsNot Nothing AndAlso exit2.LooksNormal,
              If(exit2 Is Nothing, "no event", exit2.ExitCode.ToString()))

        ' Missing java is reported, not thrown.
        Dim monitor3 As New GameProcessMonitor()
        Dim exit3 As GameExitEventArgs = Nothing
        AddHandler monitor3.Exited, Sub(s, e) exit3 = e
        Dim ok3 = monitor3.Start(Path.Combine(_root, "no-such-java.exe"), "-version", work)
        Check("missing java rejected", Not ok3)
        Check("missing java reported", exit3 IsNot Nothing AndAlso
              exit3.CrashReport IsNot Nothing AndAlso
              exit3.CrashReport.Cause = CrashCause.JavaMissing,
              If(exit3 Is Nothing, "no event", "cause=" & exit3.CrashReport.Cause.ToString()))
    End Sub

    ' ---------------------------------------------------------------
    ' Crash capture: the report the game writes must be picked up
    ' ---------------------------------------------------------------

    Sub TestCrashCapture()
        Console.WriteLine("[5] GameProcessMonitor picks up crash-reports")

        Dim work = Path.Combine(_root, "crashrun")
        Dim crashDir = Path.Combine(work, "crash-reports")
        Directory.CreateDirectory(crashDir)

        ' Stale report from an earlier session must be ignored.
        Dim stale = Path.Combine(crashDir, "crash-old.txt")
        File.WriteAllText(stale, "old crash, not ours")
        File.SetLastWriteTimeUtc(stale, DateTime.UtcNow.AddDays(-2))

        ' The "game" writes a crash report then dies, mirroring Minecraft.
        Dim script = Path.Combine(_root, "fakegame.bat")
        Dim reportPath = Path.Combine(crashDir, "crash-new.txt")
        File.WriteAllText(script,
            "@echo off" & (Convert.ToChar(13).ToString() & Convert.ToChar(10).ToString()) &
            "echo Starting fake game" & (Convert.ToChar(13).ToString() & Convert.ToChar(10).ToString()) &
            "> """ & reportPath & """ echo ---- Minecraft Crash Report ----" & (Convert.ToChar(13).ToString() & Convert.ToChar(10).ToString()) &
            ">> """ & reportPath & """ echo java.lang.OutOfMemoryError: Java heap space" & (Convert.ToChar(13).ToString() & Convert.ToChar(10).ToString()) &
            "exit 1" & (Convert.ToChar(13).ToString() & Convert.ToChar(10).ToString()))

        Dim monitor As New GameProcessMonitor()
        Dim exitArgs As GameExitEventArgs = Nothing
        AddHandler monitor.Exited, Sub(s, e) exitArgs = e

        monitor.Start("cmd.exe", "/c """ & script & """", work)
        monitor.WaitForExit(20000)
        Thread.Sleep(900)

        Check("crash exit event", exitArgs IsNot Nothing)
        If exitArgs IsNot Nothing Then
            Check("crash exit nonzero", Not exitArgs.LooksNormal, exitArgs.ExitCode.ToString())
            Check("crash report found", exitArgs.CrashReportPath = reportPath, exitArgs.CrashReportPath)
            Check("crash analyzed", exitArgs.CrashReport IsNot Nothing)
            If exitArgs.CrashReport IsNot Nothing Then
                Check("oom cause detected", exitArgs.CrashReport.Cause = CrashCause.OutOfMemory,
                      exitArgs.CrashReport.Cause.ToString())
                Check("advice present", exitArgs.CrashReport.Advice.Length > 0)
            End If
        End If

        Check("stale report untouched", File.ReadAllText(stale).Contains("old crash"))
    End Sub

    ' ---------------------------------------------------------------
    ' Instance scan: the version JSON, not the folder name, is the authority
    ' ---------------------------------------------------------------

    Sub TestInstanceScan()
        Console.WriteLine("[6] InstanceService scan/metadata")

        Dim root = Path.Combine(_root, "scanroot")
        Dim versions = Path.Combine(root, "versions")
        Directory.CreateDirectory(versions)

        ' A loader profile, named after what was installed.
        WriteInstanceJson(versions, "1.20.1-forge-47.2.0",
                          VersionNode("1.20.1-forge-47.2.0", "1.20.1", "net.minecraftforge:forge:1.20.1-47.2.0"))

        ' Renamed to something carrying neither version nor loader token.
        WriteInstanceJson(versions, "My Pack", VersionNode("My Pack", "1.19.2", ""))

        ' Plain vanilla.
        WriteInstanceJson(versions, "1.8.9", VersionNode("1.8.9", "", ""))

        ' A folder without a json is not an instance at all.
        Directory.CreateDirectory(Path.Combine(versions, "not-an-instance"))

        Dim svc As New InstanceService()
        svc.AddRoot(root)
        Dim found = svc.Scan()
        Check("scanned three instances", found.Count = 3, found.Count.ToString())

        Dim forge = found.Find(Function(x) x.Name = "1.20.1-forge-47.2.0")
        Check("loader folder found", forge IsNot Nothing)
        Check("loader detected from name", forge IsNot Nothing AndAlso forge.Loader = InstLoaderKind.Forge)
        Check("loader version split off", forge IsNot Nothing AndAlso forge.LoaderVersion = "47.2.0",
              If(forge Is Nothing, "", forge.LoaderVersion))
        Check("version comes from inheritsFrom", forge IsNot Nothing AndAlso forge.VersionId = "1.20.1",
              If(forge Is Nothing, "", forge.VersionId))

        Dim pack = found.Find(Function(x) x.Name = "My Pack")
        Check("renamed instance found", pack IsNot Nothing)
        Check("renamed keeps real version", pack IsNot Nothing AndAlso pack.VersionId = "1.19.2",
              If(pack Is Nothing, "", pack.VersionId))

        Dim vanilla = found.Find(Function(x) x.Name = "1.8.9")
        Check("vanilla is vanilla", vanilla IsNot Nothing AndAlso vanilla.Loader = InstLoaderKind.Vanilla)
        Check("vanilla version correct", vanilla IsNot Nothing AndAlso vanilla.VersionId = "1.8.9")
    End Sub

    ' ---------------------------------------------------------------
    ' Instance rename: folder, json, and jar must move together
    ' ---------------------------------------------------------------

    Sub TestInstanceRename()
        Console.WriteLine("[7] InstanceService rename")

        Dim root = Path.Combine(_root, "renameroot")
        Dim versions = Path.Combine(root, "versions")
        Directory.CreateDirectory(versions)
        WriteInstanceJson(versions, "1.20.1-forge-47.2.0",
                          VersionNode("1.20.1-forge-47.2.0", "", "net.minecraftforge:forge:1.20.1-47.2.0"))
        ' The client jar carries the same id; Resolve() derives its path from id.
        File.WriteAllBytes(Path.Combine(versions, "1.20.1-forge-47.2.0", "1.20.1-forge-47.2.0.jar"),
                           New Byte() {0})

        Dim svc As New InstanceService()
        svc.AddRoot(root)
        Dim inst = svc.Scan()(0)
        Check("pre-rename version read from folder", inst.VersionId = "1.20.1", inst.VersionId)
        Check("pre-rename loader read from folder", inst.Loader = InstLoaderKind.Forge, inst.Loader.ToString())

        ' Validation is what stops a rename escaping versions\ or creating a name
        ' Windows silently trims.
        Check("blank name rejected", InstanceService.ValidateName("  ") <> "")
        Check("path separator rejected", InstanceService.ValidateName("a" & Path.DirectorySeparatorChar & "b") <> "")
        Check("dotdot rejected", InstanceService.ValidateName("..") <> "")
        Check("trailing dot rejected", InstanceService.ValidateName("abc.") <> "")
        ' Reserved device names cannot hold a folder: the directory is never really
        ' created and writes go to the device, so they must be rejected up front.
        Check("con rejected", InstanceService.ValidateName("con") <> "")
        Check("CON rejected case-insensitively", InstanceService.ValidateName("CON") <> "")
        Check("nul rejected", InstanceService.ValidateName("nul") <> "")
        Check("com1 rejected", InstanceService.ValidateName("com1") <> "")
        Check("lpt9 rejected", InstanceService.ValidateName("lpt9") <> "")
        Check("con with extension rejected", InstanceService.ValidateName("con.txt") <> "")
        Check("console name is not over-rejected", InstanceService.ValidateName("console") = "")
        Check("com10 is not reserved", InstanceService.ValidateName("com10") = "")
        Check("good name accepted", InstanceService.ValidateName("我的整合包") = "",
              InstanceService.ValidateName("我的整合包"))

        svc.Rename(inst, "我的整合包")
        Dim target = Path.Combine(versions, "我的整合包")
        Check("folder renamed", Directory.Exists(target))
        Check("old folder gone", Not Directory.Exists(Path.Combine(versions, "1.20.1-forge-47.2.0")))
        Check("json followed", File.Exists(Path.Combine(target, "我的整合包.json")))
        Check("jar followed", File.Exists(Path.Combine(target, "我的整合包.jar")))

        ' A renamed instance must still launch. Resolve() finds the client jar only
        ' when its file name matches the id read from the json, so a rename that
        ' moved just the folder would list fine and then fail to launch.
        Dim resolved = New VersionResolver(New GameLayout(root)).Resolve("我的整合包")
        Check("renamed instance resolves its jar",
              String.Equals(resolved.JarPath, Path.Combine(target, "我的整合包.jar"), StringComparison.OrdinalIgnoreCase),
              resolved.JarPath)

        ' And a later scan must still report the real Minecraft version and loader,
        ' or mod filtering would query Modrinth for "我的整合包".
        Dim rescanned = svc.Scan()(0)
        Check("version survives rename", rescanned.VersionId = "1.20.1", rescanned.VersionId)
        Check("loader survives rename", rescanned.Loader = InstLoaderKind.Forge, rescanned.Loader.ToString())
        Check("loader version survives rename", rescanned.LoaderVersion = "47.2.0", rescanned.LoaderVersion)

        ' Renaming onto an existing instance must destroy neither one.
        WriteInstanceJson(versions, "taken", VersionNode("taken", "", ""))
        Dim blocked = False
        Try
            svc.Rename(rescanned, "taken")
        Catch ex As ArgumentException
            blocked = True
        Catch ex As InvalidOperationException
            blocked = True
        End Try
        Check("collision rejected", blocked)
        Check("renamed folder intact", File.Exists(Path.Combine(target, "我的整合包.json")))
        Check("collision target intact", File.Exists(Path.Combine(versions, "taken", "taken.json")))
    End Sub

    ' ---------------------------------------------------------------
    ' Per-instance settings: overrides write, clear, and survive a rescan
    ' ---------------------------------------------------------------

    Sub TestInstanceSettings()
        Console.WriteLine("[8] InstanceService per-instance settings")

        Dim root = Path.Combine(_root, "settingsroot")
        Dim versions = Path.Combine(root, "versions")
        Directory.CreateDirectory(versions)
        WriteInstanceJson(versions, "1.20.1", VersionNode("1.20.1", "", ""))

        Dim svc As New InstanceService()
        svc.AddRoot(root)
        Dim inst = svc.Scan()(0)

        ' Fresh scan: no overrides, everything inherits.
        Check("fresh instance has no overrides", Not inst.HasSettingOverrides())
        Check("fresh memory is inherit-zero", inst.MemoryMb = 0, inst.MemoryMb.ToString())
        Check("fresh window is inherit-zero", inst.WindowWidth = 0 AndAlso inst.WindowHeight = 0)

        ' Save overrides. Values > 0 are written into the version json; the UI
        ' reads them back through Scan, so the file, not the object, is the truth.
        inst.MemoryMb = 4096
        inst.WindowWidth = 1600
        inst.WindowHeight = 900
        svc.SaveSettings(inst)
        Check("overrides visible after save", inst.HasSettingOverrides())

        Dim rescanned = svc.Scan()(0)
        Check("memory survives rescan", rescanned.MemoryMb = 4096, rescanned.MemoryMb.ToString())
        Check("width survives rescan", rescanned.WindowWidth = 1600, rescanned.WindowWidth.ToString())
        Check("height survives rescan", rescanned.WindowHeight = 900, rescanned.WindowHeight.ToString())
        Check("overrides survive rescan", rescanned.HasSettingOverrides())

        ' The json must stay a valid version file: SaveSettings edits in place.
        Dim node = Json.Parse(File.ReadAllText(Path.Combine(versions, "1.20.1", "1.20.1.json")))
        Check("json still parses", node IsNot Nothing)
        Check("id untouched", node IsNot Nothing AndAlso
              JsonAccess.StrPath(node, "id") = "1.20.1",
              If(node Is Nothing, "", JsonAccess.StrPath(node, "id")))
        Check("mainClass untouched", node IsNot Nothing AndAlso
              JsonAccess.StrPath(node, "mainClass") = "net.minecraft.client.main.Main")

        ' Zeroing every field clears the override keys entirely, so a later
        ' global-settings change reaches this instance again (the UI's
        ' "blank clears the override" contract).
        rescanned.MemoryMb = 0
        rescanned.WindowWidth = 0
        rescanned.WindowHeight = 0
        svc.SaveSettings(rescanned)
        Check("cleared instance has no overrides", Not rescanned.HasSettingOverrides())
        Dim text = File.ReadAllText(Path.Combine(versions, "1.20.1", "1.20.1.json"))
        Check("override keys removed from json", Not text.Contains("lodestoneMemoryMb") AndAlso
              Not text.Contains("lodestoneWindowWidth") AndAlso Not text.Contains("lodestoneWindowHeight"))
        Dim final = svc.Scan()(0)
        Check("rescan after clear inherits", final.MemoryMb = 0 AndAlso final.WindowWidth = 0)

        ' SaveSettings on a missing json must be a no-op, not an exception: the
        ' UI calls it after AddRoot on any instance the user touched.
        Dim orphan As New GameInstance With {
            .Name = "no-such",
            .RootPath = root,
            .VersionId = "no-such"
        }
        Dim threw = False
        Try
            svc.SaveSettings(orphan)
        Catch
            threw = True
        End Try
        Check("missing json is a no-op", Not threw)
    End Sub

    ''' <summary>Minimal installed-version node, built as data so no quote soup.</summary>
    Private Function VersionNode(id As String, inheritsFrom As String, library As String) As Dictionary(Of String, Object)
        Dim node As New Dictionary(Of String, Object)()
        node("id") = id
        node("mainClass") = "net.minecraft.client.main.Main"
        If Not String.IsNullOrEmpty(inheritsFrom) Then node("inheritsFrom") = inheritsFrom
        If Not String.IsNullOrEmpty(library) Then
            ' "lib" is a VB reserved word (Declare ... Lib); name it libNode.
            Dim libNode As New Dictionary(Of String, Object)()
            libNode("name") = library
            node("libraries") = New List(Of Object) From {libNode}
        Else
            node("libraries") = New List(Of Object)()
        End If
        Return node
    End Function

    Private Sub WriteInstanceJson(versionsDir As String, name As String, node As Dictionary(Of String, Object))
        Dim dir = Path.Combine(versionsDir, name)
        Directory.CreateDirectory(dir)
        File.WriteAllText(Path.Combine(dir, name & ".json"),
                          JsonAccess.Serialize(node, True), New UTF8Encoding(False))
    End Sub

    ' ---------------------------------------------------------------
    ' HttpPost keeps error bodies (auth flows branch on them)
    ' ---------------------------------------------------------------

    Sub TestHttpPostFailure()
        Console.WriteLine("[9] HttpPost error handling")

        Dim r = HttpPost.PostJson("http://127.0.0.1:1/nothing-listens", "{""a"":1}")
        Check("connection refused reported", Not r.Success, r.ErrorMessage)
        Check("no fake status", r.StatusCode = 0, r.StatusCode.ToString())

        Dim r2 = HttpPost.PostForm("", New Dictionary(Of String, String))
        Check("empty url rejected", Not r2.Success, r2.ErrorMessage)
    End Sub

    ' ---------------------------------------------------------------
    ' Zip helpers
    ' ---------------------------------------------------------------

    Private Function MakeZip(fileName As String, entryName As String, content As String) As String
        Dim zipPath = Path.Combine(_root, fileName)
        If File.Exists(zipPath) Then File.Delete(zipPath)
        Using archive = ZipFile.Open(zipPath, ZipArchiveMode.Create)
            Dim e = archive.CreateEntry(entryName)
            Using s = e.Open()
                Dim bytes = Encoding.UTF8.GetBytes(content)
                s.Write(bytes, 0, bytes.Length)
            End Using
        End Using
        Return zipPath
    End Function

    Private Sub WriteEntry(zipPath As String, entryName As String, content As String)
        Using archive = ZipFile.Open(zipPath, ZipArchiveMode.Update)
            Dim e = archive.CreateEntry(entryName)
            Using s = e.Open()
                Dim bytes = Encoding.UTF8.GetBytes(content)
                s.Write(bytes, 0, bytes.Length)
            End Using
        End Using
    End Sub

End Module
