Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Linq
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Mods

''' <summary>
''' Live verification for the Modrinth search/download/install path.
''' Everything here talks to the real API; nothing is stubbed. A stub would
''' confirm that the parsing code matches my own assumptions, which is exactly
''' the thing worth checking against the service instead.
''' </summary>
Module VerifyMods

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
    End Sub

    Sub Main(args As String())
        Console.OutputEncoding = Encoding.UTF8
        Dim mc = If(args.Length > 0, args(0), "1.21.1")
        Dim loader = If(args.Length > 1, args(1), "neoforge")

        Console.WriteLine("=== Lodestone modrinth verification ===")
        Console.WriteLine("mc: " & mc & "   loader: " & loader)
        Console.WriteLine()

        Dim client As New ModrinthClient()
        Dim token = CancellationToken.None

        TestSearch(client, mc, loader, token)
        TestVersionFiltering(client, mc, loader, token)
        TestCompatibilityRules(client, mc, token)
        TestBadInput(client, token)
        TestInstall(client, mc, loader, token)

        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed ===")
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

    Sub TestSearch(client As ModrinthClient, mc As String, loader As String, token As CancellationToken)
        Console.WriteLine("[1] Search")

        Dim r = client.Search("sodium", mc, loader, token)
        Check("search returned", r.Success, If(r.Success, "", r.ErrorMessage))
        Check("has hits", r.Hits.Count > 0, r.Hits.Count & " hits of " & r.TotalHits)
        Check("total hits reported", r.TotalHits > 0, r.TotalHits.ToString())

        Dim first = r.Hits(0)
        Check("hit has slug", Not String.IsNullOrEmpty(first.Slug), first.Slug)
        Check("hit has title", Not String.IsNullOrEmpty(first.Title), first.Title)
        Check("hit has project id", Not String.IsNullOrEmpty(first.ProjectId), first.ProjectId)
        Check("hit has license", Not String.IsNullOrEmpty(first.License), first.License)

        ' Every hit must actually match the requested game version. The API
        ' filters, but a silently ignored facet would look exactly like a
        ' working search, so verify rather than trust.
        Dim allMatch = True
        For Each h In r.Hits
            If Not h.GameVersions.Contains(mc) Then
                allMatch = False
                Console.WriteLine("    mismatch: " & h.Slug & " lacks " & mc)
            End If
        Next
        Check("all hits match the game version", allMatch)

        ' Empty query must still browse, not fail.
        Dim browse = client.Search("", mc, loader, token, "mod", 5)
        Check("empty query browses", browse.Success AndAlso browse.Hits.Count > 0,
              browse.Hits.Count & " hits")

        ' Paging must move the window.
        Dim page1 = client.Search("", mc, loader, token, "mod", 5, 0)
        Dim page2 = client.Search("", mc, loader, token, "mod", 5, 5)
        Check("offset moves the window",
              page1.Hits.Count > 0 AndAlso page2.Hits.Count > 0 AndAlso
              page1.Hits(0).ProjectId <> page2.Hits(0).ProjectId,
              page1.Hits(0).Slug & " vs " & page2.Hits(0).Slug)
    End Sub

    Sub TestVersionFiltering(client As ModrinthClient, mc As String, loader As String, token As CancellationToken)
        Console.WriteLine("[2] Version listing and filtering")

        Dim vers = client.GetVersions("sodium", mc, loader, token)
        Check("versions returned", vers.Count > 0, vers.Count & " versions")

        If vers.Count = 0 Then Return

        Dim v = vers(0)
        Check("version has id", Not String.IsNullOrEmpty(v.Id), v.Id)
        Check("version has number", Not String.IsNullOrEmpty(v.VersionNumber), v.VersionNumber)
        Check("version has loader", v.Loaders.Contains(loader), String.Join(",", v.Loaders))
        Check("version has game version", v.GameVersions.Contains(mc), String.Join(",", v.GameVersions))

        Dim f = v.PrimaryFile()
        Check("primary file resolved", f IsNot Nothing, If(f Is Nothing, "null", f.Filename))
        If f Is Nothing Then Return

        Check("file url is https", f.Url.StartsWith("https"), f.Url)
        Check("file has sha1", f.Sha1.Length = 40, f.Sha1)
        Check("file has sha512", f.Sha512.Length = 128, f.Sha512.Substring(0, 16) & "...")
        Check("file size sane", f.Size > 1000, f.Size.ToString())
        Check("filename ends in .jar", f.Filename.EndsWith(".jar", StringComparison.OrdinalIgnoreCase), f.Filename)

        ' A wrong loader must not return neoforge jars.
        Dim fabricVers = client.GetVersions("sodium", mc, "fabric", token)
        Dim wrongLoader = fabricVers.Any(Function(x) Not x.Loaders.Contains("fabric"))
        Check("loader filter respected", Not wrongLoader,
              fabricVers.Count & " fabric versions, none cross-loader")
    End Sub

    Sub TestCompatibilityRules(client As ModrinthClient, mc As String, token As CancellationToken)
        Console.WriteLine("[3] Loader slug and dependency parsing")

        ' The slug table must not invent a value the API does not use.
        Check("neoforge slug", ModrinthClient.LoaderSlug("NeoForge") = "neoforge")
        Check("vanilla has no slug", ModrinthClient.LoaderSlug("Vanilla") = "")
        Check("blank loader has no slug", ModrinthClient.LoaderSlug("") = "")
        Check("unknown loader has no slug", ModrinthClient.LoaderSlug("nonexistent-loader") = "")

        ' A project known to carry a required dependency; proves the enum
        ' mapping reads the real field instead of defaulting.
        Dim vers = client.GetVersions("fzzy-config", mc, "neoforge", token)
        If vers.Count = 0 Then
            Console.WriteLine("  [SKIP] dependency sample unavailable for this target")
            Return
        End If
        Dim required = vers(0).Dependencies.Where(Function(d) d.Kind = ModDependencyKind.RequiredDep).ToList()
        Check("required dependency parsed", required.Count > 0, required.Count & " required")
        If required.Count > 0 Then
            Check("dependency carries project id", Not String.IsNullOrEmpty(required(0).ProjectId),
                  required(0).ProjectId)
        End If
    End Sub

    Sub TestBadInput(client As ModrinthClient, token As CancellationToken)
        Console.WriteLine("[4] Bad input")

        Dim missing = client.GetVersions("this-project-does-not-exist-xyz-987", "1.21.1", "neoforge", token)
        Check("unknown project yields no versions", missing.Count = 0, missing.Count.ToString())

        ' Not named "nothing": that is a VB keyword and cannot be an identifier.
        Dim noVersion = client.GetVersion("", token)
        Check("blank version id yields nothing", noVersion Is Nothing)

        Dim noProject = client.GetProject("", token)
        Check("blank project yields nothing", noProject Is Nothing)

        ' A project that exists but has no builds for this target must return
        ' empty rather than an unfiltered list.
        Dim wrongTarget = client.GetVersions("sodium", "1.7.10", "neoforge", token)
        Check("impossible target yields nothing", wrongTarget.Count = 0, wrongTarget.Count.ToString())
    End Sub

    Sub TestInstall(client As ModrinthClient, mc As String, loader As String, token As CancellationToken)
        Console.WriteLine("[5] Install into a temp instance")

        Dim root = Path.Combine(Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location), "mods_" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Dim modsDir = Path.Combine(root, "mods")
        Console.WriteLine("  target: " & root)

        Try
            Dim installer As New ModInstaller(client)
            Dim report = installer.Install("sodium", modsDir, mc, loader, token,
                                           "",
                                           Sub(pct, msg) Console.WriteLine("    " & pct.ToString("F0") & "% " & msg))

            Console.WriteLine("  message: " & report.Message)
            For Each i In report.Items
                Console.WriteLine("  item: " & i.Filename & " (" & i.VersionNumber & ") downloaded=" & i.Downloaded &
                                  " skipped=" & i.Skipped & If(i.ErrorMessage = "", "", " err=" & i.ErrorMessage))
            Next
            For Each iss In report.Issues
                Console.WriteLine("  issue: " & iss.ProjectRef & " -> " & iss.Reason &
                                  If(iss.IsBlocking, " [blocking]", ""))
            Next

            Check("install succeeded", report.Success, report.Message)
            Check("at least one file written", report.FilesWritten > 0, report.FilesWritten.ToString())
            Check("jar exists on disk", report.Items.Count > 0 AndAlso File.Exists(report.Items(0).TargetPath),
                  If(report.Items.Count = 0, "no items", report.Items(0).TargetPath))

            If report.Items.Count > 0 AndAlso File.Exists(report.Items(0).TargetPath) Then
                Dim fi As New FileInfo(report.Items(0).TargetPath)
                Check("downloaded size matches api", fi.Length = report.Items(0).Size,
                      fi.Length & " vs " & report.Items(0).Size)
                ' A jar is a zip; its first two bytes must be PK. This catches a
                ' truncated or error-page download that a size check alone
                ' would pass when the API size was also unknown.
                Dim head(1) As Byte
                Using fs = File.OpenRead(fi.FullName)
                    fs.Read(head, 0, 2)
                End Using
                Check("file is a real jar", head(0) = 80 AndAlso head(1) = 75,
                      head(0).ToString() & "," & head(1).ToString())
                Check("sha1 matches api",
                      String.Equals(Downloader.ComputeSha1(fi.FullName), report.Items(0).Sha1,
                                    StringComparison.OrdinalIgnoreCase),
                      Downloader.ComputeSha1(fi.FullName))
            End If

            ' Re-running must recognise the file instead of downloading again.
            Dim again = installer.Install("sodium", modsDir, mc, loader, token)
            Check("rerun skips existing file",
                  again.Success AndAlso again.Items.Count > 0 AndAlso again.Items(0).Skipped,
                  again.Message)

            ' A dependency-bearing project must pull its required dependency in.
            Dim withDep = installer.Install("fzzy-config", Path.Combine(root, "mods2"), mc, loader, token)
            Console.WriteLine("  dep run: " & withDep.Message & " (" & withDep.Items.Count & " files)")
            If withDep.Items.Count > 0 Then
                Check("dependency chain installed more than one file", withDep.Items.Count > 1,
                      withDep.Items.Count.ToString())
            Else
                Console.WriteLine("  [SKIP] dependency sample unavailable")
            End If

            ' A project with no build for the target must fail loudly, and say why.
            Dim impossible = installer.Install("sodium", Path.Combine(root, "mods3"), "1.7.10", "neoforge", token)
            Check("impossible target fails", Not impossible.Success, impossible.Message)
            Check("failure names the reason",
                  impossible.Message.Contains("1.7.10") OrElse
                  impossible.Issues.Count > 0, impossible.Message)

            Dim blank = installer.Install("", modsDir, mc, loader, token)
            Check("blank project rejected", Not blank.Success, blank.Message)

        Finally
            Try
                If Directory.Exists(root) Then Directory.Delete(root, True)
            Catch
            End Try
        End Try
    End Sub

End Module
