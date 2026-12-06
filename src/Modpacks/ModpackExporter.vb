Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Instances
Imports Lodestone.Mods
Imports Lodestone.Versioning

Namespace Modpacks

    ''' <summary>
    ''' How the mods in an instance reach whoever installs the pack.
    '''
    ''' Linking keeps the produced file small (kilobytes): each mod is written to
    ''' index.json as a Modrinth CDN address plus its hashes, and the installer
    ''' downloads it. That only works for mods Modrinth can identify, so anything
    ''' unmatched is bundled instead — which is why the two modes are a
    ''' preference rather than an absolute.
    ''' </summary>
    Public Enum ModpackExportMode
        ''' <summary>Reference Modrinth-hosted mods by URL; bundle the rest.</summary>
        Link = 0
        ''' <summary>Put every mod jar inside the archive (works offline).</summary>
        Bundle = 1
    End Enum

    ''' <summary>What to put in the pack. All folder names are relative to the instance root.</summary>
    Public Class ModpackExportOptions

        Public Property Name As String = ""
        Public Property Version As String = "1.0"
        Public Property Author As String = ""

        Public Property Mode As ModpackExportMode = ModpackExportMode.Link

        ''' <summary>
        ''' Folders and files copied verbatim under overrides/. Defaults cover what
        ''' a pack normally ships; anything outside this list stays out of the
        ''' archive, so a stray log or backup never leaks into a shared pack.
        ''' </summary>
        Public Property OverrideFolders As New List(Of String) From {
            "config", "defaultconfigs", "kubejs", "scripts", "resources",
            "resourcepacks", "shaderpacks", "options.txt", "servers.dat"
        }

        ''' <summary>Include the saves folder. Off by default: worlds are large and private.</summary>
        Public Property IncludeSaves As Boolean = False

        ''' <summary>
        ''' Write the mods folder into the archive even in Link mode. Useful when
        ''' the pack is meant to be a faithful copy rather than a thin manifest.
        ''' </summary>
        Public Property AlsoBundleMods As Boolean = False
    End Class

    ''' <summary>One mod as it appears in the produced pack.</summary>
    Public Class ModpackExportMod
        Public Property FileName As String = ""
        ''' <summary>Modrinth project id when the mod was identified, else "".</summary>
        Public Property ProjectId As String = ""
        Public Property Sha1 As String = ""
        Public Property Size As Long = 0
        Public Property Url As String = ""
        ''' <summary>True when the jar is copied into overrides/ instead of linked.</summary>
        Public Property Bundled As Boolean = False
        ''' <summary>Why it could not be linked; empty when it was.</summary>
        Public Property Note As String = ""
    End Class

    Public Class ModpackExportResult
        Public Property Success As Boolean = False
        Public Property OutputPath As String = ""
        Public Property Message As String = ""
        Public Property Format As ModpackFormat = ModpackFormat.Modrinth
        Public Property LinkedMods As Integer = 0
        Public Property BundledMods As Integer = 0
        Public Property OverrideFiles As Integer = 0
        Public Property BytesWritten As Long = 0
        Public Property Mods As New List(Of ModpackExportMod)
        Public Property Warnings As New List(Of String)

        Public ReadOnly Property TotalMods As Integer
            Get
                Return LinkedMods + BundledMods
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Turns an installed instance into a shareable modpack.
    '''
    ''' The output is a Modrinth .mrpack in both modes: index.json declares the
    ''' game version, the loader and every downloadable file, and overrides/
    ''' carries whatever cannot be referenced. That choice is deliberate — this
    ''' launcher's own ModpackReader already understands the shape, so a pack
    ''' written here reads back through this launcher, and other launchers that
    ''' support .mrpack can install it too.
    ''' </summary>
    Public Class ModpackExporter

        Private ReadOnly _layout As GameLayout
        Private _root As String = ""

        Public Sub New(layout As GameLayout)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
        End Sub

        ''' <summary>
        ''' Exports one instance. Cancellation is honoured between mods and between
        ''' files, and any failure deletes the temp archive, so a cancelled or
        ''' failed run never leaves a half-written .mrpack behind.
        ''' </summary>
        Public Function Export(instance As GameInstance, options As ModpackExportOptions,
                               outputPath As String,
                               Optional cancellation As CancellationToken = Nothing,
                               Optional onProgress As Action(Of Double, String) = Nothing) As ModpackExportResult

            Dim result As New ModpackExportResult()

            If instance Is Nothing Then
                result.Message = "未指定要导出的实例"
                Return result
            End If
            If options Is Nothing Then options = New ModpackExportOptions()
            If String.IsNullOrWhiteSpace(outputPath) Then
                result.Message = "未指定输出文件"
                Return result
            End If

            Dim root = instance.RootPath
            If String.IsNullOrEmpty(root) OrElse Not Directory.Exists(root) Then
                result.Message = "实例目录不存在：" & DescribePath(root)
                Return result
            End If

            ' A pack without a game version installs onto nothing. Refuse early
            ' with a sentence the caller can show, rather than writing a file that
            ' fails only when someone else tries to install it.
            If String.IsNullOrWhiteSpace(instance.VersionId) Then
                result.Message = "实例没有识别出 Minecraft 版本，无法导出"
                Return result
            End If

            _root = root

            Dim packName = options.Name
            If String.IsNullOrWhiteSpace(packName) Then packName = instance.DisplayName
            If String.IsNullOrWhiteSpace(packName) Then packName = instance.Name
            If String.IsNullOrWhiteSpace(packName) Then packName = "整合包"

            Notify(onProgress, 2, "扫描实例文件")

            Dim mods = CollectMods(root)

            ' Identify every mod before writing anything: a cancelled run has then
            ' not produced half a pack, and the progress bar reflects real work.
            If options.Mode = ModpackExportMode.Link Then
                IdentifyMods(root, mods, cancellation,
                             Sub(pct, msg) Notify(onProgress, 3 + pct * 0.55, msg))
            Else
                For Each m In mods
                    m.Bundled = True
                    m.Note = "打包模式：直接放入压缩包"
                Next
            End If

            If cancellation.IsCancellationRequested Then
                result.Message = "导出已取消"
                Return result
            End If

            ' Write beside the target and move into place only on success, so an
            ' existing pack with the same name is never truncated by a failed run.
            Dim temp = outputPath & ".part"
            SafeDelete(temp)
            Try
                Dim dir = Path.GetDirectoryName(outputPath)
                If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then
                    Directory.CreateDirectory(dir)
                End If
            Catch ex As Exception
                result.Message = "无法准备输出目录：" & ex.Message
                Return result
            End Try

            Try
                Notify(onProgress, 60, "写入压缩包")

                Using fs As New FileStream(temp, FileMode.Create, FileAccess.Write),
                      zip As New ZipArchive(fs, ZipArchiveMode.Create)

                    Dim indexJson = BuildIndex(instance, packName, options, mods, result)
                    WriteText(zip, "modrinth.index.json", indexJson)

                    WriteOverrides(zip, root, options, mods, result, cancellation,
                                   Sub(pct, msg) Notify(onProgress, 62 + pct * 0.33, msg))
                End Using

                If cancellation.IsCancellationRequested Then
                    SafeDelete(temp)
                    result.Message = "导出已取消"
                    Return result
                End If

                If File.Exists(outputPath) Then File.Delete(outputPath)
                File.Move(temp, outputPath)

                result.Success = True
                result.OutputPath = outputPath
                result.Format = ModpackFormat.Modrinth
                result.BytesWritten = New FileInfo(outputPath).Length
                result.Message = "整合包已导出：" & Path.GetFileName(outputPath) &
                                 "（链接 " & result.LinkedMods & " 个，打包 " & result.BundledMods & " 个）"
                Notify(onProgress, 100, result.Message)
                Return result

            Catch ex As OperationCanceledException
                SafeDelete(temp)
                result.Message = "导出已取消"
                Return result
            Catch ex As Exception
                SafeDelete(temp)
                result.Message = "导出失败：" & ex.Message
                Return result
            End Try
        End Function

        ' ------------------------------------------------------------------
        ' Mod collection and identification
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Every jar in mods/, disabled ones included: a pack that silently drops
        ''' the jars the author had switched off behaves differently for whoever
        ''' installs it. The ".disabled" suffix is kept in the entry name so the
        ''' original state survives a round trip.
        ''' </summary>
        Private Shared Function CollectMods(root As String) As List(Of ModpackExportMod)
            Dim out As New List(Of ModpackExportMod)()
            Dim modsDir = Path.Combine(root, "mods")
            If Not Directory.Exists(modsDir) Then Return out

            Dim files As String()
            Try
                files = Directory.GetFiles(modsDir)
            Catch
                Return out
            End Try

            For Each filePath In files
                Dim name = Path.GetFileName(filePath)
                Dim isEnabledJar = name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)
                Dim isDisabledJar = name.EndsWith(".jar.disabled", StringComparison.OrdinalIgnoreCase)
                If Not isEnabledJar AndAlso Not isDisabledJar Then Continue For

                Try
                    out.Add(New ModpackExportMod With {
                        .FileName = name,
                        .Size = New FileInfo(filePath).Length
                    })
                Catch
                    ' A file that vanished mid-scan simply does not get exported.
                End Try
            Next
            out.Sort(Function(a, b) String.Compare(a.FileName, b.FileName, StringComparison.OrdinalIgnoreCase))
            Return out
        End Function

        ''' <summary>
        ''' Asks Modrinth which version produced each jar. /version_file answers
        ''' with the exact build for a hash, which is what lets the pack link to a
        ''' specific download rather than "some version of this project".
        ''' </summary>
        Private Sub IdentifyMods(root As String, mods As List(Of ModpackExportMod),
                                 cancellation As CancellationToken,
                                 onProgress As Action(Of Double, String))

            If mods.Count = 0 Then
                Notify(onProgress, 100, "没有 mod 需要识别")
                Return
            End If

            Dim index = 0
            For Each m In mods
                index += 1
                If cancellation.IsCancellationRequested Then Return
                Notify(onProgress, 100.0 * (index - 1) / mods.Count, "识别 " & m.FileName)

                ' Disabled jars keep the .disabled suffix on disk; asking Modrinth
                ' about a hash of the real jar works either way, so hash the file
                ' as it exists.
                Dim full = Path.Combine(root, "mods", m.FileName)
                If Not File.Exists(full) Then
                    m.Bundled = True
                    m.Note = "文件不在了，跳过"
                    Continue For
                End If

                Try
                    m.Sha1 = Downloader.ComputeSha1(full)
                Catch
                    m.Sha1 = ""
                End Try
                If String.IsNullOrEmpty(m.Sha1) Then
                    m.Bundled = True
                    m.Note = "无法计算 SHA1，改为打包"
                    Continue For
                End If

                Dim body As String = ""
                Try
                    Dim url = ModrinthClient.ApiBase & "/version_file/" &
                              Uri.EscapeDataString(m.Sha1) & "?algorithm=sha1"
                    body = HttpText.TryGet(url, cancellation)
                Catch
                    body = ""
                End Try

                If String.IsNullOrEmpty(body) Then
                    m.Bundled = True
                    m.Note = "Modrinth 上没有这个文件，改为打包"
                    Continue For
                End If

                Dim node = Json.Parse(body)
                m.ProjectId = JsonAccess.StrPath(node, "project_id")
                If String.IsNullOrEmpty(m.ProjectId) Then
                    m.Bundled = True
                    m.Note = "无法识别所属项目，改为打包"
                    Continue For
                End If

                ' The CDN address of the exact file, not of the project.
                m.Url = FileUrlOf(node)
                If String.IsNullOrEmpty(m.Url) Then
                    m.Bundled = True
                    m.Note = "Modrinth 未返回下载地址，改为打包"
                    Continue For
                End If

                ' Size from the API rather than the local file: a linked entry
                ' describes what the *downloader* will fetch.
                Dim apiSize = JsonAccess.Num(JsonAccess.Path(node, "files", "0", "size"), -1)
                If apiSize <= 0 Then
                    Dim files = JsonAccess.ArrPath(node, "files")
                    If files IsNot Nothing Then
                        For Each f In files
                            Dim link = JsonAccess.StrPath(f, "url")
                            If String.Equals(link, m.Url, StringComparison.Ordinal) Then
                                apiSize = JsonAccess.Num(JsonAccess.Path(f, "size"), -1)
                                Exit For
                            End If
                        Next
                    End If
                End If
                If apiSize > 0 Then m.Size = CLng(apiSize)
            Next

            Notify(onProgress, 100, "识别完成")
        End Sub

        ''' <summary>The primary downloadable file of a /version_file response.</summary>
        Private Shared Function FileUrlOf(node As Object) As String
            Dim files = JsonAccess.ArrPath(node, "files")
            If files Is Nothing OrElse files.Count = 0 Then Return ""

            For Each f In files
                If JsonAccess.BoolPath(f, "primary") Then
                    Dim link = JsonAccess.StrPath(f, "url")
                    If Not String.IsNullOrEmpty(link) Then Return link
                End If
            Next
            For Each f In files
                Dim link = JsonAccess.StrPath(f, "url")
                If Not String.IsNullOrEmpty(link) Then Return link
            Next
            Return ""
        End Function

        Private Shared Function LoaderSlugOf(instance As GameInstance) As String
            Select Case instance.Loader
                Case LoaderKind.Fabric : Return "fabric"
                Case LoaderKind.Quilt : Return "quilt"
                Case LoaderKind.Forge : Return "forge"
                Case LoaderKind.NeoForge : Return "neoforge"
                Case Else : Return ""
            End Select
        End Function

        ' ------------------------------------------------------------------
        ' index.json
        ' ------------------------------------------------------------------

        Private Shared Function BuildIndex(instance As GameInstance, packName As String,
                                           options As ModpackExportOptions,
                                           mods As List(Of ModpackExportMod),
                                           result As ModpackExportResult) As String

            Dim sb As New StringBuilder()
            sb.Append("{")
            sb.Append("""formatVersion"":1,")
            sb.Append("""game"":""minecraft"",")
            sb.Append("""versionId"":""").Append(Escape(If(String.IsNullOrEmpty(options.Version), "1.0", options.Version))).Append(""",")
            sb.Append("""name"":""").Append(Escape(packName)).Append(""",")

            ' summary is optional in the format but every pack browser shows it,
            ' and a pack with no description reads as abandoned.
            '
            ' NOTE: VB treats the full-width quotes U+201C/U+201D as string
            ' delimiters (a historical CJK convenience), so writing
            '   "…“" & packName & "”…"
            ' does not concatenate — the compiler reads the smart quotes as the
            ' ends of three literals and the "& packName &" text is emitted
            ' verbatim into the JSON. Corner brackets keep the sentence readable
            ' without stepping on that rule.
            Dim summaryText = "由 Lodestone 从实例 「" & packName & "」 导出"
            sb.Append("""summary"":""").Append(Escape(summaryText)).Append(""",")

            sb.Append("""files"":[")
            Dim first = True
            For Each m In mods
                If m.Bundled Then Continue For
                If String.IsNullOrEmpty(m.Url) Then Continue For

                If Not first Then sb.Append(",")
                first = False

                sb.Append("{")
                sb.Append("""path"":""mods/").Append(Escape(m.FileName)).Append(""",")
                sb.Append("""hashes"":{""sha1"":""").Append(Escape(If(m.Sha1, ""))).Append("""},")
                sb.Append("""fileSize"":").Append(If(m.Size > 0, m.Size, 0)).Append(",")
                sb.Append("""downloads"":[""").Append(Escape(m.Url)).Append("""]")
                sb.Append("}")
            Next
            sb.Append("],")

            ' dependencies tell the installer which loader to prepare. A loader
            ' instance's VersionId is the vanilla base (from inheritsFrom), which
            ' is exactly what the pack needs.
            sb.Append("""dependencies"":{")
            sb.Append("""minecraft"":""").Append(Escape(instance.VersionId)).Append("""")

            Dim slug = LoaderSlugOf(instance)
            If Not String.IsNullOrEmpty(slug) Then
                If String.IsNullOrEmpty(instance.LoaderVersion) Then
                    result.Warnings.Add("实例的加载器版本未知，整合包只记录了 Minecraft 版本；“" &
                                        slug & "” 需要安装方自行选择加载器版本")
                Else
                    sb.Append(",""").Append(Escape(LoaderDependencyKey(slug)))
                    sb.Append(""":""").Append(Escape(instance.LoaderVersion)).Append("""")
                End If
            End If
            sb.Append("}")

            sb.Append("}")
            Return sb.ToString()
        End Function

        ''' <summary>Modrinth uses "fabric-loader"/"quilt-loader" but plain "forge"/"neoforge".</summary>
        Private Shared Function LoaderDependencyKey(slug As String) As String
            Select Case slug
                Case "fabric" : Return "fabric-loader"
                Case "quilt" : Return "quilt-loader"
                Case Else : Return slug
            End Select
        End Function

        ' ------------------------------------------------------------------
        ' overrides/
        ' ------------------------------------------------------------------

        Private Sub WriteOverrides(zip As ZipArchive, root As String, options As ModpackExportOptions,
                                   mods As List(Of ModpackExportMod), result As ModpackExportResult,
                                   cancellation As CancellationToken,
                                   onProgress As Action(Of Double, String))

            Dim entries As New List(Of String)(options.OverrideFolders)
            If options.IncludeSaves Then entries.Add("saves")

            ' Collect the real work list first: a denominator for the progress bar
            ' and a way to skip folders that do not exist without counting them.
            Dim dirs As New List(Of String)()
            Dim singleFiles As New List(Of String)()
            For Each entry In entries
                If String.IsNullOrWhiteSpace(entry) Then Continue For
                Dim full = Path.Combine(root, entry)
                If Directory.Exists(full) Then
                    dirs.Add(entry)
                ElseIf File.Exists(full) Then
                    singleFiles.Add(entry)
                End If
            Next

            Dim bundledMods As New List(Of ModpackExportMod)()
            For Each m In mods
                If m.Bundled Then bundledMods.Add(m)
            Next

            Dim totalFiles = bundledMods.Count + singleFiles.Count
            For Each folder In dirs
                totalFiles += CountFiles(Path.Combine(root, folder))
            Next

            Dim done = 0
            Dim report As Action(Of String) =
                Sub(label)
                    done += 1
                    If totalFiles > 0 Then
                        onProgress(100.0 * done / totalFiles, "打包 " & label)
                    End If
                End Sub

            For Each m In bundledMods
                If cancellation.IsCancellationRequested Then Throw New OperationCanceledException()
                Dim source = Path.Combine(root, "mods", m.FileName)
                If Not File.Exists(source) Then
                    result.Warnings.Add("mod 文件已不存在，跳过：" & m.FileName)
                    Continue For
                End If
                AddFile(zip, source, "overrides/mods/" & m.FileName)
                report("mods/" & m.FileName)
            Next

            ' AlsoBundleMods keeps a copy even for linked entries.
            If options.AlsoBundleMods Then
                For Each m In mods
                    If m.Bundled Then Continue For
                    Dim source = Path.Combine(root, "mods", m.FileName)
                    If Not File.Exists(source) Then Continue For
                    AddFile(zip, source, "overrides/mods/" & m.FileName)
                    result.Warnings.Add("已按设置同时打包（仍保留链接）：" & m.FileName)
                Next
            End If

            For Each entry In singleFiles
                If cancellation.IsCancellationRequested Then Throw New OperationCanceledException()
                AddFile(zip, Path.Combine(root, entry), "overrides/" & entry.Replace(Convert.ToChar(92), "/"c))
                report(entry)
            Next

            For Each folder In dirs
                Dim dir = Path.Combine(root, folder)
                Dim files As String()
                Try
                    files = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                Catch ex As Exception
                    result.Warnings.Add("无法列出 " & folder & "：" & ex.Message)
                    Continue For
                End Try

                For Each filePath In files
                    If cancellation.IsCancellationRequested Then Throw New OperationCanceledException()
                    Dim rel = filePath.Substring(dir.Length).TrimStart(Convert.ToChar(92), "/"c).Replace(Convert.ToChar(92), "/"c)
                    AddFile(zip, filePath, "overrides/" & folder & "/" & rel)
                    report(folder & "/" & rel)
                Next
            Next

            result.OverrideFiles = done
            For Each m In mods
                If m.Bundled Then
                    result.BundledMods += 1
                Else
                    result.LinkedMods += 1
                End If
                result.Mods.Add(m)
            Next
        End Sub

        Private Shared Function CountFiles(dir As String) As Integer
            Try
                Return Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Length
            Catch
                Return 0
            End Try
        End Function

        ' ------------------------------------------------------------------
        ' zip helpers
        ' ------------------------------------------------------------------

        Private Shared Sub WriteText(zip As ZipArchive, entryName As String, text As String)
            Dim entry = zip.CreateEntry(entryName, CompressionLevel.Optimal)
            Using s = entry.Open()
                Dim bytes = New UTF8Encoding(False).GetBytes(text)
                s.Write(bytes, 0, bytes.Length)
            End Using
        End Sub

        Private Shared Sub AddFile(zip As ZipArchive, sourcePath As String, entryName As String)
            Dim entry = zip.CreateEntry(entryName, CompressionLevel.Optimal)
            Try
                ' Keep the original timestamp: a pack that resets every config
                ' file's date makes it impossible to tell what was edited.
                entry.LastWriteTime = File.GetLastWriteTime(sourcePath)
            Catch
            End Try
            Using target = entry.Open()
                Using source = File.OpenRead(sourcePath)
                    source.CopyTo(target)
                End Using
            End Using
        End Sub

        Private Shared Sub SafeDelete(filePath As String)
            Try
                If File.Exists(filePath) Then File.Delete(filePath)
            Catch
            End Try
        End Sub

        Private Shared Function Escape(value As String) As String
            If String.IsNullOrEmpty(value) Then Return ""
            Dim quoteChar = Convert.ToChar(34)
            Dim backslash = Convert.ToChar(92)
            Dim sb As New StringBuilder(value.Length + 8)
            For Each c In value
                If c = quoteChar Then
                    sb.Append(backslash).Append(quoteChar)
                ElseIf c = backslash Then
                    sb.Append(backslash).Append(backslash)
                ElseIf c = Convert.ToChar(10) Then
                    sb.Append(backslash).Append("n")
                ElseIf c = Convert.ToChar(13) Then
                    sb.Append(backslash).Append("r")
                ElseIf c = Convert.ToChar(9) Then
                    sb.Append(backslash).Append("t")
                ElseIf Convert.ToInt32(c) < 32 Then
                    sb.Append(backslash).Append("u").Append(Convert.ToInt32(c).ToString("x4"))
                Else
                    sb.Append(c)
                End If
            Next
            Return sb.ToString()
        End Function

        Private Shared Function DescribePath(value As String) As String
            If String.IsNullOrEmpty(value) Then Return "(空)"
            Return value
        End Function

        Private Shared Sub Notify(onProgress As Action(Of Double, String), percent As Double, message As String)
            If onProgress Is Nothing Then Return
            Try
                onProgress(Math.Max(0, Math.Min(100, percent)), message)
            Catch
            End Try
        End Sub

    End Class

End Namespace
