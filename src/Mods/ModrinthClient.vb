Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Mods

    ''' <summary>
    ''' How a mod relates to another. Only RequiredDep is followed automatically;
    ''' the rest are reported so the user can decide.
    '''
    ''' The members carry a "Dep" suffix because Required and Optional are VB
    ''' reserved words and cannot name an enum member (BC30185).
    ''' </summary>
    Public Enum ModDependencyKind
        Unknown = 0
        RequiredDep = 1
        OptionalDep = 2
        Incompatible = 3
        Embedded = 4
    End Enum

    Public Class ModDependency
        Public Property ProjectId As String = ""
        Public Property VersionId As String = ""
        Public Property Kind As ModDependencyKind = ModDependencyKind.Unknown

        ''' <summary>Raw string from the API, kept for reporting.</summary>
        Public Property KindName As String = ""
    End Class

    Public Class ModFile
        Public Property FileId As String = ""
        Public Property Url As String = ""
        Public Property Filename As String = ""
        Public Property Sha1 As String = ""
        Public Property Sha512 As String = ""
        Public Property Size As Long = -1
        Public Property IsPrimary As Boolean = False
    End Class

    Public Class ModVersion
        Public Property Id As String = ""
        Public Property ProjectId As String = ""
        Public Property Name As String = ""
        Public Property VersionNumber As String = ""
        ''' <summary>release, beta or alpha as published.</summary>
        Public Property VersionType As String = ""
        Public Property DatePublished As String = ""
        Public Property Downloads As Long = 0
        Public Property GameVersions As New List(Of String)
        Public Property Loaders As New List(Of String)
        Public Property Files As New List(Of ModFile)
        Public Property Dependencies As New List(Of ModDependency)

        ''' <summary>
        ''' The file the author marked primary, else the first one. A version can
        ''' carry several files (sources jar, dev jar); picking blindly would
        ''' install the wrong artifact.
        ''' </summary>
        Public Function PrimaryFile() As ModFile
            For Each f In Files
                If f.IsPrimary Then Return f
            Next
            If Files.Count > 0 Then Return Files(0)
            Return Nothing
        End Function
    End Class

    Public Class ModSearchHit
        Public Property ProjectId As String = ""
        Public Property Slug As String = ""
        Public Property Title As String = ""
        Public Property Description As String = ""
        Public Property Author As String = ""
        Public Property ProjectType As String = ""
        Public Property License As String = ""
        Public Property IconUrl As String = ""
        Public Property LatestVersion As String = ""
        Public Property Downloads As Long = 0
        Public Property Follows As Long = 0
        Public Property Categories As New List(Of String)
        Public Property GameVersions As New List(Of String)

        Public ReadOnly Property ProjectRef As String
            Get
                If Not String.IsNullOrEmpty(Slug) Then Return Slug
                Return ProjectId
            End Get
        End Property
    End Class

    Public Class ModSearchResult
        Public Property Hits As New List(Of ModSearchHit)
        Public Property TotalHits As Integer = 0
        Public Property Offset As Integer = 0
        Public Property ErrorMessage As String = ""

        Public ReadOnly Property Success As Boolean
            Get
                Return String.IsNullOrEmpty(ErrorMessage)
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Modrinth v2 API. Only the read endpoints a launcher needs are wrapped:
    ''' search, version listing, single version, project metadata.
    '''
    ''' Requests go through HttpText so they inherit the same retry and
    ''' timeout behaviour as every other metadata fetch here. Modrinth requires
    ''' a User-Agent that identifies the application; omitting it gets a 400.
    ''' </summary>
    Public Class ModrinthClient

        Public Const ApiBase As String = "https://api.modrinth.com/v2"

        ''' <summary>Results per search page. The API caps this at 100.</summary>
        Public Shared Property PageSize As Integer = 20

        ''' <summary>
        ''' Modrinth's loader vocabulary. Vanilla has no loader mods at all, so
        ''' it maps to "" and the filter is dropped rather than sent as a term
        ''' that would match nothing.
        ''' </summary>
        Public Shared Function LoaderSlug(loaderName As String) As String
            Dim v = If(loaderName, "").Trim().ToLowerInvariant()
            Select Case v
                Case "neoforge"
                    Return "neoforge"
                Case "forge"
                    Return "forge"
                Case "fabric"
                    Return "fabric"
                Case "quilt"
                    Return "quilt"
                Case "liteloader"
                    Return "liteloader"
                Case Else
                    Return ""
            End Select
        End Function

        ''' <summary>
        ''' Search projects. An empty query lists what the facets allow, which is
        ''' how a "browse mods for this instance" screen works.
        '''
        ''' sortIndex maps to Modrinth's `index` parameter. "downloads" gives the
        ''' popular list a browse screen wants; "relevance" is right once the
        ''' user has typed something. Passing an empty query with "downloads" is
        ''' the hot-mods listing.
        ''' </summary>
        Public Function Search(query As String, gameVersion As String, loaderName As String,
                               cancellation As CancellationToken,
                               Optional projectType As String = "mod",
                               Optional limit As Integer = -1,
                               Optional offset As Integer = 0,
                               Optional sortIndex As String = "relevance") As ModSearchResult

            Dim result As New ModSearchResult With {.Offset = offset}

            ' Not named pageSize: VB is case-insensitive, so a local of that
            ' spelling shadows the PageSize property above and the initialiser
            ' ends up referring to itself (BC30980).
            Dim take = If(limit > 0, limit, PageSize)
            If take > 100 Then take = 100

            Dim sb As New StringBuilder(ApiBase)
            sb.Append("/search?limit=").Append(take.ToString(CultureInfo.InvariantCulture))
            sb.Append("&offset=").Append(offset.ToString(CultureInfo.InvariantCulture))
            If Not String.IsNullOrWhiteSpace(query) Then
                sb.Append("&query=").Append(Uri.EscapeDataString(query.Trim()))
            End If
            Dim indexValue = If(String.IsNullOrWhiteSpace(sortIndex), "relevance", sortIndex.Trim())
            sb.Append("&index=").Append(indexValue)

            Dim facets = BuildFacets(projectType, gameVersion, loaderName)
            If facets <> "" Then sb.Append("&facets=").Append(Uri.EscapeDataString(facets))

            Dim body = HttpText.TryGet(sb.ToString(), cancellation)
            If String.IsNullOrEmpty(body) Then
                result.ErrorMessage = "Modrinth 搜索无响应（网络或接口不可达）"
                Return result
            End If

            Dim node = Json.Parse(body)
            If node Is Nothing Then
                result.ErrorMessage = "Modrinth 返回的搜索内容无法解析"
                Return result
            End If

            result.TotalHits = CInt(JsonAccess.Num(JsonAccess.Path(node, "total_hits")))
            Dim hits = JsonAccess.ArrPath(node, "hits")
            If hits Is Nothing Then Return result

            For Each item In hits
                result.Hits.Add(ReadHit(item))
            Next
            Return result
        End Function

        Private Shared Function BuildFacets(projectType As String, gameVersion As String, loaderName As String) As String
            ' Facets are AND-ed groups of OR-ed terms. Sending them as a JSON
            ' array keeps the structure explicit instead of relying on the
            ' separator conventions of the older query syntax.
            Dim groups As New List(Of Object)

            If Not String.IsNullOrWhiteSpace(projectType) Then
                Dim g As New List(Of Object)
                g.Add("project_type:" & projectType.Trim().ToLowerInvariant())
                groups.Add(g)
            End If

            If Not String.IsNullOrWhiteSpace(gameVersion) Then
                Dim g As New List(Of Object)
                g.Add("versions:" & gameVersion.Trim())
                groups.Add(g)
            End If

            Dim slug = LoaderSlug(loaderName)
            If slug <> "" Then
                Dim g As New List(Of Object)
                g.Add("categories:" & slug)
                groups.Add(g)
            End If

            If groups.Count = 0 Then Return ""
            Return JsonAccess.Serialize(groups)
        End Function

        Private Shared Function ReadHit(item As Object) As ModSearchHit
            Dim hit As New ModSearchHit()
            hit.ProjectId = JsonAccess.StrPath(item, "project_id")
            hit.Slug = JsonAccess.StrPath(item, "slug")
            hit.Title = JsonAccess.StrPath(item, "title")
            hit.Description = JsonAccess.StrPath(item, "description")
            hit.Author = JsonAccess.StrPath(item, "author")
            hit.ProjectType = JsonAccess.StrPath(item, "project_type")
            hit.License = JsonAccess.StrPath(item, "license")
            hit.IconUrl = JsonAccess.StrPath(item, "icon_url")
            hit.LatestVersion = JsonAccess.StrPath(item, "latest_version")
            hit.Downloads = CLng(JsonAccess.Num(JsonAccess.Path(item, "downloads")))
            hit.Follows = CLng(JsonAccess.Num(JsonAccess.Path(item, "follows")))
            ReadStringList(JsonAccess.ArrPath(item, "display_categories"), hit.Categories)
            ReadStringList(JsonAccess.ArrPath(item, "versions"), hit.GameVersions)
            Return hit
        End Function

        Private Shared Sub ReadStringList(node As List(Of Object), target As List(Of String))
            If node Is Nothing Then Return
            For Each entry In node
                Dim s = JsonAccess.Str(entry)
                If Not String.IsNullOrEmpty(s) Then target.Add(s)
            Next
        End Sub

        ''' <summary>
        ''' Versions of one project, newest first. Filtering here rather than in
        ''' the caller matters: a project usually carries versions for many game
        ''' versions and loaders, and picking the newest unfiltered one installs
        ''' a jar the instance cannot load.
        ''' </summary>
        Public Function GetVersions(slugOrId As String, gameVersion As String, loaderName As String,
                                    cancellation As CancellationToken) As List(Of ModVersion)
            Dim got = TryGetVersions(slugOrId, gameVersion, loaderName, cancellation)
            If got Is Nothing Then Return New List(Of ModVersion)()
            Return got
        End Function

        ''' <summary>
        ''' Same as GetVersions, but returns Nothing when the API could not be read
        ''' (network failure, non-200, malformed body) instead of an empty list.
        ''' The UI must not tell the user "no versions" for a fetch that never
        ''' reached Modrinth; an empty list here means the project really has none.
        ''' </summary>
        Public Function TryGetVersions(slugOrId As String, gameVersion As String, loaderName As String,
                                       cancellation As CancellationToken) As List(Of ModVersion)

            If String.IsNullOrWhiteSpace(slugOrId) Then Return New List(Of ModVersion)()

            Dim sb As New StringBuilder(ApiBase)
            sb.Append("/project/").Append(Uri.EscapeDataString(slugOrId.Trim())).Append("/version")

            Dim sep = "?"c
            If Not String.IsNullOrWhiteSpace(gameVersion) Then
                sb.Append(sep).Append("game_versions=").Append(Uri.EscapeDataString(ToJsonArray(gameVersion.Trim())))
                sep = "&"c
            End If
            Dim slug = LoaderSlug(loaderName)
            If slug <> "" Then
                sb.Append(sep).Append("loaders=").Append(Uri.EscapeDataString(ToJsonArray(slug)))
            End If

            Dim body = HttpText.TryGet(sb.ToString(), cancellation)
            If String.IsNullOrEmpty(body) Then Return Nothing

            Dim node = Json.Parse(body)
            Dim arr = JsonAccess.Arr(node)
            If arr Is Nothing Then Return Nothing

            Dim out As New List(Of ModVersion)
            For Each item In arr
                Dim v = ReadVersion(item)
                If v IsNot Nothing Then out.Add(v)
            Next
            Return out
        End Function

        ''' <summary>One version by its id, or Nothing.</summary>
        Public Function GetVersion(versionId As String, cancellation As CancellationToken) As ModVersion
            If String.IsNullOrWhiteSpace(versionId) Then Return Nothing
            Dim body = HttpText.TryGet(ApiBase & "/version/" & Uri.EscapeDataString(versionId.Trim()), cancellation)
            If String.IsNullOrEmpty(body) Then Return Nothing
            Return ReadVersion(Json.Parse(body))
        End Function

        ''' <summary>Project metadata for one slug or id, or Nothing.</summary>
        Public Function GetProject(slugOrId As String, cancellation As CancellationToken) As ModSearchHit
            If String.IsNullOrWhiteSpace(slugOrId) Then Return Nothing
            Dim body = HttpText.TryGet(ApiBase & "/project/" & Uri.EscapeDataString(slugOrId.Trim()), cancellation)
            If String.IsNullOrEmpty(body) Then Return Nothing

            Dim node = Json.Parse(body)
            If node Is Nothing Then Return Nothing

            Dim hit As New ModSearchHit()
            hit.ProjectId = JsonAccess.StrPath(node, "id")
            hit.Slug = JsonAccess.StrPath(node, "slug")
            hit.Title = JsonAccess.StrPath(node, "title")
            hit.Description = JsonAccess.StrPath(node, "description")
            hit.ProjectType = JsonAccess.StrPath(node, "project_type")
            hit.License = JsonAccess.StrPath(node, "license", "id")
            hit.IconUrl = JsonAccess.StrPath(node, "icon_url")
            hit.Downloads = CLng(JsonAccess.Num(JsonAccess.Path(node, "downloads")))
            hit.Follows = CLng(JsonAccess.Num(JsonAccess.Path(node, "followers")))
            ReadStringList(JsonAccess.ArrPath(node, "categories"), hit.Categories)
            ReadStringList(JsonAccess.ArrPath(node, "game_versions"), hit.GameVersions)
            Return hit
        End Function

        Private Shared Function ReadVersion(item As Object) As ModVersion
            If item Is Nothing Then Return Nothing

            Dim v As New ModVersion()
            v.Id = JsonAccess.StrPath(item, "id")
            v.ProjectId = JsonAccess.StrPath(item, "project_id")
            v.Name = JsonAccess.StrPath(item, "name")
            v.VersionNumber = JsonAccess.StrPath(item, "version_number")
            v.VersionType = JsonAccess.StrPath(item, "version_type")
            v.DatePublished = JsonAccess.StrPath(item, "date_published")
            v.Downloads = CLng(JsonAccess.Num(JsonAccess.Path(item, "downloads")))
            ReadStringList(JsonAccess.ArrPath(item, "game_versions"), v.GameVersions)
            ReadStringList(JsonAccess.ArrPath(item, "loaders"), v.Loaders)

            Dim files = JsonAccess.ArrPath(item, "files")
            If files IsNot Nothing Then
                For Each fNode In files
                    Dim f As New ModFile()
                    f.FileId = JsonAccess.StrPath(fNode, "id")
                    f.Url = JsonAccess.StrPath(fNode, "url")
                    f.Filename = JsonAccess.StrPath(fNode, "filename")
                    f.Sha1 = JsonAccess.StrPath(fNode, "hashes", "sha1")
                    f.Sha512 = JsonAccess.StrPath(fNode, "hashes", "sha512")
                    f.Size = CLng(JsonAccess.Num(JsonAccess.Path(fNode, "size"), -1))
                    f.IsPrimary = JsonAccess.BoolPath(fNode, "primary")
                    v.Files.Add(f)
                Next
            End If

            Dim deps = JsonAccess.ArrPath(item, "dependencies")
            If deps IsNot Nothing Then
                For Each dNode In deps
                    Dim d As New ModDependency()
                    d.ProjectId = JsonAccess.StrPath(dNode, "project_id")
                    d.VersionId = JsonAccess.StrPath(dNode, "version_id")
                    d.KindName = JsonAccess.StrPath(dNode, "dependency_type")
                    d.Kind = ParseDependencyKind(d.KindName)
                    If Not String.IsNullOrEmpty(d.ProjectId) OrElse Not String.IsNullOrEmpty(d.VersionId) Then
                        v.Dependencies.Add(d)
                    End If
                Next
            End If

            Return v
        End Function

        Private Shared Function ParseDependencyKind(name As String) As ModDependencyKind
            Select Case If(name, "").Trim().ToLowerInvariant()
                Case "required"
                    Return ModDependencyKind.RequiredDep
                Case "optional"
                    Return ModDependencyKind.OptionalDep
                Case "incompatible"
                    Return ModDependencyKind.Incompatible
                Case "embedded"
                    Return ModDependencyKind.Embedded
                Case Else
                    Return ModDependencyKind.Unknown
            End Select
        End Function

        Private Shared Function ToJsonArray(value As String) As String
            Dim list As New List(Of Object)
            list.Add(value)
            Return JsonAccess.Serialize(list)
        End Function

    End Class

End Namespace
