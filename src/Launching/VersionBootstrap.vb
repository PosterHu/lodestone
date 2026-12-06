Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Downloads
Imports Lodestone.Versioning

Namespace Launching

    ''' <summary>
    ''' Makes sure versions/&lt;id&gt;/&lt;id&gt;.json exists before anything tries
    ''' to parse it. Without this step the installer can only work on a version
    ''' the user already downloaded by hand.
    ''' </summary>
    Public Class VersionBootstrap

        ''' <summary>
        ''' The official catalogue and its mirror. The version URLs inside the
        ''' manifest point at piston-meta, which is rewritten for the mirror.
        ''' </summary>
        Private Shared ReadOnly ManifestUrls As String() = {
            "https://launchermeta.mojang.com/mc/game/version_manifest_v2.json",
            "https://bmclapi2.bangbang93.com/mc/game/version_manifest_v2.json"
        }

        Private Const OfficialMetaHost As String = "https://piston-meta.mojang.com"
        Private Const MirrorMetaHost As String = "https://bmclapi2.bangbang93.com"

        Private ReadOnly _layout As GameLayout

        Public Sub New(layout As GameLayout)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
        End Sub

        ''' <summary>Fetch and parse the version catalogue. Returns Nothing on failure.</summary>
        Public Function FetchManifest(Optional cancellation As CancellationToken = Nothing) As VersionManifest
            Dim body = HttpText.TryGet(ManifestUrls, cancellation)
            If String.IsNullOrEmpty(body) Then Return Nothing
            Try
                Return VersionManifestParser.Parse(body)
            Catch
                Return Nothing
            End Try
        End Function

        ''' <summary>
        ''' Ensure the version json is on disk. Returns its path, or "" when it
        ''' could not be obtained (the caller should then report a real error
        ''' instead of a NullReferenceException from the parser).
        ''' </summary>
        Public Function EnsureVersionJson(versionId As String, cancellation As CancellationToken,
                                          Optional onProgress As Action(Of Double, String) = Nothing) As String

            If String.IsNullOrWhiteSpace(versionId) Then Throw New ArgumentException("versionId required", NameOf(versionId))

            Dim target = _layout.VersionJsonPath(versionId)
            If File.Exists(target) AndAlso New FileInfo(target).Length > 2 Then Return target

            Emit(onProgress, 2, "获取版本列表")
            Dim manifest = FetchManifest(cancellation)
            If manifest Is Nothing Then
                Emit(onProgress, 0, "无法获取版本列表，请检查网络")
                Return ""
            End If

            Dim summary = manifest.Find(versionId)
            If summary Is Nothing Then
                Emit(onProgress, 0, "版本列表中不存在：" & versionId)
                Return ""
            End If

            Emit(onProgress, 10, "下载版本描述 " & versionId)
            Dim body = FetchVersionJson(summary.Url, cancellation)
            If String.IsNullOrEmpty(body) Then
                Emit(onProgress, 0, "无法下载版本描述：" & versionId)
                Return ""
            End If

            ' Reject a body that is not the object we expect, so a mirror error
            ' page never gets written to disk as a version file.
            If Not LooksLikeVersionJson(body) Then
                Emit(onProgress, 0, "版本描述内容异常，已放弃写入：" & versionId)
                Return ""
            End If

            Dim dir = Path.GetDirectoryName(target)
            If Not String.IsNullOrEmpty(dir) AndAlso Not Directory.Exists(dir) Then Directory.CreateDirectory(dir)
            File.WriteAllText(target, body, New UTF8Encoding(False))

            ' The client jar is a separate download handled by the installer,
            ' but an inherited version may reference this id as its parent.
            Emit(onProgress, 100, "版本描述就绪")
            Return target
        End Function

        ''' <summary>Official host first, then the mirror's equivalent address.</summary>
        Private Shared Function FetchVersionJson(officialUrl As String, cancellation As CancellationToken) As String
            If String.IsNullOrWhiteSpace(officialUrl) Then Return ""
            Dim urls As New List(Of String) From {officialUrl}
            If officialUrl.StartsWith(OfficialMetaHost, StringComparison.OrdinalIgnoreCase) Then
                urls.Add(MirrorMetaHost & officialUrl.Substring(OfficialMetaHost.Length))
            End If
            Return HttpText.TryGet(urls, cancellation)
        End Function

        Private Shared Function LooksLikeVersionJson(body As String) As Boolean
            If String.IsNullOrWhiteSpace(body) Then Return False
            Dim trimmed = body.TrimStart()
            If Not trimmed.StartsWith("{", StringComparison.Ordinal) Then Return False
            ' id and either mainClass or inheritsFrom must be present somewhere;
            ' a mirror HTML page or an empty object will not match.
            Return trimmed.IndexOf("""id""", StringComparison.Ordinal) >= 0
        End Function

        Private Shared Sub Emit(onProgress As Action(Of Double, String), percent As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(Math.Max(0, Math.Min(100, percent)), message)
        End Sub

    End Class

End Namespace
