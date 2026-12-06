Imports System
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Launching

''' <summary>
''' Live check that the launcher provisions the runtime a version needs
''' instead of asking the user to install Java by hand.
'''
''' This machine has Java 17 and 25 only, so a Java 8 request can only be
''' satisfied by a real download. Nothing is faked: the archive is fetched
''' from Adoptium (or a mirror), verified against its published SHA-256 and
''' unpacked, which is exactly what a first launch of an old version does.
'''
''' Usage: Lodestone.ProbeJavaFetch [root]
''' </summary>
Module ProbeJavaFetch

    Private _pass As Integer = 0
    Private _fail As Integer = 0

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
                      Path.Combine(Path.GetTempPath(), "lodestone_javafetch_" & Guid.NewGuid().ToString("N").Substring(0, 6)))
        Directory.CreateDirectory(root)

        Console.WriteLine("=== Java provisioning verification ===")
        Console.WriteLine("root: " & root)
        Console.WriteLine()

        ' --- 1. the machine cannot satisfy 1.16.5 on its own -----------
        Dim before = JavaLocator.Discover(root)
        Console.WriteLine("  [diag] discovered " & before.Count & " runtime(s) before provisioning")
        For Each rt In before
            Console.WriteLine("  [diag]   " & rt.Path & " major=" & rt.MajorVersion)
        Next
        Dim selBefore As New JavaSelector()
        selBefore.RegisterRange(before)
        Check("no Java 8 on this machine yet (otherwise this proves nothing)",
              selBefore.SelectRuntime("1.16.5") Is Nothing)
        Console.WriteLine()

        ' --- 2. provision Java 8 for 1.16.5 ----------------------------
        ' The requirement comes from the same table the launcher uses, so this
        ' fails if that table ever regresses to 1.16.5 -> 17 again.
        Dim need = JavaSelector.GetRequirement("1.16.5")
        Check("1.16.5 requirement is 8", need = 8, need.ToString())

        Dim provisioner As New JavaProvisioner()
        provisioner.RuntimeRoot = Path.Combine(root, "runtime")
        Console.WriteLine("  [diag] provisioning Java " & need & " into " & provisioner.RuntimeRoot)

        Dim lastPct As Double = -1
        Dim fetched As JavaRuntime = provisioner.Ensure(need, CancellationToken.None,
            Sub(pct, msg)
                If Math.Abs(pct - lastPct) >= 20 Then
                    lastPct = pct
                    Console.WriteLine("  [diag] " & CInt(pct) & "% " & msg)
                End If
            End Sub)
        Console.WriteLine()

        Check("a runtime was provisioned", fetched IsNot Nothing,
              If(fetched Is Nothing, "Ensure returned Nothing", fetched.Path))
        If fetched Is Nothing Then
            Finish()
            Return
        End If

        Check("provisioned runtime is usable (java.exe present)", fetched.IsUsable(), fetched.ExePath)
        Check("provisioned runtime reports Java 8", fetched.MajorVersion = 8, fetched.MajorVersion.ToString())

        ' The release file is what the locator trusts, so read it back rather
        ' than believing the object we just built.
        Dim onDisk = JavaLocator.ReadMajorFromHome(fetched.Path)
        Check("release file on disk says 8", onDisk = 8, onDisk.ToString())
        Check("java.exe really exists on disk",
              File.Exists(Path.Combine(fetched.Path, "bin", "java.exe")))

        ' It must land beside the game, not in the process temp folder, or the
        ' next launch would download the same 40 MB again.
        Dim expected = Path.Combine(provisioner.RuntimeRoot, "java-8")
        Check("runtime stored under the game root at runtime\java-8",
              String.Equals(Path.GetFullPath(fetched.Path).TrimEnd("\"c),
                            Path.GetFullPath(expected).TrimEnd("\"c),
                            StringComparison.OrdinalIgnoreCase),
              fetched.Path)
        Console.WriteLine()

        ' --- 3. the launcher now selects it without help ---------------
        Dim after = JavaLocator.Discover(root)
        Console.WriteLine("  [diag] discovered " & after.Count & " runtime(s) after provisioning")
        Dim found8 = False
        For Each rt In after
            Console.WriteLine("  [diag]   " & rt.Path & " major=" & rt.MajorVersion)
            If rt.MajorVersion = 8 AndAlso rt.IsUsable() Then found8 = True
        Next
        Check("Discover() finds the provisioned runtime", found8)

        Dim selAfter As New JavaSelector()
        selAfter.RegisterRange(after)
        Dim picked = selAfter.SelectRuntime("1.16.5")
        Check("1.16.5 now resolves to Java 8", picked IsNot Nothing AndAlso picked.MajorVersion = 8,
              If(picked Is Nothing, "nothing", picked.ToString()))

        ' A modern version on the same machine must not drift down to the 8.
        Dim pickedModern = selAfter.SelectRuntime("1.20.1")
        Check("1.20.1 still resolves to 17, not the new 8",
              pickedModern IsNot Nothing AndAlso pickedModern.MajorVersion <> 8,
              If(pickedModern Is Nothing, "nothing", pickedModern.ToString()))
        Console.WriteLine()

        ' --- 4. a second call must not re-download ---------------------
        Dim sw = Diagnostics.Stopwatch.StartNew()
        Dim again = provisioner.Ensure(need, CancellationToken.None)
        sw.Stop()
        Check("second Ensure reuses the unpacked runtime",
              again IsNot Nothing AndAlso again.IsUsable(),
              If(again Is Nothing, "nothing", again.Path))
        Check("second Ensure was fast since nothing was fetched",
              sw.ElapsedMilliseconds < 3000, sw.ElapsedMilliseconds & " ms")

        Finish()
    End Sub

    Private Sub Finish()
        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Console.Out.Flush()
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

End Module
