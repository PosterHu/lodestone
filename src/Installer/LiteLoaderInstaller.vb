Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Versioning

Namespace Installer

    ''' <summary>
    ''' One installable LiteLoader build, mirroring the shape of the official
    ''' versions.json entry (https://dl.liteloader.com/versions/versions.json).
    ''' </summary>
    Public Class LiteLoaderBuild
        Public Property MinecraftVersion As String = ""
        Public Property LoaderVersion As String = ""
        Public Property TweakClass As String = ""
        Public Property IsSnapshot As Boolean = False
        Public Property ReleaseTime As String = ""
        Public Property LibrariesJson As String = ""
    End Class

    ''' <summary>
    ''' LiteLoader installs without running anything: its versions.json already
    ''' carries the tweak class and libraries, so the launcher only composes a
    ''' version JSON that inherits from vanilla.
    ''' </summary>
    Public Class LiteLoaderInstaller

        Private Const OfficialVersions As String = "https://dl.liteloader.com/versions/versions.json"
        Private Const BmclVersions As String =
            "https://bmclapi2.bangbang93.com/maven/com/mumfrey/liteloader/versions.json"

        Private ReadOnly _layout As GameLayout

        Public Sub New(layout As GameLayout)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
        End Sub

        ''' <summary>
        ''' Builds list for every Minecraft version LiteLoader supports. Old
        ''' versions (1.5/1.6) are skipped: they need a legacy installer jar
        ''' rather than a JSON overlay, and no modern launcher ships them.
        ''' </summary>
        Public Function GetBuilds(Optional cancellation As CancellationToken = Nothing) As List(Of LiteLoaderBuild)
            Dim result As New List(Of LiteLoaderBuild)

            Dim body = HttpText.TryGet({OfficialVersions, BmclVersions}, cancellation)
            If String.IsNullOrEmpty(body) Then Return result

            Dim root As Object
            Try
                root = Json.Parse(body)
            Catch
                Return result
            End Try

            Dim versions = JsonAccess.Obj(JsonAccess.Path(root, "versions"))
            If versions Is Nothing Then Return result

            For Each pair In versions
                Dim mcVersion = pair.Key
                If mcVersion.StartsWith("1.6", StringComparison.Ordinal) OrElse
                   mcVersion.StartsWith("1.5", StringComparison.Ordinal) Then Continue For

                ' artefacts holds releases, snapshots holds betas; prefer releases.
                Dim holder = JsonAccess.Obj(pair.Value)
                If holder Is Nothing Then Continue For

                Dim container = JsonAccess.Obj(JsonAccess.Path(holder, "artefacts"))
                If container Is Nothing Then container = JsonAccess.Obj(JsonAccess.Path(holder, "snapshots"))
                If container Is Nothing Then Continue For

                Dim entry = JsonAccess.Obj(JsonAccess.Path(container, "com.mumfrey:liteloader", "latest"))
                If entry Is Nothing Then Continue For

                Dim libsNode = JsonAccess.Path(entry, "libraries")
                Dim build As New LiteLoaderBuild With {
                    .MinecraftVersion = mcVersion,
                    .LoaderVersion = JsonAccess.StrPath(entry, "version"),
                    .TweakClass = JsonAccess.StrPath(entry, "tweakClass"),
                    .IsSnapshot = JsonAccess.StrPath(entry, "stream").ToLowerInvariant() = "snapshot",
                    .ReleaseTime = JsonAccess.StrPath(entry, "timestamp"),
                    .LibrariesJson = If(libsNode Is Nothing, "", JsonAccess.Serialize(libsNode))
                }

                If String.IsNullOrEmpty(build.LoaderVersion) Then Continue For
                result.Add(build)
            Next

            result.Sort(Function(a, b) String.CompareOrdinal(a.MinecraftVersion, b.MinecraftVersion))
            Return result
        End Function

        ''' <summary>Builds for one Minecraft version, newest first.</summary>
        Public Function GetBuildsFor(mcVersion As String,
                                     Optional cancellation As CancellationToken = Nothing) As List(Of LiteLoaderBuild)
            Dim all = GetBuilds(cancellation)
            Dim filtered As New List(Of LiteLoaderBuild)
            For Each b In all
                If String.Equals(b.MinecraftVersion, mcVersion, StringComparison.OrdinalIgnoreCase) Then filtered.Add(b)
            Next
            Return filtered
        End Function

        ''' <summary>
        ''' Writes versions/&lt;mc&gt;-LiteLoader/&lt;mc&gt;-LiteLoader.json. No jar, no
        ''' process: LiteLoader runs through launchwrapper off the vanilla jar.
        ''' </summary>
        Public Function Install(build As LiteLoaderBuild) As LoaderInstallReport
            If build Is Nothing Then Throw New ArgumentNullException(NameOf(build))

            Dim report As New LoaderInstallReport With {
                .Kind = LoaderKind.LiteLoader,
                .MinecraftVersion = build.MinecraftVersion,
                .LoaderVersion = build.LoaderVersion
            }

            If Not File.Exists(_layout.VersionJsonPath(build.MinecraftVersion)) Then
                report.Message = "请先安装原版 " & build.MinecraftVersion
                report.FailedItems.Add("缺少原版版本 JSON：" & _layout.VersionJsonPath(build.MinecraftVersion))
                Return report
            End If

            Dim vanilla = TryReadJson(_layout.VersionJsonPath(build.MinecraftVersion))
            If vanilla Is Nothing Then
                report.Message = "原版版本 JSON 无法解析"
                report.FailedItems.Add(_layout.VersionJsonPath(build.MinecraftVersion))
                Return report
            End If

            Dim versionId = build.MinecraftVersion & "-LiteLoader"
            Dim targetJson = _layout.VersionJsonPath(versionId)

            Try
                Directory.CreateDirectory(_layout.VersionDir(versionId))

                Dim sb As New StringBuilder()
                sb.Append("{")
                AppendString(sb, "id", versionId, True)
                AppendString(sb, "inheritsFrom", build.MinecraftVersion, False)
                AppendString(sb, "jar", build.MinecraftVersion, False)
                AppendString(sb, "mainClass", "net.minecraft.launchwrapper.Launch", False)
                AppendString(sb, "type", "release", False)
                sb.Append(",""minimumLauncherVersion"":18")

                ' Game arguments: the tweak class is what makes LiteLoader load.
                Dim tweak = If(String.IsNullOrEmpty(build.TweakClass),
                               "com.mumfrey.liteloader.launch.LiteLoaderTweaker",
                               build.TweakClass)
                sb.Append(",""arguments"":{""game"":[""--tweakClass"",""")
                sb.Append(EscapeJson(tweak))
                sb.Append("""]}")

                ' Libraries come straight from versions.json, plus the loader
                ' artifact itself, appended explicitly.
                sb.Append(",""libraries"":")
                sb.Append(BuildLibraries(build))

                sb.Append("}")

                File.WriteAllText(targetJson, sb.ToString(), New UTF8Encoding(False))

                report.Success = True
                report.VersionId = versionId
                report.VersionJsonPath = targetJson
                report.Message = "LiteLoader " & build.LoaderVersion & " 安装完成：" & versionId
            Catch ex As Exception
                report.Message = "写入版本 JSON 失败：" & ex.Message
                report.FailedItems.Add(ex.ToString())
            End Try

            Return report
        End Function

        ''' <summary>Re-serialise the upstream libraries and add the loader entry.</summary>
        Private Function BuildLibraries(build As LiteLoaderBuild) As String
            Dim items As New List(Of String)

            If Not String.IsNullOrEmpty(build.LibrariesJson) Then
                Dim parsed As Object = Nothing
                Try
                    parsed = Json.Parse(build.LibrariesJson)
                Catch
                    parsed = Nothing
                End Try

                Dim list = JsonAccess.Arr(parsed)
                If list IsNot Nothing Then
                    For Each node In list
                        Dim text = JsonAccess.Serialize(node)
                        If Not String.IsNullOrEmpty(text) Then items.Add(text)
                    Next
                End If
            End If

            ' The liteloader maven carries the loader artifact itself.
            items.Add("{""name"":""com.mumfrey:liteloader:" & EscapeJson(build.LoaderVersion) &
                      """,""url"":""https://dl.liteloader.com/versions/""}")

            Return "[" & String.Join(",", items.ToArray()) & "]"
        End Function

        Private Shared Function TryReadJson(path As String) As Object
            Try
                If Not File.Exists(path) Then Return Nothing
                Return Json.Parse(File.ReadAllText(path))
            Catch
                Return Nothing
            End Try
        End Function

        Private Shared Sub AppendString(sb As StringBuilder, key As String, value As String, first As Boolean)
            If Not first Then sb.Append(",")
            sb.Append("""" & EscapeJson(key) & """:""" & EscapeJson(value) & """")
        End Sub

        Private Shared Function EscapeJson(value As String) As String
            If value Is Nothing Then Return ""
            Dim sb As New StringBuilder(value.Length + 8)
            For Each ch In value
                Select Case ch
                    Case """"c
                        sb.Append("\""")
                    Case "\"c
                        sb.Append("\\")
                    Case Convert.ToChar(10)
                        sb.Append("\n")
                    Case Convert.ToChar(13)
                        sb.Append("\r")
                    Case Convert.ToChar(9)
                        sb.Append("\t")
                    Case Else
                        sb.Append(ch)
                End Select
            Next
            Return sb.ToString()
        End Function

    End Class

End Namespace
