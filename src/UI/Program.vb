Imports System
Imports System.Reflection
Imports System.Runtime.CompilerServices
Imports System.Windows

Namespace Lodestone.UI

    ''' <summary>
    ''' Entry point. The VB WPF template normally relies on My.Application to
    ''' start the app, but this project sets MyType=Empty (see AI-BRIEF section
    ''' 6), so startup is explicit. Keeping it here also makes the STA thread
    ''' requirement visible instead of implicit.
    '''
    ''' The core library is embedded in this exe rather than shipped beside it,
    ''' so the deliverable is one file. That requires resolving it by hand
    ''' before any type from it is touched.
    ''' </summary>
    Public Module Program

        Private Const CoreAssemblyName As String = "Lodestone.Core"

        <STAThread>
        Public Sub Main()
            ' VB requires AddHandler; the C# "+=" form is parsed as an attempt
            ' to call the event and fails with BC32022.
            AddHandler AppDomain.CurrentDomain.AssemblyResolve, AddressOf ResolveEmbeddedCore

            ' Last-resort handlers. Without these an exception on a worker thread
            ' or the dispatcher terminates the process with 0xE0434352 and the
            ' window simply disappears — the user sees nothing and cannot report
            ' anything useful. These never swallow the error: they show it, log
            ' it, and keep the launcher alive where that is safe.
            AddHandler AppDomain.CurrentDomain.UnhandledException, AddressOf OnDomainUnhandled
            AddHandler System.Threading.Tasks.TaskScheduler.UnobservedTaskException, AddressOf OnUnobservedTask

            ' Must stay a separate method call. Any Core type referenced from Main
            ' itself makes the JIT resolve Lodestone.Core while compiling Main --
            ' before the handler above can ever run -- so a copy of the exe with
            ' no Core.dll beside it died at startup with "could not load
            ' Lodestone.Core". Keeping the work in its own method means Main's body
            ' needs no Core reference at all, so JIT defers that until after the
            ' resolver is registered.
            RunApp()
        End Sub

        <MethodImpl(MethodImplOptions.NoInlining)>
        Private Sub RunApp()
            Dim app As New Application()
            app.ShutdownMode = ShutdownMode.OnMainWindowClose
            AddHandler app.DispatcherUnhandledException, AddressOf OnDispatcherUnhandled
            ' Theme palettes live at Application scope so secondary windows such
            ' as CrashDialog can resolve the same role brushes as MainWindow.
            app.Resources.MergedDictionaries.Add(
                New ResourceDictionary With {.Source = New Uri("/Lodestone;component/src/UI/Theme/Light.xaml", UriKind.Relative)})
            app.Resources.MergedDictionaries.Add(
                New ResourceDictionary With {.Source = New Uri("/Lodestone;component/src/UI/Theme/Styles.xaml", UriKind.Relative)})
            Dim window As New MainWindow()
            app.MainWindow = window
            app.Run(window)
        End Sub

        ''' <summary>
        ''' Show a crash instead of vanishing. Runs on the UI thread when WPF
        ''' routes the error here; the message is also appended to the log so it
        ''' survives the dialog being dismissed.
        ''' </summary>
        Private Sub OnDispatcherUnhandled(sender As Object, e As System.Windows.Threading.DispatcherUnhandledExceptionEventArgs)
            Try
                ReportFatal("界面线程未处理异常", e.Exception)
                e.Handled = True
            Catch
                ' If even the dialog fails there is nothing left to do but let it go.
            End Try
        End Sub

        ''' <summary>
        ''' A worker-thread exception cannot be recovered from: the CLR is about
        ''' to tear the process down. Tell the user before it does, because the
        ''' alternative is a window that silently disappears.
        ''' </summary>
        Private Sub OnDomainUnhandled(sender As Object, e As UnhandledExceptionEventArgs)
            Try
                Dim ex = TryCast(e.ExceptionObject, Exception)
                ReportFatal("后台线程未处理异常", ex)
            Catch
            End Try
        End Sub

        Private Sub OnUnobservedTask(sender As Object, e As System.Threading.Tasks.UnobservedTaskExceptionEventArgs)
            Try
                ' Not fatal on .NET 4.8, but it still means a download or install
                ' failed silently. Surface it rather than leaving a dead task.
                AppendFatal("[后台任务异常] " & If(e.Exception IsNot Nothing, e.Exception.ToString(), "未知"))
                e.SetObserved()
            Catch
            End Try
        End Sub

        Private Sub ReportFatal(title As String, ex As Exception)
            Dim detail = If(ex IsNot Nothing, ex.ToString(), "未知错误")
            AppendFatal("[" & title & "] " & detail)
            MessageBox.Show(
                title & "：" & Environment.NewLine & Environment.NewLine &
                If(ex IsNot Nothing, ex.Message, "未知错误") & Environment.NewLine & Environment.NewLine &
                "详细信息已写入运行日志（更多 → 日志）。" & Environment.NewLine &
                "如果原因是游戏目录不可写，请在「设置 → 目录与身份」里换一个可写目录。",
                "Lodestone",
                MessageBoxButton.OK, MessageBoxImage.Error)
        End Sub

        ''' <summary>Best-effort crash log next to the config, independent of the UI.</summary>
        Private Sub AppendFatal(line As String)
            Try
                Dim dir = Lodestone.UI.LauncherConfig.ConfigDir
                If Not IO.Directory.Exists(dir) Then IO.Directory.CreateDirectory(dir)
                IO.File.AppendText(IO.Path.Combine(dir, "crash.log")).WriteLine(
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") & "  " & line)
            Catch
            End Try
        End Sub

        ''' <summary>
        ''' Load Lodestone.Core from this assembly's resources. The handler is
        ''' registered before the first reference to a core type, and the probe
        ''' method must stay separate so the JIT does not need the assembly while
        ''' compiling Main itself.
        ''' </summary>
        Private Function ResolveEmbeddedCore(sender As Object, args As ResolveEventArgs) As Assembly
            Dim requested As New AssemblyName(args.Name)
            AppendFatal("[resolve] 请求: " & args.Name)
            If Not String.Equals(requested.Name, CoreAssemblyName, StringComparison.OrdinalIgnoreCase) Then
                Return Nothing
            End If

            Dim execAsm = Assembly.GetExecutingAssembly()
            AppendFatal("[resolve] executing asm: " & execAsm.FullName & " loc=" &
                        If(execAsm.Location, "<null>"))
            AppendFatal("[resolve] 可用资源: " & String.Join(", ", execAsm.GetManifestResourceNames()))

            Dim stream = execAsm.GetManifestResourceStream("Lodestone.Core.dll")
            If stream Is Nothing Then
                AppendFatal("[resolve] 资源 Lodestone.Core.dll 取不到")
                Return Nothing
            End If

            Try
                Dim buffer(CInt(stream.Length) - 1) As Byte
                Dim read As Integer = 0
                While read < buffer.Length
                    Dim n = stream.Read(buffer, read, buffer.Length - read)
                    If n <= 0 Then Exit While
                    read += n
                End While
                Return Assembly.Load(buffer)
            Catch ex As Exception
                ' Swallowing this used to be silent: the launcher then failed with
                ' "could not load Lodestone.Core" and no hint why. Record the real
                ' reason so it is diagnosable from the crash log.
                AppendFatal("[核心库加载失败] " & ex.ToString())
                Return Nothing
            Finally
                stream.Dispose()
            End Try
        End Function

    End Module

End Namespace
