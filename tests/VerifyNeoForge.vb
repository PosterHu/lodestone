Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Installer
Imports Lodestone.Launching
Imports Lodestone.Versioning

''' <summary>
''' End-to-end NeoForge install: download the real installer, run it with a real
''' JDK, and confirm it produces a usable version JSON.
''' Mirrors VerifyForge; NeoForge encodes MC version in its loader version.
''' </summary>
Module VerifyNeoForge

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

    Sub Main(args As String())
        Console.OutputEncoding = Encoding.UTF8
        ' 1.21.1 is the default target: NeoForge 1.20.4 pins a library that no
        ' reachable repository serves, so 1.21.1 is the newest version that
        ' completes end to end here.
        Dim mcVersion = If(args.Length > 0, args(0), "1.21.1")

        _root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location), "neoforge_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== NeoForge end-to-end install ===")
        Console.WriteLine("mc: " & mcVersion)
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Dim layout As New GameLayout(_root)

        Directory.CreateDirectory(layout.VersionDir(mcVersion))

        ' NeoForge's installer validates the vanilla manifest and downloads the
        ' client jar itself, so a stub JSON fails with "info missing from
        ' manifest". Fetch the real version doc instead — that is what a real
        ' install would have on disk.
        Dim manifestText = HttpText.TryGet({
            "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json",
            "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json"}, CancellationToken.None)
        Check("version manifest fetched", manifestText <> "",
              manifestText.Length & " chars")
        If manifestText = "" Then Finish() : Return

        Dim manifest = VersionManifestParser.Parse(manifestText)
        Dim summary = manifest.Find(mcVersion)
        Check("mc version in manifest", summary IsNot Nothing,
              If(summary Is Nothing, "not found", summary.Url))
        If summary Is Nothing Then Finish() : Return

        Dim versionDoc = HttpText.TryGet(summary.Url, CancellationToken.None)
        Check("version doc fetched", versionDoc <> "", versionDoc.Length & " chars")
        If versionDoc = "" Then Finish() : Return

        File.WriteAllText(layout.VersionJsonPath(mcVersion), versionDoc, New UTF8Encoding(False))
        ' The official doc carries a client download; without it the installer
        ' has nothing to fetch.
        Dim docNode = Json.Parse(versionDoc)
        Check("client download present",
              JsonAccess.StrPath(docNode, "downloads", "client", "url") <> "",
              JsonAccess.StrPath(docNode, "downloads", "client", "url"))

        File.WriteAllText(Path.Combine(_root, "launcher_profiles.json"),
            "{""profiles"":{},""settings"":{},""version"":3}")

        Dim javaHome = FindJavaHome()
        Check("java found", javaHome <> "", javaHome)
        If javaHome = "" Then Finish() : Return

        Dim sel As New JavaSelector()
        Dim rt = JavaSelector.DetectFromFolder(javaHome)
        Check("java probed", rt IsNot Nothing AndAlso rt.IsUsable(),
              If(rt Is Nothing, "null", rt.ToString()))
        If rt Is Nothing Then Finish() : Return
        sel.Register(rt)
        Console.WriteLine("  java major: " & rt.MajorVersion)
        Console.WriteLine()

        ' Version matching is the risky part for NeoForge: 20.4.x must map to 1.20.4.
        Dim matched = LoaderInstaller.NeoForgeMatchesMinecraft("20.4.237", "1.20.4")
        Check("version matcher 20.4.237 -> 1.20.4", matched, matched.ToString())
        Dim notMatched = LoaderInstaller.NeoForgeMatchesMinecraft("21.1.9", "1.20.4")
        Check("version matcher rejects 21.1.9 for 1.20.4", Not notMatched, notMatched.ToString())

        ' The post-1.x scheme keeps every Minecraft component in the loader
        ' version, so 26.1.2 builds are 26.1.2.x. The old rule compared loader
        ' part 0 against the SECOND component, which read 26.1.2 as 1.2 and
        ' matched nothing -- a version NeoForge really publishes reported zero
        ' available builds.
        Check("version matcher 26.1.2.129 -> 26.1.2",
              LoaderInstaller.NeoForgeMatchesMinecraft("26.1.2.129", "26.1.2"))
        Check("version matcher 26.1.2.71 -> 26.1.2 (older build)",
              LoaderInstaller.NeoForgeMatchesMinecraft("26.1.2.71", "26.1.2"))
        Check("version matcher 26.2.0.95 rejects 26.1.2",
              Not LoaderInstaller.NeoForgeMatchesMinecraft("26.2.0.95", "26.1.2"))
        Check("version matcher 26.3.0.119 rejects 26.1.2",
              Not LoaderInstaller.NeoForgeMatchesMinecraft("26.3.0.119", "26.1.2"))
        Check("version matcher handles a beta suffix",
              LoaderInstaller.NeoForgeMatchesMinecraft("26.1.2.40-beta", "26.1.2"))

        ' A blocked coordinate must be named, not reported as a generic installer
        ' crash. Feed it the exact line the NeoForge installer prints.
        Dim blockedLine = "These libraries failed to download. Try again." &
                          Convert.ToChar(10) & "net.neoforged:JarJarFileSystems:0.4.0@jar"
        Dim gaps = LoaderInstaller.FindKnownUpstreamGaps(blockedLine)
        Check("blocked coordinate detected", gaps.Count = 1, gaps.Count.ToString())
        ' An unrelated failure must not be mislabelled as the known gap.
        Dim noGap = LoaderInstaller.FindKnownUpstreamGaps("java.lang.OutOfMemoryError")
        Check("unrelated failure not mislabelled", noGap.Count = 0, noGap.Count.ToString())

        Dim installer As New LoaderInstaller(layout, Nothing, sel)
        ' NeoForge 1.20.4 pins JarJarFileSystems:0.4.0, which no reachable maven
        ' serves. A verified hand-supplied copy in this folder completes the
        ' install; absent, the run reports the gap instead of failing obscurely.
        ' Assembly lives in tests\bin\Release\, so the repo root is four levels up.
        Dim repoRoot = GetType(VerifyNeoForge).Assembly.Location
        For i As Integer = 1 To 4
            repoRoot = Path.GetDirectoryName(repoRoot)
        Next
        installer.LocalLibrarySeedDir = Path.Combine(repoRoot, "local-libs")
        Console.WriteLine("seed dir: " & installer.LocalLibrarySeedDir)
        Console.WriteLine()
        Dim builds = installer.GetLoaderBuilds(LoaderKind.NeoForge, mcVersion, CancellationToken.None)
        Check("neoforge builds listed", builds.Count > 0, builds.Count & " builds")
        If builds.Count = 0 Then Finish() : Return

        ' NeoForge versions are not ordered lexically by the maven feed; pick the
        ' highest by numeric component rather than list position.
        Dim build = NewestBuild(builds)
        Console.WriteLine("  chosen build: " & build.LoaderVersion)
        Console.WriteLine("  installer: " & build.InstallerUrl)
        Console.WriteLine()
        Console.WriteLine("--- installing (this downloads and runs the installer) ---")

        Dim lastPct = -1
        Dim report = installer.Install(build, CancellationToken.None,
            Sub(pct, msg)
                Dim bucket = CInt(Math.Floor(pct / 10)) * 10
                If bucket <> lastPct Then
                    lastPct = bucket
                    Console.WriteLine("  [" & pct.ToString("F0").PadLeft(3) & "%] " & msg)
                End If
            End Sub)

        Console.WriteLine()
        Console.WriteLine("  success: " & report.Success)
        Console.WriteLine("  message: " & report.Message)
        If report.VersionId <> "" Then Console.WriteLine("  versionId: " & report.VersionId)
        If report.FailedItems.Count > 0 Then
            For Each f In report.FailedItems
                Console.WriteLine("  failed: " & f)
            Next
        End If
        If Not report.Success AndAlso Not String.IsNullOrEmpty(report.InstallerLog) Then
            Console.WriteLine()
            Console.WriteLine("--- installer log (tail) ---")
            Dim lines = report.InstallerLog.Replace(Convert.ToChar(13).ToString(), "").Split(Convert.ToChar(10))
            Dim start = Math.Max(0, lines.Length - 40)
            For i = start To lines.Length - 1
                Console.WriteLine("  | " & lines(i))
            Next
        End If
        Console.WriteLine()

        ' A version pinned to a coordinate no repository serves cannot succeed by
        ' design. Accept that one identified outcome as expected, otherwise the
        ' suite carries a permanently red assertion that hides real regressions.
        Dim knownGap = (Not report.Success) AndAlso
                       LoaderInstaller.FindKnownUpstreamGaps(report.InstallerLog).Count > 0
        If knownGap Then
            Check("stopped on known upstream gap", True, report.Message)
            Console.WriteLine("  note: this version stays uninstallable until the artifact is published")
        Else
            Check("install reported success", report.Success, report.Message)
        End If

        If report.Success Then
            Check("version json written", File.Exists(report.VersionJsonPath), report.VersionJsonPath)
            Dim text = File.ReadAllText(report.VersionJsonPath)
            Check("json non-trivial", text.Length > 500, text.Length & " chars")
            Dim node = Json.Parse(text)
            Check("json parses", node IsNot Nothing)
            Check("has mainClass", Not String.IsNullOrEmpty(JsonAccess.StrPath(node, "mainClass")),
                  JsonAccess.StrPath(node, "mainClass"))
            Check("has libraries", JsonAccess.ArrPath(node, "libraries") IsNot Nothing,
                  If(JsonAccess.ArrPath(node, "libraries") Is Nothing, "null",
                     JsonAccess.ArrPath(node, "libraries").Count & " libs"))

            ' SelectRuntime needs the *Minecraft* version: the loader version id
        ' ("neoforge-21.1.268") carries a prefix, so its leading integer is 0 and
        ' the requirement lands on the 1.x floor, which Java 21 can never match.
        Dim probe = ProbeLaunch(layout, mcVersion)
            Check("launch command builds", probe <> "", If(probe = "", "empty", probe.Length & " chars"))
        End If

        Finish()
    End Sub

    ''' <summary>Picks the highest version by numeric components, not list order.</summary>
    Private Function NewestBuild(builds As List(Of LoaderBuild)) As LoaderBuild
        Dim best = builds(0)
        For Each b In builds
            If CompareVersions(b.LoaderVersion, best.LoaderVersion) > 0 Then best = b
        Next
        Return best
    End Function

    Private Function CompareVersions(a As String, b As String) As Integer
        Dim pa = a.Split("."c), pb = b.Split("."c)
        Dim n = Math.Min(pa.Length, pb.Length)
        For i = 0 To n - 1
            Dim x As Integer, y As Integer
            Integer.TryParse(pa(i), x) : Integer.TryParse(pb(i), y)
            If x <> y Then Return x.CompareTo(y)
        Next
        Return pa.Length.CompareTo(pb.Length)
    End Function

    Private Function ProbeLaunch(layout As GameLayout, versionId As String) As String
        Try
            Dim selector As New JavaSelector()
            Dim home = FindJavaHome()
            If home <> "" Then selector.Register(JavaSelector.DetectFromFolder(home))

            Dim rt = selector.SelectRuntime(versionId)
            If rt Is Nothing Then
                Console.WriteLine("  no java matched the requirement for " & versionId)
                Return ""
            End If

            Dim session As New Lodestone.Accounts.AccountSession(
                "Probe",
                Lodestone.Accounts.OfflineAccountProvider.GenerateOfflineUuid("Probe"),
                "0",
                "legacy",
                Lodestone.Accounts.SessionState.Valid)

            Dim node = Json.Parse(File.ReadAllText(layout.VersionJsonPath(versionId)))
            Dim mainClass = JsonAccess.StrPath(node, "mainClass")
            If String.IsNullOrEmpty(mainClass) Then
                Console.WriteLine("  installed json has no mainClass")
                Return ""
            End If

            Dim inst As New Lodestone.Instances.GameInstance With {
                .Name = "probe",
                .RootPath = layout.Root,
                .VersionId = versionId
            }

            Dim req As New LaunchRequest With {
                .Instance = inst,
                .Session = session,
                .Java = rt,
                .MaxMemoryMb = 2048
            }

            Dim cmd = New LaunchCommandBuilder().Build(req, mainClass, "")
            If Not String.IsNullOrEmpty(cmd) Then
                Console.WriteLine("  java line: " & cmd.Substring(0, Math.Min(150, cmd.Length)) & "...")
            End If
            Return If(cmd Is Nothing, "", cmd)
        Catch ex As Exception
            Console.WriteLine("  launch probe exception: " & ex.GetType().Name & ": " & ex.Message)
            Return ""
        End Try
    End Function

    ''' <summary>
    ''' Locate a JDK/JRE for NeoForge 1.21.x, which needs Java 21.
    ''' Java 25 is deliberately not preferred: the installer and the game are
    ''' both tuned for 21 here, so an exact 21 wins over a newer major.
    ''' Order: JAVA_HOME, then &lt;repo&gt;\runtime\java-21, then any other
    ''' provisioned runtime, then the standard Windows install locations.
    ''' </summary>
    Private Function FindJavaHome() As String
        Dim candidates As New List(Of String)

        Dim home = Environment.GetEnvironmentVariable("JAVA_HOME")
        If Not String.IsNullOrEmpty(home) Then candidates.Add(home)

        Dim repoRoot = Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location)
        For i As Integer = 1 To 3
            If String.IsNullOrEmpty(repoRoot) Then Exit For
            repoRoot = Path.GetDirectoryName(repoRoot)
        Next
        If Not String.IsNullOrEmpty(repoRoot) Then
            Dim runtimeDir = Path.Combine(repoRoot, "runtime")
            ' Exact Java 21 first.
            Dim preferred = Path.Combine(runtimeDir, "java-21")
            If File.Exists(Path.Combine(preferred, "bin", "java.exe")) Then candidates.Add(preferred)
            If Directory.Exists(runtimeDir) Then
                For Each d In Directory.GetDirectories(runtimeDir)
                    If File.Exists(Path.Combine(d, "bin", "java.exe")) Then candidates.Add(d)
                Next
            End If
        End If

        candidates.Add("C:\Program Files\Java")
        candidates.Add("C:\Program Files\Eclipse Adoptium")

        For Each c In candidates
            If Not Directory.Exists(c) Then Continue For
            If File.Exists(Path.Combine(c, "bin", "java.exe")) Then Return c
            For Each d In Directory.GetDirectories(c)
                If File.Exists(Path.Combine(d, "bin", "java.exe")) Then Return d
            Next
        Next
        Return ""
    End Function

    Private Sub Finish()
        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Console.WriteLine("artifacts kept at: " & _root)
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

End Module
