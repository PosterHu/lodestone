Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Accounts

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

        ''' <summary>POST /authserver/authenticate — username + password login.</summary>
        Public Shared Function Authenticate(server As String, userName As String, password As String,
                                            clientToken As String,
                                            Optional cancellation As CancellationToken = Nothing) As AuthlibResult
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            If String.IsNullOrEmpty(baseUrl) Then
                Return New AuthlibResult With {.ErrorMessage = "服务器地址为空"}
            End If

            If String.IsNullOrEmpty(clientToken) Then clientToken = Guid.NewGuid().ToString("N")

            Dim body = "{""username"":""" & Escape(userName) & """,""password"":""" & Escape(password) &
                       """,""clientToken"":""" & Escape(clientToken) & """,""agent"":{""name"":""Minecraft"",""version"":1}}"

            Dim res = HttpPost.PostJson(baseUrl & "/authserver/authenticate", body, Nothing, cancellation)
            Return ParseAuthResponse(res, clientToken)
        End Function

        ''' <summary>POST /authserver/refresh — renew without the password.</summary>
        Public Shared Function Refresh(server As String, accessToken As String, clientToken As String,
                                       Optional cancellation As CancellationToken = Nothing) As AuthlibResult
            Dim baseUrl = ResolveApiRoot(server, cancellation)
            If String.IsNullOrEmpty(accessToken) Then
                Return New AuthlibResult With {.ErrorMessage = "访问令牌为空"}
            End If

            Dim body = "{""accessToken"":""" & Escape(accessToken) & """,""clientToken"":""" &
                       Escape(clientToken) & """}"

            Dim res = HttpPost.PostJson(baseUrl & "/authserver/refresh", body, Nothing, cancellation)
            Return ParseAuthResponse(res, clientToken)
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
        ''' Success bodies carry accessToken and a selected profile; failures use
        ''' error/errorMessage with a 4xx code.
        ''' </summary>
        Private Shared Function ParseAuthResponse(res As HttpResult, clientToken As String) As AuthlibResult
            Dim result As New AuthlibResult With {.ClientToken = clientToken}

            If Not String.IsNullOrEmpty(res.Body) Then
                Dim node = ParseOrNothing(res.Body)
                If node IsNot Nothing Then
                    Dim selected = JsonAccess.Obj(JsonAccess.Path(node, "selectedProfile"))
                    Dim token = JsonAccess.StrPath(node, "accessToken")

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
                        result.ErrorMessage = "服务器返回了无法识别的响应"
                    End If
                    Return result
                End If
            End If

            result.ErrorMessage = If(res.ErrorMessage, "服务器无响应")
            Return result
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
