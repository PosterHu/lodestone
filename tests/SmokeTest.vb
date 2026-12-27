Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports Lodestone.Settings
Imports Lodestone.Core
Imports Lodestone.Tasks
Imports Lodestone.Downloads
Imports Lodestone.Accounts
Imports Lodestone.Instances
Imports Lodestone.Launching
Imports Lodestone.Crash

Module SmokeTest

    Private _fail As Integer = 0
    Private _pass As Integer = 0

    ' Scratch next to the exe: on sandboxed hosts %TEMP% may be denied to child
    ' processes while the exe's own directory is writable. Keeps the tests hermetic.
    Private ReadOnly _scratch As String =
        IO.Path.Combine(IO.Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location), "smoketest-scratch")

    Private Function ScratchFile(ext As String) As String
        IO.Directory.CreateDirectory(_scratch)
        Return IO.Path.Combine(_scratch, Guid.NewGuid().ToString("N") & ext)
    End Function

    Private Sub CleanScratch()
        Try
            If IO.Directory.Exists(_scratch) Then IO.Directory.Delete(_scratch, True)
        Catch
        End Try
    End Sub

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
        Console.OutputEncoding = Text.Encoding.UTF8
        Console.WriteLine("=== Lodestone.Core smoke test ===")
        Console.WriteLine()

        TestSettings()
        TestLayering()
        TestTasks()
        TestDownloads()
        TestDownloader()
        TestDownloadConcurrency()
        TestCrash()
        TestAccounts()
        TestJava()
        TestLaunchCommand()
        TestInstances()

        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        CleanScratch()
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

    Sub TestSettings()
        Console.WriteLine("[1] SettingRegistry")
        Dim reg As New SettingRegistry()
        reg.Register(New SettingDef("LaunchRamType", "auto", SettingScope.Inherit, SettingValueType.Text, "启动"))
        reg.Register(New SettingDef("LaunchRamCustom", 2048, SettingScope.Inherit, SettingValueType.Whole, "启动"))
        reg.Register(New SettingDef("SystemCount", 0, SettingScope.GlobalOnly, SettingValueType.Whole, "系统"))

        Check("register 3 keys", reg.Count = 3, "count=" & reg.Count)
        Check("lookup case-insensitive", reg.TryGet("launchramtype") IsNot Nothing)
        Check("category filter", reg.ByCategory("启动").Count = 2)
        Check("require missing throws", Throws(Function() reg.Require("nope")))

        Dim def = reg.Require("LaunchRamCustom")
        Check("coerce string to int", CInt(def.Coerce("4096")) = 4096)
        Check("coerce null to default", CInt(def.Coerce(Nothing)) = 2048)
    End Sub

    Sub TestLayering()
        Console.WriteLine("[2] LayeredSettings (global -> preset -> instance)")
        Dim reg As New SettingRegistry()
        reg.Register(New SettingDef("Ram", 1024, SettingScope.Inherit, SettingValueType.Whole, "启动"))
        reg.Register(New SettingDef("Count", 0, SettingScope.GlobalOnly, SettingValueType.Whole, "系统"))

        Dim g As New MemorySettingStore()
        Dim inst As New MemorySettingStore()
        g.Write("Ram", 2048)
        g.Write("Count", 7)

        Dim layered As New LayeredSettings(reg, g, inst)
        Check("inherits global", CInt(layered.Get(Of Integer)("Ram")) = 2048, layered.Get(Of Integer)("Ram").ToString())
        Check("not overridden initially", Not layered.IsOverridden("Ram"))

        layered.SetInstanceValue("Ram", 8192)
        Check("instance override wins", CInt(layered.Get(Of Integer)("Ram")) = 8192)
        Check("override recorded", layered.IsOverridden("Ram"))
        Check("other key still inherited", CInt(layered.Get(Of Integer)("Count")) = 7)

        layered.ClearInstanceValue("Ram")
        Check("reset to inherited", CInt(layered.Get(Of Integer)("Ram")) = 2048)
        Check("override cleared", Not layered.IsOverridden("Ram"))

        Check("global-only rejects override", Throws(Sub() layered.SetInstanceValue("Count", 1)))

        Dim preset As New Dictionary(Of String, Object) From {{"Ram", 6144}}
        Dim layered2 As New LayeredSettings(reg, g, New MemorySettingStore(), preset)
        Check("preset beats global", CInt(layered2.Get(Of Integer)("Ram")) = 6144)

        Dim exp = layered2.Export(False)
        Check("export resolves all keys", exp.Count = 2, "keys=" & exp.Count)
    End Sub

    Sub TestTasks()
        Console.WriteLine("[3] TaskEngine")
        Dim cts As New Threading.CancellationTokenSource()
        Dim progressReports As New List(Of Double)
        Dim seq As New TaskSequence("完整流程", cts.Token)

        Dim t1 As New ActionTask("步骤A", cts.Token, Sub(rep)
                                                          rep(50, "A一半")
                                                          rep(100, "A完成")
                                                      End Sub)
        Dim t2 As New ActionTask("步骤B", cts.Token, Sub(rep)
                                                          Threading.Thread.Sleep(20)
                                                          rep(100, "B完成")
                                                      End Sub)
        seq.Add(t1, 1.0)
        seq.Add(t2, 3.0)

        AddHandler seq.ProgressChanged, Sub(s, e) progressReports.Add(e.OverallPercent)

        Dim runner As New TaskRunner()
        Dim state = runner.RunBlocking(seq, 10000)
        Check("sequence succeeded", state = TaskState.Succeeded, state.ToString())
        Check("final percent 100", seq.Percent >= 99.9, seq.Percent.ToString("F1"))
        Check("progress reported", progressReports.Count > 0, "reports=" & progressReports.Count)

        ' weighted: t1 is weight 1 of total 4, so after t1 done overall ~25%
        Dim afterFirst = progressReports.Where(Function(p) p > 24 AndAlso p < 26).Any()
        Check("weighted progress (1:3)", afterFirst, "saw ~25%")

        ' failure path
        Dim bad As New ActionTask("会失败", cts.Token, Sub(rep)
                                                              Throw New InvalidOperationException("测试异常")
                                                          End Sub)
        Dim runner2 As New TaskRunner()
        Dim failedState = runner2.RunBlocking(bad, 5000)
        Check("failure recorded", failedState = TaskState.Failed, failedState.ToString())

        ' cancellation
        Dim cts2 As New Threading.CancellationTokenSource()
        cts2.Cancel()
        Dim canceled As New ActionTask("被取消", cts2.Token, Sub(rep) rep(50, "x"))
        Dim runner3 As New TaskRunner()
        Check("cancel honored", runner3.RunBlocking(canceled, 5000) = TaskState.Canceled)
    End Sub

    Sub TestDownloads()
        Console.WriteLine("[4] DownloadSource (multi-source fallback)")
        Dim good As New DownloadSource("好的源", SourceKind.Official, "https://good.test/api/", 20)
        Dim bad As New DownloadSource("坏的源", SourceKind.Bmclapi, "https://bad.test/api", 10)
        Dim chain As New SourceChain("version-manifest", {bad, good})

        Check("sorted by priority", chain.Sources(0).Name = "坏的源", chain.Sources(0).Name)
        Check("url join trims slash", good.BuildUrl("/v1/manifest") = "https://good.test/api/v1/manifest", good.BuildUrl("/v1/manifest"))

        Dim tried As New List(Of String)
        Dim result = chain.TryEach(Of String)(Function(src)
                                                  tried.Add(src.Name)
                                                  If src.Name = "坏的源" Then Throw New Exception("模拟超时")
                                                  Return "ok:" & src.Name
                                              End Function)
        Check("fallback to working source", result = "ok:好的源", result)
        Check("tried both in order", tried.Count = 2, String.Join(",", tried))
        Check("winner cached", chain.Preferred.Name = "好的源", chain.Preferred.Name)

        Dim def = DownloadSourceRegistry.CreateDefault()
        Check("default chains seeded", def.Keys.Count >= 7, "chains=" & def.Keys.Count)
        Check("fabric chain exists", def.TryGetChain("fabric") IsNot Nothing)
    End Sub

    Sub TestDownloader()
        Console.WriteLine("[4b] Downloader transport")

        Check("format bytes small", Downloader.FormatBytes(512) = "512 B", Downloader.FormatBytes(512))
        Check("format bytes kb", Downloader.FormatBytes(2048) = "2.0 KB", Downloader.FormatBytes(2048))
        Check("format bytes mb", Downloader.FormatBytes(3 * 1024 * 1024) = "3.0 MB", Downloader.FormatBytes(3 * 1024 * 1024))
        Check("format bytes unknown", Downloader.FormatBytes(-1) = "?", Downloader.FormatBytes(-1))

        Dim tmp = ScratchFile(".txt")
        System.IO.File.WriteAllText(tmp, "abc", Text.Encoding.ASCII)
        Try
            Dim sha = Downloader.ComputeSha1(tmp)
            Check("sha1 of abc", sha = "a9993e364706816aba3e25717850c26c9cd0d89d", sha)
            Check("sha1 is lowercase hex", sha.ToLowerInvariant() = sha AndAlso sha.Length = 40)
        Finally
            System.IO.File.Delete(tmp)
        End Try

        Dim absItem As New DownloadItem("https://example.test/a.jar", "a.jar")
        Dim relItem As New DownloadItem("net/minecraft/a.jar", "a.jar")
        Check("absolute url detected", absItem.IsAbsoluteUrl)
        Check("relative url detected", Not relItem.IsAbsoluteUrl)

        ' Existing file with unknown hash is skipped without touching the network.
        Dim skipPath = ScratchFile(".bin")
        System.IO.File.WriteAllBytes(skipPath, New Byte() {1, 2, 3, 4})
        Try
            Dim dl As New Downloader()
            Dim skipItem As New DownloadItem("https://example.test/x.bin", skipPath)
            Dim r = dl.Download(skipItem, New Threading.CancellationToken(False))
            Check("existing file skipped", r.Success AndAlso r.BytesDownloaded = 4, r.ToString())
            Check("skip reports local source", r.UsedSource = "已有文件", r.UsedSource)
        Finally
            System.IO.File.Delete(skipPath)
        End Try

        ' Unknown chain + relative url must fail cleanly, not throw.
        Dim badDl As New Downloader()
        Dim badItem As New DownloadItem("relative/thing.jar", ScratchFile(".none"))
        badItem.SourceChainKey = "no-such-chain"
        Dim badResult = badDl.Download(badItem, New Threading.CancellationToken(False))
        Check("unknown chain fails gracefully", Not badResult.Success)
        Check("failure carries message", Not String.IsNullOrEmpty(badResult.ErrorMessage), badResult.ErrorMessage)

        Dim normalDl As New Downloader(DownloadSourceRegistry.CreateDefault(), 1048576)
        Check("custom concurrency", normalDl.MaxConcurrency = 8)
        Check("resume enabled by default", normalDl.AllowResume)
    End Sub

    ''' <summary>
    ''' The batch downloader advertises 8 workers. This checks it really runs
    ''' that many transfers at once against a local server that holds each
    ''' response for 250 ms, and that a caller setting a larger value cannot
    ''' push it past the ceiling.
    ''' </summary>
    Sub TestDownloadConcurrency()
        Console.WriteLine("[4b-2] Download concurrency")

        Dim port As Integer = 18737
        Dim listener As New System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port)
        listener.Start()
        Dim stopFlag As Boolean = False
        Dim acceptThread As New System.Threading.Thread(Sub()
                                           While Not stopFlag
                                               Try
                                                   Dim client = listener.AcceptTcpClient()
                                                   Dim th As New System.Threading.Thread(Sub() ServeSerial(client)) With {.IsBackground = True}
                                                   th.Start()
                                               Catch
                                                   Exit While
                                               End Try
                                           End While
                                       End Sub)
        acceptThread.IsBackground = True
        acceptThread.Start()

        Try
            For Each n In {8, 24}
                Dim items As New List(Of DownloadItem)()
                For i = 0 To n - 1
                    Dim it As New DownloadItem("http://127.0.0.1:" & port & "/f" & i & ".bin",
                                               IO.Path.Combine(_scratch, "conc" & n & "_" & i & ".bin"))
                    it.SourceChainKey = "no-such-chain"
                    it.SizeHint = 1024
                    items.Add(it)
                Next
                _peakSerial = 0
                Dim dl As New Downloader()
                dl.MaxConcurrency = 8
                Dim results = dl.DownloadBatch(items, System.Threading.CancellationToken.None)
                Dim ok = 0
                For Each r In results
                    If r.Success Then ok += 1
                Next
                Check("batch n=" & n & " all succeed", ok = n, ok & "/" & n)
                Check("batch n=" & n & " peak concurrency reaches 8", _peakSerial >= 8, "peak=" & _peakSerial)
                Check("batch n=" & n & " never exceeds 8", _peakSerial <= 8, "peak=" & _peakSerial)
            Next

            ' A value above the ceiling is clamped.
            Dim dl2 As New Downloader()
            dl2.MaxConcurrency = 64
            ' Effective concurrency is private; prove it through behaviour with 20 files.
            Dim items2 As New List(Of DownloadItem)()
            For i = 0 To 19
                Dim it As New DownloadItem("http://127.0.0.1:" & port & "/g" & i & ".bin",
                                           IO.Path.Combine(_scratch, "cap" & i & ".bin"))
                it.SourceChainKey = "no-such-chain"
                it.SizeHint = 1024
                items2.Add(it)
            Next
            _peakSerial = 0
            dl2.DownloadBatch(items2, System.Threading.CancellationToken.None)
            Check("oversized setting is clamped to 8", _peakSerial <= 8, "peak=" & _peakSerial)
        Finally
            stopFlag = True
            listener.Stop()
        End Try
    End Sub

    Private _peakSerial As Integer = 0
    Private _activeSerial As Integer = 0

    ''' <summary>Local HTTP responder that holds the socket open briefly.</summary>
    Private Sub ServeSerial(client As System.Net.Sockets.TcpClient)
        Try
            Using stream = client.GetStream()
                Dim buf(2047) As Byte
                Dim ignored = stream.Read(buf, 0, buf.Length)
                Dim cur = System.Threading.Interlocked.Increment(_activeSerial)
                Dim pk = System.Threading.Volatile.Read(_peakSerial)
                While cur > pk AndAlso System.Threading.Interlocked.CompareExchange(_peakSerial, cur, pk) <> pk
                    pk = System.Threading.Volatile.Read(_peakSerial)
                End While
                Try
                    System.Threading.Thread.Sleep(250)
                    Dim body(1023) As Byte
                    Dim hdr = "HTTP/1.1 200 OK" & Convert.ToChar(13) & Convert.ToChar(10) &
                              "Content-Length: 1024" & Convert.ToChar(13) & Convert.ToChar(10) &
                              "Connection: close" & Convert.ToChar(13) & Convert.ToChar(10) &
                              Convert.ToChar(13) & Convert.ToChar(10)
                    Dim hb = System.Text.Encoding.ASCII.GetBytes(hdr)
                    stream.Write(hb, 0, hb.Length)
                    stream.Write(body, 0, body.Length)
                    stream.Flush()
                Finally
                    System.Threading.Interlocked.Decrement(_activeSerial)
                End Try
            End Using
        Catch
        Finally
            Try
                client.Close()
            Catch
            End Try
        End Try
    End Sub

    Sub TestCrash()
        Console.WriteLine("[4c] CrashAnalyzer (three tiers)")

        Dim analyzer As New CrashAnalyzer()
        Check("rules registered", analyzer.Rules.Count >= 12, "rules=" & analyzer.Rules.Count)

        Dim jv = analyzer.AnalyzeText("x" & Convert.ToChar(10) & "java.lang.UnsupportedClassVersionError: net/minecraft/client/Main has been compiled by a more recent version", 1)
        Check("tier1 java version", jv.Cause = CrashCause.JavaVersion, jv.Cause.ToString())
        Check("tier1 is certain", jv.Confidence = Confidence.Certain, jv.Confidence.ToString())
        Check("tier1 fills advice", Not String.IsNullOrEmpty(jv.Advice))
        Check("tier1 records evidence", jv.Evidence.Count > 0, "evidence=" & jv.Evidence.Count)

        Dim oom = analyzer.AnalyzeText("java.lang.OutOfMemoryError: Java heap space", 1)
        Check("tier1 out of memory", oom.Cause = CrashCause.OutOfMemory, oom.Cause.ToString())

        Dim dep = analyzer.AnalyzeText("Mod Resolution failed: Missing or unsupported mandatory dependencies", 1)
        Check("tier1 missing dependency", dep.Cause = CrashCause.ModMissingDependency, dep.Cause.ToString())

        Dim dup = analyzer.AnalyzeText("Found duplicate mod: jei-1.20.1.jar and jei-1.20.1-old.jar", 1)
        Check("tier1 duplicate mod", dup.Cause = CrashCause.DuplicateMod, dup.Cause.ToString())

        Dim gl = analyzer.AnalyzeText("GLFW error 65542: WGL: The driver does not appear to support OpenGL", 1)
        Check("tier1 opengl", gl.Cause = CrashCause.OpenGlNotSupported, gl.Cause.ToString())

        ' Tier 2 only: no tier1 signature present.
        Dim mixin = analyzer.AnalyzeText("org.spongepowered.asm.mixin.MixinApplyError: mixin apply failed", 1)
        Check("tier2 mod conflict", mixin.Cause = CrashCause.ModConflict, mixin.Cause.ToString())
        Check("tier2 is likely", mixin.Confidence = Confidence.Likely, mixin.Confidence.ToString())

        Dim cfg = analyzer.AnalyzeText("com.google.gson.JsonSyntaxException: Expected BEGIN_OBJECT", 1)
        Check("tier2 config broken", cfg.Cause = CrashCause.ConfigBroken, cfg.Cause.ToString())

        ' Tier 3 only.
        Dim guess = analyzer.AnalyzeText("Caused by: java.lang.NullPointerException", 1)
        Check("tier3 weak signal", guess.Cause = CrashCause.ModConflict, guess.Cause.ToString())
        Check("tier3 is guess", guess.Confidence = Confidence.Guess, guess.Confidence.ToString())

        Dim unknownReport = analyzer.AnalyzeText("hello world" & Convert.ToChar(10) & "nothing here", 1)
        Check("unknown log has no answer", Not unknownReport.HasAnswer)
        Check("unknown mentions exit code", unknownReport.Title.Contains("1"), unknownReport.Title)

        Dim emptyReport = analyzer.AnalyzeText("", 0)
        Check("empty log handled", emptyReport.Title = "日志为空", emptyReport.Title)

        Dim missing = analyzer.AnalyzeFile("C:\definitely\not\here\crash.log")
        Check("missing file handled", Not missing.HasAnswer AndAlso missing.Title = "日志不存在", missing.Title)

        ' Line numbers must point at the real line, not always 1.
        Dim multi = "line one" & Convert.ToChar(10) & "line two" & Convert.ToChar(10) & "java.lang.OutOfMemoryError"
        Dim ml = analyzer.AnalyzeText(multi, 1)
        Check("evidence line number", ml.Evidence.Count > 0 AndAlso ml.Evidence(0).LineNumber = 3, If(ml.Evidence.Count > 0, ml.Evidence(0).LineNumber.ToString(), "none"))
        Check("analyzed line count", ml.AnalyzedLines = 3, ml.AnalyzedLines.ToString())

        ' Custom rule registration.
        Dim custom As New CrashAnalyzer()
        Dim before = custom.Rules.Count
        custom.Register(New CrashRule With {.Cause = CrashCause.CorruptJar, .Tier = 1, .Confidence = Confidence.Certain,
                                            .Pattern = "MY-CUSTOM-SIG", .Title = "自定义", .Advice = "测试"})
        Check("custom rule appended", custom.Rules.Count = before + 1, custom.Rules.Count.ToString())
        Dim customHit = custom.AnalyzeText("prefix MY-CUSTOM-SIG suffix", 0)
        Check("custom rule matches", customHit.Cause = CrashCause.CorruptJar, customHit.Cause.ToString())
    End Sub

    Sub TestAccounts()
        Console.WriteLine("[5] Accounts")
        Dim uuid = OfflineAccountProvider.GenerateOfflineUuid("Notch")
        Check("offline uuid is 32 hex", uuid.Length = 32, uuid)
        Check("offline uuid deterministic", uuid = OfflineAccountProvider.GenerateOfflineUuid("Notch"))

        Dim off As New OfflineAccountProvider("Steve")
        Dim s = off.Login(Nothing)
        Check("offline login", s.UserName = "Steve" AndAlso s.IsUsable, s.UserName)
        Check("offline no interaction", Not off.RequiresInteraction)

        off.ImportState(New Dictionary(Of String, String) From {{"name", "Alex"}})
        Check("state roundtrip", off.ExportState()("name") = "Alex")

        Dim mgr As New AccountManager()
        mgr.Register(off)
        mgr.SetActive(off)
        Dim sess = mgr.AcquireSession()
        Check("manager acquires session", sess IsNot Nothing AndAlso sess.UserName = "Alex", sess.UserName)

        Dim auth As New AuthlibAccountProvider("https://skin.example.com/api/yggdrasil")
        Dim arg = auth.GetInjectorArgument("C:\path\authlib-injector.jar")
        Check("authlib javaagent arg", arg.Contains("skin.example.com") AndAlso arg.StartsWith("-javaagent:"), arg)
    End Sub

    Sub TestJava()
        Console.WriteLine("[6] Java requirement table")
        Check("1.8 needs 8", JavaSelector.GetRequirement("1.8.9") = 8, JavaSelector.GetRequirement("1.8.9").ToString())
        Check("1.16.5 needs 8", JavaSelector.GetRequirement("1.16.5") = 8)
        Check("1.17 needs 16", JavaSelector.GetRequirement("1.17.1") = 16, JavaSelector.GetRequirement("1.17.1").ToString())
        Check("1.18 needs 17", JavaSelector.GetRequirement("1.18.2") = 17, JavaSelector.GetRequirement("1.18.2").ToString())
        Check("1.20 needs 17", JavaSelector.GetRequirement("1.20.1") = 17)
        Check("1.20.6 needs 21", JavaSelector.GetRequirement("1.20.6") = 21, JavaSelector.GetRequirement("1.20.6").ToString())
        Check("1.21 needs 21", JavaSelector.GetRequirement("1.21") = 21, JavaSelector.GetRequirement("1.21").ToString())

        Dim sel As New JavaSelector()
        sel.Register(New JavaRuntime("C:\Java\jdk8", 8))
        sel.Register(New JavaRuntime("C:\Java\jdk17", 17))
        sel.Register(New JavaRuntime("C:\Java\jdk21", 21))

        Dim picked = sel.SelectRuntime("1.20.1")
        Check("picks lowest satisfying (17 not 21)", picked IsNot Nothing AndAlso picked.MajorVersion = 17, If(picked Is Nothing, "null", picked.MajorVersion.ToString()))
        Dim picked8 = sel.SelectRuntime("1.12.2")
        Check("old version picks 8", picked8 IsNot Nothing AndAlso picked8.MajorVersion = 8, If(picked8 Is Nothing, "null", picked8.MajorVersion.ToString()))
        Check("usable filter sees none on disk", sel.UsableRuntimes().Count = 0, sel.UsableRuntimes().Count.ToString())
        Check("too-new version returns null", sel.SelectRuntime("1.21", 25) Is Nothing)
    End Sub

    Sub TestLaunchCommand()
        Console.WriteLine("[7] LaunchCommandBuilder")
        Dim inst As New GameInstance With {
            .Name = "1.20.1",
            .VersionId = "1.20.1",
            .Loader = LoaderKind.Forge,
            .LoaderVersion = "47.2.0",
            .RootPath = "C:\game"
        }
        Check("version name composes", inst.GetFullVersionName() = "1.20.1-forge-47.2.0", inst.GetFullVersionName())
        Check("has loader", inst.HasLoader())

        Dim req As New LaunchRequest With {
            .Instance = inst,
            .Session = New AccountSession("Steve", "abc123", "token456", "msa", SessionState.Valid),
            .Java = New JavaRuntime("C:\Java\jdk17", 17),
            .MaxMemoryMb = 4096,
            .WindowWidth = 1280,
            .WindowHeight = 720,
            .GcPreset = "g1"
        }
        req.ExtraJvmArgs.Add("-Dfile.encoding=UTF-8")

        Dim b As New LaunchCommandBuilder()
        Dim cmd = b.Build(req, "net.minecraft.client.main.Main", "C:\game\libraries\*")
        Check("starts with java", cmd.Contains("java"), cmd.Substring(0, Math.Min(80, cmd.Length)))
        Check("has -Xmx4096m", cmd.Contains("-Xmx4096m"))
        Check("has G1GC", cmd.Contains("-XX:+UseG1GC"))
        Check("has extra jvm arg", cmd.Contains("-Dfile.encoding=UTF-8"))
        Check("has main class", cmd.Contains("net.minecraft.client.main.Main"))
        Check("has username", cmd.Contains("--username"))
        Check("has uuid", cmd.Contains("abc123"))
        Check("has width/height", cmd.Contains("--width 1280") AndAlso cmd.Contains("--height 720"))
        Check("no --fullscreen", Not cmd.Contains("--fullscreen"))

        Dim sep = LaunchCommandBuilder.SplitArguments("-a ""b c"" -d")
        Check("arg splitting honors quotes", sep.Count = 3 AndAlso sep(1) = "b c", String.Join("|", sep))
    End Sub

    Sub TestInstances()
        Console.WriteLine("[8] Instance model")
        Dim inst As New GameInstance With {.RootPath = "C:\game", .Name = "test", .Isolation = IsolationKind.Mods}
        Check("mods dir isolated", inst.ModsDir.EndsWith("mods"), inst.ModsDir)
        inst.Isolation = IsolationKind.None
        Check("no isolation uses root", inst.ModsDir = "C:\game", inst.ModsDir)

        Dim parsed As New GameInstance()
        Dim mi = GetType(InstanceService).GetMethod("ParseLoaderName", Reflection.BindingFlags.NonPublic Or Reflection.BindingFlags.Static)
        mi.Invoke(Nothing, New Object() {parsed, "1.20.1-fabric-0.15.0"})
        Check("parse fabric from name", parsed.Loader = LoaderKind.Fabric, parsed.Loader.ToString())
        Check("parse loader version", parsed.LoaderVersion = "0.15.0", parsed.LoaderVersion)

        Dim v As New GameInstance()
        mi.Invoke(Nothing, New Object() {v, "1.19.2-forge-43.2.0"})
        Check("parse forge from name", v.Loader = LoaderKind.Forge)

        Dim plain As New GameInstance()
        mi.Invoke(Nothing, New Object() {plain, "1.20.1"})
        Check("vanilla has no loader", Not plain.HasLoader())
    End Sub

    Function Throws(action As Action) As Boolean
        Try
            action()
            Return False
        Catch
            Return True
        End Try
    End Function

End Module
