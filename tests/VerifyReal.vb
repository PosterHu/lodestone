Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Accounts
Imports Lodestone.Launching
Imports Lodestone.Versioning

''' <summary>
''' Real end-to-end: download an actual Minecraft version and verify the launch
''' command against real files on disk. Nothing here is synthetic except the
''' account, which is offline by design.
'''
''' Usage: Lodestone.VerifyReal &lt;root&gt; &lt;version&gt; [--start]
'''   --start  actually spawn java and capture the first seconds of output
''' </summary>
Module VerifyReal

    Private _pass As Integer = 0
    Private _fail As Integer = 0
    Private _root As String = ""
    Private _lastLine As String = ""

    Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _pass += 1
            Console.WriteLine("  [PASS] " & name & If(detail = "", "", "  -> " & detail))
        Else
            _fail += 1
            Console.WriteLine("  [FAIL] " & name & If(detail = "", "", "  -> " & detail))
        End If
        Console.Out.Flush()
    End Sub

    Sub Main(args As String())
        Console.OutputEncoding = Encoding.UTF8
        AddHandler AppDomain.CurrentDomain.UnhandledException, AddressOf OnUnhandled

        _root = If(args.Length > 0, args(0), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LodestoneE2E"))
        Dim versionId = If(args.Length > 1, args(1), "1.20.1")
        Dim doStart As Boolean = args.Length > 2 AndAlso String.Equals(args(2), "--start", StringComparison.OrdinalIgnoreCase)

        Directory.CreateDirectory(_root)
        Console.WriteLine("=== Real end-to-end launch verification ===")
        Console.WriteLine("  root   : " & _root)
        Console.WriteLine("  version: " & versionId)
        Console.WriteLine("  start  : " & doStart)
        Console.WriteLine()

        Dim layout As New GameLayout(_root)
        Dim svc As New LaunchService(layout)

        ' --- 1. install for real --------------------------------------
        Console.WriteLine("--- installing (network) ---")
        Dim sw = Diagnostics.Stopwatch.StartNew()
        Dim report = svc.Prepare(versionId, CancellationToken.None, AddressOf OnProgress)
        sw.Stop()
        Console.WriteLine()
        Console.WriteLine("  install took " & sw.Elapsed.TotalSeconds.ToString("F1") & "s")
        Console.WriteLine("  client jar : " & If(report.ClientJarPath, "<none>"))
        Console.WriteLine("  libraries  : " & report.LibraryCount)
        Console.WriteLine("  assets     : " & report.AssetCount)
        Console.WriteLine("  natives    : " & report.NativeCount)
        Console.WriteLine("  source     : " & If(report.UsedSource, "<none>"))
        Console.WriteLine("  failures   : " & report.FailedItems.Count)
        For Each item In report.FailedItems
            Console.WriteLine("    ! " & item)
        Next
        Console.WriteLine()

        Check("install reported success", report.Success, report.Message)
        Check("no failed items", report.FailedItems.Count = 0,
              If(report.FailedItems.Count = 0, "", String.Join(" | ", report.FailedItems)))
        Check("client jar on disk", File.Exists(layout.VersionJarPath(versionId)),
              layout.VersionJarPath(versionId))
        Check("libraries downloaded", report.LibraryCount > 0, CStr(report.LibraryCount))
        ' A warm cache legitimately downloads 0; what matters is that the
        ' objects are on disk, checked below by directory scan.
        Dim warmObjects = If(Directory.Exists(layout.ObjectsDir),
                             Directory.GetFiles(layout.ObjectsDir, "*", SearchOption.AllDirectories).Length, 0)
        Check("assets available (downloaded or cached)",
              report.AssetCount > 0 OrElse warmObjects > 100,
              CStr(report.AssetCount) & " new, " & warmObjects & " on disk")
        Console.WriteLine()

        ' --- 2. java --------------------------------------------------
        ' Use the launcher's own selection rule. There is deliberately no
        ' fallback to "any runtime that exists": that fallback silently handed
        ' 1.16.5 a Java 25 and then reported "needs 8, got 25" as a pass,
        ' which measured the harness instead of the launcher. If the rule
        ' declines, this test must fail so the rule gets fixed.
        Dim selector As New JavaSelector()
        selector.RegisterRange(JavaLocator.Discover(_root))
        Dim java As JavaRuntime = selector.SelectRuntime(versionId)
        Dim requiredMajor = JavaSelector.GetRequirement(versionId)
        Check("launcher rule selects a runtime for " & versionId,
              java IsNot Nothing,
              If(java Is Nothing,
                 "none qualifies (needs Java " & requiredMajor & "); run ProbeJavaFetch first",
                 java.ToString()))
        If java Is Nothing Then Finish() : Return
        Check("selected runtime meets the version requirement",
              java.MajorVersion >= requiredMajor,
              "needs " & requiredMajor & ", got " & java.MajorVersion)
        ' An exact match is what the rule promises whenever one is installed.
        If HasExactMajor(requiredMajor) Then
            Check("exact major chosen when available",
                  java.MajorVersion = requiredMajor,
                  "expected " & requiredMajor & ", got " & java.MajorVersion)
        End If
        Console.WriteLine("  java: " & java.Path & " (major " & java.MajorVersion & ")")
        Console.WriteLine()

        ' --- 3. build the real command --------------------------------
        Dim session As New AccountSession("E2EPlayer", "11111111-2222-3333-4444-555555555555",
                                          "e2e-offline-token", "legacy", SessionState.Valid)

        Dim opts As New LaunchOptions With {
            .VersionId = versionId,
            .Session = session,
            .Java = java,
            .InstallMissing = False,
            .StartProcess = False,
            .WindowWidth = 854,
            .WindowHeight = 480
        }
        Dim result = svc.Launch(opts, CancellationToken.None)
        Dim cmd = If(result.Arguments, "")
        Console.WriteLine("--- resolved command ---")
        Console.WriteLine(cmd)
        Console.WriteLine()

        Check("launch built a command", result.Success AndAlso cmd.Length > 0, result.Message)
        Check("no unresolved placeholder", cmd.Length > 0 AndAlso cmd.IndexOf("${", StringComparison.Ordinal) < 0)
        Check("username substituted", cmd.Contains("E2EPlayer"))
        Check("token substituted", cmd.Contains("e2e-offline-token"))
        Check("username once", CountOf(cmd, "--username") = 1, CStr(CountOf(cmd, "--username")))

        ' A flag whose value resolved to empty must be dropped entirely.
        ' 1.20.1 ships "--clientId ${clientid}" and "--xuid ${auth_xuid}"; an
        ' offline account has neither, so both entries have to vanish. Leaving
        ' them produces flags with no value, which java rejects.
        Dim bareFlags As New List(Of String)
        Dim tokens = Lodestone.Launching.LaunchCommandBuilder.SplitArguments(cmd)
        For Each flag In New String() {"--clientId", "--xuid", "--userProperties", "--uuid", "--accessToken"}
            Dim idx = tokens.IndexOf(flag)
            If idx >= 0 Then
                Dim nxt As String = If(idx + 1 < tokens.Count, tokens(idx + 1), "")
                If nxt.Length = 0 OrElse nxt.StartsWith("--", StringComparison.Ordinal) Then
                    bareFlags.Add(flag)
                End If
            End If
        Next
        Check("no flag left without a value", bareFlags.Count = 0, String.Join(",", bareFlags))
        Console.WriteLine()

        ' --- 4. verify against real resolved data ---------------------
        Dim resolved = svc.Resolver.Resolve(versionId)
        Console.WriteLine("--- resolved version ---")
        Console.WriteLine("  id        : " & resolved.Id)
        Console.WriteLine("  mainClass : " & resolved.MainClass)
        Console.WriteLine("  assets idx: " & resolved.AssetIndexName)
        Console.WriteLine("  classpath : " & resolved.ClassPath.Count & " entries")
        Console.WriteLine("  natives   : " & resolved.NativeLibraries.Count & " libs")
        Console.WriteLine()

        Check("main class non-empty", Not String.IsNullOrEmpty(resolved.MainClass), resolved.MainClass)
        Check("classpath non-trivial", resolved.ClassPath.Count > 5, CStr(resolved.ClassPath.Count))

        ' Every classpath entry must exist, or java dies at startup with
        ' ClassNotFoundException instead of a clear message.
        Dim missing As New List(Of String)
        For Each entry In resolved.ClassPath
            If Not File.Exists(entry) Then missing.Add(Path.GetFileName(entry))
        Next
        Check("all classpath entries exist", missing.Count = 0,
              If(missing.Count = 0, CStr(resolved.ClassPath.Count) & " ok",
                 CStr(missing.Count) & " missing: " & String.Join(",", missing)))

        Dim nativesDir = resolved.NativesDirectory
        Dim nativeFiles = If(Directory.Exists(nativesDir), Directory.GetFiles(nativesDir).Length, 0)
        ' Two eras behave differently and both are correct:
        '   1.18 and older -> version.json has "natives" classifiers, and the
        '                     installer unpacks them into natives_directory.
        '   1.19 and newer -> native jars ride on the classpath and LWJGL extracts
        '                     them at runtime into SharedLibraryExtractPath.
        Dim nativeJarsOnClasspath = 0
        For Each entry In resolved.ClassPath
            If Path.GetFileName(entry).IndexOf("natives-windows", StringComparison.OrdinalIgnoreCase) >= 0 Then
                nativeJarsOnClasspath += 1
            End If
        Next
        Check("natives available (unpacked or on classpath)",
              nativeFiles > 0 OrElse nativeJarsOnClasspath > 0,
              nativeFiles & " unpacked, " & nativeJarsOnClasspath & " classpath jars")

        Dim indexPath = layout.IndexPath(resolved.AssetIndexName)
        Check("asset index on disk", File.Exists(indexPath), indexPath)

        Dim objectsDir = layout.ObjectsDir
        Dim objectCount = If(Directory.Exists(objectsDir),
                             Directory.GetFiles(objectsDir, "*", SearchOption.AllDirectories).Length, 0)
        Check("asset objects present", objectCount > 100, CStr(objectCount) & " objects")
        Console.WriteLine()

        ' --- 5. optionally really start -------------------------------
        If doStart Then
            Console.WriteLine("--- starting java (real process) ---")
            Dim exitCode As Integer = -1
            Dim lines As New List(Of String)
            Dim logPath = Path.Combine(_root, "e2e-java.log")

            Dim psi As New Diagnostics.ProcessStartInfo(java.ExePath, cmd)
            psi.WorkingDirectory = _root
            psi.UseShellExecute = False
            psi.RedirectStandardOutput = True
            psi.RedirectStandardError = True
            psi.CreateNoWindow = True
            ' The window would open on a desktop session; the point here is to see
            ' how far class loading and LWJGL initialisation get.
            psi.EnvironmentVariables("LIBGL_ALWAYS_SOFTWARE") = "1"

            Dim proc = Diagnostics.Process.Start(psi)
            Dim sb As New StringBuilder()
            AddHandler proc.OutputDataReceived, Sub(s, e)
                                                    If e.Data IsNot Nothing Then
                                                        SyncLock sb
                                                            sb.AppendLine(e.Data)
                                                        End SyncLock
                                                    End If
                                                End Sub
            AddHandler proc.ErrorDataReceived, Sub(s, e)
                                                   If e.Data IsNot Nothing Then
                                                       SyncLock sb
                                                           sb.AppendLine("[err] " & e.Data)
                                                       End SyncLock
                                                   End If
                                               End Sub
            proc.BeginOutputReadLine()
            proc.BeginErrorReadLine()

            ' 45s is enough to reach the first LWJGL or auth failure.
            Dim deadline = DateTime.UtcNow.AddSeconds(45)
            While Not proc.HasExited AndAlso DateTime.UtcNow < deadline
                Threading.Thread.Sleep(500)
            End While
            Dim stillRunning = Not proc.HasExited
            If stillRunning Then
                Try
                    proc.Kill()
                Catch
                End Try
                Threading.Thread.Sleep(800)
            Else
                exitCode = proc.ExitCode
            End If

            SyncLock sb
                File.WriteAllText(logPath, sb.ToString(), New UTF8Encoding(False))
                Dim separators As String() = {Convert.ToChar(13) & Convert.ToChar(10), Convert.ToChar(10)}
                For Each l In sb.ToString().Split(separators, StringSplitOptions.RemoveEmptyEntries)
                    lines.Add(l)
                Next
            End SyncLock

            Console.WriteLine("  still running after 45s: " & stillRunning)
            Console.WriteLine("  exit code             : " & exitCode)
            Console.WriteLine("  log                   : " & logPath)
            Console.WriteLine("  output lines          : " & lines.Count)
            Console.WriteLine()
            Console.WriteLine("--- first 40 lines ---")
            For i = 0 To Math.Min(39, lines.Count - 1)
                Console.WriteLine("  | " & lines(i))
            Next
            Console.WriteLine()

            Dim text = String.Join(Convert.ToChar(10).ToString(), lines)
            ' Distinguish "the launcher wired it wrong" from "the game needs a
            ' real account / a GPU", which are not launcher defects.
            Check("did not die on ClassNotFoundException",
                  text.IndexOf("ClassNotFoundException", StringComparison.OrdinalIgnoreCase) < 0)
            Check("did not die on NoClassDefFoundError",
                  text.IndexOf("NoClassDefFoundError", StringComparison.OrdinalIgnoreCase) < 0)
            Check("did not die on missing natives/UnsatisfiedLink",
                  text.IndexOf("UnsatisfiedLinkError", StringComparison.OrdinalIgnoreCase) < 0)
            Check("java reached game code (not just a usage dump)",
                  text.IndexOf("Exception in thread " & Convert.ToChar(34) & "main" & Convert.ToChar(34),
                               StringComparison.OrdinalIgnoreCase) < 0 OrElse
                  text.IndexOf("net.minecraft", StringComparison.OrdinalIgnoreCase) >= 0)
        End If

        Finish()
    End Sub

    ''' <summary>
    ''' True when some usable runtime on this machine is exactly this major, so
    ''' the "exact match" assertion is only made when it is actually achievable.
    ''' </summary>
    Private Function HasExactMajor(major As Integer) As Boolean
        For Each rt In JavaLocator.Discover(_root)
            If rt.MajorVersion = major AndAlso rt.IsUsable() Then Return True
        Next
        Return False
    End Function

    Private Sub OnProgress(percent As Double, message As String)
        Dim line = "  [" & percent.ToString("F0").PadLeft(3) & "%] " & message
        If line <> _lastLine Then
            Console.WriteLine(line)
            _lastLine = line
        End If
    End Sub

    Private Sub OnUnhandled(sender As Object, e As UnhandledExceptionEventArgs)
        Console.WriteLine()
        Console.WriteLine("!!! UNHANDLED: " & Describe(TryCast(e.ExceptionObject, Exception)))
        Console.Out.Flush()
    End Sub

    Private Function Describe(ex As Exception) As String
        If ex Is Nothing Then Return "<non-exception>"
        Dim sb As New StringBuilder()
        Dim cur = ex
        Dim depth = 0
        While cur IsNot Nothing AndAlso depth < 4
            If depth > 0 Then sb.Append(" <- ")
            sb.Append(cur.GetType().FullName).Append(": ")
            Try
                sb.Append(cur.Message)
            Catch
            End Try
            cur = cur.InnerException
            depth += 1
        End While
        Return sb.ToString()
    End Function

    Private Function CountOf(text As String, needle As String) As Integer
        If String.IsNullOrEmpty(text) Then Return 0
        Dim n = 0
        Dim i = 0
        While True
            Dim idx = text.IndexOf(needle, i, StringComparison.Ordinal)
            If idx < 0 Then Exit While
            n += 1
            i = idx + needle.Length
        End While
        Return n
    End Function

    Private Sub Finish()
        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Console.Out.Flush()
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

End Module
