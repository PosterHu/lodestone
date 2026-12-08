Imports System
Imports System.Collections.Generic
Imports System.Text
Imports System.Threading
Imports Lodestone.Core
Imports Lodestone.Downloads

Namespace Accounts

    ''' <summary>Device-code prompt handed to the UI: show it, then keep polling.</summary>
    Public Class DeviceCodePrompt
        Public Property UserCode As String = ""
        Public Property VerificationUri As String = ""
        ''' <summary>
        ''' Microsoft normally returns verification_uri_complete, which already
        ''' carries ?otc=&lt;code&gt; so the user does not type anything. Empty when the
        ''' server omitted it; the UI then appends ?otc= itself.
        ''' </summary>
        Public Property VerificationUriComplete As String = ""
        Public Property Message As String = ""
        Public Property DeviceCode As String = ""
        Public Property IntervalSeconds As Integer = 5
        Public Property ExpiresInSeconds As Integer = 900

        ''' <summary>
        ''' Best link to hand to a browser: the server's complete URI when present,
        ''' otherwise verification_uri with ?otc= appended. Falls back to the bare
        ''' URI when there is no code to embed.
        ''' </summary>
        Public Function BrowserLink() As String
            If Not String.IsNullOrWhiteSpace(VerificationUriComplete) Then Return VerificationUriComplete.Trim()
            Dim baseUri = If(VerificationUri, "").Trim()
            Dim code = If(UserCode, "").Trim()
            If baseUri.Length = 0 OrElse code.Length = 0 Then Return baseUri
            Dim sep = If(baseUri.Contains("?"), "&", "?")
            ' Fully qualified: a local named "Uri" would shadow the type name.
            Return baseUri & sep & "otc=" & System.Uri.EscapeDataString(code)
        End Function
    End Class

    ''' <summary>Raw outcome of the 6-step chain.</summary>
    Public Class MicrosoftLoginResult
        Public Property Session As AccountSession
        Public Property AccessToken As String = ""
        Public Property RefreshToken As String = ""
        Public Property ErrorMessage As String = ""
        Public ReadOnly Property Success As Boolean
            Get
                Return Session IsNot Nothing AndAlso String.IsNullOrEmpty(ErrorMessage)
            End Get
        End Property
    End Class

    ''' <summary>
    ''' Microsoft/Xbox/Minecraft authentication, the same six steps every
    ''' third-party launcher performs. Endpoints follow the public device-code flow.
    '''
    ''' Step order matters: OAuth token → XBL → XSTS → Minecraft token →
    ''' entitlement check → profile. Skipping the entitlement check lets an
    ''' account without the game get as far as the launch screen and fail there.
    ''' </summary>
    Public NotInheritable Class MicrosoftAuth

        ''' <summary>
        ''' Azure application (client) id for the device code flow.
        '''
        ''' No id ships with the published source: a launcher must not borrow
        ''' another project's application registration, because the owner can
        ''' revoke it at any time and every user of this launcher would share
        ''' that app's rate limits. Three routes supply one, in this order:
        '''
        '''   1. LODESTONE_MS_CLIENT_ID in the environment (PCL_MS_CLIENT_ID is
        '''      honoured too, so existing local setups keep working).
        '''   2. Assign this property before signing in; the settings UI does.
        '''   3. LocalClientId.Value, compiled in only when local-secrets\
        '''      ClientId.vb exists. That file is git-ignored, which is what
        '''      separates a personal build from the published one.
        '''
        ''' Routes 1 and 2 win over 3 so a machine can point at a different app
        ''' without rebuilding.
        ''' </summary>
        Private Shared _clientId As String = InitialClientId()

        Public Shared Property ClientId As String
            Get
                Return _clientId
            End Get
            Set(value As String)
                ' A pasted app id commonly arrives with a trailing newline or
                ' stray spaces, and the token endpoint answers such a request
                ' with an opaque 400 rather than naming the whitespace. Trim on
                ' assignment so every route — env, settings UI, local file —
                ' behaves the same way.
                _clientId = If(value, "").Trim()
            End Set
        End Property

        Private Shared Function InitialClientId() As String
            Dim fromEnv = EnvironmentClientId()
            If Not String.IsNullOrWhiteSpace(fromEnv) Then Return fromEnv
            Return LocalClientId.Value
        End Function

        Private Shared Function EnvironmentClientId() As String
            Dim v = Environment.GetEnvironmentVariable("LODESTONE_MS_CLIENT_ID")
            If String.IsNullOrWhiteSpace(v) Then v = Environment.GetEnvironmentVariable("PCL_MS_CLIENT_ID")
            If String.IsNullOrWhiteSpace(v) Then Return ""
            Return v.Trim()
        End Function

        ''' <summary>
        ''' Where the active id came from: "env", "local" (compiled from
        ''' local-secrets), "settings" (assigned at runtime), or "public" when
        ''' this build carries none at all. Diagnostics use it to tell a public
        ''' build from a personal one without printing the id itself.
        ''' </summary>
        Public Shared ReadOnly Property ClientIdSource As String
            Get
                If Not String.IsNullOrWhiteSpace(EnvironmentClientId()) Then Return "env"
                If Not String.IsNullOrWhiteSpace(LocalClientId.Value) Then Return "local"
                If Not String.IsNullOrWhiteSpace(ClientId) Then Return "settings"
                Return "public"
            End Get
        End Property

        ''' <summary>True when a client id has been configured by any route.</summary>
        Public Shared ReadOnly Property HasClientId As Boolean
            Get
                Return Not String.IsNullOrWhiteSpace(ClientId)
            End Get
        End Property

        ''' <summary>
        ''' Discard a runtime assignment and fall back to the environment or the
        ''' compiled-in id again. Needed when the settings box is cleared: assigning
        ''' an empty string would otherwise permanently mask an id the environment
        ''' already provided.
        ''' </summary>
        Public Shared Sub ResetClientId()
            _clientId = InitialClientId()
        End Sub

        Private Const Scope As String = "XboxLive.signin offline_access"
        Private Const LegacyScope As String = "service::user.auth.xboxlive.com::MBI_SSL"
        Private Const DeviceCodeUrl As String =
            "https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode"
        Private Const TokenUrl As String =
            "https://login.microsoftonline.com/consumers/oauth2/v2.0/token"
        Private Const RefreshUrl As String = "https://login.live.com/oauth20_token.srf"
        Private Const LegacyDeviceCodeUrl As String = "https://login.live.com/oauth20_connect.srf"

        ''' <summary>
        ''' True when the configured id is a legacy Microsoft account application
        ''' id (a 16-digit "0000000040..." form) rather than an Azure
        ''' application (a GUID).
        '''
        ''' The two registries are not interchangeable: the v2.0 endpoint answers
        ''' a legacy id with a bare 400 and no body, which is indistinguishable
        ''' from a network or TLS fault unless the id's shape is checked first.
        ''' Legacy ids must go to login.live.com with the MBI_SSL scope.
        ''' </summary>
        Public Shared ReadOnly Property IsLegacyClientId As Boolean
            Get
                Return LooksLegacy(ClientId)
            End Get
        End Property

        ''' <summary>
        ''' A GUID-shaped id is an Azure registration; anything else is legacy.
        ''' </summary>
        Private Shared Function LooksLegacy(id As String) As Boolean
            If String.IsNullOrWhiteSpace(id) Then Return False
            Dim parts = id.Trim().Split("-"c)
            Dim lens = {8, 4, 4, 4, 12}
            If parts.Length <> lens.Length Then Return True
            For i = 0 To lens.Length - 1
                If parts(i).Length <> lens(i) Then Return True
                For Each c In parts(i)
                    If Not Uri.IsHexDigit(c) Then Return True
                Next
            Next
            Return False
        End Function

        ''' <summary>
        ''' Step 1: request a device code. The caller shows the prompt and then
        ''' calls PollForToken with the returned DeviceCode.
        ''' </summary>
        Public Shared Function RequestDeviceCode(Optional cancellation As CancellationToken = Nothing) As DeviceCodePrompt
            ' Without an application id Microsoft answers with an opaque OAuth
            ' error; refusing here keeps the reason legible to the caller.
            If Not HasClientId Then Return Nothing

            Dim legacy = IsLegacyClientId
            Dim form As New Dictionary(Of String, String) From {
                {"client_id", ClientId},
                {"scope", If(legacy, LegacyScope, Scope)}
            }
            If legacy Then form("response_type") = "device_code"

            Dim res = HttpPost.PostForm(If(legacy, LegacyDeviceCodeUrl, DeviceCodeUrl), form, Nothing, cancellation)
            If Not res.Success Then Return Nothing

            Dim node = ParseOrNothing(res.Body)
            If node Is Nothing Then Return Nothing

            Dim interval = CInt(JsonAccess.Num(JsonAccess.Path(node, "interval")))
            If interval <= 0 Then interval = 5

            Return New DeviceCodePrompt With {
                .UserCode = JsonAccess.StrPath(node, "user_code"),
                .VerificationUri = JsonAccess.StrPath(node, "verification_uri"),
                .VerificationUriComplete = JsonAccess.StrPath(node, "verification_uri_complete"),
                .Message = JsonAccess.StrPath(node, "message"),
                .DeviceCode = JsonAccess.StrPath(node, "device_code"),
                .IntervalSeconds = interval,
                .ExpiresInSeconds = CInt(JsonAccess.Num(JsonAccess.Path(node, "expires_in")))
            }
        End Function

        ''' <summary>
        ''' Step 1b: poll until the user finishes signing in. Returns the OAuth
        ''' token pair, or Nothing on refusal/timeout. Treats pending and
        ''' slow_down exactly as the spec requires.
        ''' </summary>
        Public Shared Function PollForToken(prompt As DeviceCodePrompt, cancellation As CancellationToken,
                                            Optional onProgress As Action(Of String) = Nothing) As MicrosoftLoginResult
            If prompt Is Nothing OrElse String.IsNullOrEmpty(prompt.DeviceCode) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "设备码无效"}
            End If

            Dim deadline = DateTime.UtcNow.AddSeconds(Math.Max(60, prompt.ExpiresInSeconds))
            Dim interval = Math.Max(1, prompt.IntervalSeconds)
            ' A legacy id obtained its code from login.live.com, and only that
            ' endpoint will redeem it.
            Dim tokenUrl As String = If(IsLegacyClientId, RefreshUrl, TokenUrl)

            While DateTime.UtcNow < deadline
                If cancellation.IsCancellationRequested Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "登录已取消"}
                End If

                Dim form As New Dictionary(Of String, String) From {
                    {"client_id", ClientId},
                    {"grant_type", "urn:ietf:params:oauth:grant-type:device_code"},
                    {"device_code", prompt.DeviceCode}
                }

                Dim res = HttpPost.PostForm(tokenUrl, form, Nothing, cancellation)

                ' A failed POST still carries the interesting body.
                Dim errorCode = ""
                If Not String.IsNullOrEmpty(res.Body) Then
                    Dim node = ParseOrNothing(res.Body)
                    If node IsNot Nothing Then
                        errorCode = JsonAccess.StrPath(node, "error")
                        If String.IsNullOrEmpty(errorCode) Then
                            Dim access = JsonAccess.StrPath(node, "access_token")
                            Dim refresh = JsonAccess.StrPath(node, "refresh_token")
                            If Not String.IsNullOrEmpty(access) Then
                                Return New MicrosoftLoginResult With {
                                    .AccessToken = access,
                                    .RefreshToken = refresh
                                }
                            End If
                        End If
                    End If
                End If

                Select Case errorCode
                    Case "authorization_pending"
                        ' keep waiting
                    Case "slow_down"
                        interval += 5
                    Case "expired_token"
                        Return New MicrosoftLoginResult With {.ErrorMessage = "设备码已过期，请重新登录"}
                    Case "authorization_declined"
                        Return New MicrosoftLoginResult With {.ErrorMessage = "登录被拒绝"}
                    Case "bad_verification_code"
                        Return New MicrosoftLoginResult With {.ErrorMessage = "设备码无效"}
                    Case Else
                        If Not String.IsNullOrEmpty(errorCode) Then
                            Return New MicrosoftLoginResult With {.ErrorMessage = "登录失败：" & errorCode}
                        End If
                End Select

                If onProgress IsNot Nothing Then onProgress("等待用户在浏览器中完成登录…")
                If cancellation.WaitHandle.WaitOne(TimeSpan.FromSeconds(interval)) Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "登录已取消"}
                End If
            End While

            Return New MicrosoftLoginResult With {.ErrorMessage = "登录超时"}
        End Function

        ''' <summary>
        ''' Step 1c: exchange a stored refresh token. Returns Nothing when the
        ''' token is dead and the user must sign in again.
        ''' </summary>
        Public Shared Function RefreshOAuth(refreshToken As String,
                                            Optional cancellation As CancellationToken = Nothing) As MicrosoftLoginResult
            If String.IsNullOrWhiteSpace(refreshToken) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "缺少 refresh_token"}
            End If
            If Not HasClientId Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "未配置微软 Client ID，无法刷新登录"}
            End If

            Dim form As New Dictionary(Of String, String) From {
                {"client_id", ClientId},
                {"refresh_token", refreshToken},
                {"grant_type", "refresh_token"},
                {"scope", If(IsLegacyClientId, LegacyScope, Scope)}
            }
            Dim headers As New Dictionary(Of String, String) From {
                {"Accept-Language", "en-US,en;q=0.5"},
                {"X-Requested-With", "XMLHttpRequest"}
            }

            Dim res = HttpPost.PostForm(RefreshUrl, form, headers, cancellation)
            If Not res.Success Then
                ' These phrases mean "sign in again", everything else is transient.
                Dim body = If(res.Body, "")
                Dim dead = body.Contains("must sign in again") OrElse
                           body.Contains("password expired") OrElse
                           body.Contains("is not valid") OrElse
                           body.Contains("expired") OrElse
                           body.Contains("invalid_grant")
                Return New MicrosoftLoginResult With {
                    .AccessToken = If(dead, "", ""),
                    .ErrorMessage = If(dead, "登录已失效，需要重新登录", res.ErrorMessage)
                }
            End If

            Dim node = ParseOrNothing(res.Body)
            If node Is Nothing Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "刷新响应无法解析"}
            End If

            Return New MicrosoftLoginResult With {
                .AccessToken = JsonAccess.StrPath(node, "access_token"),
                .RefreshToken = JsonAccess.StrPath(node, "refresh_token")
            }
        End Function

        ''' <summary>
        ''' Runs steps 2-6 from an OAuth access token and fills the session.
        ''' This is the part shared by fresh login and refresh.
        ''' </summary>
        Public Shared Function CompleteChain(oauthToken As String, refreshToken As String,
                                             Optional cancellation As CancellationToken = Nothing,
                                             Optional onProgress As Action(Of String) = Nothing) As MicrosoftLoginResult
            If String.IsNullOrEmpty(oauthToken) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "OAuth 访问令牌为空"}
            End If

            ' Step 2: Xbox Live user token.
            If onProgress IsNot Nothing Then onProgress("验证 Xbox Live 账户…")
            Dim rps = If(oauthToken.StartsWith("d=", StringComparison.Ordinal), "", "d=") & oauthToken
            Dim xblBody = "{""Properties"":{""AuthMethod"":""RPS"",""SiteName"":""user.auth.xboxlive.com"",""RpsTicket"":""" &
                          Escape(rps) & """},""RelyingParty"":""http://auth.xboxlive.com"",""TokenType"":""JWT""}"
            Dim xblRes = HttpPost.PostJson("https://user.auth.xboxlive.com/user/authenticate", xblBody, Nothing, cancellation)
            If Not xblRes.Success Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "Xbox Live 验证失败：" & xblRes.ErrorMessage}
            End If
            Dim xblNode = ParseOrNothing(xblRes.Body)
            Dim xblToken = If(xblNode Is Nothing, "", JsonAccess.StrPath(xblNode, "Token"))
            If String.IsNullOrEmpty(xblToken) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "Xbox Live 未返回 Token"}
            End If

            ' Step 3: XSTS token + user hash.
            If onProgress IsNot Nothing Then onProgress("获取 XSTS 授权…")
            Dim xstsBody = "{""Properties"":{""SandboxId"":""RETAIL"",""UserTokens"":[""" & Escape(xblToken) &
                           """]},""RelyingParty"":""rp://api.minecraftservices.com/"",""TokenType"":""JWT""}"
            Dim xstsRes = HttpPost.PostJson("https://xsts.auth.xboxlive.com/xsts/authorize", xstsBody, Nothing, cancellation)
            If Not xstsRes.Success Then
                Return New MicrosoftLoginResult With {.ErrorMessage = DescribeXstsError(xstsRes.Body, xstsRes.ErrorMessage)}
            End If
            Dim xstsNode = ParseOrNothing(xstsRes.Body)
            Dim xstsToken = If(xstsNode Is Nothing, "", JsonAccess.StrPath(xstsNode, "Token"))
            Dim uhs = ""
            If xstsNode IsNot Nothing Then
                Dim claims = JsonAccess.Obj(JsonAccess.Path(xstsNode, "DisplayClaims"))
                Dim xui = JsonAccess.ArrPath(claims, "xui")
                If xui IsNot Nothing AndAlso xui.Count > 0 Then
                    uhs = JsonAccess.StrPath(xui(0), "uhs")
                End If
            End If
            If String.IsNullOrEmpty(xstsToken) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "XSTS 未返回 Token"}
            End If

            ' Step 4: Minecraft services token.
            If onProgress IsNot Nothing Then onProgress("登录 Minecraft 服务…")
            Dim mcBody = "{""identityToken"":""XBL3.0 x=" & Escape(uhs) & ";" & Escape(xstsToken) & """}"
            Dim mcRes = HttpPost.PostJson("https://api.minecraftservices.com/authentication/login_with_xbox",
                                          mcBody, Nothing, cancellation)
            If Not mcRes.Success Then
                Dim body = If(mcRes.Body, "")
                If mcRes.StatusCode = 429 Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "登录尝试过于频繁，请等待几分钟"}
                ElseIf mcRes.StatusCode = 403 Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "当前网络 IP 的登录尝试异常，请关闭 VPN 或更换节点"}
                ElseIf body.Contains("ACCOUNT_SUSPENDED") Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "该账号已被封禁"}
                End If
                Return New MicrosoftLoginResult With {.ErrorMessage = "Minecraft 登录失败：" & mcRes.ErrorMessage}
            End If

            Dim mcNode = ParseOrNothing(mcRes.Body)
            Dim mcAccess = If(mcNode Is Nothing, "", JsonAccess.StrPath(mcNode, "access_token"))
            Dim expiresIn = If(mcNode Is Nothing, 0.0, JsonAccess.Num(JsonAccess.Path(mcNode, "expires_in")))
            If String.IsNullOrEmpty(mcAccess) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "Minecraft 未返回访问令牌"}
            End If

            Dim headers As New Dictionary(Of String, String) From {
                {"Authorization", "Bearer " & mcAccess}
            }

            ' Step 5: entitlement. A profile-only check would pass for expired
            ' Game Pass accounts until launch, so ask explicitly.
            If onProgress IsNot Nothing Then onProgress("检查游戏所有权…")
            Dim entRes = HttpPost.Get("https://api.minecraftservices.com/entitlements/mcstore", headers, cancellation)
            If entRes.Success Then
                Dim entNode = ParseOrNothing(entRes.Body)
                Dim items = If(entNode Is Nothing, Nothing, JsonAccess.ArrPath(entNode, "items"))
                If items Is Nothing OrElse items.Count = 0 Then
                    Return New MicrosoftLoginResult With {
                        .ErrorMessage = "该账号未购买 Minecraft，或 Game Pass 已到期"
                    }
                End If
            End If

            ' Step 6: profile (uuid + name).
            If onProgress IsNot Nothing Then onProgress("读取玩家档案…")
            Dim profRes = HttpPost.Get("https://api.minecraftservices.com/minecraft/profile", headers, cancellation)
            If Not profRes.Success Then
                If profRes.StatusCode = 404 Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "该账号尚未创建 Minecraft 玩家档案"}
                ElseIf profRes.StatusCode = 429 Then
                    Return New MicrosoftLoginResult With {.ErrorMessage = "请求过于频繁，请稍后再试"}
                End If
                Return New MicrosoftLoginResult With {.ErrorMessage = "读取玩家档案失败：" & profRes.ErrorMessage}
            End If

            Dim profNode = ParseOrNothing(profRes.Body)
            Dim uuid = If(profNode Is Nothing, "", JsonAccess.StrPath(profNode, "id"))
            Dim name = If(profNode Is Nothing, "", JsonAccess.StrPath(profNode, "name"))
            If String.IsNullOrEmpty(uuid) OrElse String.IsNullOrEmpty(name) Then
                Return New MicrosoftLoginResult With {.ErrorMessage = "玩家档案缺少 UUID 或名称"}
            End If

            ' expires_in counts from now; subtract an hour so we refresh early.
            Dim expiresAt As DateTime? = Nothing
            If expiresIn > 3600 Then
                expiresAt = DateTime.UtcNow.AddSeconds(expiresIn - 3600)
            End If

            Dim session As New AccountSession(name, uuid, mcAccess, "msa",
                                             SessionState.Valid, expiresAt, "classic")

            Return New MicrosoftLoginResult With {
                .Session = session,
                .AccessToken = oauthToken,
                .RefreshToken = refreshToken
            }
        End Function

        ''' <summary>Maps the numeric XSTS error codes to what the user should do.</summary>
        Private Shared Function DescribeXstsError(body As String, fallback As String) As String
            Dim b = If(body, "")
            If b.Contains("2148916227") Then Return "该账号已被微软封禁"
            If b.Contains("2148916233") Then Return "尚未注册 Xbox 账户，请先注册"
            If b.Contains("2148916235") Then Return "当前国家或地区无法登录，请使用加速器或 VPN"
            If b.Contains("2148916238") Then Return "账号年龄不足，请先在微软账户页修改出生日期"
            Return "XSTS 授权失败：" & fallback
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
