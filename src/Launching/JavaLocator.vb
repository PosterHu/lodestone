Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

Namespace Launching

    ''' <summary>
    ''' Finds installed Java runtimes without spawning a process.
    '''
    ''' JavaSelector.DetectFromFolder guesses the major version from the folder
    ''' name, which fails for Mojang's own runtime layout
    ''' (runtime/java-runtime-gamma/windows-x64/java-runtime-gamma). Every JDK
    ''' ships a "release" file next to bin/, so that is read first and the path
    ''' guess only remains as a fallback.
    ''' </summary>
    Public NotInheritable Class JavaLocator

        Private Sub New()
        End Sub

        ''' <summary>Common parent folders that hold one directory per JVM.</summary>
        Private Shared Function CandidateRoots(mcRoot As String) As List(Of String)
            Dim roots As New List(Of String)
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            ' A 32-bit process has ProgramFiles redirected to "Program Files (x86)",
            ' so a 64-bit JDK under "C:\Program Files" is invisible through it and
            ' the launcher reports "no Java" on a machine that has one. ProgramW6432
            ' always names the real 64-bit folder; the literal paths cover the case
            ' where the variable is absent.
            Dim baseDirs As New List(Of String)
            AddUnique(baseDirs, seen, Environment.GetEnvironmentVariable("ProgramW6432"))
            AddUnique(baseDirs, seen, Environment.GetEnvironmentVariable("ProgramFiles"))
            AddUnique(baseDirs, seen, Environment.GetEnvironmentVariable("ProgramFiles(x86)"))
            AddUnique(baseDirs, seen, "C:\Program Files")
            AddUnique(baseDirs, seen, "C:\Program Files (x86)")

            For Each baseDir In baseDirs
                For Each vendor In {"Java", "Eclipse Adoptium", "Eclipse Foundation", "Microsoft",
                                    "Zulu", "BellSoft", "Amazon Corretto", "Semeru",
                                    "Programs\Eclipse Adoptium", "Programs\Java", "Programs\Microsoft",
                                    "Programs\Zulu", "Programs\BellSoft"}
                    AddUnique(roots, seen, Path.Combine(baseDir, vendor))
                Next
            Next

            ' Per-user installs land here rather than under Program Files.
            Dim localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA")
            If Not String.IsNullOrWhiteSpace(localAppData) Then
                For Each vendor In {"Programs\Eclipse Adoptium", "Programs\Java", "Programs\Microsoft",
                                    "Programs\Zulu", "Programs\BellSoft"}
                    AddUnique(roots, seen, Path.Combine(localAppData, vendor))
                Next
            End If

            If Not String.IsNullOrWhiteSpace(mcRoot) Then
                AddUnique(roots, seen, Path.Combine(mcRoot, "runtime"))
            End If

            ' Portable layouts keep the runtime beside the executable (the tests
            ' put it under the repo root, a shipped folder would have it next to
            ' Lodestone.exe). Searching only mcRoot\runtime meant a game folder
            ' other than the default could not see a Java that is plainly there,
            ' which is enough to fail every loader install with "未找到可用的 Java".
            Try
                Dim here = Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location)
                If Not String.IsNullOrWhiteSpace(here) Then
                    AddUnique(roots, seen, Path.Combine(here, "runtime"))
                    AddUnique(roots, seen, Path.Combine(here, "..", "runtime"))
                    AddUnique(roots, seen, Path.Combine(here, "..", "..", "runtime"))
                End If
            Catch
            End Try

            Return roots
        End Function

        ''' <summary>Add a path once, ignoring case; blank entries are dropped.</summary>
        Private Shared Sub AddUnique(target As List(Of String), seen As HashSet(Of String), value As String)
            If String.IsNullOrWhiteSpace(value) Then Return
            Try
                Dim full = Path.GetFullPath(value.Trim())
                If seen.Add(full) Then target.Add(full)
            Catch
            End Try
        End Sub

        ''' <summary>
        ''' All runtimes whose java executable exists, newest major first.
        ''' </summary>
        Public Shared Function Discover(Optional mcRoot As String = "") As List(Of JavaRuntime)
            Dim seenPath As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            Dim homes As New List(Of String)

            AddHome(homes, seenPath, Environment.GetEnvironmentVariable("JAVA_HOME"))

            For Each root In CandidateRoots(mcRoot)
                If String.IsNullOrWhiteSpace(root) OrElse Not Directory.Exists(root) Then Continue For
                Try
                    For Each dir In Directory.GetDirectories(root)
                        AddHome(homes, seenPath, dir)
                    Next
                Catch
                End Try
            Next

            ' Mojang runtime: runtime/<platform>/<jdk> — one level deeper than above.
            If Not String.IsNullOrWhiteSpace(mcRoot) Then
                Dim runtimeRoot = Path.Combine(mcRoot, "runtime")
                If Directory.Exists(runtimeRoot) Then
                    Try
                        For Each platform In Directory.GetDirectories(runtimeRoot)
                            For Each jdk In Directory.GetDirectories(platform)
                                AddHome(homes, seenPath, jdk)
                            Next
                        Next
                    Catch
                    End Try
                End If
            End If

            Dim result As New List(Of JavaRuntime)
            For Each home In homes
                Dim major = ReadMajor(home)
                If major <= 0 Then
                    Dim guess = JavaSelector.DetectFromFolder(home)
                    If guess Is Nothing Then Continue For
                    major = guess.MajorVersion
                End If
                If major <= 0 Then Continue For
                result.Add(New JavaRuntime(home, major))
            Next

            result.Sort(Function(a, b)
                            Dim c = b.MajorVersion.CompareTo(a.MajorVersion)
                            If c <> 0 Then Return c
                            Return String.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase)
                        End Function)
            Return result
        End Function

        Private Shared Sub AddHome(homes As List(Of String), seen As HashSet(Of String), home As String)
            If String.IsNullOrWhiteSpace(home) Then Return
            Dim full As String
            Try
                full = Path.GetFullPath(home.Trim())
            Catch
                Return
            End Try
            ' Some installs point JAVA_HOME at bin/ rather than the home.
            If String.Equals(Path.GetFileName(full), "bin", StringComparison.OrdinalIgnoreCase) Then
                full = Path.GetDirectoryName(full)
            End If
            If String.IsNullOrEmpty(full) Then Return
            If Not File.Exists(Path.Combine(full, "bin", "java.exe")) Then Return
            If seen.Add(full) Then homes.Add(full)
        End Sub

        ''' <summary>
        ''' Major version of one java home, read from its "release" file.
        ''' Public so JavaProvisioner can confirm what it just unpacked instead
        ''' of trusting the archive name.
        ''' </summary>
        Public Shared Function ReadMajorFromHome(home As String) As Integer
            Return ReadMajor(home)
        End Function

        ''' <summary>
        ''' Major version from the JDK "release" file, or 0 when unavailable.
        ''' Handles both 1.8.0_402 and 17.0.8 forms.
        ''' </summary>
        Private Shared Function ReadMajor(home As String) As Integer
            Dim releasePath = Path.Combine(home, "release")
            If Not File.Exists(releasePath) Then Return 0
            Try
                For Each line In File.ReadAllLines(releasePath, Encoding.UTF8)
                    Dim m = Regex.Match(line, "^\s*JAVA_VERSION\s*=\s*""?([^""\r\n]+)""?")
                    If Not m.Success Then Continue For
                    Return ParseMajor(m.Groups(1).Value)
                Next
            Catch
            End Try
            Return 0
        End Function

        ''' <summary>"1.8.0_402" is 8; "17.0.8" is 17; "21" is 21.</summary>
        Public Shared Function ParseMajor(versionText As String) As Integer
            If String.IsNullOrWhiteSpace(versionText) Then Return 0
            Dim text = versionText.Trim()
            If text.StartsWith("1.", StringComparison.Ordinal) Then
                Dim rest = text.Substring(2)
                Dim dot = rest.IndexOf("."c)
                If dot < 0 Then dot = rest.IndexOf("_"c)
                Dim minorText = If(dot > 0, rest.Substring(0, dot), rest)
                Dim minor As Integer = 0
                If Integer.TryParse(minorText, minor) AndAlso minor > 0 Then Return minor
                Return 0
            End If
            Dim head = text.Split("."c, "_"c, "-"c, "+"c)(0)
            Dim major As Integer = 0
            If Integer.TryParse(head, major) Then Return major
            Return 0
        End Function

    End Class

End Namespace
