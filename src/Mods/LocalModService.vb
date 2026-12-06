Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Mods

    ''' <summary>One jar sitting in an instance's mods directory.</summary>
    Public Class LocalMod

        ''' <summary>File name as it exists on disk, including .disabled.</summary>
        Public Property FileName As String = ""
        Public Property FullPath As String = ""
        Public Property Size As Long = 0
        Public Property Enabled As Boolean = True

        ''' <summary>Computed lazily by the update check; empty until then.</summary>
        Public Property Sha1 As String = ""

        Public Property DisplayName As String = ""

        ''' <summary>Filled by the update check when Modrinth knows this file.</summary>
        Public Property ProjectId As String = ""
        Public Property KnownOnModrinth As Boolean = False

        ''' <summary>Non-empty only when a newer build for this game/loader exists.</summary>
        Public Property UpdateVersionNumber As String = ""
        Public Property UpdateUrl As String = ""
        Public Property UpdateFileName As String = ""
        Public Property UpdateSha1 As String = ""

        Public ReadOnly Property HasUpdate As Boolean
            Get
                Return Not String.IsNullOrEmpty(UpdateUrl)
            End Get
        End Property

        ''' <summary>
        ''' A disabled mod keeps its jar but carries a .disabled suffix, which is
        ''' what the game and Forge both ignore. Renaming is therefore the whole
        ''' mechanism; no manifest file is involved.
        ''' </summary>
        Public ReadOnly Property StateText As String
            Get
                If Not Enabled Then Return "已禁用"
                If HasUpdate Then Return "可更新 " & UpdateVersionNumber
                Return "启用"
            End Get
        End Property

        Public ReadOnly Property SizeText As String
            Get
                If Size < 1024 Then Return Size.ToString(CultureInfo.InvariantCulture) & " B"
                If Size < 1024 * 1024 Then
                    Return (Size / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) & " KB"
                End If
                Return (Size / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.InvariantCulture) & " MB"
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Local mod management: list, disable, uninstall, and check for updates.
    '''
    ''' Everything here works on file names only. A jar's own metadata (fabric.mod.json
    ''' / mods.toml) would give a nicer title, but reading inside every jar on every
    ''' refresh costs more than it is worth for a list this size, and a mis-parsed
    ''' manifest would mislabel a row. The file name is what the user recognises.
    ''' </summary>
    Public Class LocalModService

        Private Const DisabledSuffix As String = ".disabled"

        ''' <summary>Lists jars in a mods directory. A missing directory is empty, not an error.</summary>
        Public Function Scan(modsDir As String) As List(Of LocalMod)
            Dim out As New List(Of LocalMod)()
            If String.IsNullOrWhiteSpace(modsDir) Then Return out
            If Not Directory.Exists(modsDir) Then Return out

            Dim files As String()
            Try
                files = Directory.GetFiles(modsDir)
            Catch
                Return out
            End Try

            ' Not named 'path': VB is case-insensitive, so a local spelled path
            ' shadows the Path class and Path.GetFileName stops resolving (BC30456).
            For Each filePath In files
                Dim name = Path.GetFileName(filePath)
                If Not IsModFile(name) Then Continue For

                Dim item As New LocalMod()
                item.FileName = name
                item.FullPath = filePath
                item.Enabled = Not name.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase)
                item.DisplayName = DisplayNameOf(name)
                Try
                    item.Size = New FileInfo(filePath).Length
                Catch
                    item.Size = 0
                End Try
                out.Add(item)
            Next

            out.Sort(Function(a, b) String.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase))
            Return out
        End Function

        ''' <summary>
        ''' Only .jar counts. Forge also loads .zip mods in old versions, but a
        ''' blanket "any archive" rule would list resource packs and configs.
        ''' </summary>
        Private Shared Function IsModFile(fileName As String) As Boolean
            If fileName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) Then Return True
            If fileName.EndsWith(".jar" & DisabledSuffix, StringComparison.OrdinalIgnoreCase) Then Return True
            Return False
        End Function

        Private Shared Function DisplayNameOf(fileName As String) As String
            Dim n = fileName
            If n.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase) Then
                n = n.Substring(0, n.Length - DisabledSuffix.Length)
            End If
            If n.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) Then
                n = n.Substring(0, n.Length - 4)
            End If
            Return n
        End Function

        ''' <summary>
        ''' Renames to toggle. Returns the (possibly new) path, or the old one on
        ''' failure. Fails rather than overwrites when the target name is taken,
        ''' because silently replacing another jar would destroy a mod.
        ''' </summary>
        Public Function SetEnabled(item As LocalMod, enabled As Boolean) As Boolean
            If item Is Nothing Then Return False
            If item.Enabled = enabled Then Return True
            If Not File.Exists(item.FullPath) Then Return False

            Dim target As String
            If enabled Then
                If Not item.FileName.EndsWith(DisabledSuffix, StringComparison.OrdinalIgnoreCase) Then Return False
                target = Path.Combine(Path.GetDirectoryName(item.FullPath),
                                      item.FileName.Substring(0, item.FileName.Length - DisabledSuffix.Length))
            Else
                target = item.FullPath & DisabledSuffix
            End If

            If File.Exists(target) Then Return False

            Try
                File.Move(item.FullPath, target)
            Catch
                Return False
            End Try

            item.FullPath = target
            item.FileName = Path.GetFileName(target)
            item.Enabled = enabled
            Return True
        End Function

        ''' <summary>
        ''' Uninstall: the jar is deleted. A disabled one needs no special case
        ''' because FullPath already carries the suffix.
        ''' </summary>
        Public Function Uninstall(item As LocalMod) As Boolean
            If item Is Nothing Then Return False
            Try
                If File.Exists(item.FullPath) Then File.Delete(item.FullPath)
                Return True
            Catch
                Return False
            End Try
        End Function

        ''' <summary>
        ''' Fills ProjectId and any newer build for each mod.
        '''
        ''' Modrinth maps a file hash to its version; that is the only reliable
        ''' "which project is this jar" answer for a local file. A jar the service
        ''' has never seen (a dev build, a private mod) simply stays unknown and is
        ''' reported as such rather than guessed at by name.
        ''' </summary>
        Public Sub CheckUpdates(mods As IList(Of LocalMod), gameVersion As String, loaderName As String,
                                cancellation As CancellationToken,
                                Optional onProgress As Action(Of Integer, Integer) = Nothing)
            If mods Is Nothing Then Return

            Dim client As New ModrinthClient()
            Dim loaderSlug = ModrinthClient.LoaderSlug(loaderName)

            Dim index = 0
            For Each item In mods
                index += 1
                If onProgress IsNot Nothing Then onProgress(index, mods.Count)
                If cancellation.IsCancellationRequested Then Return
                If Not item.Enabled Then Continue For

                Try
                    If String.IsNullOrEmpty(item.Sha1) Then
                        item.Sha1 = Downloader.ComputeSha1(item.FullPath)
                    End If
                    If String.IsNullOrEmpty(item.Sha1) Then Continue For

                    ' /version_file/{hash} answers with the exact version that
                    ' produced this file, project_id included.
                    Dim url = ModrinthClient.ApiBase & "/version_file/" & Uri.EscapeDataString(item.Sha1) &
                              "?algorithm=sha1"
                    Dim body = HttpText.TryGet(url, cancellation)
                    If String.IsNullOrEmpty(body) Then Continue For

                    Dim node = Json.Parse(body)
                    If node Is Nothing Then Continue For

                    item.ProjectId = JsonAccess.StrPath(node, "project_id")
                    If String.IsNullOrEmpty(item.ProjectId) Then Continue For
                    item.KnownOnModrinth = True

                    Dim latest = client.GetVersions(item.ProjectId, gameVersion, loaderSlug, cancellation)
                    If latest Is Nothing OrElse latest.Count = 0 Then Continue For

                    Dim best = latest(0)
                    Dim bestFile = best.PrimaryFile()
                    If bestFile Is Nothing Then Continue For
                    If Not String.IsNullOrEmpty(bestFile.Sha1) AndAlso
                       String.Equals(bestFile.Sha1, item.Sha1, StringComparison.OrdinalIgnoreCase) Then
                        Continue For
                    End If

                    item.UpdateVersionNumber = If(best.VersionNumber, best.Name)
                    item.UpdateUrl = bestFile.Url
                    item.UpdateFileName = bestFile.Filename
                    item.UpdateSha1 = bestFile.Sha1
                Catch
                    ' One unreachable or unknown mod must not abort the whole sweep.
                End Try
            Next
        End Sub

        ''' <summary>
        ''' Replaces a jar with the newer build. The old file is removed only after
        ''' the new one is verified, and a failing download leaves the original in
        ''' place, so an update can never leave the instance with no mod.
        ''' </summary>
        Public Function ApplyUpdate(item As LocalMod, cancellation As CancellationToken) As String
            If item Is Nothing OrElse Not item.HasUpdate Then Return "没有可用的更新"

            Dim dir = Path.GetDirectoryName(item.FullPath)
            If String.IsNullOrEmpty(dir) Then Return "无法确定目录"

            Dim tempPath = Path.Combine(dir, item.UpdateFileName & ".new")
            Try
                Dim dl As New Downloader()
                Dim dlItem As New DownloadItem(item.UpdateUrl, tempPath) With {
                    .ExpectedSha1 = item.UpdateSha1
                }
                Dim res = dl.Download(dlItem, cancellation, Nothing)
                If res Is Nothing OrElse Not res.Success Then
                    Return If(res Is Nothing, "下载失败", res.ErrorMessage)
                End If

                ' The replacement inherits the current enabled state, so updating a
                ' disabled mod must not silently turn it back on.
                Dim finalName = item.UpdateFileName
                If Not item.Enabled Then finalName &= DisabledSuffix
                Dim finalPath = Path.Combine(dir, finalName)

                Dim oldPath = item.FullPath
                If File.Exists(finalPath) Then File.Delete(finalPath)
                File.Move(tempPath, finalPath)
                If Not String.Equals(oldPath, finalPath, StringComparison.OrdinalIgnoreCase) AndAlso
                   File.Exists(oldPath) Then
                    File.Delete(oldPath)
                End If

                item.FullPath = finalPath
                item.FileName = finalName
                item.DisplayName = DisplayNameOf(finalName)
                item.UpdateUrl = ""
                item.UpdateVersionNumber = ""
                item.UpdateFileName = ""
                item.UpdateSha1 = ""
                Try
                    item.Size = New FileInfo(finalPath).Length
                Catch
                End Try
                Return ""
            Catch ex As Exception
                Try
                    If File.Exists(tempPath) Then File.Delete(tempPath)
                Catch
                End Try
                Return ex.Message
            End Try
        End Function

    End Class

End Namespace
