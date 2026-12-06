Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports Lodestone.Core

Namespace Instances

    Public Enum LoaderKind
        Vanilla = 0
        Forge = 1
        NeoForge = 2
        Fabric = 3
        Quilt = 4
        LiteLoader = 5
        OptiFine = 6
    End Enum

    Public Enum IsolationKind
        None = 0
        Mods = 1
        Full = 2
    End Enum

    ''' <summary>
    ''' A game instance. Instances live as folders under .minecraft/versions
    ''' with a launcher profile, plus explicit isolation.
    ''' </summary>
    Public Class GameInstance

        Public Property Name As String
        Public Property DisplayName As String
        Public Property RootPath As String
        Public Property VersionId As String
        Public Property Loader As LoaderKind
        Public Property LoaderVersion As String
        Public Property Isolation As IsolationKind
        Public Property CreatedAt As DateTime
        Public Property LastPlayedAt As DateTime?
        Public Property IconPath As String
        Public Property Notes As String

        ''' <summary>
        ''' Per-instance overrides. Zero means "inherit the global setting", which
        ''' is also how an instance that never opened 版本设置 behaves, so the
        ''' launcher keeps reading the global values for it.
        ''' </summary>
        Public Property MemoryMb As Integer = 0
        Public Property WindowWidth As Integer = 0
        Public Property WindowHeight As Integer = 0

        Public Sub New()
            CreatedAt = DateTime.Now
            Isolation = IsolationKind.Mods
        End Sub

        Public Function HasSettingOverrides() As Boolean
            Return MemoryMb > 0 OrElse WindowWidth > 0 OrElse WindowHeight > 0
        End Function

        ''' <summary>Directory holding this instance's game files.</summary>
        Public ReadOnly Property GameDir As String
            Get
                If Isolation = IsolationKind.Full Then Return RootPath
                Return RootPath
            End Get
        End Property

        ''' <summary>Directory holding mods (isolated when Isolation >= Mods).</summary>
        Public ReadOnly Property ModsDir As String
            Get
                If Isolation = IsolationKind.None Then Return RootPath
                Return Path.Combine(RootPath, "mods")
            End Get
        End Property

        Public ReadOnly Property VersionsDir As String
            Get
                Return Path.Combine(RootPath, "versions")
            End Get
        End Property

        Public ReadOnly Property SavesDir As String
            Get
                Return Path.Combine(GameDir, "saves")
            End Get
        End Property

        Public ReadOnly Property ConfigDir As String
            Get
                Return Path.Combine(RootPath, ".lodestone")
            End Get
        End Property

        Public Function HasLoader() As Boolean
            Return Loader <> LoaderKind.Vanilla
        End Function

        Public Function GetFullVersionName() As String
            If Not HasLoader() Then Return VersionId
            If String.IsNullOrEmpty(LoaderVersion) Then Return VersionId & "-" & Loader.ToString().ToLowerInvariant()
            Return VersionId & "-" & Loader.ToString().ToLowerInvariant() & "-" & LoaderVersion
        End Function

        ''' <summary>
        ''' Section heading for the versions drawer.
        ''' <para>
        ''' The drawer groups by loader, so each instance needs a stable label to
        ''' group on. Exposing it here beats duplicating the mapping in the UI layer,
        ''' where it would drift from LoaderKind the moment a loader is added.
        ''' </para>
        ''' </summary>
        Public ReadOnly Property LoaderGroupLabel As String
            Get
                Select Case Loader
                    Case LoaderKind.Vanilla : Return "原版"
                    Case LoaderKind.Forge : Return "Forge"
                    Case LoaderKind.NeoForge : Return "NeoForge"
                    Case LoaderKind.Fabric : Return "Fabric"
                    Case LoaderKind.Quilt : Return "Quilt"
                    Case LoaderKind.LiteLoader : Return "LiteLoader"
                    Case LoaderKind.OptiFine : Return "OptiFine"
                    Case Else : Return "其他"
                End Select
            End Get
        End Property

        ''' <summary>Sort key so 原版 leads and the loaders follow in enum order.</summary>
        Public ReadOnly Property LoaderSortOrder As Integer
            Get
                Return CInt(Loader)
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Scans for instances and creates/deletes them.
    ''' </summary>
    Public Class InstanceService

        Private ReadOnly _roots As New List(Of String)

        Public Sub AddRoot(rootDir As String)
            If String.IsNullOrWhiteSpace(rootDir) Then Return
            Dim full = System.IO.Path.GetFullPath(rootDir)
            Dim exists = _roots.Exists(Function(x) String.Equals(x, full, StringComparison.OrdinalIgnoreCase))
            If Not exists Then _roots.Add(full)
        End Sub

        Public ReadOnly Property Roots As IReadOnlyList(Of String)
            Get
                Return _roots
            End Get
        End Property

        ''' <summary>
        ''' Enumerate instances by scanning versions/*/*.json.
        ''' <para>
        ''' The folder name is the launcher-facing id, but it is NOT the Minecraft
        ''' version: a loader install folder reads "1.20.1-forge-47.2.0", and a
        ''' renamed instance can read anything at all. The version JSON is the
        ''' authority: "inheritsFrom" names the vanilla parent, and the libraries
        ''' tell the loader apart. Reading it costs one small parse per instance and
        ''' keeps mod filtering correct after a rename.
        ''' </para>
        ''' </summary>
        Public Function Scan() As List(Of GameInstance)
            Dim result As New List(Of GameInstance)
            For Each root In _roots
                Dim versionsDir = Path.Combine(root, "versions")
                If Not Directory.Exists(versionsDir) Then Continue For
                For Each dir In Directory.GetDirectories(versionsDir)
                    Dim name = Path.GetFileName(dir)
                    Dim jsonPath = Path.Combine(dir, name & ".json")
                    If Not File.Exists(jsonPath) Then Continue For
                    Dim inst As New GameInstance With {
                        .Name = name,
                        .DisplayName = name,
                        .RootPath = root,
                        .VersionId = name
                    }
                    ParseLoaderName(inst, name)
                    ApplyMetadata(inst, jsonPath)
                    result.Add(inst)
                Next
            Next
            result.Sort(Function(a, b) String.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase))
            Return result
        End Function

        ''' <summary>
        ''' Fill VersionId and the loader from the version JSON itself.
        ''' </summary>
        Private Shared Sub ApplyMetadata(inst As GameInstance, jsonPath As String)
            Dim node As Dictionary(Of String, Object) = Nothing
            Try
                node = Json.ParseObject(File.ReadAllText(jsonPath))
            Catch
                ' An unreadable JSON is the caller's problem later; fall back to
                ' the folder name so the entry still lists.
            End Try

            If node Is Nothing Then
                Dim cut = inst.VersionId.IndexOf("-"c)
                If cut > 0 Then inst.VersionId = inst.VersionId.Substring(0, cut)
                Return
            End If

            ' A renamed vanilla instance has neither inheritsFrom nor a version in
            ' its folder name, so the version it was created from is recorded in the
            ' json at rename time. Read that first; it is the only durable answer.
            Dim recorded = JsonAccess.StrPath(node, "lodestoneMcVersion")
            If Not String.IsNullOrWhiteSpace(recorded) Then
                inst.VersionId = recorded
            ElseIf Not String.IsNullOrWhiteSpace(JsonAccess.StrPath(node, "inheritsFrom")) Then
                inst.VersionId = JsonAccess.StrPath(node, "inheritsFrom")
            Else
                Dim cut = inst.VersionId.IndexOf("-"c)
                If cut > 0 Then inst.VersionId = inst.VersionId.Substring(0, cut)
            End If

            ' The folder name may have been renamed to something without a loader
            ' token, so confirm the loader from the library coordinates. Resolve the
            ' loader first: a loader found in the json still needs its version, and
            ' that lookup is driven by which loader it turned out to be.
            If inst.Loader = LoaderKind.Vanilla Then
                inst.Loader = DetectLoaderFromJson(node)
            End If
            If inst.Loader <> LoaderKind.Vanilla AndAlso String.IsNullOrEmpty(inst.LoaderVersion) Then
                inst.LoaderVersion = DetectLoaderVersionFromJson(node, inst.Loader, inst.VersionId)
            End If

            ' Per-instance overrides live beside lodestoneMcVersion rather than in
            ' a sidecar file, so renaming or copying the version folder carries
            ' them along and one file stays the single source of truth.
            inst.MemoryMb = CInt(JsonAccess.Num(JsonAccess.Path(node, "lodestoneMemoryMb"), 0))
            inst.WindowWidth = CInt(JsonAccess.Num(JsonAccess.Path(node, "lodestoneWindowWidth"), 0))
            inst.WindowHeight = CInt(JsonAccess.Num(JsonAccess.Path(node, "lodestoneWindowHeight"), 0))
        End Sub

        Private Shared Function DetectLoaderFromJson(node As Dictionary(Of String, Object)) As LoaderKind
            Dim libs = JsonAccess.ArrPath(node, "libraries")
            If libs Is Nothing Then Return LoaderKind.Vanilla
            For Each entry In libs
                Dim coord = JsonAccess.StrPath(entry, "name")
                If String.IsNullOrEmpty(coord) Then Continue For
                If coord.StartsWith("net.neoforged", StringComparison.OrdinalIgnoreCase) Then Return LoaderKind.NeoForge
                If coord.StartsWith("net.minecraftforge", StringComparison.OrdinalIgnoreCase) Then Return LoaderKind.Forge
                If coord.StartsWith("org.quiltmc", StringComparison.OrdinalIgnoreCase) Then Return LoaderKind.Quilt
                If coord.StartsWith("net.fabricmc", StringComparison.OrdinalIgnoreCase) Then Return LoaderKind.Fabric
                If coord.StartsWith("com.mumfrey", StringComparison.OrdinalIgnoreCase) Then Return LoaderKind.LiteLoader
            Next
            Return LoaderKind.Vanilla
        End Function

        ''' <summary>Pull the loader version out of its library coordinate.</summary>
        Private Shared Function DetectLoaderVersionFromJson(node As Dictionary(Of String, Object),
                                                           kind As LoaderKind,
                                                           mcVersion As String) As String
            Dim libs = JsonAccess.ArrPath(node, "libraries")
            If libs Is Nothing Then Return ""
            Dim prefix = ""
            Select Case kind
                ' Forge ships as net.minecraftforge:forge:<mc>-<loader>, so the
                ' artifact has to be part of the prefix or the version slot would
                ' read back as "forge".
                Case LoaderKind.Forge : prefix = "net.minecraftforge:forge"
                Case LoaderKind.NeoForge
                    ' NeoForge 1.21+ uses net.neoforged.fancymodloader / bootstraplauncher;
                    ' the loader proper is net.neoforged:neoforge.
                    prefix = "net.neoforged:neoforge"
                Case LoaderKind.Fabric : prefix = "net.fabricmc:fabric-loader"
                Case LoaderKind.Quilt : prefix = "org.quiltmc:quilt-loader"
                Case Else : Return ""
            End Select

            For Each entry In libs
                Dim coord = JsonAccess.StrPath(entry, "name")
                If String.IsNullOrEmpty(coord) Then Continue For
                If Not coord.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim rest = coord.Substring(prefix.Length)
                ' name:version or name:version:classifier
                Dim parts = rest.Split(":"c)
                If parts.Length >= 2 Then
                    Dim ver = parts(1)
                    ' Forge prefixes the loader version with the Minecraft version
                    ' (1.20.1-47.2.0). The instance only wants the loader part.
                    If Not String.IsNullOrEmpty(mcVersion) AndAlso
                       ver.StartsWith(mcVersion & "-", StringComparison.OrdinalIgnoreCase) Then
                        Return ver.Substring(mcVersion.Length + 1)
                    End If
                    Return ver
                End If
            Next
            Return ""
        End Function

        ''' <summary>
        ''' Detect loader from a folder name like "1.20.1-forge-47.2.0".
        ''' </summary>
        Private Shared Sub ParseLoaderName(inst As GameInstance, name As String)
            Dim parts = name.Split("-"c)
            If parts.Length < 2 Then Return
            For i = 1 To parts.Length - 1
                Dim token = parts(i).ToLowerInvariant()
                Select Case token
                    Case "forge"
                        inst.Loader = LoaderKind.Forge
                        inst.LoaderVersion = If(i + 1 < parts.Length, parts(i + 1), "")
                        Return
                    Case "neoforge"
                        inst.Loader = LoaderKind.NeoForge
                        inst.LoaderVersion = If(i + 1 < parts.Length, parts(i + 1), "")
                        Return
                    Case "fabric"
                        inst.Loader = LoaderKind.Fabric
                        inst.LoaderVersion = If(i + 1 < parts.Length, parts(i + 1), "")
                        Return
                    Case "quilt"
                        inst.Loader = LoaderKind.Quilt
                        inst.LoaderVersion = If(i + 1 < parts.Length, parts(i + 1), "")
                        Return
                    Case "liteloader"
                        inst.Loader = LoaderKind.LiteLoader
                        Return
                    Case "optifine"
                        inst.Loader = LoaderKind.OptiFine
                        Return
                End Select
            Next
        End Sub

        ''' <summary>Create an instance folder skeleton.</summary>
        Public Function Create(rootPath As String, name As String, versionId As String, loader As LoaderKind) As GameInstance
            If String.IsNullOrWhiteSpace(name) Then Throw New ArgumentException("实例名不能为空", NameOf(name))
            If String.IsNullOrWhiteSpace(versionId) Then Throw New ArgumentException("游戏版本不能为空", NameOf(versionId))

            Dim inst As New GameInstance With {
                .Name = name,
                .DisplayName = name,
                .RootPath = Path.GetFullPath(rootPath),
                .VersionId = versionId,
                .Loader = loader
            }

            Dim fullName = inst.GetFullVersionName()
            Dim target = Path.Combine(inst.VersionsDir, fullName)
            If Directory.Exists(target) Then
                Throw New InvalidOperationException("实例已存在：" & fullName)
            End If
            Directory.CreateDirectory(target)
            Directory.CreateDirectory(Path.Combine(inst.RootPath, "mods"))
            Directory.CreateDirectory(inst.ConfigDir)
            Return inst
        End Function

        ''' <summary>
        ''' Copy an instance, optionally skipping saves (HMCL/Prism copy dialog behavior).
        ''' </summary>
        Public Sub CopyInstance(source As GameInstance, targetName As String, includeSaves As Boolean)
            If source Is Nothing Then Throw New ArgumentNullException(NameOf(source))
            Dim dest As New GameInstance With {
                .Name = targetName,
                .DisplayName = targetName,
                .RootPath = source.RootPath,
                .VersionId = source.VersionId,
                .Loader = source.Loader,
                .LoaderVersion = source.LoaderVersion,
                .Isolation = source.Isolation
            }
            CopyDirectory(Path.Combine(source.VersionsDir, source.Name),
                          Path.Combine(dest.VersionsDir, dest.GetFullVersionName()),
                          includeSaves)
        End Sub

        Private Shared Sub CopyDirectory(from As String, dest As String, includeSaves As Boolean)
            If Not Directory.Exists(from) Then Return
            Directory.CreateDirectory(dest)
            For Each f In Directory.GetFiles(from)
                File.Copy(f, Path.Combine(dest, Path.GetFileName(f)), True)
            Next
            For Each d In Directory.GetDirectories(from)
                Dim leaf = Path.GetFileName(d)
                If Not includeSaves AndAlso String.Equals(leaf, "saves", StringComparison.OrdinalIgnoreCase) Then Continue For
                CopyDirectory(d, Path.Combine(dest, leaf), includeSaves)
            Next
        End Sub

        ''' <summary>
        ''' Create a new instance by copying an installed version's folder.
        ''' <para>
        ''' The folder name is the version id, so a copy has to do more than clone
        ''' files: the JSON "id" and the jar name both have to follow the new name,
        ''' or the version resolves to the source and the launcher launches the
        ''' wrong thing (or nothing). Loading a loader profile only needs the id
        ''' rewritten; its inheritsFrom must keep pointing at the vanilla parent.
        ''' </para>
        ''' </summary>
        ''' <param name="root">Game root containing versions/.</param>
        ''' <param name="newName">Folder name for the new instance.</param>
        ''' <param name="baseVersionId">Already-installed version to copy.</param>
        Public Function Create(root As String, newName As String, baseVersionId As String) As GameInstance
            If String.IsNullOrWhiteSpace(root) Then Throw New ArgumentException("root required", NameOf(root))
            If String.IsNullOrWhiteSpace(baseVersionId) Then
                Throw New ArgumentException("请先选择要复制的版本", NameOf(baseVersionId))
            End If

            Dim problem = ValidateName(newName)
            If problem <> "" Then Throw New ArgumentException(problem, NameOf(newName))

            Dim cleaned = newName.Trim()
            Dim versionsDir = Path.Combine(root, "versions")
            Dim source = Path.Combine(versionsDir, baseVersionId)
            Dim target = Path.Combine(versionsDir, cleaned)

            If Not Directory.Exists(source) Then
                Throw New InvalidOperationException("要复制的版本尚未安装：" & baseVersionId)
            End If
            If Directory.Exists(target) Then
                Throw New InvalidOperationException("已存在同名实例：" & cleaned)
            End If

            ' Which Minecraft version this folder actually is, decided the same way
            ' ApplyMetadata decides it, but read from the source before the copy
            ' exists. A renamed source has no version token in its folder name.
            Dim baseMcVersion = MinecraftVersionOfJson(
                Path.Combine(source, baseVersionId & ".json"), baseVersionId)

            CopyDirectory(source, target)

            Try
                ' JSON: rename the file and point id at the new folder name.
                Dim oldJson = Path.Combine(target, baseVersionId & ".json")
                Dim newJson = Path.Combine(target, cleaned & ".json")
                If File.Exists(oldJson) Then
                    If Not String.Equals(oldJson, newJson, StringComparison.OrdinalIgnoreCase) Then
                        File.Move(oldJson, newJson)
                    End If
                    ' Record the source version, otherwise a copy named "我的世界"
                    ' scans back as version "我的世界" and mod filtering breaks.
                    RewriteVersionId(newJson, cleaned, baseMcVersion)
                Else
                    Throw New InvalidOperationException("复制后缺少版本描述文件：" & oldJson)
                End If

                ' The jar is resolved from the id, so a vanilla copy needs it renamed.
                ' A loader profile usually has no jar of its own; skipping the missing
                ' file is the normal case there, not an error.
                Dim oldJar = Path.Combine(target, baseVersionId & ".jar")
                Dim newJar = Path.Combine(target, cleaned & ".jar")
                If File.Exists(oldJar) AndAlso Not String.Equals(oldJar, newJar, StringComparison.OrdinalIgnoreCase) Then
                    File.Move(oldJar, newJar)
                End If
            Catch
                ' Never leave a half-created folder that looks installed but is not.
                Try
                    If Directory.Exists(target) Then Directory.Delete(target, True)
                Catch
                End Try
                Throw
            End Try

            Dim inst As New GameInstance With {
                .Name = cleaned,
                .DisplayName = cleaned,
                .RootPath = root,
                .VersionId = cleaned
            }
            ParseLoaderName(inst, cleaned)
            ApplyMetadata(inst, Path.Combine(target, cleaned & ".json"))
            Return inst
        End Function

        ''' <summary>
        ''' The Minecraft version a version JSON belongs to, by the same priority
        ''' ApplyMetadata uses: recorded value, then inheritsFrom, then the dash
        ''' token of the folder name.
        ''' </summary>
        Private Shared Function MinecraftVersionOfJson(jsonPath As String, fallbackId As String) As String
            Try
                If File.Exists(jsonPath) Then
                    Dim node = Json.ParseObject(File.ReadAllText(jsonPath))
                    If node IsNot Nothing Then
                        Dim recorded = JsonAccess.StrPath(node, "lodestoneMcVersion")
                        If Not String.IsNullOrWhiteSpace(recorded) Then Return recorded
                        Dim parent = JsonAccess.StrPath(node, "inheritsFrom")
                        If Not String.IsNullOrWhiteSpace(parent) Then Return parent
                    End If
                End If
            Catch
            End Try
            Dim cut = If(fallbackId, "").IndexOf("-"c)
            If cut > 0 Then Return fallbackId.Substring(0, cut)
            Return If(fallbackId, "")
        End Function

        ''' <summary>Recursive copy; the versions folder is small (jar + json).</summary>
        Private Shared Sub CopyDirectory(source As String, target As String)
            Directory.CreateDirectory(target)
            ' The loop variable must not be called "file": VB is case-insensitive, so
            ' it would shadow the System.IO.File type and File.Copy(...) would fail to
            ' bind (BC30057). Hence srcFile/subDir below.
            For Each srcFile In Directory.GetFiles(source)
                System.IO.File.Copy(srcFile, Path.Combine(target, Path.GetFileName(srcFile)), True)
            Next
            For Each subDir In Directory.GetDirectories(source)
                CopyDirectory(subDir, Path.Combine(target, Path.GetFileName(subDir)))
            Next
        End Sub

        ''' <summary>
        ''' Delete an instance folder. Moves nothing; caller confirms first.
        ''' </summary>
        Public Sub Delete(inst As GameInstance)
            If inst Is Nothing Then Throw New ArgumentNullException(NameOf(inst))
            Dim target = Path.Combine(inst.VersionsDir, inst.Name)
            If Directory.Exists(target) Then Directory.Delete(target, True)
        End Sub

        ''' <summary>
        ''' Persist per-instance overrides into the version JSON. A zero clears the
        ''' key, so the instance goes back to inheriting the global setting instead
        ''' of pinning whatever value the global happened to have that day.
        ''' </summary>
        Public Sub SaveSettings(inst As GameInstance)
            If inst Is Nothing Then Throw New ArgumentNullException(NameOf(inst))
            Dim jsonPath = Path.Combine(inst.VersionsDir, inst.Name, inst.Name & ".json")
            If Not File.Exists(jsonPath) Then Return

            Dim text = File.ReadAllText(jsonPath)
            If String.IsNullOrWhiteSpace(text) Then Return
            Dim node = Json.ParseObject(text)
            If node Is Nothing Then Return

            WriteOverride(node, "lodestoneMemoryMb", inst.MemoryMb)
            WriteOverride(node, "lodestoneWindowWidth", inst.WindowWidth)
            WriteOverride(node, "lodestoneWindowHeight", inst.WindowHeight)

            File.WriteAllText(jsonPath, JsonAccess.Serialize(node, True), New UTF8Encoding(False))
        End Sub

        Private Shared Sub WriteOverride(node As Dictionary(Of String, Object), key As String, value As Integer)
            If value > 0 Then
                node(key) = value
            Else
                node.Remove(key)
            End If
        End Sub

        ''' <summary>
        ''' Characters Windows refuses in a folder name, plus the two that would
        ''' let a name escape the versions directory.
        ''' </summary>
        Public Shared Function ValidateName(name As String) As String
            If String.IsNullOrWhiteSpace(name) Then Return "实例名不能为空"
            Dim trimmed = name.Trim()
            If trimmed.Length > 64 Then Return "实例名太长（最多 64 个字符）"
            If trimmed = "." OrElse trimmed = ".." Then Return "实例名不合法"
            For Each c In Path.GetInvalidFileNameChars()
                If trimmed.IndexOf(c) >= 0 Then Return "实例名不能包含 " & c
            Next
            ' A trailing dot or space is legal to type but Windows silently strips
            ' it, which would make the folder name differ from the version id.
            If trimmed.EndsWith("."c) OrElse trimmed.EndsWith(" "c) Then
                Return "实例名不能以空格或句点结尾"
            End If
            ' Windows reserves these names for devices, and it honours them with an
            ' extension too: "con" and "con.txt" both resolve to the console, so the
            ' folder is never really created and every later write goes to the
            ' device. Directory.Exists even reports False while the entry lists.
            Dim stem = trimmed
            Dim dotAt = stem.IndexOf("."c)
            If dotAt > 0 Then stem = stem.Substring(0, dotAt)
            Select Case stem.ToUpperInvariant()
                Case "CON", "PRN", "AUX", "NUL",
                     "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
                     "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
                    Return "实例名不能是 Windows 保留设备名：" & trimmed
            End Select
            Return ""
        End Function

        ''' <summary>
        ''' Rename an instance folder and keep the version JSON consistent.
        ''' <para>
        ''' The folder name IS the version id here (see Scan), so a rename that
        ''' only moved the directory would leave the JSON declaring the old id and
        ''' the version would stop resolving. Both the file name and the "id"
        ''' field have to move together.
        ''' </para>
        ''' </summary>
        Public Function Rename(inst As GameInstance, newName As String) As GameInstance
            If inst Is Nothing Then Throw New ArgumentNullException(NameOf(inst))

            Dim problem = ValidateName(newName)
            If problem <> "" Then Throw New ArgumentException(problem, NameOf(newName))

            Dim cleaned = newName.Trim()
            If String.Equals(cleaned, inst.Name, StringComparison.Ordinal) Then Return inst

            Dim source = Path.Combine(inst.VersionsDir, inst.Name)
            Dim target = Path.Combine(inst.VersionsDir, cleaned)
            If Not Directory.Exists(source) Then
                Throw New InvalidOperationException("找不到实例目录：" & source)
            End If
            If Directory.Exists(target) Then
                Throw New InvalidOperationException("已存在同名实例：" & cleaned)
            End If

            Directory.Move(source, target)

            ' Everything named after the id has to follow the folder: the JSON, and
            ' the client jar that VersionResolver derives from meta.Id. Moving only
            ' the folder would list the instance and then fail to launch it, because
            ' Resolve() looks for versions\<new>\<new>.jar and finds nothing.
            Dim oldJson = Path.Combine(target, inst.Name & ".json")
            Dim newJson = Path.Combine(target, cleaned & ".json")
            Dim oldJar = Path.Combine(target, inst.Name & ".jar")
            Dim newJar = Path.Combine(target, cleaned & ".jar")
            Dim jsonMoved = False
            Dim jarMoved = False
            Try
                If File.Exists(oldJson) Then
                    If Not String.Equals(oldJson, newJson, StringComparison.OrdinalIgnoreCase) Then
                        File.Move(oldJson, newJson)
                        jsonMoved = True
                    End If
                    RewriteVersionId(newJson, cleaned, inst.VersionId)
                End If
                If File.Exists(oldJar) Then
                    If Not String.Equals(oldJar, newJar, StringComparison.OrdinalIgnoreCase) Then
                        File.Move(oldJar, newJar)
                        jarMoved = True
                    End If
                End If
            Catch
                ' Roll back rather than leave a half-renamed instance that neither
                ' name can open. Files first, then the folder.
                Try
                    If jarMoved AndAlso File.Exists(newJar) Then File.Move(newJar, oldJar)
                Catch
                End Try
                Try
                    If jsonMoved AndAlso File.Exists(newJson) Then File.Move(newJson, oldJson)
                Catch
                End Try
                Try
                    If Directory.Exists(target) Then Directory.Move(target, source)
                Catch
                End Try
                Throw
            End Try

            ' Keep the resolved Minecraft version and loader from the scan: the new
            ' folder name is a label, not a version, and overwriting VersionId with
            ' it would break mod filtering (MinecraftVersionOf) on the next scan.
            Dim renamed As New GameInstance With {
                .Name = cleaned,
                .DisplayName = cleaned,
                .RootPath = inst.RootPath,
                .VersionId = inst.VersionId,
                .Loader = inst.Loader,
                .LoaderVersion = inst.LoaderVersion,
                .Isolation = inst.Isolation,
                .CreatedAt = inst.CreatedAt,
                .LastPlayedAt = inst.LastPlayedAt,
                .Notes = inst.Notes
            }
            ' Only fill what the source could not tell us, so a rename never invents
            ' a version out of the folder name.
            If String.IsNullOrWhiteSpace(renamed.VersionId) Then
                renamed.VersionId = inst.Name
                ParseLoaderName(renamed, inst.Name)
            End If
            Return renamed
        End Function

        ''' <summary>
        ''' Point the "id" field at the folder's new name, and record the Minecraft
        ''' version the folder was created from so a later scan still knows it.
        ''' </summary>
        Private Shared Sub RewriteVersionId(jsonPath As String, newId As String, mcVersion As String)
            If Not File.Exists(jsonPath) Then Return
            Dim text = File.ReadAllText(jsonPath)
            If String.IsNullOrWhiteSpace(text) Then Return

            Dim node = Json.ParseObject(text)
            If node Is Nothing Then Return
            node("id") = newId
            If Not String.IsNullOrWhiteSpace(mcVersion) Then node("lodestoneMcVersion") = mcVersion
            File.WriteAllText(jsonPath, JsonAccess.Serialize(node, True), New UTF8Encoding(False))
        End Sub

    End Class

End Namespace
