Imports System
Imports System.Reflection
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

            Dim app As New Application()
            app.ShutdownMode = ShutdownMode.OnMainWindowClose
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
        ''' Load Lodestone.Core from this assembly's resources. The handler is
        ''' registered before the first reference to a core type, and the probe
        ''' method must stay separate so the JIT does not need the assembly while
        ''' compiling Main itself.
        ''' </summary>
        Private Function ResolveEmbeddedCore(sender As Object, args As ResolveEventArgs) As Assembly
            Dim requested As New AssemblyName(args.Name)
            If Not String.Equals(requested.Name, CoreAssemblyName, StringComparison.OrdinalIgnoreCase) Then
                Return Nothing
            End If

            Dim stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Lodestone.Core.dll")
            If stream Is Nothing Then Return Nothing

            Try
                Dim buffer(CInt(stream.Length) - 1) As Byte
                Dim read As Integer = 0
                While read < buffer.Length
                    Dim n = stream.Read(buffer, read, buffer.Length - read)
                    If n <= 0 Then Exit While
                    read += n
                End While
                Return Assembly.Load(buffer)
            Catch
                Return Nothing
            Finally
                stream.Dispose()
            End Try
        End Function

    End Module

End Namespace
