Imports System
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Installer
Imports Lodestone.Versioning

Module ProbeNeoForge
    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Dim mirror = LoaderInstaller.NeoForgeMavenMirror
        Console.WriteLine("mirror const: " & mirror)

        Dim metaUrl = mirror & "/net/neoforged/neoforge/maven-metadata.xml"
        Console.WriteLine("meta url   : " & metaUrl)

        Dim sw = Diagnostics.Stopwatch.StartNew()
        Dim xml = HttpText.TryGet({metaUrl}, CancellationToken.None)
        sw.Stop()
        Console.WriteLine("http len   : " & xml.Length & "  elapsed=" & sw.ElapsedMilliseconds & "ms")
        If xml.Length > 0 Then
            Console.WriteLine("head       : " & xml.Substring(0, Math.Min(120, xml.Length)).Replace(Convert.ToChar(10).ToString(), " "))
        Else
            Console.WriteLine("head       : <empty>")
        End If

        ' Mirror the parse logic exactly.
        Dim count = 0
        Try
            Dim doc = System.Xml.Linq.XDocument.Parse(xml)
            For Each el In doc.Descendants()
                If el.Name.LocalName = "version" AndAlso Not String.IsNullOrWhiteSpace(el.Value) Then count += 1
            Next
            Console.WriteLine("xml versions: " & count)
        Catch ex As Exception
            Console.WriteLine("parse ERR  : " & ex.GetType().Name & ": " & ex.Message)
        End Try

        Dim root = Path.Combine(Path.GetTempPath(), "probe_nf_" & Guid.NewGuid().ToString("N").Substring(0, 6))
        Directory.CreateDirectory(root)
        Dim layout As New GameLayout(root)

        sw.Restart()
        Dim inst As New LoaderInstaller(layout, Nothing, Nothing)
        Dim builds = inst.GetLoaderBuilds(LoaderKind.NeoForge, "1.20.4", CancellationToken.None)
        sw.Stop()
        Console.WriteLine("builds     : " & builds.Count & "  elapsed=" & sw.ElapsedMilliseconds & "ms")
        For i = 0 To Math.Min(2, builds.Count - 1)
            Console.WriteLine("  " & builds(i).LoaderVersion & " -> " & builds(i).InstallerUrl)
        Next
    End Sub
End Module


