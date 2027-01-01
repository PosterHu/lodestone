Imports System
Imports System.Collections.Generic
Imports System.IO
Imports Lodestone.Core

Namespace Lodestone.UI

    ''' <summary>
    ''' Launcher-wide settings that must survive a restart. Stored as one small
    ''' JSON file under %APPDATA%\Lodestone so the launcher never writes into the
    ''' game directory, and so a broken config can be deleted without touching
    ''' installed versions.
    ''' </summary>
    Public Class LauncherConfig

        Public Property GameRoot As String = ""
        Public Property PlayerName As String = "Player"
        Public Property MaxMemoryMb As Integer = 2048
        Public Property WindowWidth As Integer = 854
        Public Property WindowHeight As Integer = 480
        Public Property LastVersionId As String = ""
        Public Property CloseConsoleOnLaunch As Boolean = True

        ''' <summary>
        ''' Azure application id the user pasted into the account page. Empty means
        ''' fall back to the environment variable or the compiled-in id, so a public
        ''' build stays usable and no id is ever baked into the distributed source.
        ''' </summary>
        Public Property ClientId As String = ""

        ''' <summary>Force the game language to Simplified Chinese on every launch.</summary>
        Public Property ForceChineseLanguage As Boolean = True

        ''' <summary>Turn the game accessibility aids off on every launch.</summary>
        Public Property AccessibilityOff As Boolean = True

        ''' <summary>UI theme: "Light" (default, PCL2 look) or "Dark".</summary>
        Public Property Theme As String = "Light"
        ''' <summary>
        ''' Interface motion: fade/slide entrances for pages, drawers and overlays.
        ''' On by default; turning it off makes every switch instant.
        ''' </summary>
        Public Property AnimateUi As Boolean = True

        ''' <summary>
        ''' Download a missing Java runtime automatically. Moved out of the launch
        ''' page and defaulted on: without a runtime nothing can start, so the
        ''' launcher should fetch one rather than stopping with an error.
        ''' </summary>
        Public Property AutoDownloadJava As Boolean = True

        Public Shared ReadOnly Property ConfigDir As String
            Get
                Return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Lodestone")
            End Get
        End Property

        Public Shared ReadOnly Property ConfigPath As String
            Get
                Return Path.Combine(ConfigDir, "config.json")
            End Get
        End Property

        ''' <summary>
        ''' Load, falling back to defaults for anything missing or unreadable. A
        ''' corrupt config must not stop the launcher from opening; the user can
        ''' still fix settings in the window.
        ''' </summary>
        Public Shared Function Load() As LauncherConfig
            Dim cfg As New LauncherConfig()
            cfg.GameRoot = DefaultGameRoot()
            Try
                If Not File.Exists(ConfigPath) Then Return cfg
                Dim text = File.ReadAllText(ConfigPath, System.Text.Encoding.UTF8)
                If String.IsNullOrWhiteSpace(text) Then Return cfg
                Dim node = Json.ParseObject(text)
                If node Is Nothing Then Return cfg

                Dim root = JsonAccess.StrPath(node, "gameRoot")
                If Not String.IsNullOrWhiteSpace(root) Then cfg.GameRoot = root
                Dim player = JsonAccess.StrPath(node, "playerName")
                If Not String.IsNullOrWhiteSpace(player) Then cfg.PlayerName = player

                cfg.MaxMemoryMb = ReadInt(node, "maxMemoryMb", cfg.MaxMemoryMb)
                cfg.WindowWidth = ReadInt(node, "windowWidth", cfg.WindowWidth)
                cfg.WindowHeight = ReadInt(node, "windowHeight", cfg.WindowHeight)
                cfg.LastVersionId = JsonAccess.StrPath(node, "lastVersionId")
                cfg.CloseConsoleOnLaunch = JsonAccess.BoolPath(node, "closeConsoleOnLaunch")
                ' Absent keys keep the defaults, which are both True: a config
                ' written before these existed must not silently opt out.
                cfg.ForceChineseLanguage = ReadBool(node, "forceChineseLanguage", cfg.ForceChineseLanguage)
                cfg.AccessibilityOff = ReadBool(node, "accessibilityOff", cfg.AccessibilityOff)
                Dim savedTheme = JsonAccess.StrPath(node, "theme")
                If Not String.IsNullOrWhiteSpace(savedTheme) Then cfg.Theme = savedTheme.Trim()
                ' Absent key keeps the default (True) so configs written before
                ' this setting existed do not silently stop fetching Java.
                cfg.AutoDownloadJava = ReadBool(node, "autoDownloadJava", cfg.AutoDownloadJava)
                cfg.AnimateUi = ReadBool(node, "animateUi", cfg.AnimateUi)

                ' Only a saved value overrides the environment route. Reading an
                ' absent or empty key must not blank out an id the env provided.
                Dim savedClientId = JsonAccess.StrPath(node, "clientId")
                If Not String.IsNullOrWhiteSpace(savedClientId) Then cfg.ClientId = savedClientId.Trim()
            Catch
                ' Deliberately swallowed: a malformed config means defaults, not a
                ' crash before the first window appears.
            End Try
            Return cfg
        End Function

        Private Shared Function ReadInt(node As Dictionary(Of String, Object), key As String, fallback As Integer) As Integer
            Dim found = JsonAccess.Path(node, key)
            If found Is Nothing Then Return fallback
            Dim n = JsonAccess.Num(found, fallback)
            If n < 128 Then Return fallback
            Return CInt(n)
        End Function

        ''' <summary>
        ''' Boolean with a fallback. JsonAccess.BoolPath has no default parameter,
        ''' and an absent key reading as False would silently opt every existing
        ''' config out of a setting that defaults to on.
        ''' </summary>
        Private Shared Function ReadBool(node As Dictionary(Of String, Object), key As String, fallback As Boolean) As Boolean
            Dim found = JsonAccess.Path(node, key)
            If found Is Nothing Then Return fallback
            Return JsonAccess.Bool(found)
        End Function

        ''' <summary>Why the last Save() failed, or "" when it succeeded.</summary>
        Public Property LastSaveError As String = ""

        ''' <summary>
        ''' Persist the config. Returns False and fills LastSaveError when the file
        ''' could not be written. It used to swallow the exception and return
        ''' nothing, so the settings page reported "设置已保存" even when the write
        ''' failed -- the user then wondered why their new game directory was gone
        ''' after a restart.
        ''' </summary>
        Public Function Save() As Boolean
            LastSaveError = ""
            Try
                If Not Directory.Exists(ConfigDir) Then Directory.CreateDirectory(ConfigDir)
                Dim node As New Dictionary(Of String, Object)()
                node("gameRoot") = If(GameRoot, "")
                node("playerName") = If(PlayerName, "")
                node("maxMemoryMb") = MaxMemoryMb
                node("windowWidth") = WindowWidth
                node("windowHeight") = WindowHeight
                node("lastVersionId") = If(LastVersionId, "")
                node("closeConsoleOnLaunch") = CloseConsoleOnLaunch
                node("forceChineseLanguage") = ForceChineseLanguage
                node("accessibilityOff") = AccessibilityOff
                node("theme") = If(Theme, "Light")
                node("autoDownloadJava") = AutoDownloadJava
                node("animateUi") = AnimateUi
                ' Always written, including empty: clearing the box has to persist,
                ' otherwise deleting a bad id silently keeps it. Load() ignores an
                ' empty value, so the environment route still applies.
                node("clientId") = If(ClientId, "").Trim()
                ' Serialize lives on JsonAccess, not Json.
                File.WriteAllText(ConfigPath, JsonAccess.Serialize(node, True), New System.Text.UTF8Encoding(False))
                Return True
            Catch ex As Exception
                LastSaveError = ex.Message
                Return False
            End Try
        End Function

        ''' <summary>
        ''' Default game directory: %APPDATA%\.lodestone. Chosen over a folder next
        ''' to the exe so a read-only install location still works.
        ''' </summary>
        Public Shared Function DefaultGameRoot() As String
            Return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), ".lodestone")
        End Function

        ''' <summary>True when the folder looks like it already holds a version.</summary>
        Public Shared Function HasAnyVersion(gameRoot As String) As Boolean
            Try
                Dim versions = Path.Combine(gameRoot, "versions")
                If Not Directory.Exists(versions) Then Return False
                For Each dir In Directory.GetDirectories(versions)
                    Dim id = Path.GetFileName(dir)
                    If File.Exists(Path.Combine(dir, id & ".json")) Then Return True
                Next
            Catch
            End Try
            Return False
        End Function

    End Class

End Namespace
