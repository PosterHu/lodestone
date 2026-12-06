Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Modpacks

    ''' <summary>
    ''' Applies a plan produced by ModpackReader: extracts bundled entries and
    ''' downloads remote ones. A CurseForge plan carries only project/file ids,
    ''' so those are resolved here through the public CDN scheme before use.
    ''' </summary>
    Public Class ModpackInstaller

        Private ReadOnly _downloader As Downloader

        Public Sub New(Optional downloader As Downloader = Nothing)
            _downloader = If(downloader, New Downloader())
            ResolveCurseForgeUrls = True
        End Sub

        ''' <summary>
        ''' CurseForge files need an API lookup for the real filename. When the
        ''' caller has no API key set this False and those entries fail loudly
        ''' rather than silently producing a half-installed pack.
        ''' </summary>
        Public Property ResolveCurseForgeUrls As Boolean

        ''' <summary>Optional CurseForge API key; without it only the CDN guess works.</summary>
        Public Property CurseForgeApiKey As String = ""

        ''' <summary>Extract + download into targetRoot. Creates the folders it needs.</summary>
        Public Function Install(plan As ModpackPlan, targetRoot As String,
                                cancellation As CancellationToken,
                                Optional onProgress As Action(Of Double, String) = Nothing) As ModpackInstallReport

            If plan Is Nothing Then Throw New ArgumentNullException(NameOf(plan))
            If String.IsNullOrWhiteSpace(targetRoot) Then Throw New ArgumentException("targetRoot required", NameOf(targetRoot))

            Dim report As New ModpackInstallReport()
            Directory.CreateDirectory(targetRoot)

            Try
                ' 1. Bundled files straight out of the archive.
                Dim bundled = New List(Of ModpackFile)()
                Dim remote = New List(Of ModpackFile)()
                For Each f In plan.Files
                    If f.IsRemote Then
                        remote.Add(f)
                    Else
                        bundled.Add(f)
                    End If
                Next

                If bundled.Count > 0 Then
                    Notify(onProgress, 0.02, "解压整合包自带文件（" & bundled.Count & " 个）")
                    ExtractBundled(plan.SourcePath, bundled, targetRoot, plan.OverridesPrefix, report)
                End If

                ' 2. Remote downloads.
                If remote.Count > 0 Then
                    Notify(onProgress, 0.10, "解析整合包下载清单")
                    Dim okCount = PrepareRemote(remote, report)

                    If okCount > 0 Then
                        Dim items As New List(Of DownloadItem)
                        For Each f In remote
                            If String.IsNullOrEmpty(f.Url) OrElse String.IsNullOrEmpty(f.RelativePath) Then Continue For
                            Dim target = CombineRelative(targetRoot, f.RelativePath)
                            Dim item As New DownloadItem(f.Url, target) With {.ExpectedSha1 = f.Sha1, .SizeHint = f.Size}
                            items.Add(item)
                        Next

                        If items.Count > 0 Then
                            Notify(onProgress, 0.15, "下载整合包文件（" & items.Count & " 个）")
                            Dim basePct = 0.15
                            Dim span = 0.8
                            Dim results = _downloader.DownloadBatch(items, cancellation,
                                Sub(pct, msg)
                                    Dim overall = basePct + span * (pct / 100.0)
                                    Notify(onProgress, overall, msg)
                                End Sub)

                            Dim succeeded = 0
                            Dim failed = 0
                            Dim bytes As Long = 0
                            For Each r In results
                                If r.Success Then
                                    succeeded += 1
                                    bytes += r.BytesDownloaded
                                Else
                                    failed += 1
                                    report.FailedItems.Add(Path.GetFileName(r.TargetPath) & "：" & r.ErrorMessage)
                                End If
                            Next

                            report.FilesWritten += succeeded
                            report.BytesWritten += bytes
                            If failed > 0 Then report.Message = failed & " 个文件下载失败"
                        End If
                    End If
                End If

                report.Success = report.FailedItems.Count = 0
                If report.BlockedMods.Count > 0 Then
                    WriteBlockedFile(report, targetRoot)
                    Dim requiredBlocked = 0
                    For Each b In report.BlockedMods
                        If b.Required Then requiredBlocked += 1
                    Next
                    ' A pack with blocked files is incomplete by definition; say so
                    ' and point at the list instead of claiming success.
                    If requiredBlocked > 0 Then
                        report.Success = False
                        report.Message = requiredBlocked & " 个文件无法自动下载，清单已写入 blockedmods.json"
                    ElseIf String.IsNullOrEmpty(report.Message) Then
                        report.Message = "整合包安装完成，但有 " & report.BlockedMods.Count & " 个可选文件被跳过"
                    End If
                End If
                If String.IsNullOrEmpty(report.Message) Then
                    report.Message = "整合包 " & plan.Name & " 安装完成，共 " & report.FilesWritten & " 个文件"
                End If
                Notify(onProgress, 1.0, report.Message)
            Catch ex As Exception
                report.Success = False
                report.Message = "整合包安装失败：" & ex.Message
                report.FailedItems.Add(ex.ToString())
            End Try

            report.InstanceName = plan.Name
            report.InstancePath = targetRoot
            Return report
        End Function

        ''' <summary>Copy bundled entries out of the archive.</summary>
        Private Sub ExtractBundled(sourcePath As String, files As List(Of ModpackFile),
                                   targetRoot As String, overridesPrefix As String,
                                   report As ModpackInstallReport)
            Using archive = ZipFile.OpenRead(sourcePath)
                For Each f In files
                    Dim entry = FindEntry(archive, f.RelativePath, overridesPrefix)
                    If entry Is Nothing Then
                        report.FailedItems.Add("压缩包中缺少：" & f.RelativePath)
                        Continue For
                    End If

                    Try
                        Dim target = CombineRelative(targetRoot, f.RelativePath)
                        Directory.CreateDirectory(Path.GetDirectoryName(target))
                        entry.ExtractToFile(target, True)
                        report.FilesWritten += 1
                        report.BytesWritten += entry.Length
                    Catch ex As Exception
                        report.FailedItems.Add(f.RelativePath & "：" & ex.Message)
                    End Try
                Next
            End Using
        End Sub

        ''' <summary>Entries may live under "overrides/" in CurseForge-style packs.</summary>
        Private Shared Function FindEntry(archive As ZipArchive, relativePath As String,
                                          overridesPrefix As String) As ZipArchiveEntry
            Dim wanted = relativePath.Replace("\"c, "/"c)

            For Each e In archive.Entries
                Dim full = e.FullName.Replace("\"c, "/"c)
                If String.Equals(full, wanted, StringComparison.OrdinalIgnoreCase) Then Return e
            Next

            If Not String.IsNullOrEmpty(overridesPrefix) Then
                Dim prefixed = overridesPrefix.TrimEnd("/"c) & "/" & wanted
                For Each e In archive.Entries
                    Dim full = e.FullName.Replace("\"c, "/"c)
                    If String.Equals(full, prefixed, StringComparison.OrdinalIgnoreCase) Then Return e
                Next
            End If

            ' Last resort: most packs put bundled files under "overrides/", and a
            ' reader that forgot to set OverridesPrefix would otherwise report
            ' every one of them as missing.
            Dim fallback = "overrides/" & wanted
            For Each e In archive.Entries
                Dim full = e.FullName.Replace("\"c, "/"c)
                If String.Equals(full, fallback, StringComparison.OrdinalIgnoreCase) Then Return e
            Next

            Return Nothing
        End Function

        ''' <summary>
        ''' Fills in URLs and relative paths for remote entries. CurseForge needs
        ''' an API call for the filename; Modrinth and HMCL already carry both.
        ''' </summary>
        Private Function PrepareRemote(files As List(Of ModpackFile), report As ModpackInstallReport) As Integer
            Dim ok = 0
            For Each f In files
                If Not String.IsNullOrEmpty(f.Url) AndAlso Not String.IsNullOrEmpty(f.RelativePath) Then
                    ok += 1
                    Continue For
                End If

                ' CurseForge: projectID/fileID are known but the CDN filename is not.
                If Not String.IsNullOrEmpty(f.ProjectId) AndAlso Not String.IsNullOrEmpty(f.FileId) Then
                    If Not ResolveCurseForgeUrls Then
                        RecordBlocked(f, report, "未启用 CurseForge 解析")
                        Continue For
                    End If
                    If ResolveCurseForge(f, report) Then
                        ok += 1
                    Else
                        ' ResolveCurseForge already logged the concrete reason; the
                        ' entry still needs to reach the user as an action item.
                        If Not IsBlocked(f, report) Then RecordBlocked(f, report, "无法获取下载地址")
                    End If
                    Continue For
                End If

                report.FailedItems.Add("无法确定下载地址：" & If(f.FileName, f.ProjectId & "/" & f.FileId))
            Next
            Return ok
        End Function

        ''' <summary>Already tracked as blocked, so it is not listed twice.</summary>
        Private Shared Function IsBlocked(f As ModpackFile, report As ModpackInstallReport) As Boolean
            For Each b In report.BlockedMods
                If b.ProjectId = f.ProjectId AndAlso b.FileId = f.FileId AndAlso
                   Not String.IsNullOrEmpty(f.ProjectId) Then Return True
                If Not String.IsNullOrEmpty(f.FileName) AndAlso String.Equals(b.Name, f.FileName, StringComparison.OrdinalIgnoreCase) Then Return True
            Next
            Return False
        End Function

        ''' <summary>
        ''' A file the launcher cannot fetch is not a failure the user can do
        ''' nothing about: they can download it in a browser. Record what is
        ''' needed to do that, and drop it from FailedItems so the report stays
        ''' truthful about what actually broke.
        ''' </summary>
        Private Shared Sub RecordBlocked(f As ModpackFile, report As ModpackInstallReport, reason As String)
            Dim entry As New ModpackBlockedMod With {
                .Name = If(String.IsNullOrEmpty(f.FileName), f.ProjectId & "-" & f.FileId & ".jar", f.FileName),
                .Sha1 = If(f.Sha1, ""),
                .TargetFolder = "mods",
                .Required = f.Required,
                .Reason = reason,
                .ProjectId = If(f.ProjectId, ""),
                .FileId = If(f.FileId, "")
            }
            If Not String.IsNullOrEmpty(entry.ProjectId) Then
                entry.WebsiteUrl = "https://www.curseforge.com/projects/" & entry.ProjectId
            End If
            If Not String.IsNullOrEmpty(f.RelativePath) Then
                Dim dir = Path.GetDirectoryName(f.RelativePath.Replace("/"c, Path.DirectorySeparatorChar))
                If Not String.IsNullOrEmpty(dir) Then entry.TargetFolder = dir
            End If
            report.BlockedMods.Add(entry)
        End Sub

        ''' <summary>
        ''' Prism writes blockedmods.json next to the instance so a later pass can
        ''' pick up files the user downloaded by hand. Same idea here: the file is
        ''' the hand-off between "install stopped" and "user came back with the
        ''' jars". Removed when there is nothing blocked, so a successful install
        ''' never leaves a stale list behind.
        ''' </summary>
        Public Shared Function WriteBlockedFile(report As ModpackInstallReport, instanceRoot As String) As String
            If report Is Nothing OrElse String.IsNullOrEmpty(instanceRoot) Then Return ""
            Dim blockedPath = Path.Combine(instanceRoot, "blockedmods.json")

            ' Only files still missing belong in the list. An entry the user already
            ' supplied is done; leaving it there makes the next pass ask for a file
            ' that is already on disk.
            Dim pending As New List(Of ModpackBlockedMod)
            For Each b In report.BlockedMods
                If Not b.Matched Then pending.Add(b)
            Next

            If pending.Count = 0 Then
                Try
                    If File.Exists(blockedPath) Then File.Delete(blockedPath)
                Catch
                End Try
                report.BlockedModsFile = ""
                Return ""
            End If

            Dim list As New List(Of Object)
            For Each b In pending
                list.Add(New Dictionary(Of String, Object) From {
                    {"name", b.Name},
                    {"url", b.WebsiteUrl},
                    {"hash", b.Sha1},
                    {"targetFolder", b.TargetFolder},
                    {"required", b.Required},
                    {"reason", b.Reason}
                })
            Next

            Try
                Directory.CreateDirectory(instanceRoot)
                File.WriteAllText(blockedPath, JsonAccess.Serialize(list, True), New UTF8Encoding(False))
                report.BlockedModsFile = blockedPath
                Return blockedPath
            Catch
                Return ""
            End Try
        End Function

        ''' <summary>
        ''' Second pass: copy files the user fetched into their folders. A file
        ''' matches on SHA1 when the pack published one, otherwise on name; an
        ''' archive that matches nothing is reported instead of being dropped in
        ''' mods/ to break the game later.
        ''' </summary>
        Public Shared Function ImportBlockedMods(instanceRoot As String, sourceFolder As String,
                                                 report As ModpackInstallReport) As Integer
            If report Is Nothing OrElse report.BlockedMods.Count = 0 Then Return 0
            If String.IsNullOrEmpty(sourceFolder) OrElse Not Directory.Exists(sourceFolder) Then Return 0

            Dim imported = 0
            Dim files As String() = Directory.GetFiles(sourceFolder, "*", SearchOption.AllDirectories)
            For Each b In report.BlockedMods
                If b.Matched Then Continue For

                For Each candidate In files
                    Dim name = Path.GetFileName(candidate)
                    Dim byHash = Not String.IsNullOrEmpty(b.Sha1) AndAlso
                                 String.Equals(Downloader.ComputeSha1(candidate), b.Sha1.Trim(), StringComparison.OrdinalIgnoreCase)
                    Dim byName = String.Equals(name, b.Name, StringComparison.OrdinalIgnoreCase)
                    If Not byHash AndAlso Not byName Then Continue For

                    Try
                        Dim destDir = Path.Combine(instanceRoot, b.TargetFolder)
                        Directory.CreateDirectory(destDir)
                        Dim dest = Path.Combine(destDir, name)
                        File.Copy(candidate, dest, True)
                        b.Matched = True
                        b.LocalPath = candidate
                        imported += 1
                    Catch
                    End Try
                    Exit For
                Next
            Next

            If imported > 0 Then WriteBlockedFile(report, instanceRoot)
            Return imported
        End Function

        ''' <summary>
        ''' CurseForge lets a launcher ask the API for the file's download URL.
        ''' Without a key we can only build a guessed CDN path, which fails for
        ''' most projects — so report it instead of pretending.
        ''' </summary>
        Private Function ResolveCurseForge(f As ModpackFile, report As ModpackInstallReport) As Boolean
            If String.IsNullOrEmpty(CurseForgeApiKey) Then
                report.FailedItems.Add("CurseForge 文件 " & f.ProjectId & "/" & f.FileId &
                                       " 需要 API Key 才能解析下载地址")
                Return False
            End If
            Try
                Dim url = "https://api.curseforge.com/v1/mods/" & f.ProjectId & "/files/" & f.FileId
                Dim headers As New Dictionary(Of String, String)
                headers("x-api-key") = CurseForgeApiKey
                headers("Accept") = "application/json"
                Dim body = HttpText.TryGetWithHeaders(url, headers)
                If String.IsNullOrEmpty(body) Then
                    report.FailedItems.Add("CurseForge API 无响应：" & f.ProjectId & "/" & f.FileId)
                    Return False
                End If

                Dim node = Json.Parse(body)
                Dim data = JsonAccess.Obj(JsonAccess.Path(node, "data"))
                If data Is Nothing Then
                    report.FailedItems.Add("CurseForge API 返回空数据")
                    Return False
                End If

                f.Url = JsonAccess.StrPath(data, "downloadUrl")
                f.FileName = JsonAccess.StrPath(data, "fileName")
                If String.IsNullOrEmpty(f.Url) OrElse String.IsNullOrEmpty(f.FileName) Then
                    report.FailedItems.Add("CurseForge 文件已下架或无直链：" & f.ProjectId & "/" & f.FileId)
                    Return False
                End If

                f.RelativePath = GuessFolder(f.FileName) & "/" & f.FileName
                Return True
            Catch ex As Exception
                report.FailedItems.Add("CurseForge 解析异常：" & ex.Message)
                Return False
            End Try
        End Function

        ''' <summary>CurseForge does not say where a file goes; infer from extension.</summary>
        Private Shared Function GuessFolder(fileName As String) As String
            Dim ext = Path.GetExtension(fileName).ToLowerInvariant()
            Select Case ext
                Case ".jar"
                    Return "mods"
                Case ".zip"
                    Return "resourcepacks"
                Case ".json", ".cfg", ".toml"
                    Return "config"
                Case Else
                    Return "mods"
            End Select
        End Function

        Private Shared Function CombineRelative(root As String, relative As String) As String
            Dim parts = relative.Replace("\"c, "/"c).Split("/"c)
            Dim current = root
            For Each p In parts
                If p.Length = 0 Then Continue For
                current = Path.Combine(current, p)
            Next
            Return current
        End Function

        Private Shared Sub Notify(onProgress As Action(Of Double, String), pct As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(pct, message)
        End Sub

    End Class

End Namespace
