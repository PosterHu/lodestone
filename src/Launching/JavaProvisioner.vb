Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Security.Cryptography
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Launching

    ''' <summary>One downloadable runtime published by Adoptium.</summary>
    Public Class JavaDownloadInfo

        Public Property Major As Integer = 0
        Public Property ReleaseName As String = ""
        Public Property Url As String = ""
        Public Property Sha256 As String = ""
        Public Property Size As Long = -1
        Public Property ImageType As String = "jre"

        Public Overrides Function ToString() As String
            Return "Java " & Major & " (" & ReleaseName & ", " & Downloader.FormatBytes(Size) & ")"
        End Function

    End Class

    ''' <summary>
    ''' Gets a Java runtime onto the machine when none installed satisfies the
    ''' version being launched.
    '''
    ''' Discover() only finds what is already there. A box with Java 25 and a
    ''' 1.21.1 instance needs 21, and telling the user "install Java 21" is the
    ''' whole job this class removes: it asks Adoptium for the smallest JRE that
    ''' satisfies the requirement, verifies Adoptium's SHA-256 and unpacks it
    ''' under the launcher's own runtime folder.
    '''
    ''' The runtime lives inside the game root rather than in Program Files, so
    ''' it needs no elevation and survives a launcher reinstall. It is also what
    ''' JavaLocator.Discover(mcRoot) already scans, so the next launch finds it
    ''' without any extra bookkeeping.
    ''' </summary>
    Public Class JavaProvisioner

        Private Const AdoptiumApi As String = "https://api.adoptium.net/v3/assets/feature_releases/"

        Private ReadOnly _downloader As Downloader
        Private ReadOnly _mirrors As New List(Of String)

        Public Sub New(Optional downloader As Downloader = Nothing)
            _downloader = If(downloader, New Downloader())
            RuntimeRoot = Path.Combine(Path.GetTempPath(), "lodestone_runtime")
            Architecture = "x64"
            OsName = "windows"
            ImageType = "jre"

            ' Adoptium publishes from GitHub, which is where a Chinese network
            ' stalls: the 46 MB JRE took minutes and dropped mid-transfer. Both
            ' mirrors below were checked to serve the byte-identical archive
            ' (same length, same SHA-256), so a switch costs nothing but time.
            ' USTC answers 403 and Aliyun/NJU have no Adoptium tree at all, so
            ' they are deliberately absent rather than merely unverified.
            _mirrors.Add("https://mirrors.tuna.tsinghua.edu.cn/Adoptium/{major}/{type}/{arch}/{os}/{file}")
            _mirrors.Add("https://mirrors.huaweicloud.com/adoptium/{major}/{type}/{arch}/{os}/{file}")
        End Sub

        ''' <summary>Where unpacked runtimes go; typically &lt;gameRoot&gt;\runtime.</summary>
        Public Property RuntimeRoot As String

        ''' <summary>Adoptium architecture token: x64, x86, aarch64.</summary>
        Public Property Architecture As String

        ''' <summary>Adoptium OS token: windows, linux, mac.</summary>
        Public Property OsName As String

        ''' <summary>"jre" is enough to run the game; "jdk" is only needed to compile.</summary>
        Public Property ImageType As String

        ''' <summary>
        ''' Fallback URL templates tried after the official link. Placeholders:
        ''' {major} {type} {arch} {os} {file}. Clearing this list restores
        ''' official-only behaviour, which is what offline tests want.
        ''' </summary>
        Public ReadOnly Property Mirrors As IList(Of String)
            Get
                Return _mirrors
            End Get
        End Property

        ''' <summary>
        ''' Official link first, then each mirror. A mirror only gets a chance
        ''' when its template resolves to a real address for this release, and
        ''' every candidate is verified against Adoptium's own SHA-256, so a
        ''' mirror that serves anything else is rejected rather than trusted.
        ''' </summary>
        Public Function CandidateUrls(info As JavaDownloadInfo) As List(Of String)
            Dim list As New List(Of String)
            If info Is Nothing Then Return list
            If String.IsNullOrWhiteSpace(info.Url) Then Return list

            list.Add(info.Url)

            Dim fileName = ""
            Try
                fileName = Path.GetFileName(New Uri(info.Url).AbsolutePath)
            Catch
            End Try
            If String.IsNullOrEmpty(fileName) Then Return list

            For Each template In _mirrors
                If String.IsNullOrWhiteSpace(template) Then Continue For
                Dim url = template.Replace("{major}", info.Major.ToString()) _
                                  .Replace("{type}", info.ImageType) _
                                  .Replace("{arch}", Architecture) _
                                  .Replace("{os}", OsName) _
                                  .Replace("{file}", fileName)
                If url.StartsWith("http", StringComparison.OrdinalIgnoreCase) AndAlso Not list.Contains(url) Then
                    list.Add(url)
                End If
            Next

            Return list
        End Function

        ''' <summary>Folder for a given major version.</summary>
        Public Function TargetDirectory(major As Integer) As String
            Return Path.Combine(RuntimeRoot, "java-" & major)
        End Function

        ''' <summary>
        ''' Ask Adoptium for the newest GA build of one major version. Returns
        ''' Nothing when the network is unreachable or that major has no build.
        ''' </summary>
        Public Function FindDownload(major As Integer) As JavaDownloadInfo
            If major <= 0 Then Return Nothing

            Dim url = AdoptiumApi & major & "/ga?architecture=" & Architecture &
                      "&image_type=" & ImageType & "&os=" & OsName &
                      "&vendor=eclipse&page_size=1&sort_order=DESC"

            Dim body = HttpText.TryGet(url)
            If String.IsNullOrEmpty(body) Then Return Nothing

            Try
                Dim list = JsonAccess.Arr(Json.Parse(body))
                If list Is Nothing OrElse list.Count = 0 Then Return Nothing

                Dim entry = JsonAccess.Obj(list(0))
                If entry Is Nothing Then Return Nothing

                Dim binaries = JsonAccess.ArrPath(entry, "binaries")
                If binaries Is Nothing OrElse binaries.Count = 0 Then Return Nothing

                ' One release can carry installer, jre and jdk packages; take the
                ' archive package, not the .msi, because unpacking a zip needs no
                ' elevation and no user interaction.
                For Each b In binaries
                    Dim pkg = JsonAccess.Obj(JsonAccess.Path(b, "package"))
                    If pkg Is Nothing Then Continue For
                    Dim link = JsonAccess.StrPath(pkg, "link")
                    If Not link.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) Then Continue For

                    Dim info As New JavaDownloadInfo With {
                        .Major = major,
                        .ReleaseName = JsonAccess.StrPath(entry, "release_name"),
                        .Url = link,
                        .Sha256 = JsonAccess.StrPath(pkg, "checksum"),
                        .Size = CLng(JsonAccess.Num(JsonAccess.Path(pkg, "size"), -1)),
                        .ImageType = ImageType
                    }
                    If String.IsNullOrEmpty(info.ReleaseName) Then info.ReleaseName = Path.GetFileNameWithoutExtension(link)
                    Return info
                Next
            Catch
            End Try

            Return Nothing
        End Function

        ''' <summary>
        ''' A runtime for this major, downloading one only when nothing installed
        ''' already satisfies it. Returns Nothing when neither works.
        ''' </summary>
        Public Function Ensure(major As Integer, cancellation As CancellationToken,
                               Optional onProgress As Action(Of Double, String) = Nothing) As JavaRuntime

            If major <= 0 Then Return Nothing

            ' Already unpacked by an earlier run: reuse instead of re-downloading.
            Dim existing = JavaLocator.ReadMajorFromHome(TargetDirectory(major))
            If existing = major Then
                Dim rt As New JavaRuntime(TargetDirectory(major), major, Architecture, "Temurin")
                If rt.IsUsable() Then
                    Notify(onProgress, 100, "已有 Java " & major & "：" & rt.Path)
                    Return rt
                End If
            End If

            Dim info = FindDownload(major)
            If info Is Nothing Then Return Nothing

            Notify(onProgress, 5, "获取 " & info.ToString())
            Directory.CreateDirectory(RuntimeRoot)

            Dim zipPath = Path.Combine(RuntimeRoot, "java-" & major & "-download.zip")
            Dim candidates = CandidateUrls(info)
            Dim errors As New List(Of String)
            Dim got As Boolean = False

            For Each url In candidates
                cancellation.ThrowIfCancellationRequested()

                Dim label = SourceLabel(url)
                Dim item As New DownloadItem(url, zipPath) With {.SizeHint = info.Size, .SkipIfExists = False}
                Notify(onProgress, 5, "下载 " & info.ToString() & " ← " & label)

                Dim result = _downloader.Download(item, cancellation,
                    Sub(pct, msg) Notify(onProgress, 5 + pct * 0.7, msg))

                If Not result.Success Then
                    errors.Add(label & ": " & result.ErrorMessage)
                    ' A partial file from a failed host would otherwise be
                    ' resumed by the next candidate; drop it so the next mirror
                    ' starts from a known state instead of inheriting garbage.
                    DiscardPartial(zipPath)
                    Continue For
                End If

                ' Adoptium publishes a SHA-256 for every package, and the
                ' downloader only checks SHA-1. Verify here so a truncated,
                ' substituted or stale mirror archive never gets unpacked into
                ' the runtime folder. This is also what makes the mirror list
                ' safe: a mirror is trusted only when its bytes are Adoptium's.
                If Not String.IsNullOrWhiteSpace(info.Sha256) Then
                    Dim actual = ComputeSha256(zipPath)
                    If Not String.Equals(actual, info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase) Then
                        errors.Add(label & ": SHA-256 不符")
                        DiscardPartial(zipPath)
                        Try
                            File.Delete(zipPath)
                        Catch
                        End Try
                        Continue For
                    End If
                End If

                got = True
                Exit For
            Next

            If Not got Then
                Notify(onProgress, 100, "下载 Java 失败：" & String.Join(" | ", errors))
                Return Nothing
            End If

            Notify(onProgress, 80, "解压 Java " & major)
            Dim home As String
            Try
                home = ExtractRuntime(zipPath, major)
            Catch ex As Exception
                Notify(onProgress, 100, "解压 Java 失败：" & ex.Message)
                Return Nothing
            End Try

            Try
                File.Delete(zipPath)
            Catch
            End Try

            If String.IsNullOrEmpty(home) Then Return Nothing

            Dim runtime As New JavaRuntime(home, major, Architecture, "Temurin")
            If Not runtime.IsUsable() Then Return Nothing

            Notify(onProgress, 100, "Java " & major & " 就绪：" & home)
            Return runtime
        End Function

        ''' <summary>
        ''' Unpack into TargetDirectory(major). Adoptium archives wrap everything
        ''' in one top-level folder, so that folder becomes the java home.
        ''' </summary>
        Private Function ExtractRuntime(zipPath As String, major As Integer) As String
            Dim staging = Path.Combine(RuntimeRoot, "staging-" & major & "-" & Guid.NewGuid().ToString("N").Substring(0, 6))
            Directory.CreateDirectory(staging)

            Try
                ZipFile.ExtractToDirectory(zipPath, staging)

                Dim roots = Directory.GetDirectories(staging)
                Dim home = staging
                If roots.Length = 1 AndAlso Directory.GetFiles(staging).Length = 0 Then
                    home = roots(0)
                End If

                ' The release file is what makes the version trustworthy; without
                ' it, stop rather than hand the game an unknown runtime.
                If JavaLocator.ReadMajorFromHome(home) <> major Then Return Nothing

                Dim target = TargetDirectory(major)
                If Directory.Exists(target) Then
                    Try
                        Directory.Delete(target, True)
                    Catch
                    End Try
                End If
                Directory.CreateDirectory(Path.GetDirectoryName(target))
                Directory.Move(home, target)

                ' Move() took the inner folder; the staging wrapper is now empty
                ' or holds only leftovers.
                Try
                    If Directory.Exists(staging) Then Directory.Delete(staging, True)
                Catch
                End Try

                Return target
            Finally
                Try
                    If Directory.Exists(staging) Then Directory.Delete(staging, True)
                Catch
                End Try
            End Try
        End Function

        Public Shared Function ComputeSha256(filePath As String) As String
            Using sha As SHA256 = SHA256.Create()
                Using fs = File.OpenRead(filePath)
                    Dim hash = sha.ComputeHash(fs)
                    Dim sb As New StringBuilder(hash.Length * 2)
                    For Each b In hash
                        sb.Append(b.ToString("x2"))
                    Next
                    Return sb.ToString()
                End Using
            End Using
        End Function

        ''' <summary>
        ''' Short, human-readable name for a candidate URL, so a failure message
        ''' says which host gave up instead of printing the whole URL twice.
        ''' </summary>
        Private Shared Function SourceLabel(url As String) As String
            Try
                Dim host = New Uri(url).Host
                If host.EndsWith("tuna.tsinghua.edu.cn", StringComparison.OrdinalIgnoreCase) Then Return "清华镜像"
                If host.EndsWith("huaweicloud.com", StringComparison.OrdinalIgnoreCase) Then Return "华为云镜像"
                If host.EndsWith("github.com", StringComparison.OrdinalIgnoreCase) OrElse
                   host.EndsWith("githubusercontent.com", StringComparison.OrdinalIgnoreCase) Then Return "GitHub 官方"
                Return host
            Catch
                Return url
            End Try
        End Function

        ''' <summary>Remove a leftover sidecar so the next candidate starts clean.</summary>
        Private Shared Sub DiscardPartial(filePath As String)
            Try
                If File.Exists(filePath & ".part") Then File.Delete(filePath & ".part")
            Catch
            End Try
        End Sub

        Private Shared Sub Notify(onProgress As Action(Of Double, String), pct As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(Math.Max(0, Math.Min(100, pct)), message)
        End Sub

    End Class

End Namespace
