Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Text

Namespace Launching

    ''' <summary>
    ''' JVM/runtime descriptor for one Java installation.
    ''' </summary>
    Public NotInheritable Class JavaRuntime

        Public ReadOnly Property Path As String
        Public ReadOnly Property MajorVersion As Integer
        Public ReadOnly Property Architecture As String
        Public ReadOnly Property Vendor As String

        Public Sub New(path As String, majorVersion As Integer, Optional architecture As String = "x64", Optional vendor As String = "")
            Me.Path = path
            Me.MajorVersion = majorVersion
            Me.Architecture = If(architecture, "x64")
            Me.Vendor = If(vendor, "")
        End Sub

        Public ReadOnly Property ExePath As String
            Get
                If String.IsNullOrEmpty(Path) Then Return "java.exe"

                ' Callers pass either a java home or, often enough, the executable
                ' itself. Concatenating bin\java.exe onto an exe path produces
                ' "...\java.exe\bin\java.exe", which silently fails IsUsable and
                ' surfaces later as "Java not found".
                If IsExecutableFile(Path) Then Return Path

                Dim candidate = IO.Path.Combine(Path, "bin", "java.exe")
                If IO.File.Exists(candidate) Then Return candidate
                Return IO.Path.Combine(Path, "bin", "java")
            End Get
        End Property

        Private Shared Function IsExecutableFile(path As String) As Boolean
            Try
                If Not IO.File.Exists(path) Then Return False
                Dim name = IO.Path.GetFileName(path)
                Return String.Equals(name, "java.exe", StringComparison.OrdinalIgnoreCase) OrElse
                       String.Equals(name, "java", StringComparison.OrdinalIgnoreCase)
            Catch
                Return False
            End Try
        End Function

        Public Function IsUsable() As Boolean
            Return Not String.IsNullOrEmpty(Path) AndAlso IO.File.Exists(ExePath)
        End Function

        Public Overrides Function ToString() As String
            Dim v = If(String.IsNullOrEmpty(Vendor), "", Vendor & " ")
            Return v & "Java " & MajorVersion & " (" & Architecture & ")"
        End Function

    End Class

    ''' <summary>
    ''' Picks the Java runtime that satisfies a Minecraft version.
    ''' The requirement table is data-driven, so a new version needs no code change.
    ''' </summary>
    Public Class JavaSelector

        Private ReadOnly _runtimes As New List(Of JavaRuntime)

        Public Sub Register(rt As JavaRuntime)
            ' Register unconditionally: a runtime whose path is missing is still
            ' a known entry (e.g. moved JDK) and must be selectable with a warning.
            ' Existence is a selection-time preference, not a registration filter.
            If rt IsNot Nothing Then _runtimes.Add(rt)
        End Sub

        ''' <summary>Only runtimes whose java executable actually exists.</summary>
        Public Function UsableRuntimes() As List(Of JavaRuntime)
            Dim result As New List(Of JavaRuntime)
            For Each rt In _runtimes
                If rt.IsUsable() Then result.Add(rt)
            Next
            Return result
        End Function

        Public Sub RegisterRange(items As IEnumerable(Of JavaRuntime))
            If items Is Nothing Then Return
            For Each r In items
                Register(r)
            Next
        End Sub

        Public ReadOnly Property Runtimes As IReadOnlyList(Of JavaRuntime)
            Get
                Return _runtimes
            End Get
        End Property

        ''' <summary>
        ''' Minimum Java major version for a Minecraft version string.
        ''' 1.20.5 moved the game onto Java 21, so the patch level matters, not
        ''' just the minor: treating all of 1.20 as "Java 17" selects a runtime
        ''' that refuses to start.
        ''' </summary>
        Public Shared Function GetRequirement(mcVersion As String) As Integer
            If String.IsNullOrWhiteSpace(mcVersion) Then Return 8
            ' Version ids carry suffixes ("1.20.5-fabric", "1.21.4-pre1"), and
            ' TryParse on "5-fabric" yields 0. That silently reported 1.20.5 as
            ' needing Java 17 instead of 21, so read the leading digits of each
            ' part rather than demanding a clean number.
            Dim parts = mcVersion.Trim().Split("."c)
            Dim major = LeadingInt(parts, 0)
            Dim minor = LeadingInt(parts, 1)
            Dim micro = LeadingInt(parts, 2)

            ' 1.x scheme
            If major = 1 Then
                If minor >= 21 Then Return 21
                If minor = 20 Then Return If(micro >= 5, 21, 17)
                If minor = 19 Then Return 17
                If minor = 18 Then Return 17
                If minor = 17 Then Return 16
                Return 8
            End If

            ' Post-1.x scheme ("26.1.2"). The floor is 21 because no release of
            ' this scheme has ever taken less; the json states the real value
            ' and wins in LaunchService, so this branch only answers when the
            ' json carries no javaVersion at all.
            If major >= 2 Then Return 21
            Return 8
        End Function

        ''' <summary>Leading digits of one dot-separated part, or 0 when none.</summary>
        Private Shared Function LeadingInt(parts As String(), index As Integer) As Integer
            If index < 0 OrElse index >= parts.Length Then Return 0
            Dim text = parts(index).Trim()
            Dim stopAt = 0
            While stopAt < text.Length AndAlso Char.IsDigit(text(stopAt))
                stopAt += 1
            End While
            If stopAt = 0 Then Return 0
            Dim value As Integer
            Integer.TryParse(text.Substring(0, stopAt), value)
            Return value
        End Function

        ''' <summary>
        ''' Pick the best runtime: an exact major match, else the smallest newer
        ''' one. Legacy versions stop at 11, because launchwrapper-era releases
        ''' do not start on a modern runtime — handing 1.16.5 a Java 17 only
        ''' replaces "needs Java 8" with a crash inside the game.
        ''' </summary>
        Public Function SelectRuntime(mcVersion As String, Optional preferredMajor As Integer = 0) As JavaRuntime
            Dim required = If(preferredMajor > 0, preferredMajor, GetRequirement(mcVersion))
            Dim ceiling = If(required <= 11, 11, Integer.MaxValue)
            Dim candidates As New List(Of JavaRuntime)
            For Each rt In _runtimes
                If rt.MajorVersion >= required AndAlso rt.MajorVersion <= ceiling Then candidates.Add(rt)
            Next
            If candidates.Count = 0 Then Return Nothing
            ' Prefer installed runtimes, then an exact major, then the smallest
            ' newer one. Without the exact-major step a machine holding Java 17
            ' and 21 answers a Java 17 request with 21, which changes the GC and
            ' mixing behaviour the version was tuned for.
            candidates.Sort(Function(a, b)
                                Dim au = If(a.IsUsable(), 0, 1)
                                Dim bu = If(b.IsUsable(), 0, 1)
                                Dim c = au.CompareTo(bu)
                                If c <> 0 Then Return c
                                Dim ae = If(a.MajorVersion = required, 0, 1)
                                Dim be = If(b.MajorVersion = required, 0, 1)
                                c = ae.CompareTo(be)
                                If c <> 0 Then Return c
                                Return a.MajorVersion.CompareTo(b.MajorVersion)
                            End Function)
            Return candidates(0)
        End Function

        ''' <summary>
        ''' Detect Java majors by asking each candidate for -version output.
        ''' Uses file probing only so no process is spawned here.
        ''' </summary>
        Public Shared Function DetectFromFolder(javaHome As String) As JavaRuntime
            If String.IsNullOrWhiteSpace(javaHome) Then Return Nothing
            Dim rt As New JavaRuntime(javaHome, 0)
            If Not rt.IsUsable() Then Return Nothing
            Dim major = GuessMajorFromPath(javaHome)
            If major <= 0 Then major = 8
            Return New JavaRuntime(javaHome, major)
        End Function

        Private Shared Function GuessMajorFromPath(path As String) As Integer
            Dim lower = path.ToLowerInvariant()
            For Each token In {"1.8", "1.7"}
                If lower.Contains(token) Then Return 8
            Next
            For v = 25 To 9 Step -1
                If lower.Contains("jdk-" & v) OrElse lower.Contains("jdk" & v) OrElse
                   lower.Contains("java-" & v) OrElse lower.Contains("jre" & v) OrElse
                   lower.Contains("jre-" & v) OrElse lower.Contains("\" & v & "\") Then
                    Return v
                End If
            Next
            Return 0
        End Function

    End Class

    ''' <summary>
    ''' Everything needed to build a launch command line.
    ''' </summary>
    Public Class LaunchRequest

        Public Property Instance As Instances.GameInstance
        Public Property Session As Accounts.AccountSession
        Public Property Java As JavaRuntime
        Public Property MaxMemoryMb As Integer = 2048
        Public Property MinMemoryMb As Integer = 0
        Public Property JvmArguments As String = ""
        Public Property GameArguments As String = ""
        Public Property WindowWidth As Integer = 854
        Public Property WindowHeight As Integer = 480
        Public Property FullScreen As Boolean = False
        Public Property ExtraJvmArgs As New List(Of String)
        Public Property ExtraGameArgs As New List(Of String)
        Public Property NativesDirectory As String
        Public Property AssetsDirectory As String
        Public Property LibrariesDirectory As String
        Public Property AssetIndex As String = "legacy"
        Public Property VersionType As String = "Lodestone"
        Public Property GcPreset As String = "auto"
        Public Property DisableJlw As Boolean = False

    End Class

    ''' <summary>
    ''' Builds the java command line. Kept separate from process start so the
    ''' result is inspectable and testable before anything runs.
    ''' </summary>
    Public Class LaunchCommandBuilder

        ''' <summary>Memory + GC flags.</summary>
        Public Function BuildJvmArguments(req As LaunchRequest) As List(Of String)
            If req Is Nothing Then Throw New ArgumentNullException(NameOf(req))
            Dim args As New List(Of String)
            Dim maxMb = Math.Max(512, req.MaxMemoryMb)
            args.Add("-Xmx" & maxMb & "m")
            If req.MinMemoryMb > 0 Then args.Add("-Xms" & Math.Max(256, req.MinMemoryMb) & "m")

            ' GC preset selection
            Select Case (If(req.GcPreset, "auto")).ToLowerInvariant()
                Case "g1"
                    args.Add("-XX:+UseG1GC")
                Case "zgc"
                    args.Add("-XX:+UseZGC")
                Case "parallel"
                    args.Add("-XX:+UseParallelGC")
                Case "serial"
                    args.Add("-XX:+UseSerialGC")
                Case "auto"
                    If req.Java IsNot Nothing AndAlso req.Java.MajorVersion >= 21 Then
                        args.Add("-XX:+UseG1GC")
                    Else
                        args.Add("-XX:+UseG1GC")
                    End If
            End Select

            If Not String.IsNullOrWhiteSpace(req.JvmArguments) Then
                args.AddRange(SplitArguments(req.JvmArguments))
            End If
            If req.ExtraJvmArgs IsNot Nothing Then args.AddRange(req.ExtraJvmArgs)
            Return args
        End Function

        ''' <summary>
        ''' Full command line: java exe, JVM args, main class, game args.
        ''' </summary>
        Public Function Build(req As LaunchRequest, mainClass As String, classPath As String) As String
            If req Is Nothing Then Throw New ArgumentNullException(NameOf(req))
            If req.Java Is Nothing Then Throw New InvalidOperationException("未选择 Java。")
            If String.IsNullOrEmpty(mainClass) Then Throw New ArgumentException("mainClass required", NameOf(mainClass))

            Dim sb As New StringBuilder()
            Dim q = Convert.ToChar(34)
            sb.Append(q).Append(req.Java.ExePath).Append(q)

            For Each a In BuildJvmArguments(req)
                sb.Append(" ").Append(a)
            Next

            If Not String.IsNullOrEmpty(classPath) Then
                sb.Append(" -cp ").Append(q).Append(classPath).Append(q)
            End If

            sb.Append(" ").Append(mainClass)

            ' Vanilla game arguments
            sb.Append(" --username ").Append(Quote(req.Session.UserName))
            sb.Append(" --version ").Append(Quote(req.Instance.GetFullVersionName()))
            sb.Append(" --gameDir ").Append(Quote(req.Instance.GameDir))
            If Not String.IsNullOrEmpty(req.AssetsDirectory) Then
                sb.Append(" --assetsDir ").Append(Quote(req.AssetsDirectory))
            End If
            If Not String.IsNullOrEmpty(req.AssetIndex) Then
                sb.Append(" --assetIndex ").Append(Quote(req.AssetIndex))
            End If
            sb.Append(" --uuid ").Append(Quote(req.Session.Uuid))
            sb.Append(" --accessToken ").Append(Quote(req.Session.AccessToken))
            sb.Append(" --userType ").Append(Quote(req.Session.UserType))
            sb.Append(" --versionType ").Append(Quote(req.VersionType))
            If Not String.IsNullOrEmpty(req.NativesDirectory) Then
                sb.Append(" --nativesDir ").Append(Quote(req.NativesDirectory))
            End If

            If req.FullScreen Then
                sb.Append(" --fullscreen")
            Else
                sb.Append(" --width ").Append(req.WindowWidth)
                sb.Append(" --height ").Append(req.WindowHeight)
            End If

            If Not String.IsNullOrWhiteSpace(req.GameArguments) Then
                For Each a In SplitArguments(req.GameArguments)
                    sb.Append(" ").Append(a)
                Next
            End If
            If req.ExtraGameArgs IsNot Nothing Then
                For Each a In req.ExtraGameArgs
                    sb.Append(" ").Append(Quote(a))
                Next
            End If

            Return sb.ToString()
        End Function

        Private Shared Function Quote(value As String) As String
            Dim q = Convert.ToChar(34)
            If value Is Nothing Then Return q & q
            Return q & value.Replace(q, "\" & q) & q
        End Function

        ''' <summary>
        ''' Full command line built from an already-resolved version.
        '''
        ''' Build() above hardcodes the vanilla argument set, which is right for
        ''' inspecting a request but wrong here: a resolved version carries its own
        ''' expanded jvm and game arguments, and appending the hardcoded ones too
        ''' would pass --username and --accessToken twice.
        ''' </summary>
        Public Function BuildFromResolved(req As LaunchRequest, resolved As Versioning.ResolvedVersion) As String
            If req Is Nothing Then Throw New ArgumentNullException(NameOf(req))
            If req.Java Is Nothing Then Throw New InvalidOperationException("未选择 Java。")
            Dim q = Convert.ToChar(34)
            Return q & req.Java.ExePath & q & " " & BuildArgumentsFromResolved(req, resolved)
        End Function

        ''' <summary>
        ''' Everything after the executable. GameProcessMonitor.Start takes the exe
        ''' and the arguments separately, so the caller needs them split.
        ''' </summary>
        Public Function BuildArgumentsFromResolved(req As LaunchRequest, resolved As Versioning.ResolvedVersion) As String
            If req Is Nothing Then Throw New ArgumentNullException(NameOf(req))
            If resolved Is Nothing Then Throw New ArgumentNullException(NameOf(resolved))
            If String.IsNullOrEmpty(resolved.MainClass) Then
                Throw New InvalidOperationException("版本缺少 mainClass，无法启动：" & resolved.Id)
            End If

            Dim q = Convert.ToChar(34)
            Dim sb As New StringBuilder()

            For Each a In BuildJvmArguments(req)
                AppendArg(sb, a)
            Next

            If resolved.JvmArguments IsNot Nothing AndAlso resolved.JvmArguments.Count > 0 Then
                ' 1.13+ supplies -cp and -Djava.library.path in the version file.
                For Each a In resolved.JvmArguments
                    AppendArg(sb, a)
                Next
            Else
                ' Legacy versions ship no jvm argument list, so synthesise the two
                ' that actually matter. Without them the game cannot load natives
                ' or find its own classes.
                If Not String.IsNullOrEmpty(resolved.NativesDirectory) Then
                    AppendArg(sb, "-Djava.library.path=" & resolved.NativesDirectory)
                End If
                If Not String.IsNullOrEmpty(resolved.ClassPathString) Then
                    sb.Append(" -cp ").Append(q).Append(resolved.ClassPathString).Append(q)
                End If
            End If

            sb.Append(" ").Append(resolved.MainClass)

            If resolved.GameArguments IsNot Nothing Then
                For Each a In resolved.GameArguments
                    AppendArg(sb, a)
                Next
            End If

            If req.ExtraGameArgs IsNot Nothing Then
                For Each a In req.ExtraGameArgs
                    AppendArg(sb, a)
                Next
            End If

            Return sb.ToString().Trim()
        End Function

        ''' <summary>Quote only when the token needs it, so the line stays readable.</summary>
        Private Shared Sub AppendArg(sb As StringBuilder, value As String)
            If value Is Nothing OrElse value.Length = 0 Then Return
            Dim q = Convert.ToChar(34)
            If value.IndexOf(" "c) >= 0 OrElse value.IndexOf(q) >= 0 Then
                sb.Append(" ").Append(q).Append(value.Replace(q, "\" & q)).Append(q)
            Else
                sb.Append(" ").Append(value)
            End If
        End Sub

        ''' <summary>
        ''' Split an argument string honoring double quotes.
        ''' </summary>
        Public Shared Function SplitArguments(input As String) As List(Of String)
            Dim result As New List(Of String)
            If String.IsNullOrWhiteSpace(input) Then Return result
            Dim sb As New StringBuilder()
            Dim quoteChar = Convert.ToChar(34)
            Dim inQuotes = False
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
