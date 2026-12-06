Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Mods

    ''' <summary>One file the installer decided to fetch or skip.</summary>
    Public Class ModInstallItem
        Public Property ProjectRef As String = ""
        Public Property ProjectTitle As String = ""
        Public Property VersionNumber As String = ""
        Public Property VersionId As String = ""
        Public Property Filename As String = ""
        Public Property TargetPath As String = ""
        Public Property Url As String = ""
        Public Property Sha1 As String = ""
        Public Property Size As Long = -1

        Public Property Downloaded As Boolean = False
        Public Property Skipped As Boolean = False
        Public Property ErrorMessage As String = ""
    End Class

    ''' <summary>A dependency that could not be installed automatically.</summary>
    Public Class ModInstallIssue
        Public Property ProjectRef As String = ""
        Public Property Reason As String = ""
        Public Property IsBlocking As Boolean = False
    End Class

    Public Class ModInstallReport
        Public Property Success As Boolean = False
        Public Property Items As New List(Of ModInstallItem)
        Public Property Issues As New List(Of ModInstallIssue)
        Public Property ModsDir As String = ""
        Public Property FilesWritten As Integer = 0
        Public Property BytesWritten As Long = 0
        Public Property Message As String = ""

        Public ReadOnly Property DownloadedCount As Integer
            Get
                Dim n = 0
                For Each i In Items
                    If i.Downloaded Then n += 1
                Next
                Return n
            End Get
        End Property

        Public ReadOnly Property FailedCount As Integer
            Get
                Dim n = 0
                For Each i In Items
                    If Not i.Downloaded AndAlso Not i.Skipped Then n += 1
                Next
                Return n
            End Get
        End Property

        ''' <summary>Human-readable one-liner for a status bar.</summary>
        Public Function Summary() As String
            If Items.Count = 0 Then Return Message
            Dim sb As New System.Text.StringBuilder()
            sb.Append("已安装 ").Append(DownloadedCount).Append(" 个模组")
            Dim skipped = Items.Count - DownloadedCount - FailedCount
            If skipped > 0 Then sb.Append("，跳过 ").Append(skipped).Append(" 个（已存在）")
            If FailedCount > 0 Then sb.Append("，失败 ").Append(FailedCount).Append(" 个")
            Return sb.ToString()
        End Function
    End Class

    ''' <summary>
    ''' Resolves a mod (with its required dependencies) and installs the jars into
    ''' an instance's mods folder.
    '''
    ''' Two rules shape the design:
    '''  * Only Required dependencies are followed. Optional ones are reported,
    '''    because installing an optional dependency the user did not ask for
    '''    changes their game.
    '''  * A version is only accepted when it matches the instance's game version
    '''    and loader. Falling back to an unfiltered version would put a jar in
    '''    the folder that the loader refuses to read.
    ''' </summary>
    Public Class ModInstaller

        Private ReadOnly _client As ModrinthClient
        Private ReadOnly _downloader As Downloader

        Public Sub New(Optional client As ModrinthClient = Nothing, Optional downloader As Downloader = Nothing)
            _client = If(client, New ModrinthClient())
            _downloader = If(downloader, New Downloader())
        End Sub

        ''' <summary>
        ''' Install by project slug and, optionally, an explicit version id.
        ''' Required dependencies are pulled in recursively.
        ''' </summary>
        Public Function Install(projectRef As String, modsDir As String, gameVersion As String, loaderName As String,
                                cancellation As CancellationToken,
                                Optional versionId As String = "",
                                Optional onProgress As Action(Of Double, String) = Nothing) As ModInstallReport

            Dim report As New ModInstallReport With {.ModsDir = modsDir}

            If String.IsNullOrWhiteSpace(projectRef) Then
                report.Message = "未指定要安装的模组"
                Return report
            End If
            If String.IsNullOrWhiteSpace(modsDir) Then
                report.Message = "未指定 mods 目录"
                Return report
            End If

            Try
                Directory.CreateDirectory(modsDir)
            Catch ex As Exception
                report.Message = "无法创建 mods 目录：" & ex.Message
                Return report
            End Try

            ' Plan first, download second. Resolving up front means a missing
            ' dependency is reported before any file lands, instead of leaving a
            ' half-installed set whose failure only shows up at launch.
            Dim planned As New List(Of ModInstallItem)
            Dim seenProjects As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim seenFiles As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            Try
                Resolve(projectRef, versionId, gameVersion, loaderName, cancellation,
                        planned, seenProjects, seenFiles, report, 0)
            Catch ex As OperationCanceledException
                Throw
            Catch ex As Exception
                report.Message = "解析模组信息失败：" & ex.Message
                Return report
            End Try

            If planned.Count = 0 Then
                report.Message = If(String.IsNullOrEmpty(report.Message), "没有可安装的文件", report.Message)
                Return report
            End If

            ' The plan has to reach the report before the download loop: callers
            ' read Items to show what was installed, and an empty Items list on a
            ' successful install reads as "nothing happened" even though the jars
            ' are on disk.
            report.Items.AddRange(planned)

            ' Download. Each item goes to modsDir under its published filename;
            ' the filename is what the loader reports in errors, so it must not
            ' be rewritten to something tidier.
            Dim index = 0
            Dim lastReported = -1.0
            For Each item In planned
                cancellation.ThrowIfCancellationRequested()
                index += 1

                Dim target = System.IO.Path.Combine(modsDir, item.Filename)
                item.TargetPath = target

                Dim dlItem As New DownloadItem(item.Url, target) With {
                    .ExpectedSha1 = item.Sha1,
                    .SizeHint = item.Size,
                    .SourceChainKey = "modrinth",
                    .SkipIfExists = True
                }

                Dim overall = If(planned.Count = 0, 0.0, (index - 1) * 100.0 / planned.Count)
                Dim result = _downloader.Download(dlItem, cancellation,
                    Sub(pct, msg)
                        If onProgress Is Nothing Then Return
                        ' The downloader reports every chunk it writes. Passing
                        ' that straight through buries the log under hundreds of
                        ' lines per file; a whole-percent step is enough for a
                        ' progress bar.
                        Dim scaled = overall + pct / planned.Count
                        Dim rounded = Math.Floor(scaled)
                        If Math.Abs(rounded - lastReported) < 1.0 Then Return
                        lastReported = rounded
                        onProgress(Math.Min(100, scaled), item.Filename & " " & msg)
                    End Sub)

                If result.Success Then
                    If result.UsedSource = DownloadResult.SourceExisting Then
                        item.Skipped = True
                    Else
                        item.Downloaded = True
                        report.FilesWritten += 1
                        report.BytesWritten += result.BytesDownloaded
                    End If
                Else
                    item.ErrorMessage = result.ErrorMessage
                    report.Issues.Add(New ModInstallIssue With {
                        .ProjectRef = item.ProjectRef,
                        .Reason = item.Filename & " 下载失败：" & result.ErrorMessage
                    })
                End If
            Next

            If onProgress IsNot Nothing Then onProgress(100, report.Summary())

            report.Success = report.FailedCount = 0
            report.Message = report.Summary()
            Return report
        End Function

        ''' <summary>
        ''' Walk a project and its required dependencies into a flat file list.
        ''' Depth is capped: a dependency cycle is possible in published data and
        ''' would otherwise recurse forever.
        ''' </summary>
        Private Sub Resolve(projectRef As String, explicitVersionId As String, gameVersion As String, loaderName As String,
                            cancellation As CancellationToken,
                            planned As List(Of ModInstallItem), seenProjects As HashSet(Of String),
                            seenFiles As HashSet(Of String), report As ModInstallReport, depth As Integer)

            If depth > 8 Then
                report.Issues.Add(New ModInstallIssue With {
                    .ProjectRef = projectRef,
                    .Reason = "依赖层级过深，已停止解析"
                })
                Return
            End If

            cancellation.ThrowIfCancellationRequested()

            ' Track by project so two mods needing the same library install it once.
            Dim projectKey = projectRef.Trim()
            If seenProjects.Contains(projectKey) Then Return
            seenProjects.Add(projectKey)

            Dim version As ModVersion = Nothing
            If Not String.IsNullOrEmpty(explicitVersionId) Then
                version = _client.GetVersion(explicitVersionId, cancellation)
                ' An explicit version that does not match the instance is a
                ' caller mistake, not something to silently substitute.
                If version IsNot Nothing AndAlso Not IsCompatible(version, gameVersion, loaderName) Then
                    report.Issues.Add(New ModInstallIssue With {
                        .ProjectRef = projectRef,
                        .Reason = "指定版本 " & version.VersionNumber & " 不适用于 " & gameVersion & "/" & loaderName,
                        .IsBlocking = True
                    })
                    Return
                End If
            End If

            If version Is Nothing Then
                Dim candidates = _client.GetVersions(projectRef, gameVersion, loaderName, cancellation)
                version = PickVersion(candidates, gameVersion, loaderName)
            End If

            If version Is Nothing Then
                report.Issues.Add(New ModInstallIssue With {
                    .ProjectRef = projectRef,
                    .Reason = "没有适用于 " & gameVersion & If(loaderName = "", "", "/" & loaderName) & " 的版本",
                    .IsBlocking = True
                })
                If report.Message = "" Then
                    report.Message = projectRef & " 没有适用于 " & gameVersion &
                                     If(loaderName = "", "", "/" & loaderName) & " 的版本"
                End If
                Return
            End If

            Dim file = version.PrimaryFile()
            If file Is Nothing OrElse String.IsNullOrEmpty(file.Url) Then
                report.Issues.Add(New ModInstallIssue With {
                    .ProjectRef = projectRef,
                    .Reason = "版本 " & version.VersionNumber & " 没有可下载文件"
                })
                Return
            End If

            If Not seenFiles.Contains(file.Filename) Then
                seenFiles.Add(file.Filename)
                planned.Add(New ModInstallItem With {
                    .ProjectRef = projectRef,
                    .ProjectTitle = projectRef,
                    .VersionNumber = version.VersionNumber,
                    .VersionId = version.Id,
                    .Filename = file.Filename,
                    .Url = file.Url,
                    .Sha1 = file.Sha1,
                    .Size = file.Size
                })
            End If

            For Each dep In version.Dependencies
                Select Case dep.Kind
                    Case ModDependencyKind.RequiredDep
                        Dim depRef = If(dep.ProjectId, dep.VersionId)
                        If String.IsNullOrEmpty(depRef) Then Continue For
                        ' A pinned dependency version is honoured; otherwise the
                        ' newest compatible one is chosen.
                        Resolve(depRef, dep.VersionId, gameVersion, loaderName, cancellation,
                                planned, seenProjects, seenFiles, report, depth + 1)
                    Case ModDependencyKind.OptionalDep
                        report.Issues.Add(New ModInstallIssue With {
                            .ProjectRef = projectRef,
                            .Reason = "可选依赖 " & If(dep.ProjectId, dep.VersionId) & " 未自动安装"
                        })
                    Case ModDependencyKind.Incompatible
                        report.Issues.Add(New ModInstallIssue With {
                            .ProjectRef = projectRef,
                            .Reason = "与 " & If(dep.ProjectId, dep.VersionId) & " 不兼容",
                            .IsBlocking = True
                        })
                End Select
            Next
        End Sub

        ''' <summary>
        ''' Newest version that actually matches the instance. The API already
        ''' filters, but a project may return versions whose loader list uses a
        ''' different spelling, so the same check runs again locally.
        ''' </summary>
        Private Shared Function PickVersion(candidates As List(Of ModVersion), gameVersion As String,
                                            loaderName As String) As ModVersion
            If candidates Is Nothing OrElse candidates.Count = 0 Then Return Nothing

            ' Prefer releases, then betas, then alphas. Stability first is what a
            ' launcher should default to; the caller can pin a version otherwise.
            Dim best As ModVersion = Nothing
            Dim bestRank = Integer.MaxValue

            For Each v In candidates
                If Not IsCompatible(v, gameVersion, loaderName) Then Continue For
                Dim rank = VersionRank(v.VersionType)
                If rank < bestRank Then
                    bestRank = rank
                    best = v
                End If
            Next

            Return best
        End Function

        Private Shared Function VersionRank(versionType As String) As Integer
            Select Case If(versionType, "").Trim().ToLowerInvariant()
                Case "release"
                    Return 0
                Case "beta"
                    Return 1
                Case "alpha"
                    Return 2
                Case Else
                    Return 3
            End Select
        End Function

        Private Shared Function IsCompatible(v As ModVersion, gameVersion As String, loaderName As String) As Boolean
            If v Is Nothing Then Return False

            If Not String.IsNullOrWhiteSpace(gameVersion) Then
                Dim found = False
                For Each gv In v.GameVersions
                    If String.Equals(gv, gameVersion.Trim(), StringComparison.OrdinalIgnoreCase) Then
                        found = True
                        Exit For
                    End If
                Next
                If Not found Then Return False
            End If

            Dim slug = ModrinthClient.LoaderSlug(loaderName)
            If slug <> "" Then
                Dim found = False
                For Each l In v.Loaders
                    If String.Equals(l, slug, StringComparison.OrdinalIgnoreCase) Then
                        found = True
                        Exit For
                    End If
                Next
                If Not found Then Return False
            End If

            Return True
        End Function

    End Class

End Namespace
