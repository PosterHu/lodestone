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
''' End-to-end Forge install: download the real installer, run it with a real
''' JDK, and confirm it produces a usable version JSON.
''' No vanilla download happens — only the version file the installer requires
''' to believe a base game exists.
''' </summary>
Module VerifyForge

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
        Dim mcVersion = If(args.Length > 0, args(0), "1.20.4")

        _root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location), "forge_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== Forge end-to-end install ===")
        Console.WriteLine("mc: " & mcVersion)
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Dim layout As New GameLayout(_root)

        ' The installer refuses to run without launcher_profiles.json, and our
        ' Install() refuses without the vanilla version JSON. Both are stubs.
        Directory.CreateDirectory(layout.VersionDir(mcVersion))
        File.WriteAllText(layout.VersionJsonPath(mcVersion),
            "{""id"":""" & mcVersion & """,""type"":""release"",""mainClass"":""net.minecraft.client.main.Main""," &
            """assetIndex"":{""id"":""5"",""sha1"":""x"",""size"":1,""totalSize"":1},""assets"":""5""," &
            """libraries"":[],""downloads"":{}}")
        File.WriteAllText(Path.Combine(_root, "launcher_profiles.json"),
            "{""profiles"":{},""settings"":{},""version"":3}")

        ' Register the only JDK on this machine.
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

        Dim installer As New LoaderInstaller(layout, Nothing, sel)
        Dim builds = installer.GetLoaderBuilds(LoaderKind.Forge, mcVersion, CancellationToken.None)
        Check("forge builds listed", builds.Count > 0, builds.Count & " builds")
        If builds.Count = 0 Then Finish() : Return

        ' Newest build: most likely to be the one a user picks.
        Dim build = builds(builds.Count - 1)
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

        Check("install reported success", report.Success, report.Message)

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

            ' An installed loader must be launchable: the command builder has to
            ' produce a java line from this JSON plus a session.
            Dim probe = ProbeLaunch(layout, report.VersionId)
            Check("launch command builds", probe <> "", If(probe = "", "empty", probe.Length & " chars"))
        End If

        Finish()
    End Sub

    ''' <summary>
    ''' Builds a launch command from the freshly installed version. Missing
    ''' libraries are expected (this is not a full game install); the point is
    ''' that resolution completes and a java line comes out.
    ''' </summary>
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

            ' Read the installed JSON: mainClass and libraries come from it, and
            ' that is exactly what a launcher has to trust after an install.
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
    ''' Locate a usable JDK/JRE without hardcoding this machine's layout.
    ''' Order: JAVA_HOME, then a provisioned runtime under the repo root
    ''' (JavaProvisioner writes &lt;repo&gt;\runtime\java-NN), then the standard
    ''' Windows install locations. The exe lives in tests\bin\Release, so the
    ''' repo root is three levels up.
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
            If Directory.Exists(runtimeDir) Then
                ' Newest major first: these suites need a modern runtime.
                Dim dirs = Directory.GetDirectories(runtimeDir)
                Array.Sort(dirs)
                Array.Reverse(dirs)
                For Each d In dirs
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
