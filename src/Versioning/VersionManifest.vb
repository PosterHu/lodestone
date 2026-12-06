Imports System
Imports System.Collections.Generic
Imports Lodestone.Core

Namespace Versioning

    ''' <summary>
    ''' One row of version_manifest_v2.json.
    ''' </summary>
    Public Class VersionSummary

        Public Property Id As String = ""
        Public Property Type As String = ""
        Public Property Url As String = ""
        Public Property Sha1 As String = ""
        Public Property ReleaseTime As String = ""
        Public Property ComplianceLevel As Integer = 0

        ''' <summary>Snapshot ids carry a date; release ids are plain.</summary>
        Public ReadOnly Property IsRelease As Boolean
            Get
                Return String.Equals(Type, "release", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public ReadOnly Property IsSnapshot As Boolean
            Get
                Return String.Equals(Type, "snapshot", StringComparison.OrdinalIgnoreCase)
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Id & " (" & Type & ")"
        End Function

    End Class

    ''' <summary>
    ''' Parsed version_manifest_v2.json: the catalogue of all game versions.
    ''' </summary>
    Public Class VersionManifest

        Public Property LatestRelease As String = ""
        Public Property LatestSnapshot As String = ""
        Public Property Versions As New List(Of VersionSummary)

        Private ReadOnly _byId As New Dictionary(Of String, VersionSummary)(StringComparer.OrdinalIgnoreCase)

        Public Sub Index()
            _byId.Clear()
            For Each v In Versions
                If Not String.IsNullOrEmpty(v.Id) AndAlso Not _byId.ContainsKey(v.Id) Then
                    _byId(v.Id) = v
                End If
            Next
        End Sub

        Public Function Find(id As String) As VersionSummary
            If String.IsNullOrEmpty(id) Then Return Nothing
            If _byId.Count = 0 Then Index()
            Dim found As VersionSummary = Nothing
            If _byId.TryGetValue(id, found) Then Return found
            Return Nothing
        End Function

        ''' <summary>Release versions newest first, as the manifest orders them.</summary>
        Public Function Releases() As List(Of VersionSummary)
            Dim result As New List(Of VersionSummary)()
            For Each v In Versions
                If v.IsRelease Then result.Add(v)
            Next
            Return result
        End Function

        Public Function Snapshots() As List(Of VersionSummary)
            Dim result As New List(Of VersionSummary)()
            For Each v In Versions
                If v.IsSnapshot Then result.Add(v)
            Next
            Return result
        End Function

        Public ReadOnly Property Count As Integer
            Get
                Return Versions.Count
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Reads version_manifest_v2.json.
    ''' </summary>
    Public NotInheritable Class VersionManifestParser

        Private Sub New()
        End Sub

        Public Shared Function Parse(jsonText As String) As VersionManifest
            Dim root = Json.ParseObject(jsonText)
            Return ParseNode(root)
        End Function

        Public Shared Function ParseNode(root As Dictionary(Of String, Object)) As VersionManifest
            If root Is Nothing Then Throw New ArgumentNullException(NameOf(root))
            Dim manifest As New VersionManifest()

            Dim latest = JsonAccess.ObjPath(root, "latest")
            If latest IsNot Nothing Then
                manifest.LatestRelease = JsonAccess.StrPath(latest, "release")
                manifest.LatestSnapshot = JsonAccess.StrPath(latest, "snapshot")
            End If

            Dim arr = JsonAccess.ArrPath(root, "versions")
            If arr IsNot Nothing Then
                For Each raw In arr
                    Dim node = JsonAccess.Obj(raw)
                    If node Is Nothing Then Continue For
                    Dim v As New VersionSummary()
                    v.Id = JsonAccess.StrPath(node, "id")
                    v.Type = JsonAccess.StrPath(node, "type")
                    v.Url = JsonAccess.StrPath(node, "url")
                    v.Sha1 = JsonAccess.StrPath(node, "sha1")
                    v.ReleaseTime = JsonAccess.StrPath(node, "releaseTime")
                    v.ComplianceLevel = CInt(JsonAccess.Num(JsonAccess.Path(node, "complianceLevel"), 0))
                    If Not String.IsNullOrEmpty(v.Id) Then manifest.Versions.Add(v)
                Next
            End If

            manifest.Index()
            Return manifest
        End Function

    End Class

    ''' <summary>
    ''' Parsed assets index (assets/indexes/&lt;id&gt;.json). Only the fields needed
    ''' to download objects are kept.
    ''' </summary>
    Public Class AssetObject

        Public Property Name As String = ""
        Public Property Hash As String = ""
        Public Property Size As Long = -1

        ''' <summary>Objects live under objects/&lt;first two hex chars&gt;/&lt;hash&gt;.</summary>
        Public ReadOnly Property RelativePath As String
            Get
                If String.IsNullOrEmpty(Hash) OrElse Hash.Length < 2 Then Return Hash
                Return Hash.Substring(0, 2) & "/" & Hash
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Name & " -> " & RelativePath
        End Function

    End Class

    ''' <summary>
    ''' Reads an assets index into a flat object list. Virtual and map_to_resources
    ''' indexes carry a "virtual" flag that changes how files are laid out.
    ''' </summary>
    Public Class AssetIndex

        Public Property Id As String = ""
        Public Property Virtual As Boolean = False
        Public Property MapToResources As Boolean = False
        Public Property Objects As New List(Of AssetObject)

        Public Shared Function Parse(jsonText As String, Optional id As String = "") As AssetIndex
            Dim root = Json.ParseObject(jsonText)
            Dim index As New AssetIndex()
            index.Id = If(String.IsNullOrEmpty(id), JsonAccess.StrPath(root, "id"), id)
            index.Virtual = JsonAccess.Bool(JsonAccess.Path(root, "virtual"), False)
            index.MapToResources = JsonAccess.Bool(JsonAccess.Path(root, "map_to_resources"), False)

            Dim objects = JsonAccess.ObjPath(root, "objects")
            If objects IsNot Nothing Then
                For Each key In objects.Keys
                    Dim node = JsonAccess.Obj(objects(key))
                    If node Is Nothing Then Continue For
                    Dim o As New AssetObject()
                    o.Name = key
                    o.Hash = JsonAccess.StrPath(node, "hash")
                    o.Size = CLng(JsonAccess.Num(JsonAccess.Path(node, "size"), -1))
                    If Not String.IsNullOrEmpty(o.Hash) Then index.Objects.Add(o)
                Next
            End If

            index.Objects.Sort(Function(a, b) String.Compare(a.Name, b.Name, StringComparison.Ordinal))
            Return index
        End Function

        Public ReadOnly Property Count As Integer
            Get
                Return Objects.Count
            End Get
        End Property

        ''' <summary>Total bytes across all objects, for progress weighting.</summary>
        Public Function TotalSize() As Long
            Dim total As Long = 0
            For Each o In Objects
                If o.Size > 0 Then total += o.Size
            Next
            Return total
        End Function

    End Class

End Namespace
