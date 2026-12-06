Imports System
Imports System.Collections.Generic

Namespace Downloads

    Public Enum SourceKind
        Official = 0
        Bmclapi = 1
        Mirror = 2
        Custom = 3
    End Enum

    ''' <summary>
    ''' One download source candidate.
    ''' Official hosts and mirrors are unified here: an ordered candidate chain
    ''' per resource kind, with automatic fallback.
    ''' </summary>
    Public NotInheritable Class DownloadSource

        Public ReadOnly Property Name As String
        Public ReadOnly Property Kind As SourceKind
        Public ReadOnly Property BaseUrl As String
        Public ReadOnly Property Priority As Integer

        ''' <summary>
        ''' Official-to-mirror address rules. An absolute download URL normally
        ''' names the official host, so a mirror candidate can only take part in
        ''' the fallback chain if its host is rewritten. Without this the chain
        ''' exists on paper while every attempt hits the same blocked host.
        ''' </summary>
        Private ReadOnly _rewrites As New List(Of KeyValuePair(Of String, String))

        Public Sub New(name As String, kind As SourceKind, baseUrl As String, Optional priority As Integer = 100)
            If String.IsNullOrWhiteSpace(baseUrl) Then Throw New ArgumentException("baseUrl required", NameOf(baseUrl))
            Me.Name = If(name, kind.ToString())
            Me.Kind = kind
            Me.BaseUrl = baseUrl.TrimEnd("/"c)
            Me.Priority = priority
        End Sub

        Public Function BuildUrl(relativePath As String) As String
            If String.IsNullOrEmpty(relativePath) Then Return BaseUrl
            Return BaseUrl & "/" & relativePath.TrimStart("/"c)
        End Function

        ''' <summary>
        ''' Registers a prefix swap applied to absolute URLs handled by this source.
        ''' </summary>
        Public Sub AddRewrite(officialPrefix As String, mirrorPrefix As String)
            If String.IsNullOrWhiteSpace(officialPrefix) OrElse String.IsNullOrWhiteSpace(mirrorPrefix) Then Return
            _rewrites.Add(New KeyValuePair(Of String, String)(officialPrefix, mirrorPrefix))
        End Sub

        ''' <summary>
        ''' Rewrites an absolute URL onto this source's host. Unmatched URLs are
        ''' returned unchanged so a source never silently invents an address.
        ''' </summary>
        Public Function Rewrite(url As String) As String
            If String.IsNullOrEmpty(url) Then Return url
            For Each rule In _rewrites
                If url.StartsWith(rule.Key, StringComparison.OrdinalIgnoreCase) Then
                    Return rule.Value & url.Substring(rule.Key.Length)
                End If
            Next
            Return url
        End Function

        ''' <summary>True when this source can serve the given absolute URL.</summary>
        Public Function CanServe(url As String) As Boolean
            If String.IsNullOrEmpty(url) Then Return False
            If url.StartsWith(BaseUrl, StringComparison.OrdinalIgnoreCase) Then Return True
            For Each rule In _rewrites
                If url.StartsWith(rule.Key, StringComparison.OrdinalIgnoreCase) Then Return True
            Next
            Return False
        End Function

        Public Overrides Function ToString() As String
            Return Name & " (" & Kind.ToString() & ")"
        End Function

    End Class

    ''' <summary>
    ''' Named candidate chain, e.g. "version-manifest" or "forge-list".
    ''' Tries sources in priority order, remembering the last working one.
    ''' </summary>
    Public Class SourceChain

        Private ReadOnly _sources As New List(Of DownloadSource)
        Private _preferred As DownloadSource = Nothing

        Public ReadOnly Property Key As String

        Public Sub New(key As String, sources As IEnumerable(Of DownloadSource))
            If String.IsNullOrWhiteSpace(key) Then Throw New ArgumentException("key required", NameOf(key))
            Me.Key = key
            If sources IsNot Nothing Then
                For Each s In sources
                    _sources.Add(s)
                Next
            End If
            _sources.Sort(Function(a, b) a.Priority.CompareTo(b.Priority))
        End Sub

        Public ReadOnly Property Sources As IReadOnlyList(Of DownloadSource)
            Get
                Return _sources
            End Get
        End Property

        ''' <summary>Source that last succeeded, or the highest priority one.</summary>
        Public ReadOnly Property Preferred As DownloadSource
            Get
                If _preferred IsNot Nothing Then Return _preferred
                If _sources.Count = 0 Then Return Nothing
                Return _sources(0)
            End Get
        End Property

        Public Sub MarkWorking(source As DownloadSource)
            _preferred = source
        End Sub

        ''' <summary>
        ''' Try each source until one returns non-null. Records the winner.
        ''' </summary>
        Public Function TryEach(Of TResult)(attempt As Func(Of DownloadSource, TResult)) As TResult
            If attempt Is Nothing Then Throw New ArgumentNullException(NameOf(attempt))
            Dim errors As New List(Of String)
            Dim ordered = New List(Of DownloadSource)(_sources)
            If _preferred IsNot Nothing Then
                ordered.Remove(_preferred)
                ordered.Insert(0, _preferred)
            End If
            For Each src In ordered
                Try
                    Dim result = attempt(src)
                    If result IsNot Nothing Then
                        MarkWorking(src)
                        Return result
                    End If
                    errors.Add(src.Name & ": empty result")
                Catch ex As Exception
                    errors.Add(src.Name & ": " & ex.Message)
                End Try
            Next
            Throw New InvalidOperationException("所有下载源均失败 [" & Key & "] -> " & String.Join(" | ", errors))
        End Function

    End Class

    ''' <summary>
    ''' Registry of all source chains, ordered per resource kind.
    ''' Global setting "download source order" rewrites priorities at runtime.
    ''' </summary>
    Public Class DownloadSourceRegistry

        Private ReadOnly _chains As New Dictionary(Of String, SourceChain)(StringComparer.OrdinalIgnoreCase)

        Public Sub Register(chain As SourceChain)
            If chain Is Nothing Then Throw New ArgumentNullException(NameOf(chain))
            _chains(chain.Key) = chain
        End Sub

        Public Function GetChain(key As String) As SourceChain
            Dim c As SourceChain = Nothing
            If _chains.TryGetValue(key, c) Then Return c
            Throw New KeyNotFoundException("Unknown source chain: " & key)
        End Function

        Public Function TryGetChain(key As String) As SourceChain
            Dim c As SourceChain = Nothing
            If _chains.TryGetValue(key, c) Then Return c
            Return Nothing
        End Function

        Public ReadOnly Property Keys As IEnumerable(Of String)
            Get
                Return _chains.Keys
            End Get
        End Property

        ''' <summary>
        ''' Seed the default chains: official Mojang first, BMCLAPI as fallback.
        ''' The pairs are data, not code, so a new mirror needs no logic change.
        ''' </summary>
        Public Shared Function CreateDefault() As DownloadSourceRegistry
            Dim reg As New DownloadSourceRegistry()

            Dim official As New DownloadSource("官方源", SourceKind.Official, "https://launchermeta.mojang.com", 10)
            Dim officialRes As New DownloadSource("官方资源", SourceKind.Official, "https://resources.download.minecraft.net", 10)
            ' Library artifacts live on their own host, not on launchermeta.
            ' Without a source for it, CanServe rejects every library URL and the
            ' chain collapses to the mirror alone, so one slow mirror fails files
            ' the official host serves at full speed.
            Dim officialLibs As New DownloadSource("官方库", SourceKind.Official, "https://libraries.minecraft.net", 10)
            Dim bmcl As New DownloadSource("BMCLAPI", SourceKind.Bmclapi, "https://bmclapi2.bangbang93.com", 20)
            Dim forge As New DownloadSource("Forge 官方", SourceKind.Official, "https://files.minecraftforge.net/maven", 10)
            Dim fabric As New DownloadSource("Fabric 官方", SourceKind.Official, "https://meta.fabricmc.net", 10)
            Dim quilt As New DownloadSource("Quilt 官方", SourceKind.Official, "https://meta.quiltmc.org", 10)
            Dim neoForge As New DownloadSource("NeoForge 官方", SourceKind.Official, "https://maven.neoforged.net", 10)
            ' Modrinth serves files from its own CDN, not from a Maven repository.
            ' Without a source for it every mod download fell through to the
            ' direct-connect path, which works but reports no source name and
            ' cannot fall back to a mirror later.
            Dim modrinthCdn As New DownloadSource("Modrinth CDN", SourceKind.Official, "https://cdn.modrinth.com", 10)

            ' Loader installers are absolute URLs on the official Maven hosts, so
            ' the mirror candidate needs explicit address rules or it can never
            ' be tried. BMCLAPI fronts both Maven repositories under /maven.
            Dim bmclMaven As New DownloadSource("BMCLAPI Maven", SourceKind.Bmclapi, "https://bmclapi2.bangbang93.com/maven", 20)
            ' NeoForge serves artifacts under /releases; the mirror exposes them at
            ' /maven/<group>/... with no /releases segment. This rule must precede
            ' the bare-host rule or the resulting URL keeps a 404 path.
            bmclMaven.AddRewrite("https://maven.neoforged.net/releases", "https://bmclapi2.bangbang93.com/maven")
            bmclMaven.AddRewrite("https://maven.minecraftforge.net", "https://bmclapi2.bangbang93.com/maven")
            bmclMaven.AddRewrite("https://files.minecraftforge.net/maven", "https://bmclapi2.bangbang93.com/maven")
            bmclMaven.AddRewrite("https://maven.neoforged.net", "https://bmclapi2.bangbang93.com/maven")
            ' Mojang's library host carries plain Maven coordinates, which the
            ' mirror serves under /maven. Without this rule a preseeded library
            ' list can only ever be fetched from the official host.
            bmclMaven.AddRewrite("https://libraries.minecraft.net", "https://bmclapi2.bangbang93.com/maven")

            ' BMCLAPI answers some maven artifacts with a 302 to a CDN host that
            ' refuses connections here (measured: asm 9.10.1 redirects to
            ' bmclapi3.sakura.sld.tw and times out). Central and Aliyun serve the
            ' same coordinates directly, so they backstop the mirror. Both get the
            ' same prefix rules: a maven path is a maven path regardless of which
            ' repository originally fronted it.
            Dim central As New DownloadSource("Maven Central", SourceKind.Mirror, "https://repo1.maven.org/maven2", 30)
            Dim aliyun As New DownloadSource("Aliyun Maven", SourceKind.Mirror, "https://maven.aliyun.com/repository/public", 35)
            For Each m As DownloadSource In {central, aliyun}
                m.AddRewrite("https://maven.neoforged.net/releases", m.BaseUrl)
                m.AddRewrite("https://maven.minecraftforge.net", m.BaseUrl)
                m.AddRewrite("https://files.minecraftforge.net/maven", m.BaseUrl)
                m.AddRewrite("https://maven.neoforged.net", m.BaseUrl)
                m.AddRewrite("https://libraries.minecraft.net", m.BaseUrl)
            Next

            reg.Register(New SourceChain("version-manifest", {official, bmcl}))
            reg.Register(New SourceChain("assets", {officialRes, bmcl}))
            reg.Register(New SourceChain("libraries", {officialLibs, bmclMaven, central, aliyun}))
            reg.Register(New SourceChain("forge", {forge, bmclMaven, central, aliyun}))
            reg.Register(New SourceChain("fabric", {fabric, bmcl}))
            reg.Register(New SourceChain("quilt", {quilt, bmcl}))
            reg.Register(New SourceChain("neoforge", {neoForge, bmclMaven, central, aliyun}))
            reg.Register(New SourceChain("modrinth", {modrinthCdn}))
            Return reg
        End Function

    End Class

End Namespace
