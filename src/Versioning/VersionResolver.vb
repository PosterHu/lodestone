Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports Lodestone.Core

Namespace Versioning

    ''' <summary>
    ''' Turns a version id on disk into a launch-ready ResolvedVersion:
    ''' loads the inheritance chain, merges it, filters libraries by rules,
    ''' orders the classpath and expands every argument template.
    ''' </summary>
    Public Class VersionResolver

        Private ReadOnly _layout As GameLayout
        Private ReadOnly _ctx As RuleContext

        Public Sub New(layout As GameLayout, Optional ctx As RuleContext = Nothing)
            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
            _ctx = If(ctx, RuleContext.CreateDefault())
        End Sub

        Public ReadOnly Property Layout As GameLayout
            Get
                Return _layout
            End Get
        End Property

        Public ReadOnly Property Context As RuleContext
            Get
                Return _ctx
            End Get
        End Property

        ''' <summary>
        ''' Load the chain for a version id and follow inheritsFrom upwards.
        ''' Returns parent-first order, ending with the requested version.
        ''' </summary>
        Public Function LoadChain(versionId As String) As List(Of VersionMeta)
            If String.IsNullOrWhiteSpace(versionId) Then Throw New ArgumentException("versionId required", NameOf(versionId))

            Dim chain As New List(Of VersionMeta)()
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim current = versionId
            Dim guard As Integer = 0

            Do
                guard += 1
                If guard > 16 Then Throw New InvalidOperationException("版本继承链过深：" & versionId)
                If Not seen.Add(current) Then Throw New InvalidOperationException("版本继承出现循环：" & current)

                Dim meta = LoadOne(current)
                If meta Is Nothing Then
                    Throw New FileNotFoundException("找不到版本文件：" & _layout.VersionJsonPath(current))
                End If
                chain.Insert(0, meta)

                If String.IsNullOrWhiteSpace(meta.InheritsFrom) Then Exit Do
                current = meta.InheritsFrom
            Loop

            Return chain
        End Function

        ''' <summary>Read one version.json. Returns Nothing when the file is absent.</summary>
        Public Function LoadOne(versionId As String) As VersionMeta
            Dim filePath = _layout.VersionJsonPath(versionId)
            If Not File.Exists(filePath) Then Return Nothing
            Dim text = File.ReadAllText(filePath, Encoding.UTF8)
            Dim meta = VersionJsonParser.Parse(text)
            If String.IsNullOrEmpty(meta.Id) Then meta.Id = versionId
            Return meta
        End Function

        ''' <summary>
        ''' Merge a parent-first chain into one effective VersionMeta.
        ''' Rules: scalar fields from the child win when non-empty; library and
        ''' argument lists accumulate, with a child entry replacing a parent
        ''' entry that has the same identity.
        ''' </summary>
        Public Shared Function Merge(chain As List(Of VersionMeta)) As VersionMeta
            If chain Is Nothing OrElse chain.Count = 0 Then Throw New ArgumentException("empty chain", NameOf(chain))

            Dim result = chain(0).Clone()

            For idx = 1 To chain.Count - 1
                Dim child = chain(idx)

                If Not String.IsNullOrEmpty(child.Id) Then result.Id = child.Id
                If Not String.IsNullOrEmpty(child.Type) Then result.Type = child.Type
                If Not String.IsNullOrEmpty(child.MainClass) Then result.MainClass = child.MainClass
                If Not String.IsNullOrEmpty(child.Assets) Then result.Assets = child.Assets
                If Not String.IsNullOrEmpty(child.AssetIndexName) Then result.AssetIndexName = child.AssetIndexName
                If Not String.IsNullOrEmpty(child.AssetIndexUrl) Then result.AssetIndexUrl = child.AssetIndexUrl
                If Not String.IsNullOrEmpty(child.AssetIndexSha1) Then result.AssetIndexSha1 = child.AssetIndexSha1
                If child.AssetIndexSize >= 0 Then result.AssetIndexSize = child.AssetIndexSize
                If child.JavaVersionMajor > 0 Then result.JavaVersionMajor = child.JavaVersionMajor
                If Not String.IsNullOrEmpty(child.JavaVersionComponent) Then result.JavaVersionComponent = child.JavaVersionComponent

                If child.ClientDownload IsNot Nothing Then result.ClientDownload = child.ClientDownload
                If child.ServerDownload IsNot Nothing Then result.ServerDownload = child.ServerDownload
                If Not String.IsNullOrEmpty(child.LoggingClientArgument) Then result.LoggingClientArgument = child.LoggingClientArgument
                If child.LoggingClientFile IsNot Nothing Then result.LoggingClientFile = child.LoggingClientFile

                ' The child inheritsFrom is consumed by the chain walk, not kept.
                result.InheritsFrom = ""

                MergeLibraries(result, child)
                result.GameArguments.AddRange(child.GameArguments)
                result.JvmArguments.AddRange(child.JvmArguments)
                If child.HasModernArguments Then result.HasModernArguments = True
            Next

            Return result
        End Function

        Private Shared Sub MergeLibraries(target As VersionMeta, child As VersionMeta)
            For Each libItem In child.Libraries
                Dim key = LibraryKey(libItem)
                Dim existing As Integer = -1
                For i = 0 To target.Libraries.Count - 1
                    If String.Equals(LibraryKey(target.Libraries(i)), key, StringComparison.OrdinalIgnoreCase) Then
                        existing = i
                        Exit For
                    End If
                Next
                If existing >= 0 Then
                    target.Libraries(existing) = libItem
                Else
                    target.Libraries.Add(libItem)
                End If
            Next
        End Sub

        ''' <summary>Identity of a library entry: its maven name, or its raw name.</summary>
        Private Shared Function LibraryKey(libItem As LibraryEntry) As String
            If libItem Is Nothing Then Return ""
            If libItem.Maven IsNot Nothing Then Return libItem.Maven.ToString()
            Return If(libItem.Name, "")
        End Function

        ''' <summary>
        ''' Resolve to launch-ready form. Throws when mainClass is still empty,
        ''' because that means the version file is incomplete rather than optional.
        ''' </summary>
        Public Function Resolve(versionId As String, Optional overlay As ArgumentValues = Nothing) As ResolvedVersion
            Dim chain = LoadChain(versionId)
            Dim meta = Merge(chain)
            Return ResolveMerged(meta, overlay)
        End Function

        ''' <summary>Resolve an already-merged VersionMeta.</summary>
        ''' <param name="overlay">
        ''' Values that override the placeholder defaults before expansion. Without
        ''' this the game receives the literal account name "Player" and an all-zero
        ''' access token, because CreateDefault only exists so tests and inspection
        ''' have something harmless to expand against.
        ''' </param>
        Public Function ResolveMerged(meta As VersionMeta, Optional overlay As ArgumentValues = Nothing) As ResolvedVersion
            If meta Is Nothing Then Throw New ArgumentNullException(NameOf(meta))

            Dim rv As New ResolvedVersion()
            rv.Id = meta.Id
            rv.MainClass = meta.MainClass
            rv.AssetIndexName = meta.AssetIndexName
            rv.AssetsRoot = _layout.AssetsDir
            rv.JavaMajor = meta.JavaVersionMajor
            rv.NativesDirectory = _layout.NativesDir(meta.Id)
            rv.JarPath = _layout.VersionJarPath(meta.Id)
            rv.LoggingArgument = meta.LoggingClientArgument

            For Each libItem In meta.Libraries
                If libItem Is Nothing Then Continue For
                If Not libItem.IsAllowed(_ctx) Then Continue For

                If libItem.IsNativeLibrary Then
                    ' Only keep a natives entry when this OS has a classifier.
                    Dim cls = libItem.GetNativesClassifier(_ctx.OsName)
                    If Not String.IsNullOrEmpty(cls) Then
                        Dim artifact = ResolveNativeArtifact(libItem, cls)
                        If artifact IsNot Nothing Then
                            Dim copy As New LibraryEntry()
                            copy.Name = libItem.Name
                            copy.Maven = libItem.Maven
                            copy.Rules = libItem.Rules
                            copy.IsNativeLibrary = True
                            copy.Extract = libItem.Extract
                            copy.Artifact = artifact
                            rv.NativeLibraries.Add(copy)
                        End If
                    End If
                    Continue For
                End If

                rv.Libraries.Add(libItem)
                Dim path = LibraryFilePath(libItem)
                If Not String.IsNullOrEmpty(path) Then rv.ClassPath.Add(path)
            Next

            ' The version jar itself goes last, matching vanilla behaviour.
            If File.Exists(rv.JarPath) Then rv.ClassPath.Add(rv.JarPath)

            Dim values = BuildArgumentValues(rv, meta, overlay)
            rv.JvmArguments = ExpandConditional(meta.JvmArguments, values)
            rv.GameArguments = ExpandConditional(meta.GameArguments, values)

            Return rv
        End Function

        Private Function ResolveNativeArtifact(libItem As LibraryEntry, classifier As String) As DownloadArtifact
            ' Preferred: downloads.classifiers[<classifier>]
            Dim artifact As DownloadArtifact = Nothing
            If libItem.Classifiers IsNot Nothing Then libItem.Classifiers.TryGetValue(classifier, artifact)
            If artifact IsNot Nothing Then Return artifact

            ' Fallback: synthesise from the maven coordinate plus classifier.
            If libItem.Maven IsNot Nothing Then
                Dim m = MavenName.Parse(libItem.Maven.ToString())
                If m IsNot Nothing Then
                    m.Classifier = classifier
                    Dim synth As New DownloadArtifact()
                    synth.Path = m.ToRelativePath()
                    Return synth
                End If
            End If
            Return Nothing
        End Function

        ''' <summary>Absolute path of a library jar on disk.</summary>
        Public Function LibraryFilePath(libItem As LibraryEntry) As String
            If libItem Is Nothing OrElse libItem.Artifact Is Nothing Then Return Nothing
            Dim rel = libItem.Artifact.Path
            If String.IsNullOrEmpty(rel) Then Return Nothing
            Return _layout.LibraryPath(rel)
        End Function

        ''' <summary>
        ''' Values for placeholder expansion: layout facts first, then caller-supplied
        ''' values (account, window) layered on top. Later writes win, so the overlay
        ''' must be applied last.
        ''' </summary>
        Private Function BuildArgumentValues(rv As ResolvedVersion, meta As VersionMeta,
                                             Optional overlay As ArgumentValues = Nothing) As ArgumentValues
            Dim values = ArgumentValues.CreateDefault()
            values.Put("version_name", rv.Id)
            values.Put("game_directory", _layout.Root)
            values.Put("assets_root", _layout.AssetsDir)
            values.Put("assets_index_name", rv.AssetIndexName)
            values.Put("natives_directory", rv.NativesDirectory)
            values.Put("classpath", rv.ClassPathString)
            values.Put("classpath_separator", ";")
            values.Put("library_directory", _layout.LibrariesDir)
            values.Put("primary_jar", rv.JarPath)

            ' Legacy assets indexes map into a virtual folder.
            If String.Equals(rv.AssetIndexName, "legacy", StringComparison.OrdinalIgnoreCase) OrElse
               String.Equals(rv.AssetIndexName, "pre-1.6", StringComparison.OrdinalIgnoreCase) Then
                values.Put("game_assets", Path.Combine(_layout.AssetsDir, "virtual", "legacy"))
            Else
                values.Put("game_assets", Path.Combine(_layout.AssetsDir, "virtual", "legacy"))
            End If

            If overlay IsNot Nothing Then ApplyOverlay(values, overlay)

            Return values
        End Function

        ''' <summary>
        ''' Copy every key from the overlay onto the target. ArgumentValues exposes
        ''' no enumeration, so the overlay records the keys it set and they are
        ''' replayed here.
        ''' </summary>
        Private Shared Sub ApplyOverlay(target As ArgumentValues, overlay As ArgumentValues)
            For Each key In overlay.Keys
                Dim v = overlay.GetValue(key)
                If v IsNot Nothing Then target.Put(key, v)
            Next
        End Sub

        ''' <summary>
        ''' True when the entry is nothing but one ${placeholder}. Those stand in
        ''' for a value alone, so dropping them must also drop their flag.
        ''' </summary>
        Private Shared Function IsLonePlaceholder(template As String) As Boolean
            If String.IsNullOrEmpty(template) Then Return False
            Dim t = template.Trim()
            If Not t.StartsWith("${", StringComparison.Ordinal) Then Return False
            If Not t.EndsWith("}", StringComparison.Ordinal) Then Return False
            ' Exactly one placeholder: no second "${" inside.
            Return t.IndexOf("${", 2, StringComparison.Ordinal) < 0
        End Function

        Private Function ExpandConditional(source As List(Of ConditionalArgument), values As ArgumentValues) As List(Of String)
            Dim result As New List(Of String)()
            For Each arg In source
                If arg Is Nothing Then Continue For
                If Not arg.IsAllowed(_ctx) Then Continue For
                Dim sawEmpty As Boolean = False
                Dim expanded = ArgumentExpander.TryExpand(arg.Value, values, sawEmpty)
                If sawEmpty Then
                    ' Two shapes exist in version files:
                    '   "--clientId ${clientid}"  one entry, flag and value together
                    '   "--clientId", "${clientid}"  two separate entries
                    ' In the second shape the flag is already in the result, so an
                    ' empty value has to take the preceding flag with it. Left
                    ' alone, java receives "--clientId --xuid" and fails to parse.
                    If IsLonePlaceholder(arg.Value) AndAlso
                       result.Count > 0 AndAlso
                       result(result.Count - 1).StartsWith("--", StringComparison.Ordinal) Then
                        result.RemoveAt(result.Count - 1)
                    End If
                    Continue For
                End If
                If String.IsNullOrEmpty(expanded) Then Continue For
                If expanded.Trim().Length = 0 Then Continue For
                result.Add(expanded)
            Next
            Return result
        End Function

        ''' <summary>
        ''' Every library and native file this version needs, as download artifacts,
        ''' parent-first and de-duplicated by target path.
        ''' </summary>
        Public Function CollectLibraries(meta As VersionMeta) As List(Of LibraryEntry)
            Dim result As New List(Of LibraryEntry)()
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For Each libItem In meta.Libraries
                If libItem Is Nothing Then Continue For
                If Not libItem.IsAllowed(_ctx) Then Continue For

                If libItem.IsNativeLibrary Then
                    Dim cls = libItem.GetNativesClassifier(_ctx.OsName)
                    If String.IsNullOrEmpty(cls) Then Continue For
                    Dim artifact = ResolveNativeArtifact(libItem, cls)
                    If artifact Is Nothing Then Continue For
                    Dim copy As New LibraryEntry()
                    copy.Name = libItem.Name
                    copy.Maven = libItem.Maven
                    copy.IsNativeLibrary = True
                    copy.Extract = libItem.Extract
                    copy.Artifact = artifact
                    If artifact.Path IsNot Nothing AndAlso seen.Add(artifact.Path) Then result.Add(copy)
                    Continue For
                End If

                If libItem.Artifact Is Nothing Then Continue For
                If String.IsNullOrEmpty(libItem.Artifact.Path) Then Continue For
                If seen.Add(libItem.Artifact.Path) Then result.Add(libItem)
            Next

            Return result
        End Function

    End Class

End Namespace
