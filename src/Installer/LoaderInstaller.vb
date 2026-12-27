Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression
Imports System.Net
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Launching
Imports Lodestone.Versioning

Namespace Installer

    ''' <summary>Mod loader families the launcher can install.</summary>
    Public Enum LoaderKind
        Vanilla = 0
        Forge = 1
        NeoForge = 2
        Fabric = 3
        Quilt = 4
        LiteLoader = 5
        OptiFine = 6
    End Enum

    ''' <summary>One selectable loader build.</summary>
    Public Class LoaderBuild

        Public Property Kind As LoaderKind = LoaderKind.Fabric
        Public Property MinecraftVersion As String = ""
        Public Property LoaderVersion As String = ""
        Public Property Branch As String = ""
        Public Property IsRecommended As Boolean = False
        Public Property ReleaseTime As String = ""
        Public Property InstallerUrl As String = ""
        Public Property InstallerSha1 As String = ""

        Public Overrides Function ToString() As String
            Return Kind.ToString() & " " & LoaderVersion
        End Function

    End Class

    ''' <summary>Outcome of a loader install.</summary>
    Public Class LoaderInstallReport

        Public Property Kind As LoaderKind = LoaderKind.Fabric
        Public Property MinecraftVersion As String = ""
        Public Property LoaderVersion As String = ""
        Public Property VersionId As String = ""
        Public Property Success As Boolean = False
        Public Property Message As String = ""
        Public Property VersionJsonPath As String = ""
        Public Property InstallerLog As String = ""
        Public Property FailedItems As New List(Of String)

        Public ReadOnly Property HasFailures As Boolean
            Get
                Return FailedItems.Count > 0
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Installs mod loaders on top of an installed vanilla version.
    '''
    ''' Two very different mechanisms are involved:
    '''   * Fabric / Quilt expose a ready-made version profile over HTTP, so the
    '''     install is a fetch plus a file write and nothing is executed.
    '''   * Forge / NeoForge ship an installer jar that must be run with Java; it
    '''     writes versions/ and libraries/ itself, so the new version folder is
    '''     discovered by diffing the versions directory around the run.
    ''' </summary>
    Public Class LoaderInstaller

        Public Const FabricMeta As String = "https://meta.fabricmc.net"
        Public Const FabricMirror As String = "https://bmclapi2.bangbang93.com/fabric-meta"
        Public Const QuiltMeta As String = "https://meta.quiltmc.org"
        Public Const ForgeMaven As String = "https://maven.minecraftforge.net"
        Public Const ForgeListMirror As String = "https://bmclapi2.bangbang93.com/forge/minecraft"
        Public Const NeoForgeMaven As String = "https://maven.neoforged.net"
        Public Const NeoForgeMavenMirror As String = "https://bmclapi2.bangbang93.com/maven"

        Private ReadOnly _layout As GameLayout
        Private ReadOnly _downloader As Downloader
        Private ReadOnly _java As JavaSelector

        Public Property ProcessTimeoutMs As Integer = 600000
        Public Property KeepInstaller As Boolean = False

        ''' <summary>
        ''' Seed libraries/ from the installer's embedded profile and run it with
        ''' --offline. Forge/NeoForge installers resolve their libraries against
        ''' hardcoded official Maven hosts; where those hosts are unreachable the
        ''' online path hangs until the process timeout and then fails, while a
        ''' mirror can only help if the files are already on disk.
        ''' </summary>
        Public Property PreferOfflineInstall As Boolean = True

        ''' <summary>
        ''' Override the reachability probe. Nothing set means probe; True forces
        ''' --offline, False forces online.
        ''' </summary>
        Public Property ForceOffline As Boolean? = Nothing

        ''' <summary>
        ''' Stop with an actionable report instead of handing control to an
        ''' installer that would spend minutes timing out against a blocked host.
        ''' </summary>
        Public Property FailFastWhenLibrariesIncomplete As Boolean = True

        ''' <summary>
        ''' Folder to read a jar from when every repository returns 404 for it.
        ''' NeoForge 1.20.4 pins net.neoforged:JarJarFileSystems:0.4.0, which is
        ''' absent from every reachable Maven host, so a hand-supplied copy is the
        ''' only way to complete that install. A candidate is used only when its
        ''' SHA1 matches the installer profile, so an unrelated or tampered jar is
        ''' rejected rather than silently standing in for the real artifact.
        ''' </summary>
        Public Property LocalLibrarySeedDir As String = ""

        ''' <summary>
        ''' Coordinates that no reachable repository serves, keyed by
        ''' "group:artifact:version". Recorded so a failed install names the
        ''' known limitation instead of reading like a local misconfiguration.
        ''' NeoForge 1.20.4 pins net.neoforged:JarJarFileSystems:0.4.0; the 0.4.1
        ''' build exists but carries a different package namespace and SHA1, so
        ''' it cannot stand in for it.
        ''' </summary>
        Public Shared ReadOnly KnownUpstreamGaps As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"net.neoforged:JarJarFileSystems:0.4.0", "NeoForge 1.20.4 固定引用此版本，可达源均无该构件"}
        }

        Public Sub New(layout As GameLayout, Optional downloader As Downloader = Nothing,
                       Optional javaSelector As JavaSelector = Nothing)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
            _downloader = If(downloader, New Downloader(DownloadSourceRegistry.CreateDefault()))
            ' A caller that does not pass a selector used to get a JavaSelector with
            ' nothing registered in it. SelectRuntime then always returned Nothing,
            ' so every loader install failed with "未找到可用的 Java，无法运行 X 安装器"
            ' -- and the UI showed no reason because it swallowed the failed report.
            ' Falling back to the same discovery the launch path uses keeps both
            ' routes working without every call site having to remember to pass one.
            If javaSelector IsNot Nothing Then
                _java = javaSelector
            Else
                _java = New JavaSelector()
                Try
                    _java.RegisterRange(JavaLocator.Discover(layout.Root))
                Catch
                End Try
            End If
        End Sub

        Public ReadOnly Property Layout As GameLayout
            Get
                Return _layout
            End Get
        End Property

        ' ------------------------------------------------------------------
        ' Version lists
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Loader builds available for a Minecraft version.
        ''' Returns an empty list when the loader has no build for that version.
        ''' </summary>
        Public Function GetLoaderBuilds(kind As LoaderKind, mcVersion As String,
                                        Optional cancellation As CancellationToken = Nothing) As List(Of LoaderBuild)

            Select Case kind
                Case LoaderKind.Fabric
                    Return GetFabricBuilds(mcVersion, cancellation)
                Case LoaderKind.Quilt
                    Return GetQuiltBuilds(mcVersion, cancellation)
                Case LoaderKind.Forge
                    Return GetForgeBuilds(mcVersion, cancellation)
                Case LoaderKind.NeoForge
                    Return GetNeoForgeBuilds(mcVersion, cancellation)
                Case LoaderKind.OptiFine
                    Return GetOptiFineBuilds(mcVersion, cancellation)
                Case LoaderKind.LiteLoader
                    Return GetLiteLoaderBuilds(mcVersion, cancellation)
                Case Else
                    Return New List(Of LoaderBuild)
            End Select
        End Function

        ''' <summary>
        ''' OptiFine builds for one Minecraft version, mapped onto the common
        ''' LoaderBuild so the download page can list them beside the others.
        ''' The original OptiFineBuild is looked up again at install time by
        ''' Patch (the LoaderVersion here), so no fields are lost.
        ''' </summary>
        Private Function GetOptiFineBuilds(mcVersion As String, cancellation As CancellationToken) As List(Of LoaderBuild)
            Dim result As New List(Of LoaderBuild)()
            Try
                Dim ofi As New OptiFineInstaller(_layout, _downloader, _java)
                For Each b In ofi.GetBuildsFor(mcVersion, cancellation)
                    result.Add(New LoaderBuild With {
                        .Kind = LoaderKind.OptiFine,
                        .MinecraftVersion = b.MinecraftVersion,
                        .LoaderVersion = b.Patch,
                        .Branch = If(b.IsPreview, "preview", "release"),
                        .IsRecommended = Not b.IsPreview
                    })
                Next
            Catch
            End Try
            Return result
        End Function

        ''' <summary>LiteLoader builds for one Minecraft version.</summary>
        Private Function GetLiteLoaderBuilds(mcVersion As String, cancellation As CancellationToken) As List(Of LoaderBuild)
            Dim result As New List(Of LoaderBuild)()
            Try
                Dim ll As New LiteLoaderInstaller(_layout)
                For Each b In ll.GetBuildsFor(mcVersion, cancellation)
                    result.Add(New LoaderBuild With {
                        .Kind = LoaderKind.LiteLoader,
                        .MinecraftVersion = b.MinecraftVersion,
                        .LoaderVersion = b.LoaderVersion,
                        .Branch = If(b.IsSnapshot, "snapshot", "release"),
                        .ReleaseTime = b.ReleaseTime
                    })
                Next
            Catch
            End Try
            Return result
        End Function

        Private Function GetFabricBuilds(mcVersion As String, cancellation As CancellationToken) As List(Of LoaderBuild)
            Dim list As New List(Of LoaderBuild)
            ' Mirror FIRST. Measured on 2026-12-27: the official meta.fabricmc.net
            ' responded in 110s while bmclapi's fabric-meta took 1.3s for the same
            ' list. With the official host first, HttpText spent 3x60s retries there;
            ' the page's 45s watchdog then cancelled the whole query and Fabric showed
            ' up empty even though it had hundreds of builds. Fall back to official.
            Dim text = HttpText.TryGet({FabricMirror & "/v2/versions/loader/" & mcVersion,
                                        FabricMeta & "/v2/versions/loader/" & mcVersion}, cancellation)
            If String.IsNullOrEmpty(text) Then Return list

            Dim arr = JsonAccess.Arr(Json.Parse(text))
            If arr Is Nothing Then Return list

            For Each node In arr
                Dim obj = JsonAccess.Obj(node)
                Dim loader = JsonAccess.StrPath(obj, "loader", "version")
                If String.IsNullOrEmpty(loader) Then Continue For
                Dim stable = JsonAccess.BoolPath(obj, "loader", "stable")
                Dim build As New LoaderBuild With {
                    .Kind = LoaderKind.Fabric,
                    .MinecraftVersion = mcVersion,
                    .LoaderVersion = loader,
                    .Branch = If(stable, "stable", "unstable")
                }
                list.Add(build)
            Next

            Return list
        End Function

        Private Function GetQuiltBuilds(mcVersion As String, cancellation As CancellationToken) As List(Of LoaderBuild)
            Dim list As New List(Of LoaderBuild)
            Dim text = HttpText.TryGet({QuiltMeta & "/v3/versions/loader/" & mcVersion}, cancellation)
            If String.IsNullOrEmpty(text) Then Return list

            Dim arr = JsonAccess.Arr(Json.Parse(text))
            If arr Is Nothing Then Return list

            For Each node In arr
                Dim obj = JsonAccess.Obj(node)
                Dim loader = JsonAccess.StrPath(obj, "loader", "version")
                If String.IsNullOrEmpty(loader) Then Continue For
                list.Add(New LoaderBuild With {
                    .Kind = LoaderKind.Quilt,
                    .MinecraftVersion = mcVersion,
                    .LoaderVersion = loader
                })
            Next

            Return list
        End Function

        ''' <summary>
        ''' Forge builds come from the BMCLAPI mirror, which returns one entry per
        ''' build with a files array describing installer/universal/client flavours.
        ''' The mirror keys versions with underscores (1.7.10-pre4 compatibility).
        ''' </summary>
        Private Function GetForgeBuilds(mcVersion As String, cancellation As CancellationToken) As List(Of LoaderBuild)
            Dim list As New List(Of LoaderBuild)
            Dim text = HttpText.TryGet({ForgeListMirror & "/" & mcVersion.Replace("-"c, "_"c)}, cancellation)
            If String.IsNullOrEmpty(text) Then Return list

            Dim arr = JsonAccess.Arr(Json.Parse(text))
            If arr Is Nothing Then Return list

            For Each node In arr
                Dim obj = JsonAccess.Obj(node)
                If obj Is Nothing Then Continue For

                Dim ver = JsonAccess.StrPath(obj, "version")
                If String.IsNullOrEmpty(ver) Then Continue For

                ' Prefer the installer jar; fall back to universal/client archives,
                ' which older builds shipped instead.
                Dim category As String = ""
                Dim hash As String = ""
                Dim priority As Integer = -1

                Dim files = JsonAccess.ArrPath(obj, "files")
                If files IsNot Nothing Then
                    For Each fileNode In files
                        Dim fileObj = JsonAccess.Obj(fileNode)
                        If fileObj Is Nothing Then Continue For
                        Dim cat = JsonAccess.StrPath(fileObj, "category")
                        Dim format = JsonAccess.StrPath(fileObj, "format")
                        Select Case cat
                            Case "installer"
                                If format = "jar" AndAlso priority < 2 Then
                                    category = "installer" : hash = JsonAccess.StrPath(fileObj, "hash") : priority = 2
                                End If
                            Case "universal"
                                If format = "zip" AndAlso priority < 1 Then
                                    category = "universal" : hash = JsonAccess.StrPath(fileObj, "hash") : priority = 1
                                End If
                            Case "client"
                                If format = "zip" AndAlso priority < 0 Then
                                    category = "client" : hash = JsonAccess.StrPath(fileObj, "hash") : priority = 0
                                End If
                        End Select
                    Next
                End If

                If String.IsNullOrEmpty(category) Then Continue For

                Dim fileVer = ver
                Dim ext = If(category = "installer", "jar", "zip")
                Dim url = ForgeMaven & "/net/minecraftforge/forge/" & mcVersion & "-" & fileVer & "/forge-" & mcVersion & "-" & fileVer & "-" & category & "." & ext

                list.Add(New LoaderBuild With {
                    .Kind = LoaderKind.Forge,
                    .MinecraftVersion = mcVersion,
                    .LoaderVersion = ver,
                    .Branch = JsonAccess.StrPath(obj, "branch"),
                    .ReleaseTime = JsonAccess.StrPath(obj, "modified"),
                    .InstallerUrl = url,
                    .InstallerSha1 = hash
                })
            Next

            Return list
        End Function

        Private Function GetNeoForgeBuilds(mcVersion As String, cancellation As CancellationToken) As List(Of LoaderBuild)
            Dim list As New List(Of LoaderBuild)

            ' 1.20.1 and earlier shipped as net/neoforged/forge; later as neoforge.
            Dim artifacts As String() = {"neoforge", "forge"}
            For Each artifact In artifacts
                Dim versions = GetNeoForgeVersionStrings(artifact, cancellation)
                If versions.Count = 0 Then Continue For

                For Each ver In versions
                    ' NeoForge encodes the MC version in its own version string:
                    ' 20.4.x targets 1.20.4, 21.1.x targets 1.21.1.
                    If Not NeoForgeMatchesMinecraft(ver, mcVersion) Then Continue For

                    Dim installer = NeoForgeMaven & "/releases/net/neoforged/" & artifact & "/" & ver & "/" & artifact & "-" & ver & "-installer.jar"
                    list.Add(New LoaderBuild With {
                        .Kind = LoaderKind.NeoForge,
                        .MinecraftVersion = mcVersion,
                        .LoaderVersion = ver,
                        .InstallerUrl = installer
                    })
                Next
            Next

            Return list
        End Function

        ''' <summary>
        ''' Version strings for one NeoForge artifact. The mirror is queried first
        ''' and the official JSON API only as a fallback: on networks where the
        ''' official host is blackholed each request burns the full HttpText
        ''' timeout once per attempt, so leading with it made listing two artifacts
        ''' take about six minutes and look like a hang. The mirror answers the
        ''' same data in well under a second.
        ''' </summary>
        Private Function GetNeoForgeVersionStrings(artifact As String, cancellation As CancellationToken) As List(Of String)
            Dim result As New List(Of String)

            Dim metaUrl = NeoForgeMavenMirror & "/net/neoforged/" & artifact & "/maven-metadata.xml"
            Dim xml = HttpText.TryGet({metaUrl}, cancellation)
            If Not String.IsNullOrEmpty(xml) Then result.AddRange(ParseMavenVersions(xml))

            If result.Count = 0 Then
                Dim apiUrl = NeoForgeMaven & "/api/maven/versions/releases/net/neoforged/" & artifact
                Dim text = HttpText.TryGet({apiUrl}, cancellation)
                If Not String.IsNullOrEmpty(text) Then
                    Try
                        Dim root = Json.ParseObject(text)
                        Dim versions = JsonAccess.ArrPath(root, "versions")
                        If versions IsNot Nothing Then
                            For Each node In versions
                                Dim ver = JsonAccess.Str(node)
                                If Not String.IsNullOrEmpty(ver) Then result.Add(ver)
                            Next
                        End If
                    Catch
                        ' A malformed API body is not fatal; the list stays empty.
                    End Try
                End If
            End If

            Return result
        End Function

        ''' <summary>Extracts &lt;version&gt; values from maven-metadata.xml.</summary>
        Private Shared Function ParseMavenVersions(xml As String) As List(Of String)
            Dim list As New List(Of String)
            Try
                Dim doc = System.Xml.Linq.XDocument.Parse(xml)
                For Each el In doc.Descendants()
                    If el.Name.LocalName = "version" AndAlso Not String.IsNullOrWhiteSpace(el.Value) Then
                        list.Add(el.Value.Trim())
                    End If
                Next
            Catch
                ' Unparseable metadata yields no versions rather than throwing.
            End Try
            Return list
        End Function

        ''' <summary>
        ''' NeoForge version numbers start with the Minecraft minor/patch:
        ''' 20.4.237 -> 1.20.4, 21.1.9 -> 1.21.1. Anything else cannot be matched.
        ''' </summary>
        ''' <summary>
        ''' Whether a NeoForge build targets a given Minecraft version.
        '''
        ''' NeoForge version numbers mirror the Minecraft version they require,
        ''' with a dropped leading "1." for the 1.x era:
        '''   1.20.4 -> 20.4.x
        '''   1.21.1 -> 21.1.x
        ''' but the post-1.x scheme keeps every component verbatim:
        '''   26.1.2 -> 26.1.2.x
        ''' The old rule compared loader part 0 against the *second* Minecraft
        ''' component, which is right only for 1.x: it read 26.1.2 as minor=1,
        ''' patch=2 and therefore matched nothing, so a version that NeoForge does
        ''' publish (26.1.2.129 and later) reported zero available builds.
        ''' </summary>
        Public Shared Function NeoForgeMatchesMinecraft(loaderVersion As String, mcVersion As String) As Boolean
            If String.IsNullOrEmpty(loaderVersion) OrElse String.IsNullOrEmpty(mcVersion) Then Return False

            ' Strip pre-release tags before comparing: "26.1.2.71" vs "26.1.2".
            Dim loaderParts = NumericPrefix(loaderVersion).Split("."c)
            Dim mcParts = NumericPrefix(mcVersion).Split("."c)
            If loaderParts.Length < 2 OrElse mcParts.Length < 2 Then Return False

            If mcParts(0) = "1" Then
                ' 1.x era: NeoForge omits the leading "1.".
                '   1.20.4 -> 20.4 ; 1.20 -> 20.0
                Dim minor = mcParts(1)
                Dim patch = If(mcParts.Length >= 3, mcParts(2), "0")
                Return loaderParts(0) = minor AndAlso loaderParts(1) = patch
            End If

            ' Post-1.x era ("26.1.2"): every Minecraft component appears, and the
            ' build number follows. Compare the leading Minecraft components.
            Dim need = Math.Min(mcParts.Length, loaderParts.Length)
            If need < 2 Then Return False
            For i As Integer = 0 To need - 1
                If loaderParts(i) <> mcParts(i) Then Return False
            Next
            Return True
        End Function

        ''' <summary>
        ''' Leading digit-dot run of a version string, so "26.1.2-beta" and
        ''' "26.1.2.71" both compare on their numbers only.
        ''' </summary>
        Private Shared Function NumericPrefix(version As String) As String
            If String.IsNullOrEmpty(version) Then Return ""
            Dim sb As New StringBuilder()
            For Each c In version.Trim()
                If (c >= "0"c AndAlso c <= "9"c) OrElse c = "."c Then
                    sb.Append(c)
                Else
                    Exit For
                End If
            Next
            Return sb.ToString().TrimEnd("."c)
        End Function

        ' ------------------------------------------------------------------
        ' Install entry point
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Install one loader build. onProgress receives (percent, message).
        ''' </summary>
        Public Function Install(build As LoaderBuild, cancellation As CancellationToken,
                                Optional onProgress As Action(Of Double, String) = Nothing) As LoaderInstallReport

            If build Is Nothing Then Throw New ArgumentNullException(NameOf(build))
            If String.IsNullOrWhiteSpace(build.MinecraftVersion) Then Throw New ArgumentException("MinecraftVersion required", NameOf(build))

            ' The parent must already exist: loaders only overlay a vanilla version.
            If Not File.Exists(_layout.VersionJsonPath(build.MinecraftVersion)) Then
                Dim missing As New LoaderInstallReport With {
                    .Kind = build.Kind,
                    .MinecraftVersion = build.MinecraftVersion,
                    .LoaderVersion = build.LoaderVersion,
                    .Success = False,
                    .Message = "请先安装原版 " & build.MinecraftVersion
                }
                missing.FailedItems.Add("缺少原版版本 JSON：" & _layout.VersionJsonPath(build.MinecraftVersion))
                Return missing
            End If

            Select Case build.Kind
                Case LoaderKind.Fabric
                    Return InstallFromProfile(build, cancellation, onProgress,
                        FabricMeta & "/v2/versions/loader/" & build.MinecraftVersion & "/" & build.LoaderVersion & "/profile/json",
                        FabricMirror & "/v2/versions/loader/" & build.MinecraftVersion & "/" & build.LoaderVersion & "/profile/json",
                        "fabric-loader-" & build.LoaderVersion & "-" & build.MinecraftVersion)
                Case LoaderKind.Quilt
                    Return InstallFromProfile(build, cancellation, onProgress,
                        QuiltMeta & "/v3/versions/loader/" & build.MinecraftVersion & "/" & build.LoaderVersion & "/profile/json",
                        "",
                        "quilt-loader-" & build.LoaderVersion & "-" & build.MinecraftVersion)
                Case LoaderKind.Forge, LoaderKind.NeoForge
                    Return InstallForgelike(build, cancellation, onProgress)
                Case LoaderKind.OptiFine
                    Return InstallOptiFine(build, cancellation, onProgress)
                Case LoaderKind.LiteLoader
                    Return InstallLiteLoader(build, cancellation, onProgress)
                Case Else
                    Dim unsupported As New LoaderInstallReport With {
                        .Kind = build.Kind,
                        .MinecraftVersion = build.MinecraftVersion,
                        .LoaderVersion = build.LoaderVersion,
                        .Success = False,
                        .Message = build.Kind.ToString() & " 安装尚未实现"
                    }
                    Return unsupported
            End Select
        End Function

        ''' <summary>
        ''' Run the OptiFine installer for a LoaderBuild listed on the download
        ''' page. Previously the page's row for OptiFine was dead: GetLoaderBuilds
        ''' returned an empty list (no such kind) and Install's Else branch said
        ''' "尚未实现", even though OptiFineInstaller existed. Re-look the build up
        ''' by Patch so the modern/legacy decision uses the real OptiFineBuild.
        ''' </summary>
        Private Function InstallOptiFine(build As LoaderBuild, cancellation As CancellationToken,
                                         onProgress As Action(Of Double, String)) As LoaderInstallReport
            Dim ofi As New OptiFineInstaller(_layout, _downloader, _java)
            Dim matches = ofi.GetBuildsFor(build.MinecraftVersion, cancellation)
            Dim match As OptiFineBuild = Nothing
            For Each b In matches
                If String.Equals(b.Patch, build.LoaderVersion, StringComparison.OrdinalIgnoreCase) Then
                    match = b
                    Exit For
                End If
            Next
            If match Is Nothing Then
                Return New LoaderInstallReport With {
                    .Kind = LoaderKind.OptiFine,
                    .MinecraftVersion = build.MinecraftVersion,
                    .LoaderVersion = build.LoaderVersion,
                    .Success = False,
                    .Message = "找不到 OptiFine " & build.LoaderVersion & " 的下载项（列表可能已更新）。"
                }
            End If
            Return ofi.Install(match, cancellation, onProgress)
        End Function

        ''' <summary>
        ''' Install a LiteLoader build listed on the download page through the
        ''' existing JSON-overlay installer. Same gap as OptiFine: the row existed
        ''' but GetLoaderBuilds and Install never knew the kind.
        ''' </summary>
        Private Function InstallLiteLoader(build As LoaderBuild, cancellation As CancellationToken,
                                           onProgress As Action(Of Double, String)) As LoaderInstallReport
            Dim ll As New LiteLoaderInstaller(_layout)
            Dim matches = ll.GetBuildsFor(build.MinecraftVersion, cancellation)
            Dim match As LiteLoaderBuild = Nothing
            For Each b In matches
                If String.Equals(b.LoaderVersion, build.LoaderVersion, StringComparison.OrdinalIgnoreCase) Then
                    match = b
                    Exit For
                End If
            Next
            If match Is Nothing Then
                Return New LoaderInstallReport With {
                    .Kind = LoaderKind.LiteLoader,
                    .MinecraftVersion = build.MinecraftVersion,
                    .LoaderVersion = build.LoaderVersion,
                    .Success = False,
                    .Message = "找不到 LiteLoader " & build.LoaderVersion & " 的下载项（列表可能已更新）。"
                }
            End If
            Emit(onProgress, 0.2, "安装 LiteLoader " & match.LoaderVersion)
            Dim report = ll.Install(match)
            Emit(onProgress, 1.0, If(report.Success, "LiteLoader 安装完成", report.Message))
            Return report
        End Function

        ''' <summary>Install as a weighted task step.</summary>
        Public Function CreateInstallTask(build As LoaderBuild, cancellation As CancellationToken) As Tasks.GameTask
            Return New Tasks.ActionTask("安装 " & build.Kind.ToString() & " " & build.LoaderVersion, cancellation,
                Sub(report) Install(build, cancellation, report))
        End Function

        ' ------------------------------------------------------------------
        ' Fabric / Quilt: fetch a ready-made profile
        ' ------------------------------------------------------------------

        Private Function InstallFromProfile(build As LoaderBuild, cancellation As CancellationToken,
                                            onProgress As Action(Of Double, String),
                                            primaryUrl As String, fallbackUrl As String, versionId As String) As LoaderInstallReport

            Dim result As New LoaderInstallReport With {
                .Kind = build.Kind,
                .MinecraftVersion = build.MinecraftVersion,
                .LoaderVersion = build.LoaderVersion,
                .VersionId = versionId
            }

            Emit(onProgress, 5, "获取 " & build.Kind.ToString() & " 版本信息")
            Dim urls As New List(Of String) From {primaryUrl}
            If Not String.IsNullOrEmpty(fallbackUrl) Then urls.Add(fallbackUrl)

            Dim text = HttpText.TryGet(urls, cancellation)
            If String.IsNullOrEmpty(text) Then
                result.Message = "无法获取 " & build.Kind.ToString() & " 版本信息"
                result.FailedItems.Add("接口无响应：" & primaryUrl)
                Return result
            End If

            cancellation.ThrowIfCancellationRequested()
            Emit(onProgress, 45, "校验版本信息")

            Dim profile As Dictionary(Of String, Object)
            Try
                profile = Json.ParseObject(text)
            Catch ex As Exception
                result.Message = "版本信息解析失败"
                result.FailedItems.Add(ex.Message)
                Return result
            End Try

            If profile Is Nothing Then
                result.Message = "版本信息为空"
                Return result
            End If

            ' The profile carries inheritsFrom pointing at vanilla, which is what
            ' makes this an overlay rather than a standalone version.
            profile("id") = versionId
            If String.IsNullOrEmpty(JsonAccess.StrPath(profile, "inheritsFrom")) Then
                profile("inheritsFrom") = build.MinecraftVersion
            End If

            Emit(onProgress, 70, "写入版本 JSON")
            Dim target = _layout.VersionJsonPath(versionId)
            Dim dir = Path.GetDirectoryName(target)
            If Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)

            Try
                File.WriteAllText(target, JsonAccess.Serialize(profile), New UTF8Encoding(False))
            Catch ex As Exception
                result.Message = "写入版本 JSON 失败"
                result.FailedItems.Add(ex.Message)
                Return result
            End Try

            result.VersionJsonPath = target
            result.Success = True
            result.Message = build.Kind.ToString() & " " & build.LoaderVersion & " 安装完成：" & versionId
            Emit(onProgress, 100, result.Message)
            Return result
        End Function

        ' ------------------------------------------------------------------
        ' Forge / NeoForge: run the installer jar
        ' ------------------------------------------------------------------

        Private Function InstallForgelike(build As LoaderBuild, cancellation As CancellationToken,
                                          onProgress As Action(Of Double, String)) As LoaderInstallReport

            Dim result As New LoaderInstallReport With {
                .Kind = build.Kind,
                .MinecraftVersion = build.MinecraftVersion,
                .LoaderVersion = build.LoaderVersion
            }

            Dim loaderName = build.Kind.ToString()

            ' Java is a hard requirement: the installer is a jar we must execute.
            Emit(onProgress, 3, "选择 Java 运行环境")
            Dim runtime = _java.SelectRuntime(build.MinecraftVersion)
            If runtime Is Nothing OrElse Not runtime.IsUsable() Then
                result.Message = "未找到可用的 Java，无法运行 " & loaderName & " 安装器"
                result.FailedItems.Add("Java 未找到")
                Return result
            End If

            Dim installUrl = build.InstallerUrl
            If String.IsNullOrEmpty(installUrl) Then
                installUrl = BuildInstallerUrl(build)
            End If
            If String.IsNullOrEmpty(installUrl) Then
                result.Message = "缺少 " & loaderName & " 安装器地址"
                result.FailedItems.Add("InstallerUrl 为空")
                Return result
            End If

            cancellation.ThrowIfCancellationRequested()
            Emit(onProgress, 8, "下载 " & loaderName & " 安装器")

            Dim cacheDir = Path.Combine(_layout.Root, "cache", "installers")
            If Not Directory.Exists(cacheDir) Then Directory.CreateDirectory(cacheDir)
            Dim installerPath = Path.Combine(cacheDir,
                loaderName.ToLowerInvariant() & "-" & build.MinecraftVersion & "-" & build.LoaderVersion & "-installer.jar")

            Dim item As New DownloadItem(installUrl, installerPath) With {
                .SourceChainKey = If(build.Kind = LoaderKind.NeoForge, "neoforge", "forge"),
                .ExpectedSha1 = build.InstallerSha1,
                .SkipIfExists = False
            }
            Dim dl = _downloader.Download(item, cancellation,
                Sub(pct, msg) Emit(onProgress, 8 + pct * 0.27, "下载安装器 " & msg))

            If Not dl.Success Then
                result.Message = loaderName & " 安装器下载失败"
                result.FailedItems.Add(dl.ErrorMessage)
                Return result
            End If

            cancellation.ThrowIfCancellationRequested()
            Emit(onProgress, 36, "记录安装前状态")

            Dim before = SnapshotVersionFolders()

            ' Newer Forge installers accept --installClient <game dir>; they also
            ' need launcher_profiles.json present in the target directory.
            EnsureLauncherProfiles()

            ' The installer resolves its own libraries against hardcoded official
            ' Maven hosts and fetches the client jar manifest from the metadata
            ' host. Seeding libraries/ first helps either way, but --offline is
            ' only safe when that host is actually blocked: with --offline the
            ' installer skips the manifest and dies with "can not find client
            ' jar URL", so forcing it on a working network guarantees failure.
            Dim offlineWanted As Boolean
            If ForceOffline.HasValue Then
                offlineWanted = ForceOffline.Value
            Else
                offlineWanted = Not CanReachManifestHost()
            End If

            Dim offlineUsed As Boolean = False
            Dim missingLibs As New List(Of String)

            If PreferOfflineInstall AndAlso (build.Kind = LoaderKind.Forge OrElse build.Kind = LoaderKind.NeoForge) Then
                Emit(onProgress, 38, "预置 " & loaderName & " 依赖库")
                missingLibs = PreseedLibraries(installerPath, cancellation,
                    Sub(pct, msg) Emit(onProgress, 38 + pct * 0.22, msg))
                offlineUsed = offlineWanted

                ' Online, a gap here is not fatal: the installer fetches it itself.
                If missingLibs.Count > 0 AndAlso offlineUsed AndAlso FailFastWhenLibrariesIncomplete Then
                    result.Message = loaderName & " 依赖库不完整（缺 " & missingLibs.Count & " 个），已停止以免安装器长时间超时"
                    For i = 0 To Math.Min(4, missingLibs.Count - 1)
                        result.FailedItems.Add(missingLibs(i))
                    Next
                    Return result
                End If
            End If

            Dim args = New StringBuilder()
            ' Forge/NeoForge installers create their scratch space through
            ' Files.createTempDirectory, which honours java.io.tmpdir. Sandboxed
            ' hosts may deny %TEMP% to child processes while the game root stays
            ' writable, so point the JVM at the game root instead of failing the
            ' whole install on an access error the installer cannot recover from.
            args.Append("-Djava.io.tmpdir=""").Append(_layout.Root).Append(""" ")
            args.Append("-jar """).Append(installerPath).Append("""")
            If offlineUsed Then args.Append(" --offline")
            args.Append(" --installClient """).Append(_layout.Root).Append("""")

            Emit(onProgress, 40, "运行 " & loaderName & " 安装器")
            Dim run = RunJava(runtime.ExePath, args.ToString(), _layout.Root, cancellation,
                Sub(pct, msg) Emit(onProgress, 40 + pct * 0.5, msg))

            result.InstallerLog = run.Output

            If cancellation.IsCancellationRequested Then
                result.Message = "安装已取消"
                Return result
            End If

            If Not run.Success Then
                ' A coordinate that no repository serves fails deep inside the
                ' installer and reads like a local problem. Name it explicitly so
                ' the report states the real cause.
                Dim blocked = FindKnownUpstreamGaps(run.Output)
                If blocked.Count > 0 Then
                    result.Message = loaderName & " 安装失败：上游缺少构件 " & blocked.Count & " 个（不是本地配置问题）"
                    For Each b In blocked
                        result.FailedItems.Add(b)
                    Next
                Else
                    result.Message = loaderName & " 安装器执行失败（退出码 " & run.ExitCode & "）"
                    result.FailedItems.Add(SummariseFailure(run.Output, run.ExitCode))
                End If
                Return result
            End If

            Emit(onProgress, 92, "查找生成的版本")

            Dim created = FindNewVersionFolder(before)
            If String.IsNullOrEmpty(created) Then
                ' Some installers report success but leave the folder elsewhere;
                ' fall back to the conventional name before giving up.
                Dim guess = build.MinecraftVersion & "-" & loaderName.ToLowerInvariant() & "-" & build.LoaderVersion
                If File.Exists(_layout.VersionJsonPath(guess)) Then created = guess
            End If

            If String.IsNullOrEmpty(created) Then
                result.Message = loaderName & " 安装器未生成版本文件"
                result.FailedItems.Add("安装后未在 versions 目录发现新版本")
                Return result
            End If

            result.VersionId = created
            result.VersionJsonPath = _layout.VersionJsonPath(created)
            result.Success = True
            result.Message = loaderName & " " & build.LoaderVersion & " 安装完成：" & created

            If Not KeepInstaller Then
                Try
                    If File.Exists(installerPath) Then File.Delete(installerPath)
                Catch
                    ' A locked cache file is harmless; keep going.
                End Try
            End If

            Emit(onProgress, 100, result.Message)
            Return result
        End Function

        ''' <summary>
        ''' Seed libraries/ from the installer's embedded install_profile.json and
        ''' version.json. Every artifact those files declare is fetched through the
        ''' normal source chain, so mirror rewrite rules apply.
        ''' Returns the artifacts that could not be obtained (empty on success).
        ''' </summary>
        Private Function PreseedLibraries(installerPath As String, cancellation As CancellationToken,
                                          onProgress As Action(Of Double, String)) As List(Of String)

            Dim missing As New List(Of String)
            Dim wanted As New Dictionary(Of String, LibraryArtifact)(StringComparer.OrdinalIgnoreCase)
            Dim generated As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim batchErrors As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            Dim seedErrors As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

            Try
                Using zip = ZipFile.OpenRead(installerPath)
                    For Each entryName In {"install_profile.json", "version.json"}
                        Dim entry = zip.GetEntry(entryName)
                        If entry Is Nothing Then Continue For
                        Using reader As New StreamReader(entry.Open(), Encoding.UTF8)
                            Dim text = reader.ReadToEnd()
                            CollectLibraryArtifacts(text, wanted, generated)
                        End Using
                    Next
                End Using
            Catch ex As Exception
                missing.Add("读取安装器内嵌清单失败：" & ex.Message)
                Return missing
            End Try

            ' Processors build these files; no repository has them before the
            ' installer runs, so they must never be demanded here.
            For Each p In generated
                wanted.Remove(p)
            Next

            If wanted.Count = 0 Then
                missing.Add("安装器未声明任何依赖库")
                Return missing
            End If

            Dim libRoot = Path.Combine(_layout.Root, "libraries")
            If Not Directory.Exists(libRoot) Then Directory.CreateDirectory(libRoot)

            Dim items As New List(Of DownloadItem)
            For Each a In wanted.Values
                Dim dest = Path.Combine(libRoot, a.Path.Replace("/"c, "\"c))
                ' Already present and intact: nothing to do.
                If File.Exists(dest) AndAlso a.Sha1 <> "" AndAlso HashMatches(dest, a.Sha1) Then Continue For

                ' A locally supplied copy wins over the network, but only after the
                ' profile's SHA1 confirms it is the artifact the installer asked
                ' for. This is the one path that can satisfy a coordinate no
                ' reachable repository still serves.
                If TrySeedFromLocal(a, dest, seedErrors) Then Continue For

                Dim it As New DownloadItem(a.Url, dest) With {
                    .SourceChainKey = "libraries",
                    .ExpectedSha1 = a.Sha1,
                    .SizeHint = a.Size,
                    .SkipIfExists = False
                }
                items.Add(it)
            Next

            If items.Count > 0 Then
                Emit(onProgress, 0, "需补齐 " & items.Count & " / " & wanted.Count & " 个依赖库")
                If cancellation.IsCancellationRequested Then Return missing
                Try
                    Dim batch = _downloader.DownloadBatch(items, cancellation,
                        Sub(pct, msg) Emit(onProgress, pct, "依赖库 " & msg))
                    ' Keep why each item failed. Without this the caller only sees
                    ' "missing" and cannot tell a dead mirror from a bug.
                    For Each r In batch
                        If r IsNot Nothing AndAlso Not r.Success Then
                            batchErrors(r.TargetPath) = If(String.IsNullOrEmpty(r.ErrorMessage), "无原因", r.ErrorMessage)
                        End If
                    Next
                Catch ex As OperationCanceledException
                    Throw
                Catch ex As Exception
                    batchErrors("(batch)") = ex.Message
                End Try
            End If

            For Each a In wanted.Values
                Dim dest = Path.Combine(libRoot, a.Path.Replace("/"c, "\"c))
                If Not File.Exists(dest) Then
                    Dim why As String = Nothing
                    Dim seedWhy As String = Nothing
                    Dim haveSeed = seedErrors.TryGetValue(dest, seedWhy)
                    If batchErrors.TryGetValue(dest, why) Then
                        If haveSeed Then why = why & "；本地副本：" & seedWhy
                        missing.Add(a.Path & "（缺失：" & why & "）")
                    ElseIf haveSeed Then
                        ' A rejected local copy is the actionable cause: the file
                        ' exists on disk but is not the artifact the profile wants.
                        missing.Add(a.Path & "（缺失：本地副本：" & seedWhy & "）")
                    Else
                        missing.Add(a.Path & "（缺失）")
                    End If
                ElseIf a.Sha1 <> "" AndAlso Not HashMatches(dest, a.Sha1) Then
                    missing.Add(a.Path & "（SHA1 不符）")
                End If
            Next

            If missing.Count = 0 Then
                Emit(onProgress, 100, "依赖库齐备（" & wanted.Count & " 个）")
            Else
                Emit(onProgress, 100, "依赖库仍缺 " & missing.Count & " 个")
            End If

            Return missing
        End Function

        ''' <summary>Shape of one library entry, from either embedded manifest.</summary>
        Private Class LibraryArtifact
            Public Property Path As String = ""
            Public Property Url As String = ""
            Public Property Sha1 As String = ""
            Public Property Size As Long = -1
        End Class

        ''' <summary>
        ''' Pull downloads.artifact entries out of a manifest. Entries without a
        ''' path are skipped. Entries without a URL are recorded as generated:
        ''' Forge leaves the URL off :client and similar coordinates because its
        ''' own processors build those files from binary patches, so no repository
        ''' carries them until the installer runs.
        ''' </summary>
        Private Shared Sub CollectLibraryArtifacts(jsonText As String,
                                                   wanted As Dictionary(Of String, LibraryArtifact),
                                                   generated As HashSet(Of String))
            If String.IsNullOrWhiteSpace(jsonText) Then Return
            Dim root As Dictionary(Of String, Object) = Nothing
            Try
                root = Json.ParseObject(jsonText)
            Catch
                Return
            End Try
            If root Is Nothing Then Return

            Dim libs = JsonAccess.ArrPath(root, "libraries")
            If libs Is Nothing Then Return

            For Each node In libs
                Dim artifact = JsonAccess.ObjPath(node, "downloads", "artifact")
                If artifact Is Nothing Then Continue For

                Dim relPath = JsonAccess.StrPath(artifact, "path")
                If String.IsNullOrEmpty(relPath) Then Continue For

                Dim a As New LibraryArtifact With {
                    .Path = relPath,
                    .Url = JsonAccess.StrPath(artifact, "url"),
                    .Sha1 = JsonAccess.StrPath(artifact, "sha1"),
                    .Size = CLng(JsonAccess.Num(JsonAccess.Path(artifact, "size"), -1))
                }
                ' A missing URL means the file is produced locally, not fetched.
                ' Defaulting it to the Mojang host made the preseed demand a file
                ' no repository has, so a Forge install aborted as "incomplete"
                ' before the installer that would have generated it ever ran.
                If String.IsNullOrEmpty(a.Url) Then
                    generated.Add(relPath)
                    Continue For
                End If

                ' install_profile.json and version.json can overlap; last writer wins
                ' and both describe the same coordinates anyway.
                wanted(relPath) = a
            Next
        End Sub

        ''' <summary>
        ''' Can the installer reach the metadata host it needs for the client jar?
        ''' Returning False switches the install to --offline, which is correct
        ''' behind a blocked host and fatal in front of a working one, so this is
        ''' measured rather than assumed.
        ''' </summary>
        Private Shared Function CanReachManifestHost() As Boolean
            For Each url In {"https://launchermeta.mojang.com/mc/game/version_manifest.json",
                             "https://bmclapi2.bangbang93.com/mc/game/version_manifest.json"}
                Try
                    Dim req = DirectCast(WebRequest.Create(url), HttpWebRequest)
                    req.Method = "HEAD"
                    req.Timeout = 8000
                    req.ReadWriteTimeout = 8000
                    req.UserAgent = "Lodestone/1.0"
                    Using resp = DirectCast(req.GetResponse(), HttpWebResponse)
                        If resp.StatusCode = HttpStatusCode.OK Then Return True
                    End Using
                Catch
                    ' Try the next host.
                End Try
            Next
            Return False
        End Function

        ''' <summary>True when the file's SHA1 equals the expected lowercase or uppercase hex.</summary>
        Private Shared Function HashMatches(filePath As String, expectedSha1 As String) As Boolean
            Try
                Using sha = SHA1.Create()
                    Using stream = File.OpenRead(filePath)
                        Dim hash = sha.ComputeHash(stream)
                        Dim sb As New StringBuilder(hash.Length * 2)
                        For Each b In hash
                            sb.Append(b.ToString("x2"))
                        Next
                        Return String.Equals(sb.ToString(), expectedSha1.Trim(), StringComparison.OrdinalIgnoreCase)
                    End Using
                End Using
            Catch
                Return False
            End Try
        End Function

        ''' <summary>
        ''' Copies an artifact from LocalLibrarySeedDir into the install tree when it
        ''' matches the profile's SHA1. Accepts either the bare file name or the full
        ''' Maven-relative path under the seed folder, so a hand-downloaded jar can
        ''' be dropped in without recreating the directory layout. Returns False when
        ''' no acceptable copy exists, leaving the caller to try the network.
        ''' </summary>
        Private Function TrySeedFromLocal(a As LibraryArtifact, dest As String, seedErrors As Dictionary(Of String, String)) As Boolean
            If String.IsNullOrWhiteSpace(LocalLibrarySeedDir) Then Return False
            Try
                If Not Directory.Exists(LocalLibrarySeedDir) Then Return False

                Dim leaf = Path.GetFileName(a.Path.Replace("/"c, Path.DirectorySeparatorChar))
                Dim candidates As New List(Of String) From {
                    Path.Combine(LocalLibrarySeedDir, leaf),
                    Path.Combine(LocalLibrarySeedDir, a.Path.Replace("/"c, Path.DirectorySeparatorChar))
                }

                For Each src In candidates
                    If Not File.Exists(src) Then Continue For

                    ' No declared hash means no way to prove this is the right
                    ' artifact; refuse rather than install an unverified jar.
                    If String.IsNullOrEmpty(a.Sha1) Then
                        seedErrors(dest) = "本地副本无法校验（清单未提供 SHA1）"
                        Continue For
                    End If
                    If Not HashMatches(src, a.Sha1) Then
                        seedErrors(dest) = "本地副本 SHA1 不符：" & src
                        Continue For
                    End If

                    Dim parent = Path.GetDirectoryName(dest)
                    If Not String.IsNullOrEmpty(parent) AndAlso Not Directory.Exists(parent) Then
                        Directory.CreateDirectory(parent)
                    End If
                    File.Copy(src, dest, True)
                    Return True
                Next
            Catch ex As Exception
                seedErrors(dest) = "读取本地副本失败：" & ex.Message
            End Try
            Return False
        End Function

        Private Function BuildInstallerUrl(build As LoaderBuild) As String
            If build.Kind = LoaderKind.NeoForge Then
                Dim v = build.LoaderVersion
                ' Try the modern coordinate first, then the 1.20.1-era one.
                Return NeoForgeMaven & "/releases/net/neoforged/neoforge/" & v & "/neoforge-" & v & "-installer.jar"
            End If
            If build.Kind = LoaderKind.Forge Then
                Dim v = build.LoaderVersion
                Return ForgeMaven & "/net/minecraftforge/forge/" & build.MinecraftVersion & "-" & v &
                       "/forge-" & build.MinecraftVersion & "-" & v & "-installer.jar"
            End If
            Return ""
        End Function

        ''' <summary>Version folder names currently present.</summary>
        Private Function SnapshotVersionFolders() As HashSet(Of String)
            Dim known As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Try
                If Directory.Exists(_layout.VersionsDir) Then
                    For Each dir In Directory.GetDirectories(_layout.VersionsDir)
                        Dim name = Path.GetFileName(dir)
                        If File.Exists(Path.Combine(dir, name & ".json")) Then known.Add(name)
                    Next
                End If
            Catch
                ' An unreadable versions folder yields an empty snapshot; the
                ' conventional-name fallback still runs.
            End Try
            Return known
        End Function

        ''' <summary>
        ''' Pick the version folder that appeared during the install. When several
        ''' appeared the most recently written one wins, which is the installer's
        ''' own output.
        ''' </summary>
        Private Function FindNewVersionFolder(before As HashSet(Of String)) As String
            Dim best As String = ""
            Dim bestTime As DateTime = DateTime.MinValue

            Try
                For Each dir In Directory.GetDirectories(_layout.VersionsDir)
                    Dim name = Path.GetFileName(dir)
                    Dim jsonPath = Path.Combine(dir, name & ".json")
                    If Not File.Exists(jsonPath) Then Continue For
                    If before.Contains(name) Then Continue For

                    Dim written = File.GetLastWriteTimeUtc(jsonPath)
                    If written > bestTime Then
                        bestTime = written
                        best = name
                    End If
                Next
            Catch
                Return ""
            End Try

            Return best
        End Function

        ''' <summary>
        ''' Forge installers refuse to run without launcher_profiles.json. Writing a
        ''' minimal stub is what every third-party launcher does here.
        ''' </summary>
        Private Sub EnsureLauncherProfiles()
            Dim profilesPath = IO.Path.Combine(_layout.Root, "launcher_profiles.json")
            If File.Exists(profilesPath) Then Return
            Try
                Dim stub = "{""profiles"":{},""settings"":{""enableSnapshots"":false},""version"":3}"
                File.WriteAllText(profilesPath, stub, New UTF8Encoding(False))
            Catch
                ' If the write fails the installer will report it with a clearer
                ' message than we could produce here.
            End Try
        End Sub

        ''' <summary>
        ''' Match installer output against KnownUpstreamGaps. The installers list
        ''' the failing coordinate as "group:artifact:version@jar", so a substring
        ''' match on the coordinate is enough to identify it.
        ''' </summary>
        Public Shared Function FindKnownUpstreamGaps(output As String) As List(Of String)
            Dim found As New List(Of String)
            If String.IsNullOrWhiteSpace(output) Then Return found
            For Each kv In KnownUpstreamGaps
                If output.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0 Then
                    found.Add(kv.Key & "（" & kv.Value & "）")
                End If
            Next
            Return found
        End Function

        Private Shared Function SummariseFailure(output As String, exitCode As Integer) As String
            If String.IsNullOrWhiteSpace(output) Then Return "退出码 " & exitCode
            Dim lines = output.Replace(Convert.ToChar(13), Convert.ToChar(10)).Split(Convert.ToChar(10))
            Dim picked As New List(Of String)
            For i = lines.Length - 1 To 0 Step -1
                Dim line = lines(i)
                If String.IsNullOrWhiteSpace(line) Then Continue For
                Dim trimmed = line.Trim()
                If trimmed.StartsWith("at ") Then Continue For
                picked.Insert(0, trimmed)
                If picked.Count >= 4 Then Exit For
            Next
            If picked.Count = 0 Then Return "退出码 " & exitCode
            Return "退出码 " & exitCode & "：" & String.Join(" / ", picked.ToArray())
        End Function

        ' ------------------------------------------------------------------
        ' Process helper
        ' ------------------------------------------------------------------

        Private Class ProcessOutcome
            Public Property Success As Boolean = False
            Public Property ExitCode As Integer = -1
            Public Property Output As String = ""
        End Class

        ''' <summary>
        ''' Run the installer and stream its output. Java installers are chatty, so
        ''' the tail of stdout/stderr is kept for diagnostics on failure.
        ''' </summary>
        Private Function RunJava(javaExe As String, arguments As String, workDir As String,
                                 cancellation As CancellationToken,
                                 onProgress As Action(Of Double, String)) As ProcessOutcome

            Dim outcome As New ProcessOutcome()
            Dim log As New StringBuilder()

            Dim info As New ProcessStartInfo() With {
                .FileName = javaExe,
                .Arguments = arguments,
                .WorkingDirectory = workDir,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True
            }

            Using proc As New Process()
                proc.StartInfo = info
                Dim gate As New Object()

                AddHandler proc.OutputDataReceived,
                    Sub(sender, e)
                        If e.Data Is Nothing Then Return
                        SyncLock gate
                            AppendLog(log, e.Data)
                        End SyncLock
                        ReportInstallerLine(onProgress, e.Data)
                    End Sub

                AddHandler proc.ErrorDataReceived,
                    Sub(sender, e)
                        If e.Data Is Nothing Then Return
                        SyncLock gate
                            AppendLog(log, e.Data)
                        End SyncLock
                        ReportInstallerLine(onProgress, e.Data)
                    End Sub

                proc.Start()
                proc.BeginOutputReadLine()
                proc.BeginErrorReadLine()

                Dim waited As Integer = 0
                While Not proc.WaitForExit(500)
                    If cancellation.IsCancellationRequested Then
                        Try
                            proc.Kill()
                        Catch
                        End Try
                        outcome.Output = log.ToString()
                        outcome.Success = False
                        outcome.ExitCode = -1
                        Return outcome
                    End If
                    waited += 500
                    If ProcessTimeoutMs > 0 AndAlso waited > ProcessTimeoutMs Then
                        Try
                            proc.Kill()
                        Catch
                        End Try
                        SyncLock gate
                            AppendLog(log, "安装器超时（" & ProcessTimeoutMs & " ms），已终止")
                        End SyncLock
                        outcome.Output = log.ToString()
                        outcome.Success = False
                        outcome.ExitCode = -2
                        Return outcome
                    End If
                End While

                ' Flush the async readers before reading ExitCode.
                proc.WaitForExit()

                outcome.ExitCode = proc.ExitCode
                outcome.Success = (proc.ExitCode = 0)
                SyncLock gate
                    outcome.Output = log.ToString()
                End SyncLock
            End Using

            Return outcome
        End Function

        Private Shared Sub AppendLog(log As StringBuilder, line As String)
            log.AppendLine(line)
            ' Installer logs can reach megabytes; keep only the tail.
            If log.Length > 200000 Then
                Dim text = log.ToString()
                log.Clear()
                log.Append(text.Substring(text.Length - 100000))
            End If
        End Sub

        Private Shared Sub ReportInstallerLine(onProgress As Action(Of Double, String), line As String)
            If onProgress Is Nothing OrElse String.IsNullOrWhiteSpace(line) Then Return
            Dim trimmed = line.Trim()
            If trimmed.Length > 90 Then trimmed = trimmed.Substring(0, 90)
            onProgress(0.5, "安装器：" & trimmed)
        End Sub

        Private Shared Sub Emit(onProgress As Action(Of Double, String), percent As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(Math.Max(0, Math.Min(100, percent)), message)
        End Sub

    End Class

End Namespace
