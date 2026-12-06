Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Launching

''' <summary>
''' Live check that the launcher provisions every runtime the game asks for:
''' Java 8, 17, 21 and 25. Nothing is stubbed. Each major is really fetched
''' from Adoptium, verified against the published SHA-256, unpacked, and then
''' executed so the reported version is the one the binary prints, not the one
''' we assumed from a release file.
'''
''' Also checks the reverse direction: once all four sit side by side, the
''' selector must still hand each Minecraft version the major it needs rather
''' than drifting to whichever runtime happens to be newest.
'''
''' Usage: Lodestone.ProbeJavaAll [root]
''' </summary>
Module ProbeJavaAll

    Private _pass As Integer = 0
    Private _fail As Integer = 0

    ' The four majors the user asked about. Missing one here is what lets a
    ' "supports Java 8 17 21 25" claim pass while a real launch fails.
    Private ReadOnly Majors As Integer() = {8, 17, 21, 25}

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
        Dim root = If(args.Length > 0, args(0),
                      Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location), "javaall_" & Guid.NewGuid().ToString("N").Substring(0, 6)))
        Directory.CreateDirectory(root)

        Console.WriteLine("=== Java 8/17/21/25 provisioning verification ===")
        Console.WriteLine("root: " & root)
        Console.WriteLine("arch: " & If(Environment.Is64BitOperatingSystem, "x64", "x86"))
        Console.WriteLine()

        Dim provisioner As New JavaProvisioner()
        provisioner.RuntimeRoot = Path.Combine(root, "runtime")

        For Each major In Majors
            VerifyOne(provisioner, major)
        Next

        Console.WriteLine()
        VerifySelection(root)
        VerifyReuse(provisioner)

        Finish()
    End Sub

    ' ------------------------------------------------------------------
    ' one major at a time
    ' ------------------------------------------------------------------

    Private Sub VerifyOne(provisioner As JavaProvisioner, major As Integer)
        Console.WriteLine("--- Java " & major & " ---")

        Dim sw = Stopwatch.StartNew()
        Dim lastStep As Integer = -1
        Dim rt = provisioner.Ensure(major, CancellationToken.None,
            Sub(pct, msg)
                ' "step" is a VB reserved word (For ... Step); naming a local
                ' that fails with BC30183 rather than anything helpful.
                Dim pctNow = CInt(pct)
                If pctNow - lastStep >= 25 Then
                    lastStep = pctNow
                    Console.WriteLine("  [diag] " & pctNow & "% " & msg)
                End If
            End Sub)
        sw.Stop()

        If rt Is Nothing Then
            Check("Java " & major & " provisioned", False, "Ensure returned Nothing")
            Return
        End If
        Check("Java " & major & " provisioned", True, sw.ElapsedMilliseconds & " ms  " & rt.Path)
        Check("Java " & major & " java.exe on disk", File.Exists(Path.Combine(rt.Path, "bin", "java.exe")),
              rt.ExePath)
        Check("Java " & major & " reports the requested major", rt.MajorVersion = major,
              rt.MajorVersion.ToString())

        ' The release file is what the locator trusts on later runs, so read it
        ' back independently of the object we just built.
        Dim onDisk = JavaLocator.ReadMajorFromHome(rt.Path)
        Check("Java " & major & " release file says " & major, onDisk = major, onDisk.ToString())

        ' Strongest available evidence: run the binary. A truncated or
        ' mismatched archive can still contain a java.exe and a plausible
        ' release file, but it will not start.
        Dim printed = RunJavaVersion(rt.ExePath)
        Check("Java " & major & " actually starts", printed.Length > 0, If(printed.Length = 0, "no output", printed))
        If printed.Length > 0 Then
            ' ParseMajor takes a bare version ("1.8.0_504"), not the whole line
            ' (openjdk version "1.8.0_504"), so pull the quoted token out first.
            ' Handing it the full line returns 0 and looks like a wrong runtime.
            Dim token = QuotedToken(printed)
            Dim printedMajor = JavaLocator.ParseMajor(token)
            Check("Java " & major & " binary prints major " & major, printedMajor = major,
                  token & " -> " & printedMajor)
        End If

        ' Each major must own its own folder; a shared directory would let one
        ' download overwrite another.
        Dim expected = Path.Combine(provisioner.RuntimeRoot, "java-" & major)
        Check("Java " & major & " stored at runtime\java-" & major,
              String.Equals(Path.GetFullPath(rt.Path).TrimEnd("\"c),
                            Path.GetFullPath(expected).TrimEnd("\"c),
                            StringComparison.OrdinalIgnoreCase),
              rt.Path)
        Console.WriteLine()
    End Sub

    ''' <summary>
    ''' First double-quoted token in a version line, e.g.
    ''' 'openjdk version "17.0.20.1" 2026-08-18' gives 17.0.20.1. Returns the
    ''' whole text when nothing is quoted.
    ''' </summary>
    Private Function QuotedToken(line As String) As String
        Dim quote = Convert.ToChar(34)
        Dim first = line.IndexOf(quote)
        If first < 0 Then Return line.Trim()
        Dim second = line.IndexOf(quote, first + 1)
        If second < 0 Then Return line.Trim()
        Return line.Substring(first + 1, second - first - 1)
    End Function

    ''' <summary>
    ''' Run "java -version" and return the version line. java writes this to
    ''' stderr, so both streams are drained; reading one and waiting would
    ''' deadlock once the other fills its buffer.
    ''' </summary>
    Private Function RunJavaVersion(exePath As String) As String
        Try
            Dim psi As New ProcessStartInfo()
            psi.FileName = exePath
            psi.Arguments = "-version"
            psi.UseShellExecute = False
            psi.CreateNoWindow = True
            psi.RedirectStandardOutput = True
            psi.RedirectStandardError = True

            Dim p = Process.Start(psi)
            Dim errText = p.StandardError.ReadToEnd()
            Dim outText = p.StandardOutput.ReadToEnd()
            p.WaitForExit(30000)

            Dim all = errText & Convert.ToChar(10) & outText
            For Each line In all.Split(Convert.ToChar(10))
                If line.Contains("version") Then Return line.Trim()
            Next
            Return ""
        Catch ex As Exception
            Return ""
        End Try
    End Function

    ' ------------------------------------------------------------------
    ' selection with all four present
    ' ------------------------------------------------------------------

    Private Sub VerifySelection(root As String)
        Console.WriteLine("--- selection with all four installed ---")

        Dim found = JavaLocator.Discover(root)
        Console.WriteLine("  [diag] Discover() saw " & found.Count & " runtime(s)")
        For Each rt In found
            Console.WriteLine("  [diag]   " & rt.MajorVersion & "  " & rt.Path)
        Next

        Dim have As New List(Of Integer)
        For Each major In Majors
            Dim hit = found.Find(Function(x) x.MajorVersion = major AndAlso x.IsUsable())
            Check("Discover() sees Java " & major, hit IsNot Nothing)
            If hit IsNot Nothing Then have.Add(major)
        Next

        Dim sel As New JavaSelector()
        sel.RegisterRange(found)

        ' Each Minecraft generation must get its own major, exactly. Without
        ' the exact-major preference every one of these would come back as 25.
        Dim cases As New List(Of KeyValuePair(Of String, Integer))
        cases.Add(New KeyValuePair(Of String, Integer)("1.16.5", 8))
        cases.Add(New KeyValuePair(Of String, Integer)("1.12.2", 8))
        cases.Add(New KeyValuePair(Of String, Integer)("1.20.1", 17))
        cases.Add(New KeyValuePair(Of String, Integer)("1.18.2", 17))
        cases.Add(New KeyValuePair(Of String, Integer)("1.21.1", 21))
        cases.Add(New KeyValuePair(Of String, Integer)("1.20.5", 21))

        For Each c In cases
            Dim need = JavaSelector.GetRequirement(c.Key)
            Check(c.Key & " requires Java " & c.Value, need = c.Value, need.ToString())
            Dim picked = sel.SelectRuntime(c.Key)
            Check(c.Key & " selects Java " & c.Value,
                  picked IsNot Nothing AndAlso picked.MajorVersion = c.Value,
                  If(picked Is Nothing, "nothing", picked.MajorVersion.ToString()))
        Next

        ' Java 25 is the case the version table cannot answer: no Minecraft
        ' release needs it yet, so only an explicit request (the version json's
        ' javaVersion) may select it.
        Dim explicit25 = sel.SelectRuntime("26.1.2", 25)
        Check("explicit request selects Java 25",
              explicit25 IsNot Nothing AndAlso explicit25.MajorVersion = 25,
              If(explicit25 Is Nothing, "nothing", explicit25.MajorVersion.ToString()))

        ' A legacy version must never be handed a modern runtime, even when
        ' that runtime is the only thing installed.
        Dim only25 As New JavaSelector()
        only25.Register(New JavaRuntime(Path.Combine(root, "runtime", "java-25"), 25))
        Check("1.16.5 refuses a lone Java 25", only25.SelectRuntime("1.16.5") Is Nothing)

        Dim only21 As New JavaSelector()
        only21.Register(New JavaRuntime(Path.Combine(root, "runtime", "java-21"), 21))
        Check("1.20.1 falls back to Java 21 when 17 is absent",
              only21.SelectRuntime("1.20.1") IsNot Nothing AndAlso
              only21.SelectRuntime("1.20.1").MajorVersion = 21)
        Console.WriteLine()
    End Sub

    ' ------------------------------------------------------------------
    ' idempotence
    ' ------------------------------------------------------------------

    Private Sub VerifyReuse(provisioner As JavaProvisioner)
        Console.WriteLine("--- second pass downloads nothing ---")
        For Each major In Majors
            Dim sw = Stopwatch.StartNew()
            Dim again = provisioner.Ensure(major, CancellationToken.None)
            sw.Stop()
            Check("Java " & major & " reused without downloading",
                  again IsNot Nothing AndAlso again.IsUsable() AndAlso sw.ElapsedMilliseconds < 3000,
                  sw.ElapsedMilliseconds & " ms")
        Next
        Console.WriteLine()
    End Sub

    Private Sub Finish()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Console.Out.Flush()
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

End Module
