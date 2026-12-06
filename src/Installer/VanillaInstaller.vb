Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Tasks
Imports Lodestone.Versioning

Namespace Installer

    ''' <summary>
    ''' Result of a vanilla install: what was written and what failed.
    ''' </summary>
    Public Class InstallReport

        Public Property VersionId As String = ""
        Public Property Success As Boolean = False
        Public Property ClientJarPath As String = ""
        Public Property AssetIndexPath As String = ""
        Public Property LibraryCount As Integer = 0
        Public Property AssetCount As Integer = 0
        Public Property NativeCount As Integer = 0
        Public Property FailedItems As New List(Of String)
        Public Property UsedSource As String = ""
        Public Property Message As String = ""

        Public ReadOnly Property HasFailures As Boolean
            Get
                Return FailedItems.Count > 0
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Installs a vanilla Minecraft version from its version.json:
    ''' client jar, libraries, asset index, asset objects and natives.
    ''' Every network fetch goes through Downloader so the source chain,
    ''' retries and resume behaviour stay in one place.
    ''' </summary>
    Public Class VanillaInstaller

        Private ReadOnly _layout As GameLayout
        Private ReadOnly _downloader As Downloader
        Private ReadOnly _resolver As VersionResolver

        Public Sub New(layout As GameLayout, Optional downloader As Downloader = Nothing,
                       Optional resolver As VersionResolver = Nothing)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
            _downloader = If(downloader, New Downloader(DownloadSourceRegistry.CreateDefault()))
            _resolver = If(resolver, New VersionResolver(layout))
        End Sub

        Public ReadOnly Property Layout As GameLayout
            Get
                Return _layout
            End Get
        End Property

        ''' <summary>
        ''' Install a version already present in versions/&lt;id&gt;/&lt;id&gt;.json.
        ''' onProgress receives (percent, message).
        ''' </summary>
        Public Function Install(versionId As String, cancellation As CancellationToken,
                                Optional onProgress As Action(Of Double, String) = Nothing) As InstallReport

            If String.IsNullOrWhiteSpace(versionId) Then Throw New ArgumentException("versionId required", NameOf(versionId))

            Dim report As New InstallReport With {.VersionId = versionId}
            Dim chain = _resolver.LoadChain(versionId)
            Dim meta = VersionResolver.Merge(chain)
            Dim resolved = _resolver.ResolveMerged(meta)

            ' 1. Client jar ---------------------------------------------------
            EmitProgress(onProgress, 2, "准备客户端文件")
            If meta.ClientDownload IsNot Nothing Then
                Dim jarItem = MakeItem(meta.ClientDownload, _layout.VersionJarPath(versionId), "version-manifest")
                Dim jarResult = _downloader.Download(jarItem, cancellation)
                If jarResult.Success Then
                    report.ClientJarPath = jarResult.TargetPath
                    report.UsedSource = jarResult.UsedSource
                Else
                    report.FailedItems.Add("客户端 jar：" & jarResult.ErrorMessage)
                End If
            ElseIf Not File.Exists(_layout.VersionJarPath(versionId)) Then
                report.FailedItems.Add("version.json 未提供客户端下载地址")
            End If

            cancellation.ThrowIfCancellationRequested()

            ' 2. Libraries ----------------------------------------------------
            EmitProgress(onProgress, 8, "准备依赖库")
            Dim libItems As New List(Of DownloadItem)
            For Each libItem In _resolver.CollectLibraries(meta)
                If libItem Is Nothing OrElse libItem.Artifact Is Nothing Then Continue For
                If String.IsNullOrEmpty(libItem.Artifact.Path) Then Continue For
                Dim chainKey = LibraryChainKey(libItem)
                libItems.Add(MakeItem(libItem.Artifact, _layout.LibraryPath(libItem.Artifact.Path), chainKey))
            Next

            If libItems.Count > 0 Then
                Dim libResults = _downloader.DownloadBatch(libItems, cancellation,
                    Sub(pct, msg) EmitProgress(onProgress, 8 + pct * 0.42, "下载依赖库 " & msg))
                report.LibraryCount = CountSuccess(libResults)
                CollectFailures(report, libResults, "依赖库")
            End If

            cancellation.ThrowIfCancellationRequested()

            ' 3. Asset index --------------------------------------------------
            EmitProgress(onProgress, 52, "下载资源索引")
            Dim indexId = If(String.IsNullOrEmpty(resolved.AssetIndexName), meta.Assets, resolved.AssetIndexName)
            If String.IsNullOrEmpty(indexId) Then indexId = "legacy"

            Dim indexPath = _layout.IndexPath(indexId)
            Dim indexOk = True
            If Not String.IsNullOrEmpty(meta.AssetIndexUrl) Then
                Dim indexItem As New DownloadItem(meta.AssetIndexUrl, indexPath) With {
                    .ExpectedSha1 = meta.AssetIndexSha1,
                    .SizeHint = meta.AssetIndexSize,
                    .SourceChainKey = "version-manifest"
                }
                Dim indexResult = _downloader.Download(indexItem, cancellation)
                indexOk = indexResult.Success
                If Not indexOk Then report.FailedItems.Add("资源索引：" & indexResult.ErrorMessage)
            ElseIf Not File.Exists(indexPath) Then
                ' No index URL and no cached copy: assets cannot be enumerated.
                indexOk = False
                report.FailedItems.Add("version.json 未提供资源索引地址")
            End If
            report.AssetIndexPath = indexPath

            cancellation.ThrowIfCancellationRequested()

            ' 4. Asset objects ------------------------------------------------
            If indexOk AndAlso File.Exists(indexPath) Then
                EmitProgress(onProgress, 56, "读取资源清单")
                Dim assetIndex As AssetIndex = Nothing
                Try
                    assetIndex = AssetIndex.Parse(File.ReadAllText(indexPath, Encoding.UTF8), indexId)
                Catch ex As Exception
                    report.FailedItems.Add("解析资源索引失败：" & ex.Message)
                End Try

                If assetIndex IsNot Nothing Then
                    Dim assetItems As New List(Of DownloadItem)
                    For Each obj In assetIndex.Objects
                        If obj Is Nothing OrElse String.IsNullOrEmpty(obj.Hash) Then Continue For
                        Dim target = _layout.AssetObjectPath(obj.Hash)
                        If File.Exists(target) Then Continue For
                        Dim item As New DownloadItem("", target) With {
                            .ExpectedSha1 = obj.Hash,
                            .SizeHint = obj.Size,
                            .SourceChainKey = "assets"
                        }
                        ' Objects are content-addressed; build the URL from the hash.
                        item.Url = obj.RelativePath
                        assetItems.Add(item)
                    Next

                    report.AssetCount = 0
                    If assetItems.Count > 0 Then
                        Dim assetResults = _downloader.DownloadBatch(assetItems, cancellation,
                            Sub(pct, msg) EmitProgress(onProgress, 56 + pct * 0.38, "下载资源 " & msg))
                        report.AssetCount = CountSuccess(assetResults)
                        CollectFailures(report, assetResults, "资源")
                    End If

                    ' Legacy indexes need files laid out by name under virtual/legacy.
                    If assetIndex.Virtual OrElse assetIndex.MapToResources Then
                        Try
                            Dim virtualRoot = Path.Combine(_layout.AssetsDir, "virtual", indexId)
                            CopyVirtualAssets(assetIndex, virtualRoot)
                        Catch ex As Exception
                            report.FailedItems.Add("整理 legacy 资源失败：" & ex.Message)
                        End Try
                    End If
                End If
            End If

            cancellation.ThrowIfCancellationRequested()

            ' 5. Logging config ----------------------------------------------
            If meta.LoggingClientFile IsNot Nothing AndAlso Not String.IsNullOrEmpty(meta.LoggingClientFile.Path) Then
                EmitProgress(onProgress, 95, "下载日志配置")
                Dim logTarget = Path.Combine(_layout.VersionDir(versionId), "log4j.xml")
                Dim logItem = MakeItem(meta.LoggingClientFile, logTarget, "version-manifest")
                Dim logResult = _downloader.Download(logItem, cancellation)
                If Not logResult.Success Then report.FailedItems.Add("日志配置：" & logResult.ErrorMessage)
            End If

            ' 6. Natives ------------------------------------------------------
            EmitProgress(onProgress, 97, "解压本地库")
            Try
                Dim extractor As New NativesExtractor()
                report.NativeCount = extractor.ExtractAll(resolved, Function(rel) _layout.LibraryPath(rel))
            Catch ex As Exception
                report.FailedItems.Add("解压本地库失败：" & ex.Message)
            End Try

            report.Success = Not report.HasFailures
            report.Message = If(report.Success,
                                "安装完成：" & report.LibraryCount & " 个库，" & report.AssetCount & " 个资源，" & report.NativeCount & " 个本地库文件",
                                "安装完成但有 " & report.FailedItems.Count & " 项失败")
            EmitProgress(onProgress, 100, report.Message)
            Return report
        End Function

        ''' <summary>Install as a weighted task step.</summary>
        Public Function CreateInstallTask(versionId As String, cancellation As CancellationToken) As GameTask
            Return New ActionTask("安装版本 " & versionId, cancellation,
                Sub(report) Install(versionId, cancellation, report))
        End Function

        Private Shared Sub EmitProgress(onProgress As Action(Of Double, String), percent As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(Math.Max(0, Math.Min(100, percent)), message)
        End Sub

        Private Shared Function MakeItem(artifact As DownloadArtifact, targetPath As String, chainKey As String) As DownloadItem
            Dim item As New DownloadItem(artifact.Url, targetPath) With {
                .ExpectedSha1 = artifact.Sha1,
                .SizeHint = If(artifact.Size >= 0, artifact.Size, -1),
                .SourceChainKey = chainKey
            }
            Return item
        End Function

        ''' <summary>
        ''' Pick the source chain by maven group so Forge/NeoForge/Fabric
        ''' artifacts go to their own repositories rather than Mojang libraries.
        ''' </summary>
        Private Shared Function LibraryChainKey(libItem As LibraryEntry) As String
            Dim text = If(libItem.Maven IsNot Nothing, libItem.Maven.ToString(), If(libItem.Name, ""))
            If String.IsNullOrEmpty(text) Then Return "libraries"
            If text.StartsWith("net.minecraftforge", StringComparison.OrdinalIgnoreCase) Then Return "forge"
            If text.StartsWith("net.neoforged", StringComparison.OrdinalIgnoreCase) Then Return "neoforge"
            If text.StartsWith("net.fabricmc", StringComparison.OrdinalIgnoreCase) Then Return "fabric"
            If text.StartsWith("org.quiltmc", StringComparison.OrdinalIgnoreCase) Then Return "quilt"
            Return "libraries"
        End Function

        Private Shared Function CountSuccess(results As List(Of DownloadResult)) As Integer
            Dim n As Integer = 0
            If results Is Nothing Then Return n
            For Each r In results
                If r IsNot Nothing AndAlso r.Success Then n += 1
            Next
            Return n
        End Function

        Private Shared Sub CollectFailures(report As InstallReport, results As List(Of DownloadResult), label As String)
            If results Is Nothing Then Return
            For Each r In results
                If r Is Nothing OrElse r.Success Then Continue For
                report.FailedItems.Add(label & "：" & Path.GetFileName(If(r.TargetPath, "")) & " — " & r.ErrorMessage)
            Next
        End Sub

        ''' <summary>
        ''' Legacy asset indexes address files by name, so objects are copied
        ''' into <c>virtual/&lt;index&gt;/&lt;name&gt;</c>.
        ''' </summary>
        Private Sub CopyVirtualAssets(index As AssetIndex, virtualRoot As String)
            For Each obj In index.Objects
                If obj Is Nothing OrElse String.IsNullOrEmpty(obj.Hash) OrElse String.IsNullOrEmpty(obj.Name) Then Continue For
                Dim src = _layout.AssetObjectPath(obj.Hash)
                If Not File.Exists(src) Then Continue For
                Dim dest = Path.Combine(virtualRoot, obj.Name.Replace("/"c, Path.DirectorySeparatorChar))
                Dim parent = Path.GetDirectoryName(dest)
                If Not String.IsNullOrEmpty(parent) AndAlso Not Directory.Exists(parent) Then Directory.CreateDirectory(parent)
                If Not File.Exists(dest) Then File.Copy(src, dest, True)
            Next
        End Sub

    End Class

End Namespace
