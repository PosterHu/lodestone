Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Installer
Imports Lodestone.Versioning
Imports Lodestone.Launching

' Real OptiFine end-to-end: fetch the true vanilla 1.20.4 doc, install it,
' then download the real OptiFine installer from BMCLAPI and run it with
' local Java. Mirrors VerifyForge/VerifyNeoForge in shape.

Module VerifyOptiFine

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
        Try
            Run()
        Catch ex As Exception
            Console.WriteLine("MAIN EXC " & ex.GetType().FullName & ": " & ex.Message)
            Console.WriteLine(ex.StackTrace)
            Environment.ExitCode = 2
        End Try
    End Sub

    Sub Run()
        Console.OutputEncoding = Encoding.UTF8
        ' Scratch next to the exe: %TEMP% may be denied to child processes here.
        _root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location),
                             "optifine_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== OptiFine end-to-end install ===")
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Dim layout As New GameLayout(_root)

        ' 1. Real vanilla 1.20.4. The bootstrap writes the version doc (the
        ' installer's LoadChain requires it), then VanillaInstaller fetches
        ' client jar, libraries, natives and the 3800-object asset index.
        Dim bootstrap As New VersionBootstrap(layout)
        Dim ensured = bootstrap.EnsureVersionJson("1.20.4", CancellationToken.None)
        Check("vanilla json ensured", ensured <> "", ensured)
        If ensured = "" Then Finish() : Return

        Dim vanilla As New VanillaInstaller(layout)
        Console.WriteLine("--- installing vanilla 1.20.4 (real download) ---")
        Dim vLast As Integer = -1
        Dim vrep = vanilla.Install("1.20.4", CancellationToken.None,
            Sub(pct, msg)
                Dim bucket = CInt(Math.Floor(pct / 20)) * 20
                If bucket <> vLast Then
                    vLast = bucket
                    Console.WriteLine("  [" & pct.ToString("F0").PadLeft(3) & "%] " & msg)
                End If
            End Sub)
        Check("vanilla install", vrep.Success, If(vrep.FailedItems.Count > 0, vrep.FailedItems(0), vrep.UsedSource))
        If Not vrep.Success Then Finish() : Return

        Check("vanilla json exists", File.Exists(layout.VersionJsonPath("1.20.4")))
        Check("vanilla jar exists", File.Exists(layout.VersionJarPath("1.20.4")),
              layout.VersionJarPath("1.20.4"))

        File.WriteAllText(Path.Combine(_root, "launcher_profiles.json"),
            "{""profiles"":{},""settings"":{},""version"":3}")

        ' 2. Java: register the local runtime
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

        ' 3. OptiFine: list builds from BMCLAPI, pick a stable one for 1.20.4
        Dim installer As New OptiFineInstaller(layout, Nothing, sel)
        Dim all = installer.GetBuilds(CancellationToken.None)
        Check("optifine builds listed", all.Count > 0, all.Count & " builds")
        If all.Count = 0 Then Finish() : Return

        Dim builds = installer.GetBuildsFor("1.20.4", CancellationToken.None)
        Check("optifine builds for 1.20.4", builds.Count > 0, builds.Count & " builds")
        If builds.Count = 0 Then Finish() : Return

        ' Prefer a non-preview build; the newest stable is what a user picks.
        Dim build As OptiFineBuild = Nothing
        For Each b In builds
            If Not b.IsPreview Then build = b
        Next
        If build Is Nothing Then build = builds(builds.Count - 1)
        Console.WriteLine("  chosen: " & build.DisplayName)
        Console.WriteLine()

        Console.WriteLine("--- installing OptiFine (real download + real installer) ---")
        Dim lastPct = -1
        Dim rep = installer.Install(build, CancellationToken.None,
            Sub(pct, msg)
                Dim bucket = CInt(Math.Floor(pct / 10)) * 10
                If bucket <> lastPct Then
                    lastPct = bucket
                    Console.WriteLine("  [" & pct.ToString("F0").PadLeft(3) & "%] " & msg)
                End If
            End Sub)

        Console.WriteLine()
        Console.WriteLine("  success: " & rep.Success)
        Console.WriteLine("  message: " & rep.Message)
        If rep.VersionId <> "" Then Console.WriteLine("  versionId: " & rep.VersionId)
        If rep.FailedItems.Count > 0 Then
            For Each f In rep.FailedItems
                Console.WriteLine("  failed: " & f)
            Next
        End If
        If Not rep.Success AndAlso Not String.IsNullOrEmpty(rep.InstallerLog) Then
            Console.WriteLine()
            Console.WriteLine("--- installer log (tail) ---")
            Dim lines = rep.InstallerLog.Replace(Convert.ToChar(13).ToString(), "").Split(Convert.ToChar(10))
            Dim start = Math.Max(0, lines.Length - 40)
            For i = start To lines.Length - 1
                Console.WriteLine("  | " & lines(i))
            Next
        End If
        Console.WriteLine()

        Check("install reported success", rep.Success, rep.Message)

        If rep.Success Then
            Check("version json written", File.Exists(rep.VersionJsonPath), rep.VersionJsonPath)
            Dim text = File.ReadAllText(rep.VersionJsonPath)
            Check("json non-trivial", text.Length > 200, text.Length & " chars")
            Dim node = Json.Parse(text)
            Check("json parses", node IsNot Nothing)
            Check("inheritsFrom vanilla", JsonAccess.StrPath(node, "inheritsFrom") = "1.20.4",
                  JsonAccess.StrPath(node, "inheritsFrom"))
            Dim tweaker = JsonAccess.StrPath(node, "arguments", "game")
            ' Modern OptiFine carries its tweaker via arguments or mainClass depending on path
            Dim hasEntry = JsonAccess.StrPath(node, "mainClass") <> "" OrElse text.Contains("OptiFineTweaker")
            Check("has launch entry", hasEntry)

            ' Launch command builds for the combined instance
            Dim probe = ProbeLaunch(layout, rep.VersionId)
            Check("launch command builds", probe <> "", If(probe = "", "empty", probe.Length & " chars"))
        End If

        Finish()
    End Sub

    Private Function ProbeLaunch(layout As GameLayout, versionId As String) As String
        Try
            Dim selector As New JavaSelector()
            Dim home = FindJavaHome()
            If home <> "" Then selector.Register(JavaSelector.DetectFromFolder(home))

            ' Pass the Minecraft version, not the loader id (see VerifyNeoForge).
            Dim rt2 = selector.SelectRuntime("1.20.4")
            If rt2 Is Nothing Then
                Console.WriteLine("  no java matched")
                Return ""
            End If

            Dim session As New Lodestone.Accounts.AccountSession(
                "Probe",
                Lodestone.Accounts.OfflineAccountProvider.GenerateOfflineUuid("Probe"),
                "0", "legacy", Lodestone.Accounts.SessionState.Valid)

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
                .Java = rt2,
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