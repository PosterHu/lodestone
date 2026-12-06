Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Accounts

    ''' <summary>One character owned by an authlib account.</summary>
    Public Class AuthlibProfile
        Public Property Uuid As String = ""
        Public Property UserName As String = ""
    End Class

    ''' <summary>Result of an authlib-injector (Yggdrasil) call.</summary>
    Public Class AuthlibResult
        Public Property Success As Boolean = False
        Public Property UserName As String = ""
        Public Property Uuid As String = ""
        Public Property AccessToken As String = ""
        Public Property ClientToken As String = ""
        ''' <summary>Server-side reason, e.g. ForbiddenOperationException.</summary>
        Public Property ErrorCode As String = ""
        Public Property ErrorMessage As String = ""
        ''' <summary>
        ''' Every character the account owns. Populated on success too, so a UI can
        ''' offer a picker instead of silently taking the first one.
        ''' </summary>
        Public Property AvailableProfiles As New List(Of AuthlibProfile)
    End Class

    ''' <summary>
    ''' authlib-injector / Yggdrasil authentication. Third-party skin sites
    ''' (LittleSkin, Blessing Skin, ...) implement this same protocol, so one
    ''' client covers all of them.
    '''
    ''' Endpoints live under an API root that differs per deployment: LittleSkin
    ''' serves /api/yggdrasil, Blessing Skin deployments often serve the site
    ''' root, and a user may paste the API root directly. Assuming "root + path"
    ''' silently yields HTML or 404s, so the root is discovered from metadata
    ''' that must parse as JSON and carry a signature key.
    ''' </summary>
    Public NotInheritable Class AuthlibAuth

        ''' <summary>
        ''' Resolved API roots, keyed by the normalised server address. Discovery
        ''' costs one request, so it is cached for the process lifetime.
        ''' </summary>
        Private Shared ReadOnly RootCache As New Dictionary(Of String, String)
        Private Shared ReadOnly RootLock As New Object()

        ''' <summary>
        ''' POST /authserver/authenticate — username + password login.
        '''
        ''' preferredProfileName picks a character when the account owns several.
        ''' An empty value takes the first one, which is what a single-character
        ''' account gets anyway.
        ''' </summary>
        Public Shared Function Authenticate(server As String, userName As String, password As String,
                                            clientToken As String,
                                            Optional cancellation As CancellationToken = Nothing,
                                            Optional preferredProfileName As String = Nothing) As AuthlibResult
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            If String.IsNullOrEmpty(baseUrl) Then
                Return New AuthlibResult With {.ErrorMessage = "服务器地址为空"}
            End If

            If String.IsNullOrEmpty(clientToken) Then clientToken = Guid.NewGuid().ToString("N")

            Dim body = "{""username"":""" & Escape(userName) & """,""password"":""" & Escape(password) &
                       """,""clientToken"":""" & Escape(clientToken) & """,""agent"":{""name"":""Minecraft"",""version"":1}}"

            Dim res = HttpPost.PostJson(baseUrl & "/authserver/authenticate", body, Nothing, cancellation)
            Return ParseAuthResponse(res, clientToken, preferredProfileName)
        End Function

        ''' <summary>
        ''' POST /authserver/refresh — renew without the password, and the way to
        ''' bind a character to a token.
        '''
        ''' An account owning several characters authenticates with an unbound
        ''' token: the server answers 200 but validate returns 403 and refresh
        ''' says "has no profile assigned". Binding needs BOTH id and name in
        ''' selectedProfile — LittleSkin answers 400 to an id-only object, which
        ''' is why the profile name has to be carried along.
        ''' </summary>
        Public Shared Function Refresh(server As String, accessToken As String, clientToken As String,
                                       Optional cancellation As CancellationToken = Nothing,
                                       Optional profileId As String = Nothing,
                                       Optional profileName As String = Nothing) As AuthlibResult
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            If String.IsNullOrEmpty(accessToken) Then
                Return New AuthlibResult With {.ErrorMessage = "访问令牌为空"}
            End If

            Dim body = "{""accessToken"":""" & Escape(accessToken) & """,""clientToken"":""" &
                       Escape(clientToken) & """"
            If Not String.IsNullOrWhiteSpace(profileId) Then
                body &= ",""selectedProfile"":{""id"":""" & Escape(profileId.Trim()) & """"
                If Not String.IsNullOrWhiteSpace(profileName) Then
                    body &= ",""name"":""" & Escape(profileName.Trim()) & """"
                End If
                body &= "}"
            End If
            body &= "}"

            Dim res = HttpPost.PostJson(baseUrl & "/authserver/refresh", body, Nothing, cancellation)
            Return ParseAuthResponse(res, clientToken)
        End Function

        ''' <summary>
        ''' Authenticate, then bind the chosen character.
        '''
        ''' This is the call a launcher should use. authenticate alone leaves a
        ''' multi-character account with a token the session server rejects, which
        ''' shows up as "Invalid session" in game rather than as a login error, so
        ''' the binding is done here instead of leaving it to the caller.
        ''' </summary>
        Public Shared Function Login(server As String, userName As String, password As String,
                                     clientToken As String,
                                     Optional preferredProfileName As String = Nothing,
                                     Optional cancellation As CancellationToken = Nothing) As AuthlibResult

            Dim auth = Authenticate(server, userName, password, clientToken, cancellation, preferredProfileName)
            If Not auth.Success Then Return auth

            ' Already bound: nothing to do.
            If Validate(server, auth.AccessToken, auth.ClientToken, cancellation) Then Return auth

            Dim bound = Refresh(server, auth.AccessToken, auth.ClientToken, cancellation,
                                auth.Uuid, auth.UserName)
            If Not bound.Success Then
                ' Keep the authenticate result but surface why binding failed: the
                ' token exists, it just will not be accepted for play.
                auth.ErrorCode = bound.ErrorCode
                auth.ErrorMessage = "令牌未能绑定角色：" & bound.ErrorMessage
                Return auth
            End If

            ' Refresh returns a fresh token; keep the profile list from authenticate.
            bound.AvailableProfiles = auth.AvailableProfiles
            If String.IsNullOrEmpty(bound.UserName) Then bound.UserName = auth.UserName
            If String.IsNullOrEmpty(bound.Uuid) Then bound.Uuid = auth.Uuid
            Return bound
        End Function

        ''' <summary>POST /authserver/validate — cheap token liveness check.</summary>
        Public Shared Function Validate(server As String, accessToken As String, clientToken As String,
                                        Optional cancellation As CancellationToken = Nothing) As Boolean
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            Dim body = "{""accessToken"":""" & Escape(accessToken) & """,""clientToken"":""" &
                       Escape(clientToken) & """}"
            Dim res = HttpPost.PostJson(baseUrl & "/authserver/validate", body, Nothing, cancellation)
            Return res.Success AndAlso res.StatusCode = 204
        End Function

        ''' <summary>POST /authserver/invalidate — sign out server-side.</summary>
        Public Shared Function Invalidate(server As String, accessToken As String, clientToken As String,
                                          Optional cancellation As CancellationToken = Nothing) As Boolean
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            Dim body = "{""accessToken"":""" & Escape(accessToken) & """,""clientToken"":""" &
                       Escape(clientToken) & """}"
            Dim res = HttpPost.PostJson(baseUrl & "/authserver/invalidate", body, Nothing, cancellation)
            Return res.Success
        End Function

        ''' <summary>
        ''' Resolves the canonical name and UUID. Returns an empty result when the
        ''' name is unknown.
        '''
        ''' POST /api/profiles/minecraft with a name array is the form that every
        ''' deployment answers; the GET /api/profiles/minecraft/&lt;name&gt; variant is
        ''' not implemented by LittleSkin and returns a route-not-found 404.
        ''' </summary>
        Public Shared Function LookupProfile(server As String, userName As String,
                                             Optional cancellation As CancellationToken = Nothing) As AuthlibResult
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            If String.IsNullOrEmpty(userName) Then
                Return New AuthlibResult With {.ErrorMessage = "用户名为空"}
            End If

            Dim body = "[""" & Uri.EscapeDataString(userName) & """]"
            Dim res = HttpPost.PostJson(baseUrl & "/api/profiles/minecraft", body, Nothing, cancellation)
            If Not res.Success Then
                Return New AuthlibResult With {.ErrorMessage = If(res.ErrorMessage, "查询失败")}
            End If

            Dim arr = JsonAccess.Arr(ParseOrNothing(res.Body))
            If arr Is Nothing Then
                Return New AuthlibResult With {.ErrorMessage = "响应无法解析"}
            End If

            ' An empty array means "no such name", which is not an error.
            If arr.Count = 0 Then
                Return New AuthlibResult With {.Success = False, .ErrorMessage = "未找到该玩家"}
            End If

            Dim item = JsonAccess.Obj(arr(0))
            Return New AuthlibResult With {
                .Success = True,
                .UserName = JsonAccess.StrPath(item, "name"),
                .Uuid = JsonAccess.StrPath(item, "id")
            }
        End Function

        ''' <summary>
        ''' Reads the server metadata that authlib-injector consumes, including
        ''' the signature keys the launcher must pass to the java agent.
        ''' </summary>
        Public Shared Function GetMetadata(server As String,
                                           Optional cancellation As CancellationToken = Nothing) As String
            Dim root = ResolveApiRoot(server, cancellation)
            If String.IsNullOrEmpty(root) Then Return ""
            Dim res = HttpPost.Get(root, Nothing, cancellation)
            If Not res.Success Then Return ""
            Return res.Body
        End Function

        ''' <summary>
        ''' Finds the API root for a server. Tries, in order: the address as
        ''' given, the address with /api/yggdrasil appended, and the site root.
        ''' A candidate only wins when it answers with JSON carrying
        ''' signaturePublickey — HTML pages and route-not-found bodies are
        ''' rejected, which is why a bare status check is not enough.
        ''' </summary>
        Public Shared Function ResolveApiRoot(server As String,
                                              Optional cancellation As CancellationToken = Nothing) As String
            Dim given = NormalizeServer(server)
            If String.IsNullOrEmpty(given) Then Return ""

            SyncLock RootLock
                Dim cached As String = Nothing
                If RootCache.TryGetValue(given, cached) Then Return cached
            End SyncLock

            Dim candidates As New List(Of String) From {given}
            If Not given.EndsWith("/api/yggdrasil", StringComparison.OrdinalIgnoreCase) Then
                candidates.Add(given & "/api/yggdrasil")
            End If
            ' A user who pasted a deep link still deserves the site root tried.
            Dim siteRoot = SiteRootOf(given)
            If candidates.IndexOf(siteRoot) < 0 Then candidates.Add(siteRoot)

            For Each candidate In candidates
                Dim res = HttpPost.Get(candidate, Nothing, cancellation)
                If Not res.Success Then Continue For
                Dim node = ParseOrNothing(res.Body)
                If node Is Nothing Then Continue For
                Dim key = JsonAccess.StrPath(node, "signaturePublickey")
                If String.IsNullOrEmpty(key) Then Continue For

                SyncLock RootLock
                    RootCache(given) = candidate
                End SyncLock
                Return candidate
            Next

            ' Nothing verified: fall back to the given address so callers still
            ' get a real HTTP error to report instead of a blank "bad address".
            Return given
        End Function

        ''' <summary>scheme://host from a possibly deeper URL.</summary>
        Private Shared Function SiteRootOf(url As String) As String
            Try
                Dim uri As New Uri(url)
                Return uri.GetLeftPart(UriPartial.Authority)
            Catch
                Return url
            End Try
        End Function

        ''' <summary>Normalises to scheme://host[/path] without a trailing slash.</summary>
        Public Shared Function NormalizeServer(server As String) As String
            If String.IsNullOrWhiteSpace(server) Then Return ""
            Dim s = server.Trim()
            If Not s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) AndAlso
               Not s.StartsWith("https://", StringComparison.OrdinalIgnoreCase) Then
                s = "https://" & s
            End If
            Return s.TrimEnd("/"c)
        End Function

        ''' <summary>
        ''' Parses an authenticate/refresh success body without touching the
        ''' network. Exposed so the response rules (multi-character accounts,
        ''' explicit profile choice) can be tested offline; a suite that called
        ''' LittleSkin directly would fail whenever a third party is down.
        ''' </summary>
        Public Shared Function ParseAuthBody(body As String, clientToken As String,
                                             Optional preferredProfileName As String = Nothing) As AuthlibResult
            Dim fake As New HttpResult With {.Success = True, .StatusCode = 200, .Body = body}
            Return ParseAuthResponse(fake, clientToken, preferredProfileName)
        End Function

        ''' <summary>
        ''' Success bodies carry accessToken and the profiles the account owns.
        '''
        ''' selectedProfile is OPTIONAL in the Yggdrasil specification, and servers
        ''' leave it null whenever the account owns more than one character —
        ''' LittleSkin does exactly that. Requiring it made every multi-character
        ''' account fail with "服务器返回了无法识别的响应" even though the server
        ''' had returned 200 and a valid token. When it is absent, the first
        ''' availableProfiles entry is used; the caller can pick another with
        ''' selectedProfileName.
        ''' </summary>
        Private Shared Function ParseAuthResponse(res As HttpResult, clientToken As String,
                                                  Optional preferredProfileName As String = Nothing) As AuthlibResult
            Dim result As New AuthlibResult With {.ClientToken = clientToken}

            If Not String.IsNullOrEmpty(res.Body) Then
                Dim node = ParseOrNothing(res.Body)
                If node IsNot Nothing Then
                    Dim token = JsonAccess.StrPath(node, "accessToken")
                    Dim selected = JsonAccess.Obj(JsonAccess.Path(node, "selectedProfile"))

                    ' Fall back to availableProfiles. A JSON null parses to
                    ' Nothing, which is the multi-character case.
                    Dim available = JsonAccess.ArrPath(node, "availableProfiles")
                    If available IsNot Nothing AndAlso available.Count > 0 Then
                        If Not String.IsNullOrWhiteSpace(preferredProfileName) Then
                            For Each entry In available
                                Dim entryName = JsonAccess.StrPath(entry, "name")
                                If String.Equals(entryName, preferredProfileName.Trim(),
                                                  StringComparison.OrdinalIgnoreCase) Then
                                    selected = JsonAccess.Obj(entry)
                                    Exit For
                                End If
                            Next
                            ' A name that does not exist is the caller's mistake, and
                            ' silently using another character would log the user in
                            ' as somebody else. Say so instead.
                            ' NOTE: corner brackets, not full-width quotes — VB reads
                            ' U+201C/U+201D as string delimiters, which turns the
                            ' concatenation below into literal text.
                            If selected Is Nothing Then
                                result.ErrorCode = "ProfileNotFound"
                                result.ErrorMessage = "账号下没有名为 「" & preferredProfileName &
                                                      "」 的角色。可选角色：" & ProfileNames(available)
                                result.AvailableProfiles = ProfileListOf(available)
                                Return result
                            End If
                        ElseIf selected Is Nothing Then
                            selected = JsonAccess.Obj(available(0))
                        End If
                    End If

                    result.AvailableProfiles = ProfileListOf(available)

                    If Not String.IsNullOrEmpty(token) AndAlso selected IsNot Nothing Then
                        result.Success = True
                        result.AccessToken = token
                        result.UserName = JsonAccess.StrPath(selected, "name")
                        result.Uuid = JsonAccess.StrPath(selected, "id")
                        Return result
                    End If

                    result.ErrorCode = JsonAccess.StrPath(node, "error")
                    result.ErrorMessage = JsonAccess.StrPath(node, "errorMessage")
                    If String.IsNullOrEmpty(result.ErrorMessage) Then
                        result.ErrorMessage = result.ErrorCode
                    End If
                    If String.IsNullOrEmpty(result.ErrorMessage) Then
                        If Not String.IsNullOrEmpty(token) AndAlso available IsNot Nothing AndAlso available.Count = 0 Then
                            result.ErrorMessage = "该账号还没有创建角色，请先到皮肤站创建"
                        Else
                            result.ErrorMessage = "服务器返回了无法识别的响应"
                        End If
                    End If
                    Return result
                End If
            End If

            result.ErrorMessage = If(res.ErrorMessage, "服务器无响应")
            Return result
        End Function

        ''' <summary>Comma-joined character names, for an error message a user can act on.</summary>
        Private Shared Function ProfileNames(available As List(Of Object)) As String
            Dim names As New List(Of String)
            If available IsNot Nothing Then
                For Each entry In available
                    Dim n = JsonAccess.StrPath(entry, "name")
                    If Not String.IsNullOrEmpty(n) Then names.Add(n)
                Next
            End If
            Return String.Join("、", names.ToArray())
        End Function

        Private Shared Function ProfileListOf(available As List(Of Object)) As List(Of AuthlibProfile)
            Dim out As New List(Of AuthlibProfile)
            If available IsNot Nothing Then
                For Each entry In available
                    Dim p As New AuthlibProfile With {
                        .Uuid = JsonAccess.StrPath(entry, "id"),
                        .UserName = JsonAccess.StrPath(entry, "name")
                    }
                    If Not String.IsNullOrEmpty(p.Uuid) Then out.Add(p)
                Next
            End If
            Return out
        End Function

        Private Shared Function ParseOrNothing(text As String) As Object
            If String.IsNullOrWhiteSpace(text) Then Return Nothing
            Try
                Return Json.Parse(text)
            Catch
                Return Nothing
            End Try
        End Function

        Private Shared Function Escape(value As String) As String
            If value Is Nothing Then Return ""
            Dim sb As New StringBuilder(value.Length + 8)
            For Each ch In value
                Select Case ch
                    Case """"c
                        sb.Append("\""")
                    Case "\"c
                        sb.Append("\\")
                    Case Convert.ToChar(10)
                        sb.Append("\n")
                    Case Convert.ToChar(13)
                        sb.Append("\r")
                    Case Convert.ToChar(9)
                        sb.Append("\t")
                    Case Else
                        sb.Append(ch)
                End Select
            Next
            Return sb.ToString()
        End Function

    End Class

End Namespace
