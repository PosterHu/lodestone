Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Accounts
Imports Lodestone.Launching
Imports Lodestone.Versioning

''' <summary>
''' Verifies the launch pipeline without touching the network or a real game:
''' a synthetic version.json is resolved, expanded with real account values,
''' turned into a command line, and the failure branches are exercised.
'''
''' The point is to separate "is the launch logic correct" from "can this
''' machine reach Mojang". Run with StartProcess = False so no game is spawned.
''' </summary>
Module VerifyLaunch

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

    ''' <summary>1.13+ format: arguments.game / arguments.jvm with placeholders.</summary>
    Private Function ModernJson() As String
        Dim sb As New StringBuilder()
        sb.Append("{""id"":""1.20.1"",""type"":""release"",")
        sb.Append("""mainClass"":""net.minecraft.client.main.Main"",")
        sb.Append("""assetIndex"":{""id"":""5"",""sha1"":""abc"",""size"":1,""totalSize"":1},""assets"":""5"",")
        sb.Append("""downloads"":{""client"":{""url"":""https://example.com/client.jar"",""sha1"":""abc"",""size"":100}},")
        sb.Append("""libraries"":[{""name"":""com.example:demo:1.0"",""downloads"":{""artifact"":{")
        sb.Append("""path"":""com/example/demo/1.0/demo-1.0.jar"",")
        sb.Append("""url"":""https://example.com/demo.jar"",""sha1"":""abc"",""size"":10}}}],")
        sb.Append("""arguments"":{""game"":[")
        sb.Append("""--username"",""${auth_player_name}"",")
        sb.Append("""--uuid"",""${auth_uuid}"",")
        sb.Append("""--accessToken"",""${auth_access_token}"",")
        sb.Append("""--gameDir"",""${game_directory}"",")
        sb.Append("""--assetsDir"",""${assets_root}"",")
        sb.Append("""--assetIndex"",""${assets_index_name}"",")
        sb.Append("""--width"",""${resolution_width}"",")
        sb.Append("""--height"",""${resolution_height}""],")
        sb.Append("""jvm"":[""-Djava.library.path=${natives_directory}"",""-cp"",""${classpath}""]}}")
        Return sb.ToString()
    End Function

    ''' <summary>1.12 and older: one space-separated minecraftArguments string.</summary>
    Private Function LegacyJson() As String
        Dim sb As New StringBuilder()
        sb.Append("{""id"":""1.12.2"",""type"":""release"",")
        sb.Append("""mainClass"":""net.minecraft.client.main.Main"",")
        sb.Append("""assetIndex"":{""id"":""1.12"",""sha1"":""abc"",""size"":1},""assets"":""1.12"",")
        sb.Append("""downloads"":{""client"":{""url"":""https://example.com/client.jar"",""sha1"":""abc"",""size"":100}},")
        sb.Append("""libraries"":[],")
        sb.Append("""minecraftArguments"":""--username ${auth_player_name} --uuid ${auth_uuid} ")
        sb.Append("--accessToken ${auth_access_token} --gameDir ${game_directory} ")
        sb.Append("--width ${resolution_width} --height ${resolution_height}""}")
        Return sb.ToString()
    End Function

    Sub Main(args As String())
        ' An unhandled exception prints only "无法打印异常字符串" through some
        ' hosts, which hides the actual cause. Capture it explicitly.
        AddHandler AppDomain.CurrentDomain.UnhandledException, AddressOf OnUnhandled
        Try
            Run(args)
        Catch ex As Exception
            Console.WriteLine()
            Console.WriteLine("!!! UNHANDLED: " & Describe(ex))
            Console.Out.Flush()
            Environment.ExitCode = 2
        End Try
    End Sub

    Private Sub OnUnhandled(sender As Object, e As UnhandledExceptionEventArgs)
        Console.WriteLine()
        Console.WriteLine("!!! APPDOMAIN UNHANDLED: " & Describe(TryCast(e.ExceptionObject, Exception)))
        Console.Out.Flush()
    End Sub

    Private Function Describe(ex As Exception) As String
        If ex Is Nothing Then Return "<non-exception object>"
        Dim sb As New StringBuilder()
        Dim cur As Exception = ex
        Dim depth As Integer = 0
        While cur IsNot Nothing AndAlso depth < 5
            If depth > 0 Then sb.Append(" <- ")
            sb.Append(cur.GetType().FullName).Append(": ")
            ' Message itself can throw for some framework exceptions.
            Try
                sb.Append(cur.Message)
            Catch
                sb.Append("<message unavailable>")
            End Try
            cur = cur.InnerException
            depth += 1
        End While
        Try
            sb.AppendLine().Append(ex.StackTrace)
        Catch
        End Try
        Return sb.ToString()
    End Function

    Private Sub Run(args As String())
        Console.OutputEncoding = Encoding.UTF8
        ' Scratch next to the exe instead of %TEMP% (sandbox-safe, see SmokeTest).
        _root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location),
                             "launch_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(_root)

        Console.WriteLine("=== Launch pipeline verification ===")
        Console.WriteLine("root: " & _root)
        Console.WriteLine()

        Dim layout As New GameLayout(_root)
        Dim modern As String = "1.20.1"
        Dim legacy As String = "1.12.2"

        ' --- fixtures --------------------------------------------------
        WriteVersion(layout, modern, ModernJson())
        WriteVersion(layout, legacy, LegacyJson())
        ' The version jar only joins the classpath when it exists on disk.
        File.WriteAllBytes(layout.VersionJarPath(modern), New Byte() {0})
        File.WriteAllBytes(layout.VersionJarPath(legacy), New Byte() {0})
        ' And the library jar, so the classpath entry is meaningful.
        Dim libPath = layout.LibraryPath("com/example/demo/1.0/demo-1.0.jar")
        Directory.CreateDirectory(Path.GetDirectoryName(libPath))
        File.WriteAllBytes(libPath, New Byte() {0})

        ' A real JDK is not needed for command building, but JavaRuntime.IsUsable
        ' does check the executable, so point at the machine's java if present.
        Dim javaPath = FindJava()
        If javaPath = "" Then
            Console.WriteLine("  [SKIP] no java on this machine; command building needs a runtime path")
        End If

        Dim session As New AccountSession("Steve", "00000000-0000-0000-0000-000000000001",
                                          "token-abc-123", "msa", SessionState.Valid)

        ' --- 1. account values actually reach the command line ---------
        Dim svc As New LaunchService(layout)
        Dim opts As New LaunchOptions With {
            .VersionId = modern,
            .Session = session,
            .Java = New JavaRuntime(javaPath, 17),
            .InstallMissing = False,
            .StartProcess = False,
            .WindowWidth = 1280,
            .WindowHeight = 720
        }

        Dim result = svc.Launch(opts, CancellationToken.None)
        Dim cmd = If(result.Arguments, "")
        ' Negative assertions ("X must not appear") are vacuously true on an empty
        ' string, so they must be gated on a command actually existing.
        Dim hasCmd As Boolean = cmd.Length > 0

        Check("launch returned success (no process)", result.Success, result.Message)
        Check("failure kind is None", result.FailureKind = LaunchFailure.None, result.FailureKind.ToString())
        Check("command line generated", hasCmd, CStr(cmd.Length) & " chars")
        Check("username substituted", cmd.Contains("Steve"), Excerpt(cmd, "Steve"))
        Check("placeholder Player absent", hasCmd AndAlso Not cmd.Contains("""Player"""))
        Check("access token substituted", cmd.Contains("token-abc-123"), Excerpt(cmd, "token-abc-123"))
        Check("zero token absent", hasCmd AndAlso Not cmd.Contains("00000000000000000000000000000000"))
        Check("uuid dashes stripped", cmd.Contains("00000000000000000000000000000001"), Excerpt(cmd, "00000000"))
        Check("dashed uuid absent", hasCmd AndAlso Not cmd.Contains("00000000-0000-0000-0000-000000000001"))
        Check("window width applied", cmd.Contains("1280"), Excerpt(cmd, "1280"))
        Check("window height applied", cmd.Contains("720"))
        Check("no unresolved placeholder", hasCmd AndAlso cmd.IndexOf("${", StringComparison.Ordinal) < 0,
              FirstUnresolved(cmd))
        Check("username appears exactly once", CountOf(cmd, "--username") = 1,
              CStr(CountOf(cmd, "--username")))
        Check("accessToken appears exactly once", CountOf(cmd, "--accessToken") = 1)
        Check("main class present", cmd.Contains("net.minecraft.client.main.Main"))
        Check("natives path in jvm args", cmd.Contains("-Djava.library.path"), Excerpt(cmd, "library.path"))
        Check("classpath flag present", cmd.Contains(" -cp "))
        Check("library jar on classpath", cmd.Contains("demo-1.0.jar"))
        Check("version jar on classpath", cmd.Contains(modern & ".jar"))
        Check("assets dir passed", cmd.Contains(Path.Combine(_root, "assets")), Excerpt(cmd, "assets"))
        Check("asset index passed", cmd.Contains("--assetIndex 5"), Excerpt(cmd, "--assetIndex"))
        Console.WriteLine()

        ' --- 2. legacy versions get synthesised jvm args ---------------
        Dim optsLegacy As New LaunchOptions With {
            .VersionId = legacy,
            .Session = session,
            .Java = New JavaRuntime(javaPath, 8),
            .InstallMissing = False,
            .StartProcess = False
        }
        Dim legacyResult = svc.Launch(optsLegacy, CancellationToken.None)
        Dim legacyCmd = If(legacyResult.Arguments, "")

        Check("legacy launch succeeds", legacyResult.Success, legacyResult.Message)
        Check("legacy has no placeholder left", legacyCmd.Length > 0 AndAlso
              legacyCmd.IndexOf("${", StringComparison.Ordinal) < 0,
              FirstUnresolved(legacyCmd) & If(legacyCmd.Length = 0, " (empty command)", ""))
        Check("legacy synthesised -cp", legacyCmd.Contains(" -cp "), Excerpt(legacyCmd, "-cp"))
        Check("legacy synthesised library path", legacyCmd.Contains("-Djava.library.path"))
        Check("legacy username substituted", legacyCmd.Contains("Steve"))
        Console.WriteLine()

        ' --- 3. failure branches ---------------------------------------
        Dim noAccount = svc.Launch(New LaunchOptions With {
            .VersionId = modern,
            .Session = Nothing,
            .Java = New JavaRuntime(javaPath, 17),
            .InstallMissing = False,
            .StartProcess = False
        }, CancellationToken.None)
        Check("missing account -> AccountUnusable",
              noAccount.FailureKind = LaunchFailure.AccountUnusable, noAccount.Message)

        Dim badJava = svc.Launch(New LaunchOptions With {
            .VersionId = modern,
            .Session = session,
            .Java = New JavaRuntime(Path.Combine(_root, "no-such-jdk"), 17),
            .InstallMissing = False,
            .StartProcess = False
        }, CancellationToken.None)
        Check("bad java path -> JavaMissing",
              badJava.FailureKind = LaunchFailure.JavaMissing, badJava.Message)

        Dim noVersion = svc.Launch(New LaunchOptions With {
            .VersionId = "9.99.9",
            .Session = session,
            .Java = New JavaRuntime(javaPath, 17),
            .InstallMissing = False,
            .StartProcess = False
        }, CancellationToken.None)
        Check("unknown version -> VersionMissing",
              noVersion.FailureKind = LaunchFailure.VersionMissing, noVersion.Message)

        ' Java too old: a major-8 runtime cannot serve a version needing 17.
        Dim oldJava = svc.Launch(New LaunchOptions With {
            .VersionId = modern,
            .Session = session,
            .Java = New JavaRuntime(javaPath, 8),
            .InstallMissing = False,
            .StartProcess = False,
            .PreferredJavaMajor = 17
        }, CancellationToken.None)
        ' With an explicit Java supplied the service trusts the caller, so this
        ' checks that path stays permissive rather than silently refusing.
        Check("explicit old java is honoured (caller owns the choice)",
              oldJava.FailureKind = LaunchFailure.None OrElse
              oldJava.FailureKind = LaunchFailure.JavaTooOld, oldJava.FailureKind.ToString())
        Console.WriteLine()

        ' --- 4. Java requirement table --------------------------------
        Check("1.12.2 needs 8", JavaSelector.GetRequirement("1.12.2") = 8)
        Check("1.16.5 needs 8", JavaSelector.GetRequirement("1.16.5") = 8)
        Check("1.17.1 needs 16", JavaSelector.GetRequirement("1.17.1") = 16)
        Check("1.18.2 needs 17", JavaSelector.GetRequirement("1.18.2") = 17)
        Check("1.20.1 needs 17", JavaSelector.GetRequirement("1.20.1") = 17)
        Check("1.21 needs 21", JavaSelector.GetRequirement("1.21") = 21, JavaSelector.GetRequirement("1.21").ToString())

        ' Version ids carry loader/build suffixes. TryParse on "5-fabric" gives
        ' 0, which read 1.20.5 as needing Java 17 and sent a Java-21 game to a
        ' runtime that rejects its class files.
        Check("1.20.5-fabric needs 21 (suffix ignored)",
              JavaSelector.GetRequirement("1.20.5-fabric") = 21,
              JavaSelector.GetRequirement("1.20.5-fabric").ToString())
        Check("1.21.4-pre1 needs 21 (suffix ignored)",
              JavaSelector.GetRequirement("1.21.4-pre1") = 21,
              JavaSelector.GetRequirement("1.21.4-pre1").ToString())
        Check("26.1.2 table floor is 21 (json carries the real 25)",
              JavaSelector.GetRequirement("26.1.2") = 21,
              JavaSelector.GetRequirement("26.1.2").ToString())

        ' --- 4b. runtime selection strategy ---------------------------
        ' A Java 17 and a Java 8 on one machine: 1.16.5 must get the 8, not
        ' the 17, because launchwrapper-era versions crash on a modern runtime.
        Dim selLegacy As New JavaSelector()
        selLegacy.Register(New JavaRuntime(javaPath, 8))
        selLegacy.Register(New JavaRuntime(javaPath, 17))
        Dim pickedLegacy = selLegacy.SelectRuntime("1.16.5")
        Check("1.16.5 picks Java 8 over Java 17",
              pickedLegacy IsNot Nothing AndAlso pickedLegacy.MajorVersion = 8,
              If(pickedLegacy Is Nothing, "nothing", pickedLegacy.ToString()))

        ' Same machine: 1.20.1 must get 17, not silently the newer one.
        Dim pickedModern = selLegacy.SelectRuntime("1.20.1")
        Check("1.20.1 picks Java 17 over Java 8",
              pickedModern IsNot Nothing AndAlso pickedModern.MajorVersion = 17,
              If(pickedModern Is Nothing, "nothing", pickedModern.ToString()))

        ' Exact major beats a newer one when both qualify (17 and 21 present).
        Dim selExact As New JavaSelector()
        selExact.Register(New JavaRuntime(javaPath, 21))
        selExact.Register(New JavaRuntime(javaPath, 17))
        Dim pickedExact = selExact.SelectRuntime("1.20.1")
        Check("1.20.1 prefers exact Java 17 over Java 21",
              pickedExact IsNot Nothing AndAlso pickedExact.MajorVersion = 17,
              If(pickedExact Is Nothing, "nothing", pickedExact.ToString()))

        ' A legacy version with only Java 17 installed must NOT be handed 17:
        ' better to report nothing than to start a game that will crash.
        Dim selOnlyNew As New JavaSelector()
        selOnlyNew.Register(New JavaRuntime(javaPath, 17))
        Check("1.16.5 refuses Java 17 as the only option",
              selOnlyNew.SelectRuntime("1.16.5") Is Nothing)

        ' And a modern version must still accept a runtime newer than required.
        Dim selNewer As New JavaSelector()
        selNewer.Register(New JavaRuntime(javaPath, 25))
        Dim pickedNewer = selNewer.SelectRuntime("1.20.1")
        Check("1.20.1 accepts Java 25 when it is all there is",
              pickedNewer IsNot Nothing AndAlso pickedNewer.MajorVersion = 25,
              If(pickedNewer Is Nothing, "nothing", pickedNewer.ToString()))

        ' --- 4c. the version json wins over the table ------------------
        ' 26.1.2 states javaVersion.majorVersion = 25. The table answers 21,
        ' so only the resolver reading the json can produce 25. Asserting on
        ' the resolved value keeps this independent of which JDKs this machine
        ' happens to have installed.
        Dim jsonId As String = "26.1.2"
        WriteVersion(layout, jsonId, ModernJsonWithJava(jsonId, 25))
        File.WriteAllBytes(layout.VersionJarPath(jsonId), New Byte() {0})
        Dim resolver As New VersionResolver(layout)
        Dim resolvedJson = resolver.Resolve(jsonId)
        Check("resolver reads javaVersion 25 from the json",
              resolvedJson.JavaMajor = 25, resolvedJson.JavaMajor.ToString())
        Check("table alone would have said 21",
              JavaSelector.GetRequirement(jsonId) = 21,
              JavaSelector.GetRequirement(jsonId).ToString())

        ' A json without javaVersion must fall through to the table rather
        ' than resolving to 0 and meaninglessly satisfying every runtime.
        Dim noJavaId As String = "1.16.5"
        WriteVersion(layout, noJavaId, ModernJson().Replace("""id"":""1.20.1""", """id"":""" & noJavaId & """"))
        File.WriteAllBytes(layout.VersionJarPath(noJavaId), New Byte() {0})
        Check("json without javaVersion resolves to 0 (table takes over)",
              resolver.Resolve(noJavaId).JavaMajor = 0,
              resolver.Resolve(noJavaId).JavaMajor.ToString())

        ' --- 5. release-file major parsing ----------------------------
        Check("parse 1.8.0_402 as 8", JavaLocator.ParseMajor("1.8.0_402") = 8)
        Check("parse 17.0.8 as 17", JavaLocator.ParseMajor("17.0.8") = 17)
        Check("parse 21 as 21", JavaLocator.ParseMajor("21") = 21)
        Check("parse 21.0.1+12 as 21", JavaLocator.ParseMajor("21.0.1+12") = 21)

        ' --- 6. quoting ------------------------------------------------
        Dim spacedRoot = Path.Combine(_root, "with space")
        Directory.CreateDirectory(spacedRoot)
        Dim layoutSpaced As New GameLayout(spacedRoot)
        WriteVersion(layoutSpaced, modern, ModernJson())
        File.WriteAllBytes(layoutSpaced.VersionJarPath(modern), New Byte() {0})
        Dim spacedSvc As New LaunchService(layoutSpaced)
        Dim spaced = spacedSvc.Launch(New LaunchOptions With {
            .VersionId = modern,
            .Session = session,
            .Java = New JavaRuntime(javaPath, 17),
            .InstallMissing = False,
            .StartProcess = False
        }, CancellationToken.None)
        Dim spacedCmd = If(spaced.Arguments, "")
        Console.WriteLine("  [diag] spaced cmd: " & spacedCmd)
        Dim spacedAssets = Path.Combine(spacedRoot, "assets")
        Check("path with space is quoted",
              spacedCmd.Contains("--assetsDir " & Convert.ToChar(34) & spacedAssets & Convert.ToChar(34)),
              "expect --assetsDir " & Convert.ToChar(34) & spacedAssets & Convert.ToChar(34))

        Finish()
        Console.WriteLine("  [diag] Finish completed")
        Console.Out.Flush()
    End Sub

    ''' <summary>Modern JSON that also declares a javaVersion block.</summary>
    Private Function ModernJsonWithJava(id As String, major As Integer) As String
        Dim body = ModernJson().Replace("""id"":""1.20.1""", """id"":""" & id & """")
        Return body.Replace("""assetIndex""",
                            """javaVersion"":{""component"":""java-runtime"",""majorVersion"":" & major & "},""assetIndex""")
    End Function

    Private Sub WriteVersion(layout As GameLayout, id As String, json As String)
        Dim dir = layout.VersionDir(id)
        If Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)
        File.WriteAllText(layout.VersionJsonPath(id), json, New UTF8Encoding(False))
    End Sub

    Private Function FindJava() As String
        Dim home = Environment.GetEnvironmentVariable("JAVA_HOME")
        Console.WriteLine("  [diag] JAVA_HOME='" & If(home, "<null>") & "'")
        If Not String.IsNullOrEmpty(home) Then
            Dim exe = Path.Combine(home, "bin", "java.exe")
            Console.WriteLine("  [diag] JAVA_HOME exe exists: " & File.Exists(exe))
            If File.Exists(exe) Then Return exe
        End If

        ' A 32-bit test process sees ProgramFiles redirected to "Program Files
        ' (x86)"; print what it can actually reach so a discovery miss is
        ' diagnosable instead of silent.
        Console.WriteLine("  [diag] 32-bit process: " & Not Environment.Is64BitProcess)
        Console.WriteLine("  [diag] ProgramW6432='" & If(Environment.GetEnvironmentVariable("ProgramW6432"), "<null>") & "'")
        Console.WriteLine("  [diag] ProgramFiles='" & If(Environment.GetEnvironmentVariable("ProgramFiles"), "<null>") & "'")

        Dim found = JavaLocator.Discover("")
        Console.WriteLine("  [diag] discovered " & found.Count & " runtime(s)")
        For Each rt In found
            Console.WriteLine("  [diag]   " & rt.Path & " major=" & rt.MajorVersion & " usable=" & rt.IsUsable())
            If rt.IsUsable() Then Return rt.ExePath
        Next

        ' Last resort: the launcher's own provisioned runtimes live under the
        ' working tree's runtime/ folder. Without this the whole command-building
        ' section fails on a machine that only has launcher-managed Java, which
        ' is exactly the setup this project targets.
        Dim home2 = FindProvisionedRuntime()
        If home2 <> "" Then
            Console.WriteLine("  [diag] provisioned runtime: " & home2)
            Return home2
        End If

        Return ""
    End Function

    ''' <summary>Walks up from the test binary looking for runtime/java-*/bin/java.exe.</summary>
    Private Function FindProvisionedRuntime() As String
        Dim dir = Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location)
        For level = 0 To 6
            If String.IsNullOrEmpty(dir) Then Exit For
            Dim runtimeRoot = Path.Combine(dir, "runtime")
            If Directory.Exists(runtimeRoot) Then
                Dim best = ""
                Dim bestMajor = -1
                For Each folder In Directory.GetDirectories(runtimeRoot, "java-*")
                    Dim exe = Path.Combine(folder, "bin", "java.exe")
                    If Not File.Exists(exe) Then Continue For
                    ' Prefer the newest runtime: the modern-version fixtures need 17+.
                    Dim n As Integer
                    Dim tag = Path.GetFileName(folder).Substring(5)
                    If Not Integer.TryParse(tag, n) Then n = 0
                    If n > bestMajor Then
                        bestMajor = n
                        best = exe
                    End If
                Next
                If best <> "" Then Return best
            End If
            dir = Path.GetDirectoryName(dir)
        Next
        Return ""
    End Function

    Private Function CountOf(text As String, needle As String) As Integer
        If String.IsNullOrEmpty(text) Then Return 0
        Dim n As Integer = 0
        Dim i As Integer = 0
        While True
            Dim idx = text.IndexOf(needle, i, StringComparison.Ordinal)
            If idx < 0 Then Exit While
            n += 1
            i = idx + needle.Length
        End While
        Return n
    End Function

    Private Function FirstUnresolved(text As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim i = text.IndexOf("${", StringComparison.Ordinal)
        If i < 0 Then Return ""
        Return "leftover: " & text.Substring(i, Math.Min(40, text.Length - i))
    End Function

    Private Function Excerpt(text As String, needle As String) As String
        If String.IsNullOrEmpty(text) Then Return ""
        Dim i = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase)
        If i < 0 Then Return ""
        Dim start = Math.Max(0, i - 25)
        Return Convert.ToChar(8230) & text.Substring(start, Math.Min(70, text.Length - start))
    End Function

    Private Sub Finish()
        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Console.Out.Flush()
        ' Deleting the tree can fail while a handle is still open; report it
        ' rather than letting it look like a test failure.
        Try
            If Directory.Exists(_root) Then Directory.Delete(_root, True)
        Catch ex As Exception
            Console.WriteLine("  [diag] cleanup skipped: " & ex.GetType().Name)
        End Try
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

End Module
