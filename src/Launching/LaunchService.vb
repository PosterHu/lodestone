Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Threading
Imports Lodestone.Accounts
Imports Lodestone.Downloads
Imports Lodestone.Installer
Imports Lodestone.Instances
Imports Lodestone.Versioning

Namespace Launching

    ''' <summary>Outcome of one launch attempt.</summary>
    Public Class LaunchResult

        Public Property Success As Boolean = False
        Public Property Started As Boolean = False
        Public Property VersionId As String = ""
        Public Property CommandLine As String = ""
        Public Property Arguments As String = ""
        Public Property JavaPath As String = ""
        Public Property WorkDir As String = ""
        Public Property InstallReport As Installer.InstallReport = Nothing
        Public Property Message As String = ""

        ''' <summary>Why it failed, in a form a UI can show without extra work.</summary>
        Public Property FailureKind As LaunchFailure = LaunchFailure.None

        ''' <summary>What GameOptions did, for the log; empty when not requested.</summary>
        Public Property OptionsMessage As String = ""

        Public ReadOnly Property Failed As Boolean
            Get
                Return Not Success
            End Get
        End Property

    End Class

    Public Enum LaunchFailure
        None = 0
        VersionMissing = 1
        VersionIncomplete = 2
        JavaMissing = 3
        JavaTooOld = 4
        ResourceIncomplete = 5
        AccountUnusable = 6
        ProcessStartFailed = 7
        Canceled = 8
    End Enum

    ''' <summary>Options for one launch.</summary>
    Public Class LaunchOptions

        Public Property VersionId As String = ""
        ''' <summary>Where the game runs. Defaults to the layout root.</summary>
        Public Property GameDirectory As String = ""

        Public Property Session As AccountSession = Nothing
        Public Property Java As JavaRuntime = Nothing
        Public Property PreferredJavaMajor As Integer = 0

        Public Property MaxMemoryMb As Integer = 2048
        Public Property MinMemoryMb As Integer = 0
        Public Property GcPreset As String = "auto"
        Public Property JvmArguments As String = ""
        Public Property ExtraJvmArgs As New List(Of String)
        Public Property ExtraGameArgs As New List(Of String)

        Public Property WindowWidth As Integer = 854
        Public Property WindowHeight As Integer = 480
        Public Property FullScreen As Boolean = False
        Public Property VersionType As String = "Lodestone"

        ''' <summary>Run the installer when files are missing. Off = verify only.</summary>
        Public Property InstallMissing As Boolean = True
        ''' <summary>
        ''' Fetch a matching Java runtime when nothing installed satisfies the
        ''' version. Off = report the version requirement and stop.
        ''' </summary>
        Public Property AutoDownloadJava As Boolean = True
        ''' <summary>Where fetched runtimes go. Defaults to &lt;game dir&gt;\runtime.</summary>
        Public Property JavaRuntimeRoot As String = ""
        ''' <summary>Start java after building the command line.</summary>
        Public Property StartProcess As Boolean = True
        ''' <summary>Analyse the exit when the game dies.</summary>
        Public Property WatchProcess As Boolean = True

        ''' <summary>
        ''' Language and accessibility values written into options.txt before the
        ''' game starts. Nothing when the caller does not want them touched.
        ''' </summary>
        Public Property GamePreferences As GameOptionPreferences = Nothing

        ''' <summary>
        ''' Where this instance keeps its mods. Defaults to &lt;game dir&gt;\mods;
        ''' set it explicitly when version isolation puts them somewhere else.
        ''' Crash attribution scans this folder to turn a mod id into a name and a
        ''' removable file.
        ''' </summary>
        Public Property ModsDirectory As String = ""

    End Class

    ''' <summary>
    ''' One entry point for launching: make sure the version json exists, install
    ''' whatever is missing, resolve the version, expand its arguments with the
    ''' real account values, build the command line and start java.
    '''
    ''' Each of those steps already existed; nothing wired them together, which
    ''' is why the library could read a version file and still not start a game.
    ''' </summary>
    Public Class LaunchService

        Private ReadOnly _layout As GameLayout
        Private ReadOnly _downloader As Downloader
        Private ReadOnly _resolver As VersionResolver
        Private ReadOnly _bootstrap As VersionBootstrap
        Private ReadOnly _builder As LaunchCommandBuilder

        ''' <summary>Raised for every stdout/stderr line once the game is running.</summary>
        Public Event OutputLine As EventHandler(Of GameLogEventArgs)
        Public Event Exited As EventHandler(Of GameExitEventArgs)

        Public Property Monitor As GameProcessMonitor = Nothing


        Public Sub New(layout As GameLayout,
                       Optional downloader As Downloader = Nothing,
                       Optional resolver As VersionResolver = Nothing)

            If layout Is Nothing Then Throw New ArgumentNullException(NameOf(layout))
            _layout = layout
            _downloader = If(downloader, New Downloader(DownloadSourceRegistry.CreateDefault()))
            _resolver = If(resolver, New VersionResolver(layout))
            _bootstrap = New VersionBootstrap(layout)
            _builder = New LaunchCommandBuilder()
        End Sub

        Public ReadOnly Property Layout As GameLayout
            Get
                Return _layout
            End Get
        End Property

        Public ReadOnly Property Resolver As VersionResolver
            Get
                Return _resolver
            End Get
        End Property

        ''' <summary>
        ''' Bring a version to a launchable state: json on disk, client jar,
        ''' libraries, assets, natives. Returns the install report.
        ''' </summary>
        Public Function Prepare(versionId As String, cancellation As CancellationToken,
                                Optional onProgress As Action(Of Double, String) = Nothing) As Installer.InstallReport

            If String.IsNullOrWhiteSpace(versionId) Then Throw New ArgumentException("versionId required", NameOf(versionId))

            Dim jsonPath = _bootstrap.EnsureVersionJson(versionId, cancellation,
                Sub(p, m) Emit(onProgress, p * 0.1, m))
            If String.IsNullOrEmpty(jsonPath) Then
                Return New Installer.InstallReport With {
                    .VersionId = versionId,
                    .Success = False,
                    .Message = "拿不到版本描述文件：" & versionId
                }
            End If

            Dim installer As New VanillaInstaller(_layout, _downloader, _resolver)
            Return installer.Install(versionId, cancellation,
                Sub(p, m) Emit(onProgress, 10 + p * 0.9, m))
        End Function

        ''' <summary>
        ''' Full launch. Returns a result instead of throwing so a UI can show the
        ''' reason; cancellation still throws as usual.
        ''' </summary>
        Public Function Launch(options As LaunchOptions, cancellation As CancellationToken,
                               Optional onProgress As Action(Of Double, String) = Nothing) As LaunchResult

            If options Is Nothing Then Throw New ArgumentNullException(NameOf(options))
            Dim result As New LaunchResult With {.VersionId = options.VersionId}
            If String.IsNullOrWhiteSpace(options.VersionId) Then
                result.Message = "未指定游戏版本"
                result.FailureKind = LaunchFailure.VersionMissing
                Return result
            End If

            Dim workDir = If(String.IsNullOrWhiteSpace(options.GameDirectory),
                             _layout.Root, options.GameDirectory)

            Try
                ' 1. Version json -------------------------------------------
                Emit(onProgress, 1, "检查版本文件")
                Dim jsonPath = _bootstrap.EnsureVersionJson(options.VersionId, cancellation,
                    Sub(p, m) Emit(onProgress, 1 + p * 0.07, m))
                If String.IsNullOrEmpty(jsonPath) Then
                    result.Message = "找不到版本 " & options.VersionId & "，且无法从网络获取"
                    result.FailureKind = LaunchFailure.VersionMissing
                    Return result
                End If

                ' 2. Resources ----------------------------------------------
                If options.InstallMissing Then
                    Emit(onProgress, 8, "检查游戏文件")
                    Dim report = Prepare(options.VersionId, cancellation,
                        Sub(p, m) Emit(onProgress, 8 + p * 0.62, m))
                    result.InstallReport = report
                    If report IsNot Nothing AndAlso report.HasFailures Then
                        ' Partial installs can still be attempted: a single missing
                        ' optional library should not block a launch that works.
                        result.Message = "资源不完整：" & String.Join("；", report.FailedItems)
                        result.FailureKind = LaunchFailure.ResourceIncomplete
                    End If
                End If

                cancellation.ThrowIfCancellationRequested()

                ' 3. Resolve ------------------------------------------------
                Emit(onProgress, 72, "解析版本")
                Dim resolved As ResolvedVersion
                Try
                    resolved = _resolver.Resolve(options.VersionId, BuildAccountOverlay(options, workDir))
                Catch ex As FileNotFoundException
                    result.Message = "版本文件缺失：" & ex.Message
                    result.FailureKind = LaunchFailure.VersionMissing
                    Return result
                Catch ex As InvalidOperationException
                    result.Message = "版本文件不完整：" & ex.Message
                    result.FailureKind = LaunchFailure.VersionIncomplete
                    Return result
                End Try

                If String.IsNullOrEmpty(resolved.MainClass) Then
                    result.Message = "版本缺少 mainClass，无法启动：" & options.VersionId
                    result.FailureKind = LaunchFailure.VersionIncomplete
                    Return result
                End If

                ' 4. Account ------------------------------------------------
                Dim session = options.Session
                If session Is Nothing OrElse Not session.IsUsable Then
                    result.Message = "账号不可用，请先登录"
                    result.FailureKind = LaunchFailure.AccountUnusable
                    Return result
                End If

                ' 5. Java ---------------------------------------------------
                Emit(onProgress, 80, "选择 Java")
                Dim java = options.Java
                ' The version json is authoritative: it names the runtime the
                ' game was published against (25 for 26.1.2). The hard-coded
                ' table is only a fallback for files that omit javaVersion, so
                ' a future bump cannot silently select a too-old runtime.
                Dim needMajor = If(options.PreferredJavaMajor > 0,
                                   options.PreferredJavaMajor,
                                   If(resolved.JavaMajor > 0,
                                      resolved.JavaMajor,
                                      JavaSelector.GetRequirement(options.VersionId)))

                If java Is Nothing Then
                    Dim found = JavaLocator.Discover(workDir)
                    Dim selector As New JavaSelector()
                    selector.RegisterRange(found)
                    java = selector.SelectRuntime(options.VersionId, needMajor)

                    ' A runtime fetched by an earlier launch lives under the game
                    ' root, so Discover() finds it above; nothing extra needed.
                    If java Is Nothing AndAlso options.AutoDownloadJava AndAlso options.InstallMissing Then
                        Emit(onProgress, 82, "没有可用的 Java " & needMajor & "，正在获取")
                        Dim provisioner As New JavaProvisioner(_downloader)
                        ' Downloaded runtimes belong beside the game, not in the
                        ' process temp folder: a temp path survives the session
                        ' only until Windows cleans it, so every launch would
                        ' re-download the same runtime.
                        provisioner.RuntimeRoot = If(String.IsNullOrWhiteSpace(options.JavaRuntimeRoot),
                                                     Path.Combine(workDir, "runtime"),
                                                     options.JavaRuntimeRoot)

                        Dim fetched = provisioner.Ensure(needMajor, cancellation,
                            Sub(pct, msg) Emit(onProgress, 82 + pct * 0.06, msg))

                        If fetched IsNot Nothing AndAlso fetched.IsUsable() Then
                            java = fetched
                            found.Add(fetched)
                        End If
                    End If

                    ' "No Java at all" and "Java too old" need different fixes, so
                    ' they must not collapse into one message.
                    If java Is Nothing AndAlso found.Count > 0 Then
                        result.Message = "已安装的 Java 版本过低，需要 Java " & needMajor &
                                         " 或更高，自动获取也未成功。当前找到：" & DescribeRuntimes(found)
                        result.FailureKind = LaunchFailure.JavaTooOld
                        Return result
                    End If
                End If

                If java Is Nothing Then
                    result.Message = "没有找到可用的 Java " & needMajor & "，自动获取也未成功，请手动安装或在设置中指定"
                    result.FailureKind = LaunchFailure.JavaMissing
                    Return result
                End If
                If Not java.IsUsable() Then
                    result.Message = "Java 路径不存在：" & java.Path
                    result.FailureKind = LaunchFailure.JavaMissing
                    Return result
                End If

                result.JavaPath = java.ExePath

                ' 6. Command line -------------------------------------------
                Emit(onProgress, 90, "生成启动命令")
                Dim req = BuildRequest(options, resolved, java, session, workDir)
                Dim args As String
                Try
                    args = _builder.BuildArgumentsFromResolved(req, resolved)
                Catch ex As InvalidOperationException
                    result.Message = ex.Message
                    result.FailureKind = LaunchFailure.VersionIncomplete
                    Return result
                End Try

                result.Arguments = args
                result.CommandLine = Convert.ToChar(34) & java.ExePath & Convert.ToChar(34) & " " & args
                result.WorkDir = workDir

                ' 6b. Game options -----------------------------------------
                ' Minecraft rewrites options.txt on exit, so language and the
                ' accessibility toggles have to be re-applied before every launch
                ' rather than once at install time. A failure here is not fatal:
                ' the game starts fine with its own defaults, and refusing to
                ' launch over a settings file would be worse than ignoring it.
                If options.GamePreferences IsNot Nothing Then
                    Try
                        Dim optionsPath = Launching.GameOptions.PathFor(workDir)
                        Dim applied = New Launching.GameOptions().Apply(optionsPath, options.GamePreferences)
                        result.OptionsMessage = applied.Message
                        If Not applied.Success Then
                            Emit(onProgress, 92, "启动设置未能写入：" & applied.Message)
                        ElseIf applied.KeysWritten > 0 Then
                            Emit(onProgress, 92, applied.Message)
                        End If
                    Catch ex As Exception
                        result.OptionsMessage = "启动设置出错：" & ex.Message
                        Emit(onProgress, 92, result.OptionsMessage)
                    End Try
                End If

                If Not options.StartProcess Then
                    result.Success = True
                    result.Message = "命令已生成（未启动进程）"
                    Emit(onProgress, 100, result.Message)
                    Return result
                End If

                ' 7. Start --------------------------------------------------
                Emit(onProgress, 95, "启动游戏")
                Dim monitor As New GameProcessMonitor()
                monitor.LogDirectory = If(String.IsNullOrEmpty(workDir), "", Path.Combine(workDir, "logs"))
                ' Crash attribution needs the folder the mods ACTUALLY live in.
                ' With version isolation on, that is <root>\mods even though the
                ' game's working directory is <root> - deriving it from workDir
                ' would scan the wrong place and report ids with no file names.
                monitor.ModsDirectory = If(String.IsNullOrWhiteSpace(options.ModsDirectory),
                                           Path.Combine(workDir, "mods"),
                                           options.ModsDirectory)
                AddHandler monitor.OutputLine, Sub(s, e) RaiseEvent OutputLine(Me, e)
                AddHandler monitor.Exited, Sub(s, e) RaiseEvent Exited(Me, e)
                Monitor = monitor

                Dim ok = monitor.Start(java.ExePath, args, workDir)
                If Not ok Then
                    result.Message = "Java 进程启动失败，请检查 Java 是否可用"
                    result.FailureKind = LaunchFailure.ProcessStartFailed
                    Return result
                End If

                result.Started = True
                result.Success = True
                ' A partial install that still launched is a success with a note.
                If result.FailureKind = LaunchFailure.ResourceIncomplete Then
                    result.Message = "已启动，但部分资源未就绪：" & result.Message
                Else
                    result.Message = "已启动：" & options.VersionId
                End If
                Emit(onProgress, 100, result.Message)
                Return result

            Catch ex As OperationCanceledException
                result.Message = "已取消"
                result.FailureKind = LaunchFailure.Canceled
                Throw
            End Try
        End Function

        ''' <summary>Stop the running game, if any.</summary>
        Public Sub StopGame()
            Dim m = Monitor
            If m IsNot Nothing Then m.StopGame()
        End Sub

        Public ReadOnly Property IsRunning As Boolean
            Get
                Dim m = Monitor
                Return m IsNot Nothing AndAlso m.IsRunning
            End Get
        End Property

        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Account and window values for placeholder expansion. This is the step
        ''' that was missing: without it the game is handed the literal name
        ''' "Player" and an all-zero access token.
        ''' </summary>
        Private Shared Function BuildAccountOverlay(options As LaunchOptions, workDir As String) As ArgumentValues
            Dim v As New ArgumentValues()
            Dim s = options.Session
            If s IsNot Nothing Then
                v.Put("auth_player_name", s.UserName)
                v.Put("auth_uuid", FixUuid(s.Uuid))
                v.Put("auth_access_token", s.AccessToken)
                v.Put("auth_session", "token:" & s.AccessToken & ":" & FixUuid(s.Uuid))
                v.Put("user_type", If(String.IsNullOrEmpty(s.UserType), "legacy", s.UserType))
                ' Microsoft accounts need an xuid for the profile key chain; an
                ' empty value is accepted by the client.
                v.Put("auth_xuid", "")
                v.Put("user_properties", "{}")
            End If

            ' The resolver defaults game_directory to the layout root. When the
            ' caller launches in a different folder, the working directory and
            ' --gameDir must agree or the game writes saves and options into a
            ' folder the launcher does not consider the instance.
            If Not String.IsNullOrWhiteSpace(workDir) Then v.Put("game_directory", workDir)

            v.Put("version_type", If(String.IsNullOrEmpty(options.VersionType), "Lodestone", options.VersionType))
            v.Put("resolution_width", options.WindowWidth.ToString())
            v.Put("resolution_height", options.WindowHeight.ToString())
            Return v
        End Function

        ''' <summary>
        ''' Minecraft wants a 32-char uuid without dashes; offline providers may
        ''' already produce that, Microsoft's chain returns dashed form.
        ''' </summary>
        Private Shared Function FixUuid(raw As String) As String
            If String.IsNullOrEmpty(raw) Then Return "00000000000000000000000000000000"
            Return raw.Replace("-", "")
        End Function

        Private Function BuildRequest(options As LaunchOptions, resolved As ResolvedVersion,
                                      java As JavaRuntime, session As AccountSession,
                                      workDir As String) As LaunchRequest

            Dim inst As New GameInstance With {
                .Name = options.VersionId,
                .DisplayName = options.VersionId,
                .RootPath = workDir,
                .VersionId = options.VersionId
            }

            Dim req As New LaunchRequest With {
                .Instance = inst,
                .Session = session,
                .Java = java,
                .MaxMemoryMb = options.MaxMemoryMb,
                .MinMemoryMb = options.MinMemoryMb,
                .JvmArguments = options.JvmArguments,
                .GcPreset = options.GcPreset,
                .WindowWidth = options.WindowWidth,
                .WindowHeight = options.WindowHeight,
                .FullScreen = options.FullScreen,
                .NativesDirectory = resolved.NativesDirectory,
                .AssetsDirectory = _layout.AssetsDir,
                .AssetIndex = resolved.AssetIndexName,
                .LibrariesDirectory = _layout.LibrariesDir,
                .VersionType = options.VersionType
            }

            If options.ExtraJvmArgs IsNot Nothing Then req.ExtraJvmArgs = options.ExtraJvmArgs
            If options.ExtraGameArgs IsNot Nothing Then req.ExtraGameArgs = options.ExtraGameArgs
            Return req
        End Function

        Private Shared Sub Emit(onProgress As Action(Of Double, String), percent As Double, message As String)
            If onProgress IsNot Nothing Then onProgress(Math.Max(0, Math.Min(100, percent)), message)
        End Sub

        Private Shared Function DescribeRuntimes(items As List(Of JavaRuntime)) As String
            If items Is Nothing OrElse items.Count = 0 Then Return "无"
            Dim parts As New List(Of String)
            For Each rt In items
                parts.Add("Java " & rt.MajorVersion & " @ " & rt.Path)
            Next
            Return String.Join("；", parts)
        End Function

    End Class

End Namespace
