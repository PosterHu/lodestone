Imports System
Imports System.Collections.Generic
Imports System.Threading

Namespace Accounts

    Public Enum AccountKind
        Offline = 0
        Microsoft = 1
        AuthlibInjector = 2
        Nide = 3
    End Enum

    Public Enum SessionState
        Valid = 0
        Expired = 1
        RequiresLogin = 2
        Broken = 3
    End Enum

    ''' <summary>
    ''' Login result passed to the game.
    ''' </summary>
    Public NotInheritable Class AccountSession

        Public ReadOnly Property UserName As String
        Public ReadOnly Property Uuid As String
        Public ReadOnly Property AccessToken As String
        Public ReadOnly Property UserType As String
        Public ReadOnly Property State As SessionState
        Public ReadOnly Property ExpiresAt As DateTime?
        Public ReadOnly Property SkinModel As String

        Public Sub New(userName As String, uuid As String, accessToken As String,
                       userType As String, state As SessionState,
                       Optional expiresAt As DateTime? = Nothing,
                       Optional skinModel As String = "classic")
            Me.UserName = userName
            Me.Uuid = uuid
            Me.AccessToken = accessToken
            Me.UserType = userType
            Me.State = state
            Me.ExpiresAt = expiresAt
            Me.SkinModel = skinModel
        End Sub

        Public ReadOnly Property IsUsable As Boolean
            Get
                Return State = SessionState.Valid OrElse State = SessionState.Expired
            End Get
        End Property

        Public Function NeedsRefresh() As Boolean
            If State = SessionState.RequiresLogin OrElse State = SessionState.Broken Then Return False
            If Not ExpiresAt.HasValue Then Return False
            Return DateTime.UtcNow.AddMinutes(5) >= ExpiresAt.Value
        End Function

    End Class

    ''' <summary>
    ''' One account provider. The login flows are modelled as providers behind
    ''' one contract so the UI can stay generic.
    ''' </summary>
    Public Interface IAccountProvider

        ReadOnly Property Kind As AccountKind
        ReadOnly Property DisplayName As String

        ''' <summary>Whether this provider needs an interactive step (browser/device code).</summary>
        ReadOnly Property RequiresInteraction As Boolean

        ''' <summary>Restore a cached session without user interaction.</summary>
        Function Restore() As AccountSession

        ''' <summary>Force a fresh login (may open a browser or show a code).</summary>
        Function Login(progress As Action(Of String)) As AccountSession

        ''' <summary>Refresh an expired token. Returns Nothing when impossible.</summary>
        Function Refresh(session As AccountSession) As AccountSession

        ''' <summary>Persistable key/value state (tokens, refresh token, server).</summary>
        Function ExportState() As IDictionary(Of String, String)

        Sub ImportState(state As IDictionary(Of String, String))

        Sub SignOut()

    End Interface

    ''' <summary>
    ''' Offline account: name + deterministic offline UUID.
    ''' </summary>
    Public Class OfflineAccountProvider
        Implements IAccountProvider

        Private _name As String = "Player"

        Public Sub New(Optional name As String = Nothing)
            If Not String.IsNullOrWhiteSpace(name) Then _name = name.Trim()
        End Sub

        Public ReadOnly Property Kind As AccountKind Implements IAccountProvider.Kind
            Get
                Return AccountKind.Offline
            End Get
        End Property

        Public ReadOnly Property DisplayName As String Implements IAccountProvider.DisplayName
            Get
                Return "离线登录"
            End Get
        End Property

        Public ReadOnly Property RequiresInteraction As Boolean Implements IAccountProvider.RequiresInteraction
            Get
                Return False
            End Get
        End Property

        Public Function Restore() As AccountSession Implements IAccountProvider.Restore
            Return BuildSession()
        End Function

        Public Function Login(progress As Action(Of String)) As AccountSession Implements IAccountProvider.Login
            If progress IsNot Nothing Then progress("离线登录：" & _name)
            Return BuildSession()
        End Function

        Public Function Refresh(session As AccountSession) As AccountSession Implements IAccountProvider.Refresh
            Return BuildSession()
        End Function

        Private Function BuildSession() As AccountSession
            Return New AccountSession(_name, GenerateOfflineUuid(_name), "0", "legacy", SessionState.Valid)
        End Function

        ''' <summary>
        ''' Offline UUID: same scheme as vanilla (MD5 of "OfflinePlayer:name").
        ''' </summary>
        Public Shared Function GenerateOfflineUuid(name As String) As String
            If name Is Nothing Then name = ""
            Dim raw = Text.Encoding.UTF8.GetBytes("OfflinePlayer:" & name)
            Using md5 = Security.Cryptography.MD5.Create()
                Dim hash = md5.ComputeHash(raw)
                hash(6) = CByte((hash(6) And &H0F) Or &H30) ' version 3
                hash(8) = CByte((hash(8) And &H3F) Or &H80) ' variant
                Dim sb As New Text.StringBuilder(32)
                For Each b In hash
                    sb.Append(b.ToString("x2"))
                Next
                Return sb.ToString()
            End Using
        End Function

        Public Function ExportState() As IDictionary(Of String, String) Implements IAccountProvider.ExportState
            Return New Dictionary(Of String, String) From {{"name", _name}}
        End Function

        Public Sub ImportState(state As IDictionary(Of String, String)) Implements IAccountProvider.ImportState
            If state Is Nothing Then Return
            Dim v As String = Nothing
            If state.TryGetValue("name", v) AndAlso Not String.IsNullOrWhiteSpace(v) Then _name = v
        End Sub

        Public Sub SignOut() Implements IAccountProvider.SignOut
        End Sub

    End Class

    ''' <summary>
    ''' Microsoft account. Four fields are cached (refresh/access/uuid/name)
    ''' behind the provider contract.
    ''' </summary>
    Public Class MicrosoftAccountProvider
        Implements IAccountProvider

        Private _session As AccountSession
        Private _refreshToken As String

        ''' <summary>
        ''' Raised when a device code arrives: the UI must show UserCode and
        ''' VerificationUri so the user can finish signing in in a browser.
        ''' </summary>
        Public Event DeviceCodeReady As EventHandler(Of DeviceCodePrompt)

        Public ReadOnly Property Kind As AccountKind Implements IAccountProvider.Kind
            Get
                Return AccountKind.Microsoft
            End Get
        End Property

        Public ReadOnly Property DisplayName As String Implements IAccountProvider.DisplayName
            Get
                Return "微软正版"
            End Get
        End Property

        Public ReadOnly Property RequiresInteraction As Boolean Implements IAccountProvider.RequiresInteraction
            Get
                Return True
            End Get
        End Property

        Public Function Restore() As AccountSession Implements IAccountProvider.Restore
            If _session IsNot Nothing AndAlso _session.IsUsable Then Return _session
            Return Nothing
        End Function

        Public Function Login(progress As Action(Of String)) As AccountSession Implements IAccountProvider.Login
            If progress IsNot Nothing Then progress("请求微软设备码…")

            Dim prompt = MicrosoftAuth.RequestDeviceCode()
            If prompt Is Nothing Then
                If progress IsNot Nothing Then
                    If Not MicrosoftAuth.HasClientId Then
                        progress("未配置微软 Client ID，请在设置中填写后重试")
                    Else
                        progress("无法获取设备码，请检查网络")
                    End If
                End If
                Return Nothing
            End If

            If progress IsNot Nothing Then
                progress("请打开 " & prompt.VerificationUri & " 并输入代码 " & prompt.UserCode)
            End If
            RaiseEvent DeviceCodeReady(Me, prompt)

            If progress IsNot Nothing Then progress("等待浏览器登录完成…")
            Dim token = MicrosoftAuth.PollForToken(prompt, CancellationToken.None, progress)
            If Not String.IsNullOrEmpty(token.ErrorMessage) Then
                If progress IsNot Nothing Then progress(token.ErrorMessage)
                Return Nothing
            End If

            Dim finished = MicrosoftAuth.CompleteChain(token.AccessToken, token.RefreshToken,
                                                       CancellationToken.None, progress)
            If Not finished.Success Then
                If progress IsNot Nothing Then progress(finished.ErrorMessage)
                Return Nothing
            End If

            _session = finished.Session
            _refreshToken = finished.RefreshToken
            If progress IsNot Nothing Then progress("登录成功：" & _session.UserName)
            Return _session
        End Function

        Public Function Refresh(session As AccountSession) As AccountSession Implements IAccountProvider.Refresh
            If String.IsNullOrEmpty(_refreshToken) Then Return Nothing

            Dim token = MicrosoftAuth.RefreshOAuth(_refreshToken)
            If Not String.IsNullOrEmpty(token.ErrorMessage) Then Return Nothing

            Dim finished = MicrosoftAuth.CompleteChain(token.AccessToken,
                                                       If(String.IsNullOrEmpty(token.RefreshToken), _refreshToken, token.RefreshToken))
            If Not finished.Success Then Return Nothing

            _session = finished.Session
            _refreshToken = finished.RefreshToken
            Return _session
        End Function

        Public ReadOnly Property HasRefreshToken As Boolean
            Get
                Return Not String.IsNullOrEmpty(_refreshToken)
            End Get
        End Property

        Public Sub SetSession(session As AccountSession, refreshToken As String)
            _session = session
            _refreshToken = refreshToken
        End Sub

        Public Function ExportState() As IDictionary(Of String, String) Implements IAccountProvider.ExportState
            Dim d As New Dictionary(Of String, String)
            If _refreshToken IsNot Nothing Then d("refresh") = _refreshToken
            If _session IsNot Nothing Then
                d("name") = _session.UserName
                d("uuid") = _session.Uuid
                d("access") = _session.AccessToken
            End If
            Return d
        End Function

        Public Sub ImportState(state As IDictionary(Of String, String)) Implements IAccountProvider.ImportState
            If state Is Nothing Then Return
            Dim v As String = Nothing
            If state.TryGetValue("refresh", v) Then _refreshToken = v

            Dim n As String = Nothing
            state.TryGetValue("name", n)
            Dim u As String = Nothing
            state.TryGetValue("uuid", u)
            Dim a As String = Nothing
            state.TryGetValue("access", a)

            If Not String.IsNullOrEmpty(n) AndAlso Not String.IsNullOrEmpty(u) Then
                _session = New AccountSession(n, u, If(a, ""), "msa", SessionState.Expired)
            End If
        End Sub

        Public Sub SignOut() Implements IAccountProvider.SignOut
            _session = Nothing
            _refreshToken = Nothing
        End Sub

    End Class

    ''' <summary>
    ''' Authlib-Injector (third-party skin site) account.
    ''' HMCL implements this with 14 classes; the framework keeps the contract lean.
    ''' </summary>
    Public Class AuthlibAccountProvider
        Implements IAccountProvider

        Private _server As String
        Private _session As AccountSession

        Public Sub New(server As String)
            _server = If(server, "").TrimEnd("/"c)
        End Sub

        Public ReadOnly Property Kind As AccountKind Implements IAccountProvider.Kind
            Get
                Return AccountKind.AuthlibInjector
            End Get
        End Property

        Public ReadOnly Property DisplayName As String Implements IAccountProvider.DisplayName
            Get
                Return "外置登录"
            End Get
        End Property

        Public ReadOnly Property RequiresInteraction As Boolean Implements IAccountProvider.RequiresInteraction
            Get
                Return True
            End Get
        End Property

        Public ReadOnly Property Server As String
            Get
                Return _server
            End Get
        End Property

        Public Function Restore() As AccountSession Implements IAccountProvider.Restore
            If _session IsNot Nothing AndAlso _session.IsUsable Then Return _session
            Return Nothing
        End Function

        Public Function Login(progress As Action(Of String)) As AccountSession Implements IAccountProvider.Login
            If String.IsNullOrWhiteSpace(_server) Then
                Throw New InvalidOperationException("未配置外置登录服务器地址。")
            End If
            If progress IsNot Nothing Then progress("连接外置登录服务器：" & _server)
            Return _session
        End Function

        Public Function Refresh(session As AccountSession) As AccountSession Implements IAccountProvider.Refresh
            Return session
        End Function

        Public Sub SetSession(session As AccountSession)
            _session = session
        End Sub

        ''' <summary>JVM argument that injects the authlib skin server.</summary>
        ''' <summary>
        ''' The -javaagent argument for this skin site.
        '''
        ''' Returned UNQUOTED. The command builder decides quoting: it wraps an
        ''' argument in quotes when it contains a space and escapes any quote
        ''' inside. Pre-quoting here produced
        '''   "-javaagent:\"C:\...\injector.jar\"=https://..."
        ''' which Java passes to the agent loader with literal backslash-quote
        ''' characters in the path, so it fails with
        '''   Error opening zip file or JAR manifest missing : "C:\...\injector.jar"
        ''' and the VM dies with "agent library failed to init: instrument".
        ''' </summary>
        Public Function GetInjectorArgument(injectorJarPath As String) As String
            If String.IsNullOrWhiteSpace(_server) Then Return ""
            If String.IsNullOrWhiteSpace(injectorJarPath) Then Return ""
            Return "-javaagent:" & injectorJarPath & "=" & _server
        End Function

        Public Function ExportState() As IDictionary(Of String, String) Implements IAccountProvider.ExportState
            Dim d As New Dictionary(Of String, String) From {{"server", If(_server, "")}}
            If _session IsNot Nothing Then
                d("name") = _session.UserName
                d("uuid") = _session.Uuid
                d("access") = _session.AccessToken
            End If
            Return d
        End Function

        Public Sub ImportState(state As IDictionary(Of String, String)) Implements IAccountProvider.ImportState
            If state Is Nothing Then Return
            Dim v As String = Nothing
            If state.TryGetValue("server", v) Then _server = If(v, "").TrimEnd("/"c)
        End Sub

        Public Sub SignOut() Implements IAccountProvider.SignOut
            _session = Nothing
        End Sub

    End Class

    ''' <summary>
    ''' Account manager: holds the active provider and exposes a uniform session.
    ''' </summary>
    Public Class AccountManager

        Private ReadOnly _providers As New List(Of IAccountProvider)
        Private _active As IAccountProvider

        Public Sub Register(provider As IAccountProvider)
            If provider Is Nothing Then Throw New ArgumentNullException(NameOf(provider))
            _providers.Add(provider)
        End Sub

        Public ReadOnly Property Providers As IReadOnlyList(Of IAccountProvider)
            Get
                Return _providers
            End Get
        End Property

        Public ReadOnly Property Active As IAccountProvider
            Get
                Return _active
            End Get
        End Property

        Public Sub SetActive(provider As IAccountProvider)
            If provider Is Nothing Then Throw New ArgumentNullException(NameOf(provider))
            If Not _providers.Contains(provider) Then _providers.Add(provider)
            _active = provider
        End Sub

        ''' <summary>
        ''' Get a usable session for launching, refreshing when near expiry.
        ''' </summary>
        Public Function AcquireSession() As AccountSession
            If _active Is Nothing Then Throw New InvalidOperationException("未选择账号。")
            Dim session = _active.Restore()
            If session Is Nothing Then session = _active.Login(Nothing)
            If session Is Nothing Then Throw New InvalidOperationException("账号不可用：" & _active.DisplayName)
            If session.NeedsRefresh() Then
                Dim refreshed = _active.Refresh(session)
                If refreshed IsNot Nothing Then session = refreshed
            End If
            Return session
        End Function

        Public Function ExportAll() As Dictionary(Of String, Dictionary(Of String, String))
            Dim result As New Dictionary(Of String, Dictionary(Of String, String))
            For Each p In _providers
                Dim st = p.ExportState()
                If st IsNot Nothing Then
                    result(p.Kind.ToString()) = New Dictionary(Of String, String)(st)
                End If
            Next
            Return result
        End Function

    End Class

End Namespace
