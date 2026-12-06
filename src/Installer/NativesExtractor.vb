Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Text

Namespace Installer

    ''' <summary>
    ''' Extracts native libraries into the instance natives folder.
    ''' Mojang natives jars carry META-INF plus platform binaries; only the
    ''' binaries belong in the game directory, so META-INF is always skipped.
    ''' A version entry may add further exclusions through its extract rules.
    ''' </summary>
    Public Class NativesExtractor

        Public Property Overwrite As Boolean = True

        ''' <summary>
        ''' Extract one jar into targetDir. Returns the files actually written.
        ''' </summary>
        Public Function ExtractJar(jarPath As String, targetDir As String,
                                   Optional exclusions As IEnumerable(Of String) = Nothing) As List(Of String)

            Dim written As New List(Of String)()
            If String.IsNullOrWhiteSpace(jarPath) Then Return written
            If Not File.Exists(jarPath) Then Return written

            If Not Directory.Exists(targetDir) Then Directory.CreateDirectory(targetDir)

            Dim excluded = BuildExclusionList(exclusions)

            Using archive As ZipArchive = ZipFile.OpenRead(jarPath)
                For Each entry In archive.Entries
                    ' Directory entries carry an empty name and need no work.
                    If String.IsNullOrEmpty(entry.Name) Then Continue For
                    If IsExcluded(entry.FullName, excluded) Then Continue For

                    Dim dest = Path.Combine(targetDir, entry.FullName.Replace("/"c, Path.DirectorySeparatorChar))
                    If Not Overwrite AndAlso File.Exists(dest) Then Continue For

                    Dim parent = Path.GetDirectoryName(dest)
                    If Not String.IsNullOrEmpty(parent) AndAlso Not Directory.Exists(parent) Then Directory.CreateDirectory(parent)

                    entry.ExtractToFile(dest, True)
                    written.Add(dest)
                Next
            End Using

            Return written
        End Function

        ''' <summary>
        ''' Extract every native library of a resolved version.
        ''' Returns the total number of files written.
        ''' </summary>
        Public Function ExtractAll(version As Versioning.ResolvedVersion, libraryPathResolver As Func(Of String, String)) As Integer

            If version Is Nothing Then Throw New ArgumentNullException(NameOf(version))
            If libraryPathResolver Is Nothing Then Throw New ArgumentNullException(NameOf(libraryPathResolver))

            Dim total As Integer = 0
            Dim target = version.NativesDirectory

            For Each nativeLib In version.NativeLibraries
                If nativeLib Is Nothing OrElse nativeLib.Artifact Is Nothing Then Continue For
                Dim jarPath = libraryPathResolver(nativeLib.Artifact.Path)
                If String.IsNullOrEmpty(jarPath) OrElse Not File.Exists(jarPath) Then Continue For

                ' Keep the per-library exclusions; META-INF is added by BuildExclusionList.
                total += ExtractJar(jarPath, target, nativeLib.Extract).Count
            Next

            Return total
        End Function

        Private Shared Function BuildExclusionList(extra As IEnumerable(Of String)) As List(Of String)
            ' META-INF/ is not optional: it holds signatures that break on re-extract.
            Dim list As New List(Of String) From {"META-INF/"}
            If extra IsNot Nothing Then
                For Each item In extra
                    If Not String.IsNullOrWhiteSpace(item) Then list.Add(item.Trim())
                Next
            End If
            Return list
        End Function

        Private Shared Function IsExcluded(fullName As String, excluded As List(Of String)) As Boolean
            If String.IsNullOrEmpty(fullName) Then Return True
            For Each rule In excluded
                If fullName.StartsWith(rule, StringComparison.OrdinalIgnoreCase) Then Return True
                ' A bare name rule (no slash) also matches at any depth.
                If rule.IndexOf("/"c) < 0 AndAlso
                   String.Equals(Path.GetFileName(fullName), rule, StringComparison.OrdinalIgnoreCase) Then Return True
            Next
            Return False
        End Function

    End Class

End Namespace
