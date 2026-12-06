Imports System
Imports System.Collections.Generic
Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading
Imports Lodestone.Crash

Namespace Launching

    ''' <summary>Raised for each line the game writes to stdout/stderr.</summary>
    Public Class GameLogEventArgs
        Inherits EventArgs

        Public ReadOnly Property Line As String
        Public ReadOnly Property IsError As Boolean

        Public Sub New(line As String, isError As Boolean)
            Me.Line = line
            Me.IsError = isError
        End Sub
    End Class

    ''' <summary>Raised once the process is gone and the report is ready.</summary>
    Public Class GameExitEventArgs
        Inherits EventArgs

        Public ReadOnly Property ExitCode As Integer
        Public ReadOnly Property RanFor As TimeSpan
        Public ReadOnly Property WasKilled As Boolean
        Public ReadOnly Property CrashReport As CrashReport
        Public ReadOnly Property LogPath As String
        Public ReadOnly Property CrashReportPath As String

        Public Sub New(exitCode As Integer, ranFor As TimeSpan, wasKilled As Boolean,
                       report As CrashReport, logPath As String, crashReportPath As String)
            Me.ExitCode = exitCode
            Me.RanFor = ranFor
            Me.WasKilled = wasKilled
            Me.CrashReport = report
            Me.LogPath = logPath
            Me.CrashReportPath = crashReportPath
        End Sub

        ''' <summary>201 usually means a clean quit; 0 happens too.</summary>
        Public ReadOnly Property LooksNormal As Boolean
            Get
                Return ExitCode = 0 OrElse ExitCode = 201
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Runs the game and watches it. Everything a launcher needs after the
    ''' click lives here: log capture, exit detection, and pulling the newest
    ''' crash report into the analyzer so the user gets advice instead of a
    ''' silent window close.
    '''
    ''' The monitor never blocks the caller: Start returns immediately and the
    ''' events fire on a background thread.
    ''' </summary>
    Public Class GameProcessMonitor

        Private ReadOnly _analyzer As CrashAnalyzer
        Private _process As Process
        Private _startedAt As DateTime
        Private _killed As Boolean
        Private _logPath As String
        Private _gate As New Object()
        Private _finished As Boolean

        ''' <summary>Where logs are written; defaults to &lt;gameRoot&gt;/logs.</summary>
        Public Property LogDirectory As String = ""
        ''' <summary>Seconds to wait for exit after a kill request.</summary>
        Public Property KillTimeoutMs As Integer = 15000
        ''' <summary>Keeps only the tail of very chatty logs in memory.</summary>
        Public Property MaxInMemoryLogChars As Integer = 4 * 1024 * 1024

        Public Event OutputLine As EventHandler(Of GameLogEventArgs)
        Public Event Exited As EventHandler(Of GameExitEventArgs)
        Public Event StateChanged As EventHandler

        Public Sub New(Optional analyzer As CrashAnalyzer = Nothing)
            _analyzer = If(analyzer, CrashAnalyzer.CreateDefault())
        End Sub

        ''' <summary>
        ''' The instance mods folder, handed to the analyser so a crash can name
        ''' the offending mod instead of only its id. Start() sets this from the
        ''' working directory when the caller has not.
        ''' </summary>
        Public Property ModsDirectory As String = ""

        Public ReadOnly Property IsRunning As Boolean
            Get
                Dim p = _process
                If p Is Nothing Then Return False
                Try
                    Return Not p.HasExited
                Catch
                    Return False
                End Try
            End Get
        End Property

        Public ReadOnly Property ProcessId As Integer
            Get
                Dim p = _process
                If p Is Nothing Then Return 0
                Try
                    Return p.Id
                Catch
                    Return 0
                End Try
            End Get
        End Property

        Public ReadOnly Property LogPath As String
            Get
                Return _logPath
            End Get
        End Property

        ''' <summary>
        ''' Starts java with the given arguments. The working directory must be
        ''' the game root: Minecraft resolves assets and saves relative to it.
        ''' </summary>
        Public Function Start(javaExe As String, arguments As String, workingDirectory As String) As Boolean
            If String.IsNullOrWhiteSpace(javaExe) Then Throw New ArgumentException("javaExe required", NameOf(javaExe))
            If String.IsNullOrWhiteSpace(workingDirectory) Then Throw New ArgumentException("workingDirectory required", NameOf(workingDirectory))
            If IsRunning Then Throw New InvalidOperationException("已有游戏进程在运行")

            If Not File.Exists(workingDirectory) Then Directory.CreateDirectory(workingDirectory)

            ' Attribution needs the mods folder to turn a mod id into a name.
            ' Only default it when the caller did not set it, so a caller
            ' that already knows better (per-instance mods dir) wins.
            If String.IsNullOrEmpty(ModsDirectory) AndAlso Not String.IsNullOrEmpty(workingDirectory) Then
                ModsDirectory = Path.Combine(workingDirectory, "mods")
            End If
            If _analyzer IsNot Nothing Then _analyzer.ModsDirectory = ModsDirectory

            ' Launchers get told "java" or a bare exe name often enough that a
            ' strict File.Exists check is wrong; resolve through the working
            ' directory and PATH first.
            Dim resolvedExe = ResolveExecutable(javaExe, workingDirectory)
            If String.IsNullOrEmpty(resolvedExe) Then
                Dim missing As New CrashReport With {
                    .Cause = CrashCause.JavaMissing,
                    .Confidence = Confidence.Certain,
                    .Title = "找不到 Java",
                    .Advice = "指定的 Java 路径不存在：" & javaExe
                }
                _logPath = ""
                RaiseExit(-1, False, missing, "")
                Return False
            End If

            If Not Directory.Exists(workingDirectory) Then Directory.CreateDirectory(workingDirectory)

            Dim logsDir = If(String.IsNullOrEmpty(LogDirectory), Path.Combine(workingDirectory, "logs"), LogDirectory)
            Directory.CreateDirectory(logsDir)
            _logPath = Path.Combine(logsDir, "lodestone-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & ".log")

            Dim info As New ProcessStartInfo() With {
                .FileName = resolvedExe,
                .Arguments = arguments,
                .WorkingDirectory = workingDirectory,
                .UseShellExecute = False,
                .CreateNoWindow = True,
                .RedirectStandardOutput = True,
                .RedirectStandardError = True,
                .StandardOutputEncoding = Encoding.UTF8,
                .StandardErrorEncoding = Encoding.UTF8
            }

            Dim proc As New Process()
            proc.StartInfo = info
            proc.EnableRaisingEvents = True

            Dim writer As StreamWriter = Nothing
            Try
                writer = New StreamWriter(_logPath, False, New UTF8Encoding(False))
            Catch
                writer = Nothing
            End Try

            AddHandler proc.OutputDataReceived,
                Sub(sender, e)
                    If e.Data Is Nothing Then Return
                    WriteLog(writer, e.Data)
                    RaiseOutput(e.Data, False)
                End Sub

            AddHandler proc.ErrorDataReceived,
                Sub(sender, e)
                    If e.Data Is Nothing Then Return
                    WriteLog(writer, e.Data)
                    RaiseOutput(e.Data, True)
                End Sub

            AddHandler proc.Exited,
                Sub(sender, e)
                    OnProcessExited(writer, workingDirectory)
                End Sub

            Try
                _process = proc
                _startedAt = DateTime.UtcNow
                _killed = False
                _finished = False
                proc.Start()
                proc.BeginOutputReadLine()
                proc.BeginErrorReadLine()
                RaiseState()
                Return True
            Catch ex As Exception
                Try
                    If writer IsNot Nothing Then writer.Dispose()
                Catch
                End Try
                _process = Nothing

                Dim report As New CrashReport With {
                    .Cause = CrashCause.JavaMissing,
                    .Confidence = Confidence.Likely,
                    .Title = "无法启动 Java",
                    .Advice = "启动进程失败：" & ex.Message
                }
                RaiseExit(-1, False, report, "")
                Return False
            End Try
        End Function

        ''' <summary>
        ''' Absolute path wins; otherwise try the working directory, then PATH.
        ''' Returns "" when nothing usable is found.
        ''' </summary>
        Private Shared Function ResolveExecutable(exe As String, workingDirectory As String) As String
            If String.IsNullOrWhiteSpace(exe) Then Return ""

            If Path.IsPathRooted(exe) Then
                Return If(File.Exists(exe), exe, "")
            End If

            Dim local = Path.Combine(workingDirectory, exe)
            If File.Exists(local) Then Return local

            Try
                Dim pathVar = Environment.GetEnvironmentVariable("PATH")
                If Not String.IsNullOrEmpty(pathVar) Then
                    For Each dir In pathVar.Split(Path.PathSeparator)
                        If String.IsNullOrWhiteSpace(dir) Then Continue For
                        Dim candidate = Path.Combine(dir.Trim(), exe)
                        If File.Exists(candidate) Then Return candidate
                    Next
                End If
            Catch
            End Try

            Return ""
        End Function

        ''' <summary>Ask the game to stop. Minecraft saves on SIGTERM-less kill, so warn first.</summary>
        Public Sub StopGame()
            Dim p = _process
            If p Is Nothing Then Return
            Try
                If p.HasExited Then Return
                _killed = True
                p.Kill()
            Catch
            End Try
        End Sub

        ''' <summary>Block until the game exits or the timeout elapses.</summary>
        Public Function WaitForExit(timeoutMs As Integer) As Boolean
            Dim p = _process
            If p Is Nothing Then Return True
            Try
                Return p.WaitForExit(Math.Max(0, timeoutMs))
            Catch
                Return True
            End Try
        End Function

        ' --------------------------------------------------------------

        Private Sub OnProcessExited(writer As StreamWriter, workingDirectory As String)
            SyncLock _gate
                If _finished Then Return
                _finished = True
            End SyncLock

            Try
                If writer IsNot Nothing Then
                    writer.Flush()
                    writer.Dispose()
                End If
            Catch
            End Try

            Dim exitCode As Integer = -1
            Try
                exitCode = _process.ExitCode
            Catch
            End Try

            Dim ranFor = DateTime.UtcNow - _startedAt

            RaiseState()

            ' A clean quit needs no analysis; anything else gets one.
            Dim report As CrashReport = Nothing
            Dim crashPath As String = ""
            If exitCode <> 0 AndAlso exitCode <> 201 Then
                crashPath = FindNewestCrashReport(workingDirectory)
                report = AnalyzeExit(workingDirectory, crashPath, exitCode)
            End If

            RaiseExit(exitCode, _killed, report, crashPath)
        End Sub

        ''' <summary>
        ''' Prefer the crash report the game wrote; fall back to our own log when
        ''' the game died before it could produce one.
        ''' </summary>
        Private Function AnalyzeExit(workingDirectory As String, crashPath As String,
                                     exitCode As Integer) As CrashReport
            If Not String.IsNullOrEmpty(crashPath) Then
                Try
                    Return _analyzer.AnalyzeFile(crashPath, exitCode)
                Catch
                End Try
            End If

            If Not String.IsNullOrEmpty(_logPath) AndAlso File.Exists(_logPath) Then
                Try
                    Return _analyzer.AnalyzeFile(_logPath, exitCode)
                Catch
                End Try
            End If

            Return New CrashReport With {
                .Cause = CrashCause.Unknown,
                .Confidence = Confidence.Guess,
                .ExitCode = exitCode,
                .Title = "游戏异常退出",
                .Advice = "退出码 " & exitCode & "，且没有找到日志"
            }
        End Function

        ''' <summary>Newest file in crash-reports/, or "" when there is none.</summary>
        Private Shared Function FindNewestCrashReport(workingDirectory As String) As String
            Try
                Dim dir = Path.Combine(workingDirectory, "crash-reports")
                If Not Directory.Exists(dir) Then Return ""

                Dim newest As String = ""
                Dim newestTime As DateTime = DateTime.MinValue

                For Each f In Directory.GetFiles(dir, "*.txt")
                    Dim t = File.GetLastWriteTimeUtc(f)
                    ' Only reports written after this run started are relevant;
                    ' the monitor sets _startedAt just before spawning.
                    If t > newestTime Then
                        newestTime = t
                        newest = f
                    End If
                Next

                If newest.Length = 0 Then Return ""
                ' Ignore stale reports older than a minute before launch.
                If newestTime < DateTime.UtcNow.AddHours(-6) Then Return ""
                Return newest
            Catch
                Return ""
            End Try
        End Function

        Private Sub WriteLog(writer As StreamWriter, line As String)
            If writer Is Nothing Then Return
            Try
                SyncLock _gate
                    writer.WriteLine(line)
                End SyncLock
            Catch
            End Try
        End Sub

        Private Sub RaiseOutput(line As String, isError As Boolean)
            Try
                RaiseEvent OutputLine(Me, New GameLogEventArgs(line, isError))
            Catch
            End Try
        End Sub

        Private Sub RaiseState()
            Try
                RaiseEvent StateChanged(Me, EventArgs.Empty)
            Catch
            End Try
        End Sub

        Private Sub RaiseExit(exitCode As Integer, wasKilled As Boolean, report As CrashReport, crashPath As String)
            Dim ranFor As TimeSpan = If(_startedAt = DateTime.MinValue, TimeSpan.Zero, DateTime.UtcNow - _startedAt)
            Try
                RaiseEvent Exited(Me, New GameExitEventArgs(exitCode, ranFor, wasKilled, report, _logPath, crashPath))
            Catch
            End Try
        End Sub

    End Class

End Namespace
