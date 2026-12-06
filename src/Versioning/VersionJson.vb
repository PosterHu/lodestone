Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text
Imports Lodestone.Core

Namespace Versioning

    ''' <summary>
    ''' OS facts a version.json rule can test. Mirrors Mojang's rule vocabulary:
    ''' os.name is windows/osx/linux, os.arch is x86/x64/arm64.
    ''' </summary>
    Public Class RuleContext

        Public Property OsName As String = "windows"
        Public Property OsArch As String = "x64"
        Public Property OsVersion As String = "10.0"
        Public Property Features As New HashSet(Of String)(StringComparer.Ordinal)

        Public Shared Function CreateDefault() As RuleContext
            Dim ctx As New RuleContext()
            ctx.OsName = DetectOsName()
            ctx.OsArch = DetectArch()
            ctx.OsVersion = Environment.OSVersion.Version.ToString()
            Return ctx
        End Function

        Private Shared Function DetectOsName() As String
            Select Case Environment.OSVersion.Platform
                Case PlatformID.Win32NT, PlatformID.Win32Windows, PlatformID.Win32S, PlatformID.WinCE
                    Return "windows"
                Case PlatformID.MacOSX
                    Return "osx"
                Case Else
                    Return "linux"
            End Select
        End Function

        Private Shared Function DetectArch() As String
            Select Case Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE")
                Case "ARM64"
                    Return "arm64"
                Case "x86"
                    Return "x86"
                Case Else
                    Return "x64"
            End Select
        End Function

    End Class

    ''' <summary>
    ''' Evaluates a rule list. Rules apply in order: a matching "allow" enables,
    ''' a matching "disallow" disables. An empty list means allowed.
    ''' </summary>
    Public NotInheritable Class RuleEvaluator

        Private Sub New()
        End Sub

        Public Shared Function IsAllowed(rules As List(Of Object), ctx As RuleContext) As Boolean
            If rules Is Nothing OrElse rules.Count = 0 Then Return True
            If ctx Is Nothing Then ctx = RuleContext.CreateDefault()

            Dim allowed As Boolean = False
            For Each raw In rules
                Dim rule = JsonAccess.Obj(raw)
                If rule Is Nothing Then Continue For
                If Not Matches(rule, ctx) Then Continue For
                Dim action = JsonAccess.StrPath(rule, "action")
                If String.Equals(action, "allow", StringComparison.OrdinalIgnoreCase) Then
                    allowed = True
                ElseIf String.Equals(action, "disallow", StringComparison.OrdinalIgnoreCase) Then
                    allowed = False
                End If
            Next
            Return allowed
        End Function

        Private Shared Function Matches(rule As Dictionary(Of String, Object), ctx As RuleContext) As Boolean
            ' A rule with no conditions always matches.
            Dim osNode = JsonAccess.ObjPath(rule, "os")
            Dim featuresNode = JsonAccess.ObjPath(rule, "features")

            If osNode IsNot Nothing Then
                Dim osName = JsonAccess.StrPath(osNode, "name")
                If Not String.IsNullOrEmpty(osName) AndAlso Not String.Equals(osName, ctx.OsName, StringComparison.OrdinalIgnoreCase) Then
                    Return False
                End If
                Dim osArch = JsonAccess.StrPath(osNode, "arch")
                If Not String.IsNullOrEmpty(osArch) AndAlso Not String.Equals(osArch, ctx.OsArch, StringComparison.OrdinalIgnoreCase) Then
                    Return False
                End If
                Dim osVersion = JsonAccess.StrPath(osNode, "version")
                If Not String.IsNullOrEmpty(osVersion) Then
                    Dim re As Text.RegularExpressions.Regex = Nothing
                    Try
                        re = New Text.RegularExpressions.Regex(osVersion)
                    Catch
                        re = Nothing
                    End Try
                    If re IsNot Nothing AndAlso Not re.IsMatch(ctx.OsVersion) Then Return False
                End If
            End If

            If featuresNode IsNot Nothing Then
                For Each key In featuresNode.Keys
                    Dim required = JsonAccess.Bool(featuresNode(key))
                    Dim present = ctx.Features.Contains(key)
                    If required <> present Then Return False
                Next
            End If

            Return True
        End Function

    End Class

    ''' <summary>
    ''' One downloadable file inside a library or asset entry.
    ''' </summary>
    Public Class DownloadArtifact

        Public Property Path As String = ""
        Public Property Sha1 As String = ""
        Public Property Size As Long = -1
        Public Property Url As String = ""
        Public ReadOnly Property IsAbsoluteUrl As Boolean
            Get
                Return Not String.IsNullOrEmpty(Url) AndAlso
                       (Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) OrElse
                        Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return If(Path, Url)
        End Function

    End Class

    ''' <summary>
    ''' A maven coordinate: group:artifact:version[:classifier][@ext].
    ''' </summary>
    Public Class MavenName

        Public Property Group As String = ""
        Public Property Artifact As String = ""
        Public Property Version As String = ""
        Public Property Classifier As String = ""
        Public Property Extension As String = "jar"

        Public Shared Function Parse(raw As String) As MavenName
            If String.IsNullOrWhiteSpace(raw) Then Return Nothing
            Dim m As New MavenName()

            ' Trailing @ext is optional and applies to the artifact only.
            Dim body = raw.Trim()
            Dim at = body.LastIndexOf("@"c)
            If at >= 0 AndAlso at < body.Length - 1 Then
                m.Extension = body.Substring(at + 1)
                body = body.Substring(0, at)
            End If

            Dim parts = body.Split(":"c)
            If parts.Length < 3 Then Return Nothing
            m.Group = parts(0)
            m.Artifact = parts(1)
            m.Version = parts(2)
            If parts.Length >= 4 Then m.Classifier = parts(3)
            Return m
        End Function

        ''' <summary>Path relative to a maven repository root.</summary>
        Public Function ToRelativePath() As String
            Dim file = Artifact & "-" & Version
            If Not String.IsNullOrEmpty(Classifier) Then file &= "-" & Classifier
            file &= "." & Extension
            Return Group.Replace("."c, "/"c) & "/" & Artifact & "/" & Version & "/" & file
        End Function

        Public Overrides Function ToString() As String
            Dim s = Group & ":" & Artifact & ":" & Version
            If Not String.IsNullOrEmpty(Classifier) Then s &= ":" & Classifier
            If Not String.IsNullOrEmpty(Extension) AndAlso Extension <> "jar" Then s &= "@" & Extension
            Return s
        End Function

    End Class

    ''' <summary>
    ''' One entry of the version's library list.
    ''' </summary>
    Public Class LibraryEntry

        Public Property Name As String = ""
        Public Property Maven As MavenName
        Public Property Rules As List(Of Object)
        Public Property Artifact As DownloadArtifact
        Public Property Classifiers As New Dictionary(Of String, DownloadArtifact)(StringComparer.OrdinalIgnoreCase)
        Public Property Natives As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
        Public Property Extract As List(Of String) = Nothing
        Public Property IsNativeLibrary As Boolean = False

        ''' <summary>Resolve the natives classifier for a given OS name.</summary>
        Public Function GetNativesClassifier(osName As String) As String
            If Natives Is Nothing OrElse Natives.Count = 0 Then Return Nothing
            Dim value As String = Nothing
            If Natives.TryGetValue(osName, value) Then Return ExpandClassifier(value)
            Return Nothing
        End Function

        Private Function ExpandClassifier(raw As String) As String
            If String.IsNullOrEmpty(raw) Then Return raw
            Return raw.Replace("${arch}", If(Environment.Is64BitProcess, "64", "86"))
        End Function

        Public Function IsAllowed(ctx As RuleContext) As Boolean
            Return RuleEvaluator.IsAllowed(Rules, ctx)
        End Function

        Public Overrides Function ToString() As String
            Return Name
        End Function

    End Class

    ''' <summary>
    ''' A game argument that may carry its own rules (1.13+ format).
    ''' </summary>
    Public Class ConditionalArgument

        Public Property Value As String = ""
        Public Property Rules As List(Of Object)
        Public Property IsPlainString As Boolean = True

        Public Function IsAllowed(ctx As RuleContext) As Boolean
            Return RuleEvaluator.IsAllowed(Rules, ctx)
        End Function

        Public Overrides Function ToString() As String
            Return Value
        End Function

    End Class

    ''' <summary>
    ''' Parsed version.json. Fields absent from the file stay at their defaults.
    ''' </summary>
    Public Class VersionMeta

        Public Property Id As String = ""
        Public Property Type As String = ""
        Public Property MainClass As String = ""
        Public Property Assets As String = ""
        Public Property AssetIndexName As String = ""
        Public Property AssetIndexUrl As String = ""
        Public Property AssetIndexSha1 As String = ""
        Public Property AssetIndexSize As Long = -1
        Public Property InheritsFrom As String = ""
        Public Property JavaVersionMajor As Integer = 0
        Public Property JavaVersionComponent As String = ""
        Public Property ReleaseTime As String = ""

        Public Property Libraries As New List(Of LibraryEntry)
        Public Property GameArguments As New List(Of ConditionalArgument)
        Public Property JvmArguments As New List(Of ConditionalArgument)
        Public Property HasModernArguments As Boolean = False

        Public Property ClientDownload As DownloadArtifact = Nothing
        Public Property ServerDownload As DownloadArtifact = Nothing
        Public Property LoggingClientArgument As String = ""
        Public Property LoggingClientFile As DownloadArtifact = Nothing

        ''' <summary>True when this file is a loader overlay referencing a parent.</summary>
        Public ReadOnly Property IsOverlay As Boolean
            Get
                Return Not String.IsNullOrEmpty(InheritsFrom)
            End Get
        End Property

        Public Function Clone() As VersionMeta
            Dim c As New VersionMeta()
            c.Id = Id
            c.Type = Type
            c.MainClass = MainClass
            c.Assets = Assets
            c.AssetIndexName = AssetIndexName
            c.AssetIndexUrl = AssetIndexUrl
            c.AssetIndexSha1 = AssetIndexSha1
            c.AssetIndexSize = AssetIndexSize
            c.InheritsFrom = InheritsFrom
            c.JavaVersionMajor = JavaVersionMajor
            c.JavaVersionComponent = JavaVersionComponent
            c.ReleaseTime = ReleaseTime
            c.Libraries = New List(Of LibraryEntry)(Libraries)
            c.GameArguments = New List(Of ConditionalArgument)(GameArguments)
            c.JvmArguments = New List(Of ConditionalArgument)(JvmArguments)
            c.HasModernArguments = HasModernArguments
            c.ClientDownload = ClientDownload
            c.ServerDownload = ServerDownload
            c.LoggingClientArgument = LoggingClientArgument
            c.LoggingClientFile = LoggingClientFile
            Return c
        End Function

        Public Overrides Function ToString() As String
            Return Id & " (" & MainClass & ")"
        End Function

    End Class

    ''' <summary>
    ''' Turns version.json text into VersionMeta. Tolerant by design: a missing
    ''' optional section yields defaults rather than an exception.
    ''' </summary>
    Public NotInheritable Class VersionJsonParser

        Private Sub New()
        End Sub

        Public Shared Function Parse(jsonText As String) As VersionMeta
            Dim root = Json.ParseObject(jsonText)
            Return ParseNode(root)
        End Function

        Public Shared Function ParseNode(root As Dictionary(Of String, Object)) As VersionMeta
            If root Is Nothing Then Throw New ArgumentNullException(NameOf(root))
            Dim meta As New VersionMeta()

            meta.Id = JsonAccess.StrPath(root, "id")
            meta.Type = JsonAccess.StrPath(root, "type")
            meta.MainClass = JsonAccess.StrPath(root, "mainClass")
            meta.Assets = JsonAccess.StrPath(root, "assets")
            meta.InheritsFrom = JsonAccess.StrPath(root, "inheritsFrom")
            meta.ReleaseTime = JsonAccess.StrPath(root, "releaseTime")

            Dim assetIndex = JsonAccess.ObjPath(root, "assetIndex")
            If assetIndex IsNot Nothing Then
                meta.AssetIndexName = JsonAccess.StrPath(assetIndex, "id")
                meta.AssetIndexUrl = JsonAccess.StrPath(assetIndex, "url")
                meta.AssetIndexSha1 = JsonAccess.StrPath(assetIndex, "sha1")
                meta.AssetIndexSize = CLng(JsonAccess.Num(JsonAccess.Path(assetIndex, "size"), -1))
            End If
            If String.IsNullOrEmpty(meta.AssetIndexName) AndAlso Not String.IsNullOrEmpty(meta.Assets) Then
                meta.AssetIndexName = meta.Assets
            End If

            Dim javaVersion = JsonAccess.ObjPath(root, "javaVersion")
            If javaVersion IsNot Nothing Then
                meta.JavaVersionMajor = CInt(JsonAccess.Num(JsonAccess.Path(javaVersion, "majorVersion"), 0))
                meta.JavaVersionComponent = JsonAccess.StrPath(javaVersion, "component")
            End If

            ParseDownloads(root, meta)
            ParseLibraries(root, meta)
            ParseArguments(root, meta)
            Return meta
        End Function

        Private Shared Sub ParseDownloads(root As Dictionary(Of String, Object), meta As VersionMeta)
            Dim downloads = JsonAccess.ObjPath(root, "downloads")
            If downloads Is Nothing Then Return

            meta.ClientDownload = ReadArtifact(JsonAccess.ObjPath(downloads, "client"))
            meta.ServerDownload = ReadArtifact(JsonAccess.ObjPath(downloads, "server"))

            Dim logging = JsonAccess.ObjPath(downloads, "client_logging")
            If logging IsNot Nothing Then
                meta.LoggingClientArgument = JsonAccess.StrPath(logging, "argument")
                meta.LoggingClientFile = ReadArtifact(JsonAccess.ObjPath(logging, "file"))
            End If
        End Sub

        Private Shared Function ReadArtifact(node As Dictionary(Of String, Object)) As DownloadArtifact
            If node Is Nothing Then Return Nothing
            Dim a As New DownloadArtifact()
            a.Path = JsonAccess.StrPath(node, "path")
            a.Sha1 = JsonAccess.StrPath(node, "sha1")
            a.Url = JsonAccess.StrPath(node, "url")
            a.Size = CLng(JsonAccess.Num(JsonAccess.Path(node, "size"), -1))
            Return a
        End Function

        Private Shared Sub ParseLibraries(root As Dictionary(Of String, Object), meta As VersionMeta)
            Dim arr = JsonAccess.ArrPath(root, "libraries")
            If arr Is Nothing Then Return

            For Each raw In arr
                Dim node = JsonAccess.Obj(raw)
                If node Is Nothing Then Continue For

                Dim entry As New LibraryEntry()
                entry.Name = JsonAccess.StrPath(node, "name")
                entry.Maven = MavenName.Parse(entry.Name)
                entry.Rules = JsonAccess.ArrPath(node, "rules")
                entry.Extract = Nothing

                Dim downloads = JsonAccess.ObjPath(node, "downloads")
                If downloads IsNot Nothing Then
                    entry.Artifact = ReadArtifact(JsonAccess.ObjPath(downloads, "artifact"))
                    Dim classifiers = JsonAccess.ObjPath(downloads, "classifiers")
                    If classifiers IsNot Nothing Then
                        For Each cls In classifiers.Keys
                            entry.Classifiers(cls) = ReadArtifact(JsonAccess.Obj(classifiers(cls)))
                        Next
                    End If
                End If

                Dim natives = JsonAccess.ObjPath(node, "natives")
                If natives IsNot Nothing Then
                    For Each osKey In natives.Keys
                        entry.Natives(osKey) = JsonAccess.Str(natives(osKey))
                    Next
                    entry.IsNativeLibrary = entry.Natives.Count > 0
                End If

                Dim extract = JsonAccess.ObjPath(node, "extract")
                If extract IsNot Nothing Then
                    Dim exclude = JsonAccess.ArrPath(extract, "exclude")
                    If exclude IsNot Nothing Then
                        entry.Extract = New List(Of String)()
                        For Each e In exclude
                            entry.Extract.Add(JsonAccess.Str(e))
                        Next
                    End If
                End If

                ' Some old entries carry only a bare maven name with no downloads
                ' block; synthesise the path so a maven-chain download can still work.
                If entry.Artifact Is Nothing AndAlso entry.Maven IsNot Nothing Then
                    entry.Artifact = New DownloadArtifact()
                    entry.Artifact.Path = entry.Maven.ToRelativePath()
                ElseIf entry.Artifact IsNot Nothing AndAlso String.IsNullOrEmpty(entry.Artifact.Path) AndAlso entry.Maven IsNot Nothing Then
                    entry.Artifact.Path = entry.Maven.ToRelativePath()
                End If

                meta.Libraries.Add(entry)
            Next
        End Sub

        ''' <summary>
        ''' 1.13+ uses {"arguments":{"game":[...],"jvm":[...]}}. Older files use
        ''' plain strings under minecraftArguments. Both are normalised into
        ''' ConditionalArgument lists.
        ''' </summary>
        Private Shared Sub ParseArguments(root As Dictionary(Of String, Object), meta As VersionMeta)
            Dim arguments = JsonAccess.ObjPath(root, "arguments")
            If arguments IsNot Nothing Then
                meta.HasModernArguments = True
                ParseArgumentList(JsonAccess.ArrPath(arguments, "game"), meta.GameArguments)
                ParseArgumentList(JsonAccess.ArrPath(arguments, "jvm"), meta.JvmArguments)
                Return
            End If

            ' Legacy format: one whitespace-separated string.
            Dim legacy = JsonAccess.StrPath(root, "minecraftArguments")
            If Not String.IsNullOrWhiteSpace(legacy) Then
                meta.HasModernArguments = False
                For Each token In SplitLoose(legacy)
                    Dim arg As New ConditionalArgument()
                    arg.Value = token
                    arg.IsPlainString = True
                    meta.GameArguments.Add(arg)
                Next
            End If
        End Sub

        Private Shared Sub ParseArgumentList(source As List(Of Object), target As List(Of ConditionalArgument))
            If source Is Nothing Then Return
            For Each raw In source
                If TypeOf raw Is String Then
                    Dim arg As New ConditionalArgument()
                    arg.Value = CStr(raw)
                    arg.IsPlainString = True
                    target.Add(arg)
                    Continue For
                End If

                Dim node = JsonAccess.Obj(raw)
                If node Is Nothing Then Continue For

                Dim valueNode = JsonAccess.Path(node, "value")
                Dim rules = JsonAccess.ArrPath(node, "rules")

                ' value may be one string or a list of strings.
                ' Note: Single is a VB keyword, so the local cannot be named that.
                Dim singleValue = TryCast(valueNode, String)
                Dim valueList = TryCast(valueNode, List(Of Object))
                If singleValue IsNot Nothing Then
                    Dim arg As New ConditionalArgument()
                    arg.Value = singleValue
                    arg.Rules = rules
                    arg.IsPlainString = False
                    target.Add(arg)
                ElseIf valueList IsNot Nothing Then
                    For Each v In valueList
                        Dim arg As New ConditionalArgument()
                        arg.Value = JsonAccess.Str(v)
                        arg.Rules = rules
                        arg.IsPlainString = False
                        target.Add(arg)
                    Next
                End If
            Next
        End Sub

        ''' <summary>Split on whitespace, keeping quoted runs together.</summary>
        Private Shared Function SplitLoose(input As String) As List(Of String)
            Dim result As New List(Of String)()
            If String.IsNullOrEmpty(input) Then Return result
            Dim sb As New StringBuilder()
            Dim quoteChar = Convert.ToChar(34)
            Dim inQuotes As Boolean = False
            For Each ch In input
                If ch = quoteChar Then
                    inQuotes = Not inQuotes
                ElseIf Char.IsWhiteSpace(ch) AndAlso Not inQuotes Then
                    If sb.Length > 0 Then
                        result.Add(sb.ToString())
                        sb.Clear()
                    End If
                Else
                    sb.Append(ch)
                End If
            Next
            If sb.Length > 0 Then result.Add(sb.ToString())
            Return result
        End Function

    End Class

End Namespace
