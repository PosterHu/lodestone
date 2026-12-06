Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Versioning

Namespace Modpacks

    ''' <summary>The modpack formats the launcher can recognise.</summary>
    Public Enum ModpackFormat
        Unknown = 0
        ''' <summary>Plain zip of a .minecraft folder, or a CurseForge-style archive.</summary>
        Zip = 1
        ''' <summary>Modrinth .mrpack (index.json inside a zip).</summary>
        Modrinth = 2
        ''' <summary>CurseForge manifest.json (plus optional modlist.html).</summary>
        CurseForge = 3
        ''' <summary>MultiMC / Prism instance archive (instance.cfg + mmc-pack.json).</summary>
        MultiMc = 4
        ''' <summary>HMCL exported pack (modpack.json).</summary>
        Hmcl = 5
        ''' <summary>ATLauncher instance json.</summary>
        AtLauncher = 6
        ''' <summary>Technic Solder / platform pack (bin/modpack.jar + mods).</summary>
        Technic = 7
    End Enum

    ''' <summary>One file a pack wants downloaded.</summary>
    Public Class ModpackFile
        Public Property Url As String = ""
        Public Property FileName As String = ""
        ''' <summary>Path inside the game root, using forward slashes.</summary>
        Public Property RelativePath As String = ""
        Public Property Sha1 As String = ""
        Public Property Size As Long = -1
        ''' <summary>True for CurseForge entries resolved through the API.</summary>
        Public Property IsRemote As Boolean = False
        Public Property ProjectId As String = ""
        Public Property FileId As String = ""
        ''' <summary>False for CurseForge entries the manifest marks optional.</summary>
        Public Property Required As Boolean = True
    End Class

    ''' <summary>Everything a pack declares before any file is written.</summary>
    Public Class ModpackPlan
        Public Property SourcePath As String = ""
        Public Property Name As String = ""
        Public Property Version As String = ""
        Public Property Author As String = ""
        Public Property Format As ModpackFormat = ModpackFormat.Unknown
        Public Property MinecraftVersion As String = ""
        Public Property Loader As String = ""
        Public Property LoaderVersion As String = ""
        Public Property Files As New List(Of ModpackFile)
        Public Property OverridesPrefix As String = ""
        Public Property Warnings As New List(Of String)

        Public ReadOnly Property FileCount As Integer
            Get
                Return Files.Count
            End Get
        End Property

        Public Function TotalBytes() As Long
            Dim sum As Long = 0
            For Each f In Files
                If f.Size > 0 Then sum += f.Size
            Next
            Return sum
        End Function
    End Class

    ''' <summary>
    ''' A pack file the launcher cannot fetch itself. CurseForge hides
    ''' downloadUrl for some projects (author opt-out), and without an API key
    ''' every project is opaque; both cases end up here so the user gets a
    ''' concrete list instead of a generic "install failed".
    ''' </summary>
    Public Class ModpackBlockedMod
        ''' <summary>File name as the pack declares it, or "project/file" when unknown.</summary>
        Public Property Name As String = ""
        ''' <summary>Page the user can download from by hand.</summary>
        Public Property WebsiteUrl As String = ""
        ''' <summary>Expected SHA1, empty when the pack did not publish one.</summary>
        Public Property Sha1 As String = ""
        ''' <summary>Folder inside the instance, e.g. "mods".</summary>
        Public Property TargetFolder As String = "mods"
        Public Property Required As Boolean = True
        ''' <summary>Why it could not be fetched; shown to the user.</summary>
        Public Property Reason As String = ""
        ''' <summary>Set once a local file has been matched to this entry.</summary>
        Public Property Matched As Boolean = False
        Public Property LocalPath As String = ""
        Public Property ProjectId As String = ""
        Public Property FileId As String = ""
    End Class

    Public Class ModpackInstallReport
        Public Property Success As Boolean = False
        Public Property InstanceName As String = ""
        Public Property InstancePath As String = ""
        Public Property FilesWritten As Integer = 0
        Public Property BytesWritten As Long = 0
        Public Property FailedItems As New List(Of String)
        ''' <summary>Files the pack wants but this launcher cannot download.</summary>
        Public Property BlockedMods As New List(Of ModpackBlockedMod)
        ''' <summary>Where the blocked list was written, when there were entries.</summary>
        Public Property BlockedModsFile As String = ""
        Public Property Message As String = ""
    End Class

    ''' <summary>
    ''' Detects and unpacks modpacks. Detection is by content, not by extension:
    ''' users rename these files constantly, and .mrpack is the only format with
    ''' a reliable marker.
    ''' </summary>
    Public Class ModpackReader

        ''' <summary>Inspect an archive and build a plan without extracting.</summary>
        Public Function Read(path As String, Optional cancellation As CancellationToken = Nothing) As ModpackPlan
            Dim plan As New ModpackPlan With {.SourcePath = path}

            If Not File.Exists(path) Then
                plan.Warnings.Add("文件不存在：" & path)
                Return plan
            End If

            plan.Name = IO.Path.GetFileNameWithoutExtension(path)

            Try
                Using archive = ZipFile.OpenRead(path)
                    Dim entries As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                    For Each e In archive.Entries
                        entries.Add(e.FullName.Replace("\"c, "/"c))
                    Next

                    If entries.Contains("modrinth.index.json") Then
                        plan.Format = ModpackFormat.Modrinth
                        ReadModrinth(archive, plan)
                    ElseIf entries.Contains("manifest.json") Then
                        plan.Format = ModpackFormat.CurseForge
                        ReadCurseForge(archive, plan)
                    ElseIf entries.Contains("mmc-pack.json") OrElse entries.Contains("instance.cfg") Then
                        plan.Format = ModpackFormat.MultiMc
                        ReadMultiMc(archive, plan)
                    ElseIf entries.Contains("modpack.json") Then
                        plan.Format = ModpackFormat.Hmcl
                        ReadHmcl(archive, plan)
                    ElseIf entries.Contains("instance.json") Then
                        plan.Format = ModpackFormat.AtLauncher
                        ReadAtLauncher(archive, plan)
                    ElseIf entries.Contains("bin/modpack.jar") OrElse entries.Contains("bin/modpack.zip") Then
                        plan.Format = ModpackFormat.Technic
                        ReadTechnic(archive, plan)
                    Else
                        plan.Format = ModpackFormat.Zip
                        ReadPlainZip(archive, plan)
                    End If
                End Using
            Catch ex As Exception
                plan.Warnings.Add("无法作为 zip 打开：" & ex.Message)
            End Try

            Return plan
        End Function

        ' --------------------------------------------------------------
        ' Format readers
        ' --------------------------------------------------------------

        ''' <summary>Modrinth: index.json lists explicit download URLs.</summary>
        Private Sub ReadModrinth(archive As ZipArchive, plan As ModpackPlan)
            Dim node = ReadEntryJson(archive, "modrinth.index.json")
            If node Is Nothing Then
                plan.Warnings.Add("modrinth.index.json 无法解析")
                Return
            End If

            plan.Name = If(JsonAccess.StrPath(node, "name"), plan.Name)
            plan.Version = JsonAccess.StrPath(node, "versionId")

            Dim deps = JsonAccess.Obj(JsonAccess.Path(node, "dependencies"))
            If deps IsNot Nothing Then
                Dim mc = ""
                If deps.TryGetValue("minecraft", mc) Then plan.MinecraftVersion = mc
                For Each pair In deps
                    Select Case pair.Key
                        Case "fabric-loader"
                            plan.Loader = "fabric"
                            plan.LoaderVersion = JsonAccess.Str(pair.Value)
                        Case "quilt-loader"
                            plan.Loader = "quilt"
                            plan.LoaderVersion = JsonAccess.Str(pair.Value)
                        Case "forge"
                            plan.Loader = "forge"
                            plan.LoaderVersion = JsonAccess.Str(pair.Value)
                        Case "neoforge"
                            plan.Loader = "neoforge"
                            plan.LoaderVersion = JsonAccess.Str(pair.Value)
                    End Select
                Next
            End If

            Dim files = JsonAccess.ArrPath(node, "files")
            If files IsNot Nothing Then
                For Each f In files
                    Dim downloads = JsonAccess.ArrPath(f, "downloads")
                    If downloads Is Nothing OrElse downloads.Count = 0 Then Continue For

                    Dim item As New ModpackFile With {
                        .Url = JsonAccess.Str(downloads(0)),
                        .RelativePath = JsonAccess.StrPath(f, "path"),
                        .IsRemote = True
                    }
                    Dim hashes = JsonAccess.Obj(JsonAccess.Path(f, "hashes"))
                    If hashes IsNot Nothing Then item.Sha1 = JsonAccess.StrPath(hashes, "sha1")
                    Dim sizeNode = JsonAccess.Path(f, "fileSize")
                    If sizeNode IsNot Nothing Then item.Size = CLng(JsonAccess.Num(sizeNode))

                    Dim env = JsonAccess.Obj(JsonAccess.Path(f, "env"))
                    If env IsNot Nothing Then
                        Dim client = JsonAccess.StrPath(env, "client")
                        If client = "unsupported" Then Continue For
                    End If

                    item.FileName = Path.GetFileName(item.RelativePath)
                    plan.Files.Add(item)
                Next
            End If

            ' The overrides/ folder is never listed in index.json: it holds the
            ' pack's own files (configs, resource packs, scripts) that ship inside
            ' the archive. Reading only the "files" array silently dropped every
            ' one of them, so a real 51-file pack installed its mods but none of
            ' its settings.
            plan.OverridesPrefix = "overrides"
            CollectOverrides(archive, plan, "overrides/")
        End Sub

        ''' <summary>
        ''' Records every file under <paramref name="prefix"/> as a bundled entry.
        '''
        ''' IsRemote stays False so the installer extracts these from the archive
        ''' instead of downloading them. Directory entries are skipped: extracting
        ''' them would only create empty folders.
        ''' </summary>
        Private Shared Sub CollectOverrides(archive As ZipArchive, plan As ModpackPlan, prefix As String)
            For Each e In archive.Entries
                Dim full = e.FullName.Replace("\"c, "/"c)
                If Not full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Continue For
                If full.EndsWith("/", StringComparison.Ordinal) Then Continue For

                ' Strip the prefix: the installer writes RelativePath under the
                ' game root, so "overrides/config/a.json" becomes "config/a.json".
                Dim rel = full.Substring(prefix.Length)
                If rel.Length = 0 Then Continue For

                ' index.json wins when it lists the same path, because it carries
                ' the hashes a download needs.
                Dim exists = False
                For Each existing In plan.Files
                    If String.Equals(existing.RelativePath, rel, StringComparison.OrdinalIgnoreCase) Then
                        exists = True
                        Exit For
                    End If
                Next
                If exists Then Continue For

                plan.Files.Add(New ModpackFile With {
                    .RelativePath = rel,
                    .FileName = Path.GetFileName(rel),
                    .Size = e.Length,
                    .IsRemote = False
                })
            Next
        End Sub

        ''' <summary>CurseForge: projectID/fileID pairs resolved through the CDN URL scheme.</summary>
        Private Sub ReadCurseForge(archive As ZipArchive, plan As ModpackPlan)
            Dim node = ReadEntryJson(archive, "manifest.json")
            If node Is Nothing Then
                plan.Warnings.Add("manifest.json 无法解析")
                Return
            End If

            plan.Name = If(JsonAccess.StrPath(node, "name"), plan.Name)
            plan.Version = JsonAccess.StrPath(node, "version")
            plan.Author = JsonAccess.StrPath(node, "author")

            Dim mc = JsonAccess.Obj(JsonAccess.Path(node, "minecraft"))
            If mc IsNot Nothing Then
                plan.MinecraftVersion = JsonAccess.StrPath(mc, "version")

                Dim loaders = JsonAccess.ArrPath(mc, "modLoaders")
                If loaders IsNot Nothing Then
                    For Each l In loaders
                        If Not JsonAccess.BoolPath(l, "primary") Then Continue For
                        Dim id = JsonAccess.StrPath(l, "id")
                        If id.StartsWith("forge-", StringComparison.OrdinalIgnoreCase) Then
                            plan.Loader = "forge"
                            plan.LoaderVersion = id.Substring(6)
                        ElseIf id.StartsWith("neoforge-", StringComparison.OrdinalIgnoreCase) Then
                            plan.Loader = "neoforge"
                            plan.LoaderVersion = id.Substring(9)
                        ElseIf id.StartsWith("fabric-", StringComparison.OrdinalIgnoreCase) Then
                            plan.Loader = "fabric"
                            plan.LoaderVersion = id.Substring(7)
                        ElseIf id.StartsWith("quilt-", StringComparison.OrdinalIgnoreCase) Then
                            plan.Loader = "quilt"
                            plan.LoaderVersion = id.Substring(6)
                        End If
                        Exit For
                    Next
                End If
            End If

            plan.OverridesPrefix = If(JsonAccess.StrPath(node, "overrides"), "overrides")

            Dim files = JsonAccess.ArrPath(node, "files")
            If files IsNot Nothing Then
                For Each f In files
                    Dim projectId As Double = JsonAccess.Num(JsonAccess.Path(f, "projectID"))
                    Dim fileId As Double = JsonAccess.Num(JsonAccess.Path(f, "fileID"))
                    If projectId <= 0 OrElse fileId <= 0 Then Continue For

                    Dim pid = projectId.ToString("F0")
                    Dim fid = fileId.ToString("F0")

                    ' CurseForge's CDN path layout is deterministic; the filename
                    ' is not, so the resolver fetches it lazily at install time.
                    plan.Files.Add(New ModpackFile With {
                        .ProjectId = pid,
                        .FileId = fid,
                        .IsRemote = True,
                        .Url = "",
                        .RelativePath = "",
                        .Required = JsonAccess.Bool(JsonAccess.Path(f, "required"), True)
                    })
                Next
            End If

            If plan.Files.Count > 0 Then
                plan.Warnings.Add("CurseForge 文件需要通过 API 解析文件名，安装时会逐个查询")
            End If

            ' CurseForge keeps bundled files under the folder named by the
            ' manifest's "overrides" field (usually "overrides"). Without this
            ' every config and resource pack in the pack was dropped.
            Dim overrideFolder = JsonAccess.StrPath(node, "overrides")
            If String.IsNullOrWhiteSpace(overrideFolder) Then overrideFolder = "overrides"
            plan.OverridesPrefix = overrideFolder
            CollectOverrides(archive, plan, overrideFolder.TrimEnd("/"c) & "/")
        End Sub

        ''' <summary>MultiMC/Prism: mmc-pack.json declares components; jar mods are in the archive.</summary>
        Private Sub ReadMultiMc(archive As ZipArchive, plan As ModpackPlan)
            Dim pack = ReadEntryJson(archive, "mmc-pack.json")
            If pack IsNot Nothing Then
                Dim components = JsonAccess.ArrPath(pack, "components")
                If components IsNot Nothing Then
                    For Each c In components
                        Dim uid = JsonAccess.StrPath(c, "uid")
                        Select Case uid
                            Case "net.minecraft"
                                plan.MinecraftVersion = JsonAccess.StrPath(c, "version")
                            Case "net.minecraftforge"
                                plan.Loader = "forge"
                                plan.LoaderVersion = JsonAccess.StrPath(c, "version")
                            Case "net.neoforged"
                                plan.Loader = "neoforge"
                                plan.LoaderVersion = JsonAccess.StrPath(c, "version")
                            Case "net.fabricmc.fabric-loader"
                                plan.Loader = "fabric"
                                plan.LoaderVersion = JsonAccess.StrPath(c, "version")
                            Case "org.quiltmc.quilt-loader"
                                plan.Loader = "quilt"
                                plan.LoaderVersion = JsonAccess.StrPath(c, "version")
                        End Select
                    Next
                End If
            End If

            ' instance.cfg holds the display name.
            Dim cfg = ReadEntryText(archive, "instance.cfg")
            If Not String.IsNullOrEmpty(cfg) Then
                For Each line In cfg.Split(Convert.ToChar(10))
                    Dim t = line.Trim()
                    If t.StartsWith("name=", StringComparison.OrdinalIgnoreCase) Then
                        plan.Name = t.Substring(5).Trim()
                        Exit For
                    End If
                Next
            End If

            PlanBundledFiles(archive, plan, "minecraft/")
        End Sub

        ''' <summary>HMCL: modpack.json with a manifest of remote files.</summary>
        Private Sub ReadHmcl(archive As ZipArchive, plan As ModpackPlan)
            Dim node = ReadEntryJson(archive, "modpack.json")
            If node Is Nothing Then
                plan.Warnings.Add("modpack.json 无法解析")
                Return
            End If

            plan.Name = If(JsonAccess.StrPath(node, "name"), plan.Name)
            plan.Version = JsonAccess.StrPath(node, "version")

            Dim mc = JsonAccess.Obj(JsonAccess.Path(node, "minecraft"))
            If mc IsNot Nothing Then plan.MinecraftVersion = JsonAccess.StrPath(mc, "version")

            Dim files = JsonAccess.ArrPath(node, "files")
            If files IsNot Nothing Then
                For Each f In files
                    Dim item As New ModpackFile With {
                        .Url = JsonAccess.StrPath(f, "url"),
                        .RelativePath = JsonAccess.StrPath(f, "path"),
                        .Sha1 = JsonAccess.StrPath(f, "sha1"),
                        .IsRemote = True
                    }
                    item.FileName = Path.GetFileName(item.RelativePath)
                    If Not String.IsNullOrEmpty(item.Url) Then plan.Files.Add(item)
                Next
            End If

            ' HMCL packs keep configs and resource packs in the archive; only the
            ' "files" array was read, so they never reached the instance.
            plan.OverridesPrefix = "overrides"
            CollectOverrides(archive, plan, "overrides/")
        End Sub

        ''' <summary>ATLauncher: instance.json in a fairly loose schema.</summary>
        Private Sub ReadAtLauncher(archive As ZipArchive, plan As ModpackPlan)
            Dim node = ReadEntryJson(archive, "instance.json")
            If node Is Nothing Then
                plan.Warnings.Add("instance.json 无法解析")
                Return
            End If

            plan.Name = If(JsonAccess.StrPath(node, "name"), plan.Name)
            plan.Version = JsonAccess.StrPath(node, "version")
            plan.MinecraftVersion = JsonAccess.StrPath(node, "minecraftVersion")

            Dim loader = JsonAccess.StrPath(node, "loader")
            If Not String.IsNullOrEmpty(loader) Then
                plan.Loader = loader.ToLowerInvariant()
                plan.LoaderVersion = JsonAccess.StrPath(node, "loaderVersion")
            End If
        End Sub

        ''' <summary>Technic: mods are already in the archive, pack identity is in bin/.</summary>
        Private Sub ReadTechnic(archive As ZipArchive, plan As ModpackPlan)
            PlanBundledFiles(archive, plan, "")
            Dim pack = ReadEntryText(archive, "bin/modpack.jar")
            If String.IsNullOrEmpty(pack) Then
                plan.Warnings.Add("Technic 包无法读取版本信息，需要手工指定 Minecraft 版本")
            End If
        End Sub

        ''' <summary>Unknown archive: treat as a .minecraft dump and copy what looks sane.</summary>
        Private Sub ReadPlainZip(archive As ZipArchive, plan As ModpackPlan)
            PlanBundledFiles(archive, plan, "")
        End Sub

        ' --------------------------------------------------------------
        ' Helpers
        ' --------------------------------------------------------------

        ''' <summary>
        ''' Bundled files become copy operations, not downloads. The prefix strips
        ''' the wrapper folder some exporters add.
        ''' </summary>
        Private Sub PlanBundledFiles(archive As ZipArchive, plan As ModpackPlan, prefix As String)
            For Each e In archive.Entries
                If String.IsNullOrEmpty(e.Name) Then Continue For

                Dim full = e.FullName.Replace("\"c, "/"c)
                Dim rel = full
                If prefix.Length > 0 AndAlso rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then
                    rel = rel.Substring(prefix.Length)
                End If

                ' Skip pack metadata that must not land in the game root.
                If rel = "mmc-pack.json" OrElse rel = "instance.cfg" OrElse rel = "modpack.json" OrElse
                   rel = "manifest.json" OrElse rel = "modrinth.index.json" OrElse rel = "instance.json" Then
                    Continue For
                End If
                If rel.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) Then Continue For

                plan.Files.Add(New ModpackFile With {
                    .FileName = e.Name,
                    .RelativePath = rel,
                    .Size = e.Length,
                    .IsRemote = False,
                    .Url = "" ' empty URL means "extract from archive"
                })
            Next
        End Sub

        Private Shared Function ReadEntryJson(archive As ZipArchive, name As String) As Object
            Dim text = ReadEntryText(archive, name)
            If String.IsNullOrEmpty(text) Then Return Nothing
            Try
                Return Json.Parse(text)
            Catch
                Return Nothing
            End Try
        End Function

        Private Shared Function ReadEntryText(archive As ZipArchive, name As String) As String
            Try
                For Each e In archive.Entries
                    If String.Equals(e.FullName.Replace("\"c, "/"c), name, StringComparison.OrdinalIgnoreCase) Then
                        Using s = e.Open()
                            Using reader As New StreamReader(s, Encoding.UTF8)
                                Return reader.ReadToEnd()
                            End Using
                        End Using
                    End If
                Next
            Catch
            End Try
            Return Nothing
        End Function

    End Class

End Namespace
