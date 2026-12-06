Imports System
Imports System.Collections.Generic
Imports System.Linq
Imports System.Text
Imports System.Threading
Imports Lodestone.Accounts
Imports Lodestone.Core
Imports Lodestone.Downloads

''' <summary>
''' Live account tests. Everything here runs against real endpoints without
''' asking for credentials: the device-code grant is anonymous by design, and
''' authlib failures (wrong password, unknown user) are exactly what a launcher
''' has to classify correctly.
''' </summary>
Module VerifyAccounts

    Private _pass As Integer = 0
    Private _fail As Integer = 0
    Private _skip As Integer = 0

    Sub Check(name As String, condition As Boolean, Optional detail As String = "")
        If condition Then
            _pass += 1
            Console.WriteLine("  [PASS] " & name & If(detail = "", "", "  -> " & detail))
        Else
            _fail += 1
            Console.WriteLine("  [FAIL] " & name & If(detail = "", "", "  -> " & detail))
        End If
    End Sub

    ''' <summary>
    ''' Record a check that cannot run here. A missing Client ID is a deployment
    ''' gap, not a defect, so it must not read as a failure and mask real ones.
    ''' </summary>
    Sub Skip(name As String, reason As String)
        _skip += 1
        Console.WriteLine("  [SKIP] " & name & "  -> " & reason)
    End Sub

    Sub Main()
        Console.OutputEncoding = Encoding.UTF8
        Console.WriteLine("=== Lodestone account verification (live) ===")
        Console.WriteLine()

        TestNormalizeServer()
        TestClientIdVariants()
        TestDeviceCodeLive()
        TestRefreshDeadToken()
        TestAuthlibLive()
        TestAuthlibBadCredentials()
        TestAccountStore()

        Console.WriteLine()
        Console.WriteLine("=== RESULT: " & _pass & " passed, " & _fail & " failed, " & _skip & " skipped ===")
        Environment.ExitCode = If(_fail = 0, 0, 1)
    End Sub

    ' ---------------------------------------------------------------

    Sub TestNormalizeServer()
        Console.WriteLine("[1] NormalizeServer")
        Check("adds https", AuthlibAuth.NormalizeServer("littleskin.cn") = "https://littleskin.cn",
              AuthlibAuth.NormalizeServer("littleskin.cn"))
        Check("keeps http", AuthlibAuth.NormalizeServer("http://localhost:8080") = "http://localhost:8080")
        Check("strips trailing slash", AuthlibAuth.NormalizeServer("https://a.b/c/") = "https://a.b/c",
              AuthlibAuth.NormalizeServer("https://a.b/c/"))
        Check("blank stays blank", AuthlibAuth.NormalizeServer("   ") = "")
        Check("keeps path", AuthlibAuth.NormalizeServer("littleskin.cn/api/yggdrasil") = "https://littleskin.cn/api/yggdrasil")
    End Sub

    ' ---------------------------------------------------------------
    ' The client-id switch. Two builds share this source: the published
    ' one carries no app id, a personal one has local-secrets\
    ' ClientId.vb compiled in. What must hold either way is that an
    ' absent id reads as absent instead of turning into a crash later,
    ' and that a runtime id can still be supplied.
    ' ---------------------------------------------------------------

    Sub TestClientIdVariants()
        Console.WriteLine("[1b] Client id variants")

        Dim original = MicrosoftAuth.ClientId
        Dim env = Environment.GetEnvironmentVariable("LODESTONE_MS_CLIENT_ID")
        Dim hadEnv = Not String.IsNullOrWhiteSpace(env)
        Try
            ' Whatever this build is, the source label has to agree with the
            ' value: no id must never be reported as a configured one.
            Check("source label is coherent",
                  If(MicrosoftAuth.HasClientId, MicrosoftAuth.ClientIdSource <> "public",
                     MicrosoftAuth.ClientIdSource = "public"),
                  MicrosoftAuth.ClientIdSource)

            Check("source is a known value",
                  MicrosoftAuth.ClientIdSource = "public" OrElse
                  MicrosoftAuth.ClientIdSource = "local" OrElse
                  MicrosoftAuth.ClientIdSource = "env" OrElse
                  MicrosoftAuth.ClientIdSource = "settings",
                  MicrosoftAuth.ClientIdSource)

            If hadEnv Then
                Check("env wins when set", MicrosoftAuth.ClientIdSource = "env", MicrosoftAuth.ClientIdSource)
            End If

            ' An assigned id must be usable even on a public build; this is
            ' how the settings UI hands one over without a rebuild.
            MicrosoftAuth.ClientId = "  aaaa-bbbb  "
            Check("assigned id counts as configured", MicrosoftAuth.HasClientId)
            Check("assigned id is trimmed", MicrosoftAuth.ClientId.Trim() = MicrosoftAuth.ClientId,
                  "[" & MicrosoftAuth.ClientId & "]")

            ' Blanking it must read as missing, not as an empty-but-present id.
            MicrosoftAuth.ClientId = "   "
            Check("blank id reads as missing", Not MicrosoftAuth.HasClientId)
            Check("blank id blocks device code", MicrosoftAuth.RequestDeviceCode(CancellationToken.None) Is Nothing)
        Finally
            MicrosoftAuth.ClientId = original
        End Try
    End Sub

    ' ---------------------------------------------------------------
    ' Anonymous part of the Microsoft flow: asking for a device code
    ' proves client id, scope and endpoint are all accepted.
    ' ---------------------------------------------------------------

    Sub TestDeviceCodeLive()
        Console.WriteLine("[2] Microsoft device code (live)")

        ' The device-code grant needs an application client id. Without one the
        ' endpoint returns nothing, which says something about this machine and
        ' nothing about the code.
        If Not MicrosoftAuth.HasClientId Then
            Skip("microsoft device code", "未配置 LODESTONE_MS_CLIENT_ID")
            Return
        End If

        Dim prompt = MicrosoftAuth.RequestDeviceCode(CancellationToken.None)
        Check("device code returned", prompt IsNot Nothing)
        If prompt Is Nothing Then Return

        Check("has user code", Not String.IsNullOrEmpty(prompt.UserCode), prompt.UserCode)
        Check("has verification uri", prompt.VerificationUri.StartsWith("https"),
              prompt.VerificationUri)
        Check("has device code", Not String.IsNullOrEmpty(prompt.DeviceCode))
        Check("interval sane", prompt.IntervalSeconds >= 1, prompt.IntervalSeconds.ToString())
        Check("expiry sane", prompt.ExpiresInSeconds > 60, prompt.ExpiresInSeconds.ToString())
        Check("user code is 8 alphanumerics", prompt.UserCode.Length = 8 AndAlso
              prompt.UserCode.All(Function(c) Char.IsLetterOrDigit(c)), prompt.UserCode)
        Check("message mentions the uri",
              String.IsNullOrEmpty(prompt.Message) OrElse prompt.Message.Contains("microsoft.com") OrElse
              prompt.Message.Contains("device"), prompt.Message)

        ' Polling must honour cancellation instead of blocking for 15 minutes.
        Dim cts As New CancellationTokenSource()
        cts.CancelAfter(1200)
        Dim sw = Diagnostics.Stopwatch.StartNew()
        Dim polled = MicrosoftAuth.PollForToken(prompt, cts.Token)
        sw.Stop()

        Check("poll respects cancellation", polled IsNot Nothing AndAlso
              polled.ErrorMessage.Contains("取消"), If(polled Is Nothing, "null", polled.ErrorMessage))
        Check("poll returned promptly", sw.Elapsed.TotalSeconds < 20,
              sw.Elapsed.TotalSeconds.ToString("F1") & "s")
        Check("no token without user action", polled IsNot Nothing AndAlso
              String.IsNullOrEmpty(polled.AccessToken))
    End Sub

    ' ---------------------------------------------------------------
    ' A dead refresh token must be classified as "sign in again", not as
    ' a transient network problem — otherwise the launcher retries forever.
    ' ---------------------------------------------------------------

    Sub TestRefreshDeadToken()
        Console.WriteLine("[3] Refresh with dead token (live)")

        ' Refresh also sends client_id; the server rejects the request before it
        ' ever looks at the token, so the classification cannot be exercised.
        If Not MicrosoftAuth.HasClientId Then
            Skip("refresh with dead token", "未配置 LODESTONE_MS_CLIENT_ID")

            ' The blank-token guard is purely local and still worth proving.
            Dim localBlank = MicrosoftAuth.RefreshOAuth("", CancellationToken.None)
            Check("blank token rejected locally", localBlank IsNot Nothing AndAlso
                  localBlank.ErrorMessage.Contains("refresh_token"),
                  If(localBlank Is Nothing, "null", localBlank.ErrorMessage))
            Return
        End If

        Dim dead = MicrosoftAuth.RefreshOAuth("M.R3_BAY.not-a-real-token", CancellationToken.None)
        Check("returned a result", dead IsNot Nothing)
        If dead Is Nothing Then Return
        Check("no access token", String.IsNullOrEmpty(dead.AccessToken))
        Check("error message present", Not String.IsNullOrEmpty(dead.ErrorMessage), dead.ErrorMessage)
        Check("classified as re-login", dead.ErrorMessage.Contains("重新登录"), dead.ErrorMessage)

        Dim blank = MicrosoftAuth.RefreshOAuth("", CancellationToken.None)
        Check("blank token rejected locally", blank IsNot Nothing AndAlso
              blank.ErrorMessage.Contains("refresh_token"), If(blank Is Nothing, "null", blank.ErrorMessage))
    End Sub

    ' ---------------------------------------------------------------
    ' authlib-injector against the public LittleSkin skin site.
    ' ---------------------------------------------------------------

    Sub TestAuthlibLive()
        Console.WriteLine("[4] authlib-injector / LittleSkin (live)")

        Dim server = "littleskin.cn"

        Dim meta = AuthlibAuth.GetMetadata(server, CancellationToken.None)
        Check("metadata fetched", Not String.IsNullOrEmpty(meta), If(meta Is Nothing, "null", meta.Length & " chars"))
        If Not String.IsNullOrEmpty(meta) Then
            Dim node = Json.Parse(meta)
            Check("metadata parses", node IsNot Nothing)
            Dim sk = JsonAccess.StrPath(node, "signaturePublickey")
            Check("metadata carries signature key", Not String.IsNullOrEmpty(sk),
                  If(String.IsNullOrEmpty(sk), "missing", sk.Substring(0, Math.Min(30, sk.Length)) & "..."))
            Dim links = JsonAccess.ObjPath(node, "meta", "links")
            Check("metadata has implementation links", links IsNot Nothing,
                  If(links Is Nothing, "missing", String.Join(",", links.Keys)))
        End If

        ' An almost-certainly-unused name: the server must answer with an empty
        ' array, and we must report "not found" rather than inventing a profile.
        Dim unknown = "lodestone_probe_" & Guid.NewGuid().ToString("N").Substring(0, 10)
        Dim prof = AuthlibAuth.LookupProfile(server, unknown, CancellationToken.None)
        Check("unknown name handled", prof IsNot Nothing)
        If prof IsNot Nothing Then
            Check("unknown name not reported as found", Not prof.Success,
                  "success=" & prof.Success & " err=" & prof.ErrorMessage)
            Check("unknown name yields no uuid", String.IsNullOrEmpty(prof.Uuid), "uuid=" & prof.Uuid)
        End If

        ' Root discovery must land on /api/yggdrasil for LittleSkin; assuming
        ' the site root silently produces HTML and 404s.
        Dim root = AuthlibAuth.ResolveApiRoot(server, CancellationToken.None)
        Check("api root discovered", root.EndsWith("/api/yggdrasil"), root)

        ' A pasted API root must not be doubled into /api/yggdrasil/api/yggdrasil.
        Dim pasted = AuthlibAuth.ResolveApiRoot("littleskin.cn/api/yggdrasil", CancellationToken.None)
        Check("pasted api root kept", pasted.EndsWith("/api/yggdrasil") AndAlso
              pasted.IndexOf("/api/yggdrasil/api/yggdrasil", StringComparison.OrdinalIgnoreCase) < 0, pasted)
    End Sub

    ' ---------------------------------------------------------------
    ' Wrong password: the server says ForbiddenOperationException. The
    ' launcher has to surface that instead of "unknown error".
    ' ---------------------------------------------------------------

    Sub TestAuthlibBadCredentials()
        Console.WriteLine("[5] authlib wrong password (live)")

        Dim res = AuthlibAuth.Authenticate("littleskin.cn",
                                           "lodestone_probe_" & Guid.NewGuid().ToString("N").Substring(0, 8),
                                           "definitely-not-the-password",
                                           "", CancellationToken.None)
        Check("result returned", res IsNot Nothing)
        If res Is Nothing Then Return
        Check("not successful", Not res.Success)
        Check("no token leaked", String.IsNullOrEmpty(res.AccessToken))
        Check("error code or message reported",
              Not String.IsNullOrEmpty(res.ErrorCode) OrElse Not String.IsNullOrEmpty(res.ErrorMessage),
              "code=" & res.ErrorCode & " msg=" & res.ErrorMessage)
        Check("message is user-readable", Not res.ErrorMessage.Contains("Exception") OrElse
              res.ErrorMessage.Contains("ForbiddenOperation"), res.ErrorMessage)

        ' Validate with a bogus token must be false, not an exception.
        Dim ok = AuthlibAuth.Validate("littleskin.cn", "bogus-access-token", "bogus-client", CancellationToken.None)
        Check("validate rejects bogus token", Not ok)
    End Sub

    ' ---------------------------------------------------------------

    ''' <summary>
    ''' Round-trip the DPAPI account store. This is the only proof that a login
    ''' survives a restart, and it must not touch the user's real accounts.dat:
    ''' the store directory is redirected to a temp folder for the duration.
    ''' </summary>
    Sub TestAccountStore()
        Console.WriteLine("[6] account store (dpapi round-trip)")

        ' Scratch next to the exe instead of %TEMP% (sandbox-safe, see SmokeTest).
        Dim tempDir = IO.Path.Combine(IO.Path.GetDirectoryName(Reflection.Assembly.GetExecutingAssembly().Location),
                                      "acct_" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Dim realOverride = AccountStore.DirectoryOverride
        Try
            AccountStore.DirectoryOverride = tempDir

            ' A missing file is the first-run case, not an error.
            Dim empty = AccountStore.Load()
            Check("missing file loads empty",
                  empty.Accounts.Count = 0 AndAlso String.IsNullOrEmpty(empty.LoadError))

            Dim s As New AccountSession("Steve", "069a79f444e94726a5befca90e38aaf5", "tok-abc", "msa",
                                        SessionState.Valid, Date.UtcNow.AddHours(1))
            Dim store = AccountStore.Load()
            store.Upsert(AccountStore.FromSession(AccountKind.Microsoft, s, "refresh-xyz"))
            Check("save succeeds", store.Save(), If(store.SaveError, ""))
            Check("file created", IO.File.Exists(AccountStore.StorePath))

            Dim reloaded = AccountStore.Load()
            Check("reload count", reloaded.Accounts.Count = 1, reloaded.Accounts.Count.ToString())
            Dim got = reloaded.Active
            Check("name survives", got IsNot Nothing AndAlso got.UserName = "Steve")
            Check("uuid survives", got IsNot Nothing AndAlso got.Uuid = "069a79f444e94726a5befca90e38aaf5")
            Check("access token survives", got IsNot Nothing AndAlso got.AccessToken = "tok-abc")
            Check("refresh token survives", got IsNot Nothing AndAlso got.RefreshToken = "refresh-xyz")
            Check("kind survives", got IsNot Nothing AndAlso got.Kind = AccountKind.Microsoft)
            Check("expiry survives", got IsNot Nothing AndAlso got.ExpiresAtUnix > 0)
            Check("rebuilt provider available", AccountStore.CreateProvider(got) IsNot Nothing)

            ' The point of DPAPI: the secret must not be readable in the file.
            Dim rawText = Encoding.UTF8.GetString(IO.File.ReadAllBytes(AccountStore.StorePath))
            Check("refresh token not stored in clear", Not rawText.Contains("refresh-xyz"))
            Check("file is not plain json", Not rawText.TrimStart().StartsWith("{"))

            ' Re-login of the same identity refreshes in place instead of
            ' growing a duplicate row.
            Dim again = AccountStore.Load()
            Dim s2 As New AccountSession("Steve", "069a79f444e94726a5befca90e38aaf5", "tok-new", "msa",
                                         SessionState.Valid, Date.UtcNow.AddHours(2))
            again.Upsert(AccountStore.FromSession(AccountKind.Microsoft, s2, "refresh-new"))
            Check("same user does not duplicate", again.Accounts.Count = 1, again.Accounts.Count.ToString())
            again.Save()
            Dim third = AccountStore.Load()
            Check("token updated in place", third.Accounts(0).AccessToken = "tok-new")

            ' A second account coexists and can be made active.
            Dim offline As New AccountSession("Alex", "11111111222233334444555555555555", "", "legacy",
                                              SessionState.Valid)
            third.Upsert(AccountStore.FromSession(AccountKind.Offline, offline))
            Check("second account added", third.Accounts.Count = 2, third.Accounts.Count.ToString())
            third.SetActive(third.Accounts(1).Id)
            third.Save()
            Dim fourth = AccountStore.Load()
            Check("active id persists",
                  fourth.Active IsNot Nothing AndAlso fourth.Active.UserName = "Alex",
                  If(fourth.Active Is Nothing, "none", fourth.Active.UserName))

            ' Deleting the active account must fall back to a remaining one.
            fourth.Remove(fourth.Active.Id)
            Check("delete works", fourth.Accounts.Count = 1, fourth.Accounts.Count.ToString())
            Check("active falls back",
                  fourth.Active IsNot Nothing AndAlso fourth.Active.UserName = "Steve")

            ' KindLabel/Display are what the account list renders; an unset kind
            ' would show up as a blank row.
            Check("display text built",
                  fourth.Active IsNot Nothing AndAlso fourth.Active.Display.Contains("Steve"))
        Finally
            AccountStore.DirectoryOverride = realOverride
            Try
                If IO.Directory.Exists(tempDir) Then IO.Directory.Delete(tempDir, True)
            Catch
            End Try
        End Try
    End Sub

End Module
