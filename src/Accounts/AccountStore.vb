Imports System
Imports System.Collections.Generic
Imports System.Globalization
Imports System.IO
Imports System.Security.Cryptography
Imports System.Text
Imports Lodestone.Core

Namespace Accounts

    ''' <summary>
    ''' One account as written to disk. Access and refresh tokens live here, which
    ''' is why the whole file is DPAPI-encrypted: a plain JSON file in %APPDATA%
    ''' would leak a usable credential to any process running as this user, and to
    ''' anyone who copies the folder to another machine.
    ''' </summary>
    Public Class SavedAccount

        Public Property Id As String = ""
        Public Property Kind As AccountKind = AccountKind.Offline
        Public Property UserName As String = ""
        Public Property Uuid As String = ""
        Public Property UserType As String = "legacy"
        ''' <summary>Authlib skin server base url; empty for other kinds.</summary>
        Public Property Server As String = ""
        Public Property AccessToken As String = ""
        Public Property RefreshToken As String = ""
        ''' <summary>
        ''' Password for an authlib skin-site account, when the user asked us to
        ''' remember it. Stored inside the same DPAPI-protected blob as the tokens,
        ''' so it is protected exactly like they are. Empty for every other kind.
        ''' </summary>
        Public Property Password As String = ""
        ''' <summary>ISO-8601 UTC timestamp; empty when the token has no expiry.</summary>
        Public Property ExpiresAt As String = ""
        Public Property ExpiresAtUnix As Long = 0
        Public Property LastUsedUnix As Long = 0

        Public ReadOnly Property KindLabel As String
            Get
                Select Case Kind
                    Case AccountKind.Microsoft
                        Return "微软正版"
                    Case AccountKind.AuthlibInjector
                        Return "皮肤站"
                    Case AccountKind.Nide
                        Return "Nide"
                    Case Else
                        Return "离线"
                End Select
            End Get
        End Property

        ''' <summary>What the account list shows.</summary>
        Public ReadOnly Property Display As String
            Get
                Return UserName & "  ·  " & KindLabel
            End Get
        End Property

        ''' <summary>Secondary line under the name in the account list.</summary>
        Public ReadOnly Property Detail As String
            Get
                Dim parts As New List(Of String)()
                If Not String.IsNullOrEmpty(Uuid) Then
                    parts.Add(If(Uuid.Length > 8, Uuid.Substring(0, 8), Uuid))
                End If
                If Not String.IsNullOrEmpty(Server) Then parts.Add(Server)
                If LastUsedUnix > 0 Then
                    parts.Add("上次 " & DateUnix(LastUsedUnix).ToLocalTime().ToString("MM-dd HH:mm"))
                End If
                If TokenExpired() Then parts.Add("令牌已过期")
                Return String.Join("  ·  ", parts)
            End Get
        End Property

        ''' <summary>
        ''' True when the stored token is past its expiry. Only meaningful for
        ''' kinds that report one.
        ''' </summary>
        Public Function TokenExpired() As Boolean
            If ExpiresAtUnix <= 0 Then Return False
            Return Date.UtcNow >= DateUnix(ExpiresAtUnix).AddMinutes(-5)
        End Function

        Public Shared Function DateUnix(unix As Long) As DateTime
            Return New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(unix)
        End Function

        Public Shared Function UnixNow() As Long
            Return CLng((Date.UtcNow - New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds)
        End Function

    End Class

    ''' <summary>
    ''' Persists the saved accounts, one of which is active.
    ''' <para>
    ''' Storage is a single DPAPI blob under %APPDATA%\Lodestone\accounts.dat.
    ''' DataProtectionScope.CurrentUser means the file is unreadable after the
    ''' folder is copied to another machine or opened by another Windows account,
    ''' which is the intended behaviour for a file holding refresh tokens.
    ''' </para>
    ''' <para>
    ''' Every failure path here degrades to "no accounts" rather than throwing:
    ''' a launcher that cannot read this file must still start and let the user
    ''' log in again.
    ''' </para>
    ''' </summary>
    Public Class AccountStore

        ' App-specific entropy. Not a secret (it ships in the binary); it only
        ' keeps this blob from being interchangeable with other DPAPI data.
        Private Shared ReadOnly Entropy As Byte() =
            Encoding.UTF8.GetBytes("Lodestone.Accounts.v1")

        Public Property Accounts As New List(Of SavedAccount)()
        Public Property ActiveId As String = ""
        ''' <summary>Set when the store could not be read, for the UI to surface.</summary>
        Public Property LoadError As String = ""

        ''' <summary>
        ''' Overrides the store directory. Left Nothing in production so the real
        ''' %APPDATA% path applies; tests point it at a temp folder instead of
        ''' clobbering whatever accounts the user actually has saved.
        ''' </summary>
        Public Shared Property DirectoryOverride As String = Nothing

        Public Shared ReadOnly Property StoreDir As String
            Get
                If Not String.IsNullOrEmpty(DirectoryOverride) Then Return DirectoryOverride
                Return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lodestone")
            End Get
        End Property

        Public Shared ReadOnly Property StorePath As String
            Get
                Return Path.Combine(StoreDir, "accounts.dat")
            End Get
        End Property

        Public ReadOnly Property Active As SavedAccount
            Get
                If Accounts.Count = 0 Then Return Nothing
                If Not String.IsNullOrEmpty(ActiveId) Then
                    Dim hit = Accounts.Find(Function(a) String.Equals(a.Id, ActiveId, StringComparison.Ordinal))
                    If hit IsNot Nothing Then Return hit
                End If
                Return Accounts(0)
            End Get
        End Property

        ' ------------------------------------------------------------------
        ' load / save
        ' ------------------------------------------------------------------

        Public Shared Function Load() As AccountStore
            Dim store As New AccountStore()
            Try
                If Not File.Exists(StorePath) Then Return store

                Dim blob = File.ReadAllBytes(StorePath)
                If blob.Length = 0 Then Return store

                Dim plain As Byte()
                Try
                    plain = ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser)
                Catch ex As Exception
                    ' Wrong Windows account, copied from another machine, or a
                    ' corrupted blob. Say so instead of silently showing zero
                    ' accounts and looking like the user never logged in.
                    store.LoadError = "账户文件无法解密（可能来自其他电脑或账户）：" & ex.Message
                    Return store
                End Try

                Dim text = Encoding.UTF8.GetString(plain)
                Dim node = Json.ParseObject(text)
                If node Is Nothing Then Return store

                store.ActiveId = JsonAccess.StrPath(node, "activeId")
                Dim list = JsonAccess.ArrPath(node, "accounts")
                If list Is Nothing Then Return store

                For Each entry In list
                    Dim a = ReadAccount(entry)
                    If a IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(a.UserName) Then store.Accounts.Add(a)
                Next
            Catch ex As Exception
                store.LoadError = "读取账户文件失败：" & ex.Message
            End Try
            Return store
        End Function

        Private Shared Function ReadAccount(node As Object) As SavedAccount
            If node Is Nothing Then Return Nothing
            Dim a As New SavedAccount()
            a.Id = JsonAccess.StrPath(node, "id")
            a.Kind = CType(CInt(JsonAccess.Num(JsonAccess.Path(node, "kind"), 0)), AccountKind)
            a.UserName = JsonAccess.StrPath(node, "userName")
            a.Uuid = JsonAccess.StrPath(node, "uuid")
            a.UserType = JsonAccess.StrPath(node, "userType")
            a.Server = JsonAccess.StrPath(node, "server")
            a.AccessToken = JsonAccess.StrPath(node, "accessToken")
            a.RefreshToken = JsonAccess.StrPath(node, "refreshToken")
            a.Password = JsonAccess.StrPath(node, "password")
            a.ExpiresAt = JsonAccess.StrPath(node, "expiresAt")
            a.ExpiresAtUnix = CLng(JsonAccess.Num(JsonAccess.Path(node, "expiresAtUnix"), 0))
            a.LastUsedUnix = CLng(JsonAccess.Num(JsonAccess.Path(node, "lastUsedUnix"), 0))
            If a.Id Is Nothing OrElse a.Id.Length = 0 Then a.Id = NewId()
            Return a
        End Function

        ''' <summary>Write the store. Returns False and sets SaveError on failure.</summary>
        Public Function Save() As Boolean
            SaveError = ""
            Try
                If Not Directory.Exists(StoreDir) Then Directory.CreateDirectory(StoreDir)

                Dim node As New Dictionary(Of String, Object)()
                node("version") = 1
                node("activeId") = If(ActiveId, "")

                Dim arr As New List(Of Object)()
                For Each a In Accounts
                    Dim d As New Dictionary(Of String, Object)()
                    d("id") = a.Id
                    d("kind") = CInt(a.Kind)
                    d("userName") = If(a.UserName, "")
                    d("uuid") = If(a.Uuid, "")
                    d("userType") = If(a.UserType, "")
                    d("server") = If(a.Server, "")
                    d("accessToken") = If(a.AccessToken, "")
                    d("refreshToken") = If(a.RefreshToken, "")
                    d("password") = If(a.Password, "")
                    d("expiresAt") = If(a.ExpiresAt, "")
                    d("expiresAtUnix") = a.ExpiresAtUnix
                    d("lastUsedUnix") = a.LastUsedUnix
                    arr.Add(d)
                Next
                node("accounts") = arr

                Dim json = JsonAccess.Serialize(node, True)
                Dim plain = Encoding.UTF8.GetBytes(json)
                Dim blob = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser)
                File.WriteAllBytes(StorePath, blob)
                Return True
            Catch ex As Exception
                SaveError = ex.Message
                Return False
            End Try
        End Function

        Public Property SaveError As String = ""

        ' ------------------------------------------------------------------
        ' mutation
        ' ------------------------------------------------------------------

        ''' <summary>Stable id for a new record.</summary>
        Public Shared Function NewId() As String
            Return Guid.NewGuid().ToString("N")
        End Function

        ''' <summary>
        ''' Add or update by (kind, user name). Re-logging into the same account
        ''' must refresh its tokens in place, not grow a duplicate entry.
        ''' </summary>
        Public Function Upsert(account As SavedAccount) As SavedAccount
            If account Is Nothing Then Return Nothing
            If String.IsNullOrWhiteSpace(account.Id) Then account.Id = NewId()

            Dim existing = Accounts.Find(
                Function(a) a.Kind = account.Kind AndAlso
                            String.Equals(a.UserName, account.UserName, StringComparison.OrdinalIgnoreCase) AndAlso
                            String.Equals(If(a.Server, ""), If(account.Server, ""), StringComparison.OrdinalIgnoreCase))

            If existing IsNot Nothing Then
                existing.Id = If(String.IsNullOrEmpty(existing.Id), account.Id, existing.Id)
                existing.Uuid = account.Uuid
                existing.UserType = account.UserType
                existing.AccessToken = account.AccessToken
                If Not String.IsNullOrEmpty(account.RefreshToken) Then existing.RefreshToken = account.RefreshToken
                ' Empty means "the user chose not to remember it": drop any password
                ' saved by an earlier login rather than silently keeping it.
                existing.Password = If(account.Password, "")
                existing.ExpiresAt = account.ExpiresAt
                existing.ExpiresAtUnix = account.ExpiresAtUnix
                existing.LastUsedUnix = account.LastUsedUnix
                ActiveId = existing.Id
                Return existing
            End If

            Accounts.Add(account)
            ActiveId = account.Id
            Return account
        End Function

        Public Function FindById(id As String) As SavedAccount
            If String.IsNullOrEmpty(id) Then Return Nothing
            Return Accounts.Find(Function(a) String.Equals(a.Id, id, StringComparison.Ordinal))
        End Function

        Public Sub Remove(id As String)
            Dim hit = FindById(id)
            If hit Is Nothing Then Return
            Accounts.Remove(hit)
            If String.Equals(ActiveId, id, StringComparison.Ordinal) Then
                ActiveId = If(Accounts.Count > 0, Accounts(0).Id, "")
            End If
        End Sub

        ''' <summary>Mark an account as the one launches use.</summary>
        Public Sub SetActive(id As String)
            If FindById(id) Is Nothing Then Return
            ActiveId = id
            Dim hit = FindById(id)
            If hit IsNot Nothing Then hit.LastUsedUnix = SavedAccount.UnixNow()
        End Sub

        ' ------------------------------------------------------------------
        ' provider bridging
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Build a provider seeded with this record's tokens, so the existing
        ''' login/refresh code does not need a second implementation.
        ''' </summary>
        Public Shared Function CreateProvider(account As SavedAccount) As IAccountProvider
            If account Is Nothing Then Return Nothing
            Select Case account.Kind
                Case AccountKind.Microsoft
                    Dim p As New MicrosoftAccountProvider()
                    p.ImportState(BuildState(account))
                    Return p
                Case AccountKind.AuthlibInjector
                    Dim p As New AuthlibAccountProvider(account.Server)
                    p.ImportState(BuildState(account))
                    Return p
                Case Else
                    Return New OfflineAccountProvider(account.UserName)
            End Select
        End Function

        Private Shared Function BuildState(account As SavedAccount) As IDictionary(Of String, String)
            Dim d As New Dictionary(Of String, String)()
            d("name") = If(account.UserName, "")
            d("uuid") = If(account.Uuid, "")
            d("access") = If(account.AccessToken, "")
            If Not String.IsNullOrEmpty(account.RefreshToken) Then d("refresh") = account.RefreshToken
            If Not String.IsNullOrEmpty(account.Server) Then d("server") = account.Server
            Return d
        End Function

        ''' <summary>
        ''' Turn a live session into a record ready to store. Expiry is carried as
        ''' both ISO text (readable) and unix seconds (comparable).
        ''' </summary>
        Public Shared Function FromSession(kind As AccountKind, session As AccountSession,
                                           Optional refreshToken As String = "",
                                           Optional server As String = "") As SavedAccount
            If session Is Nothing Then Return Nothing
            Dim a As New SavedAccount()
            a.Id = NewId()
            a.Kind = kind
            a.UserName = session.UserName
            a.Uuid = session.Uuid
            a.UserType = session.UserType
            a.Server = If(server, "")
            a.AccessToken = session.AccessToken
            a.RefreshToken = If(refreshToken, "")
            a.LastUsedUnix = SavedAccount.UnixNow()
            If session.ExpiresAt.HasValue Then
                Dim utc = session.ExpiresAt.Value.ToUniversalTime()
                a.ExpiresAt = utc.ToString("o", CultureInfo.InvariantCulture)
                a.ExpiresAtUnix = CLng((utc - New DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds)
            End If
            Return a
        End Function

    End Class

End Namespace
