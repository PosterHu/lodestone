Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports Lodestone.Core

Namespace Versioning

    ''' <summary>
    ''' Directory layout of one .minecraft root. Kept explicit so tests can point
    ''' at a temporary folder instead of a real installation.
    ''' </summary>
    Public Class GameLayout

        Public Property Root As String = ""

        Public Sub New(Optional root As String = "")
            Me.Root = If(String.IsNullOrEmpty(root), ".", root)
        End Sub

        Public ReadOnly Property VersionsDir As String
            Get
                Return Path.Combine(Root, "versions")
            End Get
        End Property

        Public ReadOnly Property LibrariesDir As String
            Get
                Return Path.Combine(Root, "libraries")
            End Get
        End Property

        Public ReadOnly Property AssetsDir As String
            Get
                Return Path.Combine(Root, "assets")
            End Get
        End Property

        Public ReadOnly Property IndexesDir As String
            Get
                Return Path.Combine(AssetsDir, "indexes")
            End Get
        End Property

        Public ReadOnly Property ObjectsDir As String
            Get
                Return Path.Combine(AssetsDir, "objects")
            End Get
        End Property

        Public Function VersionDir(versionId As String) As String
            Return Path.Combine(VersionsDir, versionId)
        End Function

        Public Function VersionJsonPath(versionId As String) As String
            Return Path.Combine(VersionDir(versionId), versionId & ".json")
        End Function

        Public Function VersionJarPath(versionId As String) As String
            Return Path.Combine(VersionDir(versionId), versionId & ".jar")
        End Function

        Public Function LibraryPath(relativePath As String) As String
            Return Path.Combine(LibrariesDir, relativePath.Replace("/"c, Path.DirectorySeparatorChar))
        End Function

        Public Function AssetObjectPath(hash As String) As String
            If String.IsNullOrEmpty(hash) OrElse hash.Length < 2 Then Return Path.Combine(ObjectsDir, hash)
            Return Path.Combine(ObjectsDir, hash.Substring(0, 2), hash)
        End Function

        Public Function IndexPath(indexId As String) As String
            Return Path.Combine(IndexesDir, indexId & ".json")
        End Function

        Public Function NativesDir(versionId As String) As String
            Return Path.Combine(VersionDir(versionId), "natives")
        End Function

    End Class

    ''' <summary>
    ''' A fully resolved version: inheritance applied, libraries filtered by rules,
    ''' classpath ordered, arguments expanded. This is what actually launches.
    ''' </summary>
    Public Class ResolvedVersion

        Public Property Id As String = ""
        Public Property MainClass As String = ""
        Public Property AssetIndexName As String = ""
        Public Property AssetsRoot As String = ""
        Public Property NativesDirectory As String = ""
        Public Property JarPath As String = ""
        Public Property JavaMajor As Integer = 0

        Public Property ClassPath As New List(Of String)
        Public Property JvmArguments As New List(Of String)
        Public Property GameArguments As New List(Of String)
        Public Property Libraries As New List(Of LibraryEntry)
        Public Property NativeLibraries As New List(Of LibraryEntry)
        Public Property LoggingArgument As String = ""

        Public ReadOnly Property ClassPathString As String
            Get
                Return String.Join(";", ClassPath)
            End Get
        End Property

        Public Overrides Function ToString() As String
            Return Id & " / " & MainClass & " / " & ClassPath.Count & " libs"
        End Function

    End Class

    ''' <summary>
    ''' Value sources for argument placeholder expansion. Minecraft game arguments
    ''' contain tokens like ${auth_player_name} that must be substituted.
    ''' </summary>
    Public Class ArgumentValues

        Private ReadOnly _map As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)

        Public Sub Put(key As String, value As String)
            _map(key) = If(value, "")
        End Sub

        Public Function GetValue(key As String) As String
            Dim v As String = Nothing
            If _map.TryGetValue(key, v) Then Return v
            Return Nothing
        End Function

        Public ReadOnly Property Count As Integer
            Get
                Return _map.Count
            End Get
        End Property

        ''' <summary>
        ''' Keys currently set, in insertion order. Needed so one value set can be
        ''' layered over another (the resolver builds layout facts, then the caller
        ''' layers account and window values on top).
        ''' </summary>
        Public ReadOnly Property Keys As IReadOnlyList(Of String)
            Get
                Return New List(Of String)(_map.Keys)
            End Get
        End Property

        ''' <summary>Standard set for a normal launch.</summary>
        Public Shared Function CreateDefault() As ArgumentValues
            Dim v As New ArgumentValues()
            v.Put("auth_player_name", "Player")
            v.Put("version_name", "")
            v.Put("game_directory", ".")
            v.Put("assets_root", "assets")
            v.Put("game_assets", "assets/virtual/legacy")
            v.Put("assets_index_name", "legacy")
            v.Put("auth_uuid", "00000000000000000000000000000000")
            v.Put("auth_access_token", "0")
            v.Put("auth_session", "0")
            v.Put("user_type", "legacy")
            v.Put("version_type", "Lodestone")
            v.Put("user_properties", "{}")
            v.Put("clientid", "")
            v.Put("auth_xuid", "")
            v.Put("natives_directory", "")
            v.Put("launcher_name", "Lodestone")
            v.Put("launcher_version", "1.0")
            v.Put("classpath", "")
            v.Put("classpath_separator", ";")
            v.Put("library_directory", "libraries")
            v.Put("primary_jar", "")
            ' 1.12 and older version files carry --width ${resolution_width} and
            ' --height ${resolution_height}; without these keys the placeholders
            ' survive into the command line verbatim.
            v.Put("resolution_width", "854")
            v.Put("resolution_height", "480")
            Return v
        End Function

    End Class

    ''' <summary>
    ''' Expands ${token} placeholders in a string.
    ''' </summary>
    Public NotInheritable Class ArgumentExpander

        Private Sub New()
        End Sub

        Public Shared Function Expand(template As String, values As ArgumentValues) As String
            Dim ignored As Boolean = False
            Return ExpandCore(template, values, ignored)
        End Function

        ''' <summary>
        ''' Expand and report whether a placeholder resolved to an empty value.
        ''' Callers that build a command line need this: version files pair a flag
        ''' with its value in one entry ("--clientId ${clientid}"), so an empty
        ''' value must remove the whole entry, not just the value.
        ''' </summary>
        Public Shared Function TryExpand(template As String, values As ArgumentValues,
                                         ByRef sawEmpty As Boolean) As String
            sawEmpty = False
            Return ExpandCore(template, values, sawEmpty)
        End Function

        ''' <summary>
        ''' Expand, reporting whether any placeholder resolved to an empty value.
        ''' Version files pair a flag with its value in one entry
        ''' ("--clientId ${clientid}"); when the value is empty the whole entry has
        ''' to go, or java receives a flag with nothing after it.
        ''' </summary>
        Private Shared Function ExpandCore(template As String, values As ArgumentValues,
                                           ByRef sawEmpty As Boolean) As String
            If String.IsNullOrEmpty(template) Then Return template
            If values Is Nothing OrElse template.IndexOf("${", StringComparison.Ordinal) < 0 Then Return template

            Dim sb As New StringBuilder()
            Dim i As Integer = 0
            While i < template.Length
                Dim startIdx = template.IndexOf("${", i, StringComparison.Ordinal)
                If startIdx < 0 Then
                    sb.Append(template.Substring(i))
                    Exit While
                End If
                sb.Append(template.Substring(i, startIdx - i))
                Dim endIdx = template.IndexOf("}"c, startIdx + 2)
                If endIdx < 0 Then
                    ' Unterminated placeholder: keep the remainder verbatim.
                    sb.Append(template.Substring(startIdx))
                    Exit While
                End If
                Dim key = template.Substring(startIdx + 2, endIdx - startIdx - 2)
                Dim value = values.GetValue(key)
                If value Is Nothing Then
                    ' Unknown placeholder: keep it visible rather than dropping it,
                    ' so a mismatch is diagnosable instead of silent.
                    sb.Append(template.Substring(startIdx, endIdx - startIdx + 1))
                Else
                    If value.Length = 0 Then sawEmpty = True
                    sb.Append(value)
                End If
                i = endIdx + 1
            End While
            Return sb.ToString()
        End Function

        ''' <summary>Expand and drop entries that became empty.</summary>
        Public Shared Function ExpandList(templates As IEnumerable(Of String), values As ArgumentValues) As List(Of String)
            Dim result As New List(Of String)()
            If templates Is Nothing Then Return result
            For Each t In templates
                If t Is Nothing Then Continue For
                Dim sawEmpty As Boolean = False
                Dim expanded = ExpandCore(t, values, sawEmpty)
                ' An entry that referenced an unavailable value is dropped whole.
                ' Example: 1.20.1 ships "--xuid ${auth_xuid}", which must vanish
                ' for an offline account instead of becoming a bare "--xuid".
                If sawEmpty Then Continue For
                If expanded.Length = 0 Then Continue For
                ' A trailing space means the value went missing without the
                ' placeholder being seen; dropping is still the safe answer.
                If expanded.Trim().Length = 0 Then Continue For
                result.Add(expanded)
            Next
            Return result
        End Function

    End Class

End Namespace
