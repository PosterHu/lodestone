Imports System
Imports System.Collections.Generic
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows
Imports System.Windows.Controls
Imports Microsoft.Win32
Imports Lodestone.Accounts
Imports Lodestone.Core
Imports Lodestone.Downloads
Imports Lodestone.Instances
Imports Lodestone.Installer
Imports Lodestone.Launching
Imports Lodestone.Modpacks
Imports Lodestone.Mods
Imports Lodestone.Versioning

' Two LoaderKind enums exist: Lodestone.Instances.LoaderKind (instance metadata)
' and Lodestone.Installer.LoaderKind (what the installers accept). Both
' namespaces are imported here, so the bare name is ambiguous (BC30561).
' Everything this window passes to an installer is the Installer one.
Imports LoaderKind = Lodestone.Installer.LoaderKind

Namespace Lodestone.UI

    ''' <summary>
    ''' The single window. Wiring rules worth knowing before editing:
    '''
    ''' - Every service is created per operation, never cached across launches.
    '''   LaunchService holds a GameProcessMonitor; reusing one instance after a
    '''   launch would attach handlers twice and report each log line twice.
    ''' - All work that touches the network or the disk runs on a background
    '''   thread. Only UI touching code runs on the dispatcher, through SetStatus
    '''   / AppendLog / RunOnUi. Doing downloads on the UI thread freezes the
    '''   window for minutes with no repaint and looks like a hang.
    ''' - The progress callbacks passed to the core library are invoked from that
    '''   background thread, so they must marshal before touching controls.
    ''' </summary>
    Partial Public Class MainWindow



        ''' <summary>
        ''' UI-only wrapper around a manifest version: adds an "installed" badge
        ''' to the download combo without changing the core VersionSummary type.
        ''' </summary>
        Public Class VersionChoice
            Public Property Summary As Lodestone.Versioning.VersionSummary
            Public Property Id As String
            Public Property InstalledVisibility As Visibility
            Public Property VersionType As String
            Public Property ReleaseTime As String
            Public Property ReleaseDate As String
            Public Property IsInstalled As Boolean
            Public Property CardOpacity As Double
        End Class

        Private _config As LauncherConfig
        Private _instances As New List(Of GameInstance)()
        ' The instance CollectionView is kept so the search box can filter it
        ' without rescanning the disk on every keystroke.
        Private _instanceView As System.Windows.Data.CollectionViewSource = Nothing
        Private _manifest As VersionManifest = Nothing
        ' Newest release / snapshot from the manifest, shown in the 最新版本 card.
        Private _latestRelease As Lodestone.Versioning.VersionSummary = Nothing
        Private _latestSnapshot As Lodestone.Versioning.VersionSummary = Nothing
        ' Every manifest version as a UI choice; the year-group view filters it.
        Private _allVersionChoices As List(Of VersionChoice) = Nothing
        ' Years the user has explicitly collapsed in the vanilla download list.
        Private ReadOnly _collapsedYears As New HashSet(Of String)()
        Private _launcher As LaunchService = Nothing
        Private _busy As Boolean = False
        Private _cancelSource As CancellationTokenSource = Nothing

        ' --- download page state -------------------------------------------------
        ' The search result list is replaced per query, so the offset only has to
        ' survive between 搜索 and 加载更多.
        Private _modHits As New List(Of ModSearchHit)()
        Private _modOffset As Integer = 0
        Private _modTotal As Integer = 0
        Private _modQueryUsed As String = ""
        ' True when the current list came from the no-query popular listing.
        ' Clearing the search box returns here instead of showing an empty grid.
        Private _modShowingPopular As Boolean = False
        ' Guards against re-fetching the popular list every time the tab is shown.
        Private _modPopularLoaded As Boolean = False
        Private _packPlan As ModpackPlan = Nothing
        Private _packPlanPath As String = ""
        ' Guards the version-list fetch against out-of-order replies: clicking
        ' through several mods quickly starts one request each, and the slow one
        ' must not overwrite the list for the mod the user is actually on.
        Private _modVersionToken As Integer = 0

        ' Version picked inside the mod detail drawer. The old versions combobox on
        ' the right rail still exists for compatibility, but the drawer is what the
        ' user actually clicks now.
        Private _modPickedVersion As ModVersion = Nothing
        Private _modDetailFor As String = ""
        ' The project title of the mod whose detail is open; each version card
        ' names it like PCL2 does ("[26.3] Fabric API 0.170.0+26.3").
        Private _modDetailTitle As String = ""

        ' --- account page state --------------------------------------------------
        ' Sessions are persisted through AccountStore (DPAPI-encrypted), so a
        ' restart no longer forces a re-login. _accountStore is the in-memory
        ' view of accounts.dat; every mutation is followed by Save().
        Private _accountStore As AccountStore = Nothing
        Private _accountSession As AccountSession = Nothing
        Private _msRefreshToken As String = ""
        ' Full device-login URL including ?otc=<code>, captured when the prompt
        ' arrives so the browser button does not have to re-derive it.
        Private _deviceBrowserLink As String = ""
        Private _loginCancellation As CancellationTokenSource = Nothing

        ' --- external (authlib-injector) login -----------------------------------
        ' The server is kept separately from the session because launching needs
        ' it for -javaagent even when the session object itself is opaque. Empty
        ' means "not using external login" and the injector argument is skipped.
        Private _authlibServer As String = ""
        ' The client token the server issued; needed to rebind a character.
        Private _authlibClientToken As String = ""
        Private _authlibInjectorPath As String = ""

        ' --- local mod management ------------------------------------------------
        ' _localMods is the list bound to the version-settings page. It is rebuilt
        ' on every refresh; _localModsFor records which instance it belongs to so
        ' a stale list is never shown against a different instance.
        Private _localModService As New LocalModService()
        Private _localMods As New List(Of LocalMod)()
        Private _localModsFor As String = ""

        Public Sub New()
            InitializeComponent()
            AddHandler Loaded, AddressOf OnWindowLoaded
            AddHandler Closing, AddressOf OnWindowClosing
            AddHandler BtnTitleMin.Click, AddressOf OnTitleMinClick
            AddHandler BtnTitleMax.Click, AddressOf OnTitleMaxClick
            AddHandler BtnTitleClose.Click, AddressOf OnTitleCloseClick
            AddHandler TxtInstanceSearch.TextChanged, AddressOf OnInstanceSearchChanged
            AddHandler BtnUseSuggestedRoot.Click, AddressOf OnUseSuggestedRootClick
            AddHandler BtnOpenParentDir.Click, AddressOf OnOpenParentDirClick
            AddHandler TxtGameRoot.LostFocus, AddressOf OnGameRootLostFocus
            AddHandler BtnCopyLog.Click, AddressOf OnCopyLogClick
            AddHandler BtnSaveLog.Click, AddressOf OnSaveLogClick
            AddHandler BtnClearLog.Click, AddressOf OnClearLogClick
            AddHandler BtnAutoScroll.Click, AddressOf OnToggleAutoScrollClick
            AddHandler ComboTheme.SelectionChanged, AddressOf OnThemeChanged
            AddHandler ChkAnimateUi.Checked, AddressOf OnAnimateUiChanged
            AddHandler ChkAnimateUi.Unchecked, AddressOf OnAnimateUiChanged
            AddHandler BtnEntryPackImport.Click, AddressOf OnEntryPackImportClick
            AddHandler BtnEntryPackExport.Click, AddressOf OnEntryPackExportClick
            AddHandler BtnEntryModSearch.Click, AddressOf OnEntryModSearchClick
            AddHandler BtnEntryAbout.Click, AddressOf OnEntryAboutClick
            AddHandler BtnEntryCrashAnalyze.Click, AddressOf OnEntryCrashAnalyzeClick
            AddHandler BtnNavLaunch.Click, AddressOf OnNavLaunchClick
            AddHandler BtnNavDownload.Click, AddressOf OnNavDownloadClick
            AddHandler BtnNavMore.Click, AddressOf OnNavMoreClick
            AddHandler BtnNavSettings.Click, AddressOf OnNavSettingsClick

            ' PageLaunch is the only page Visible in XAML, so the rail must agree
            ' at startup or no entry looks active until the first click.
            HighlightRail(BtnNavLaunch)

            AddHandler BtnRefresh.Click, AddressOf OnRefreshClick
            AddHandler BtnOpenFolder.Click, AddressOf OnOpenFolderClick
            ' Homepage quick shortcuts reuse the drawer handlers; no new logic.
            AddHandler BtnQuickRefresh.Click, AddressOf OnRefreshClick
            AddHandler BtnQuickOpenFolder.Click, AddressOf OnOpenFolderClick
            ' The right column duplicates the centre setrows on purpose (prototype
            ' has both); wire them to the same handlers so there is one behaviour.
            AddHandler BtnQuickVersionSettings.Click, AddressOf OnVersionSettingsClick
            AddHandler BtnQuickAccount.Click, AddressOf OnAccountManageClick
            AddHandler BtnNewInstance.Click, AddressOf OnNewInstanceClick
            AddHandler BtnRenameInstance.Click, AddressOf OnRenameInstanceClick
            AddHandler BtnDeleteInstance.Click, AddressOf OnDeleteInstanceClick
            AddHandler BtnInstall.Click, AddressOf OnInstallClick
            AddHandler BtnInstallLatestRelease.Click, AddressOf OnInstallLatestReleaseClick
            AddHandler BtnInstallLatestSnapshot.Click, AddressOf OnInstallLatestSnapshotClick
            AddHandler BtnLaunch.Click, AddressOf OnLaunchClick
            AddHandler BtnStop.Click, AddressOf OnStopClick
            AddHandler BtnApply.Click, AddressOf OnApplySettingsClick
            AddHandler BtnApplyDir.Click, AddressOf OnApplySettingsClick
            AddHandler BtnBrowseRoot.Click, AddressOf OnBrowseRootClick
            AddHandler BtnSetCatLaunch.Click, AddressOf OnSetCatLaunchClick
            AddHandler BtnSetCatDir.Click, AddressOf OnSetCatDirClick
            AddHandler BtnSetCatAbout.Click, AddressOf OnSetCatAboutClick
            AddHandler InstanceList.SelectionChanged, AddressOf OnInstanceSelected
            AddHandler BtnModSearch.Click, AddressOf OnModSearchClick
            AddHandler BtnModRetry.Click, AddressOf OnModRetryClick
            AddHandler BtnModGoLoader.Click, AddressOf OnModGoLoaderClick
            AddHandler TxtModQuery.TextChanged, AddressOf OnModQueryChanged
            AddHandler TxtModQuery.KeyDown, AddressOf OnModQueryKeyDown
            AddHandler DownloadTabs.SelectionChanged, AddressOf OnDownloadTabChanged
            ' Sub-navigation on the download page (加载器 / 原版 / 模组 / 整合包).
            AddHandler BtnSubLoader.Click, Sub(s, e) ShowDownloadSection("loader")
            AddHandler BtnSubVanilla.Click, Sub(s, e) ShowDownloadSection("vanilla")
            AddHandler BtnSubMod.Click, Sub(s, e) ShowDownloadSection("mod")
            AddHandler BtnSubPack.Click, Sub(s, e) ShowDownloadSection("pack")
            AddHandler TxtVersionSearch.TextChanged, Sub(s, e) RebuildYearGroups()
            AddHandler ComboVersionSort.SelectionChanged, Sub(s, e) RebuildYearGroups()
            AddHandler BtnSegLog.Click, Sub(s, e) ShowMoreTab("log")
            AddHandler BtnSegAccount.Click, Sub(s, e) ShowMoreTab("account")
            ' Prototype overlays: command palette (Ctrl+K), log drawer, toast.
            AddHandler BtnCommandPalette.Click, Sub(s, e) ToggleCommandPalette(True)
            AddHandler BtnCloseLogDrawer.Click, Sub(s, e) ToggleLogDrawer(False)
            AddHandler PanelOverlay.MouseLeftButtonDown, Sub(s, e) CloseOverlays()
            AddHandler TxtCommandQuery.TextChanged, Sub(s, e) RenderCommands()
            AddHandler TxtCommandQuery.PreviewKeyDown, AddressOf OnCommandKeyDown
            AddHandler CommandList.MouseDoubleClick, Sub(s, e) RunSelectedCommand()
            AddHandler PreviewKeyDown, AddressOf OnWindowPreviewKeyDown
            ' The drawers use a custom template without Expander's header
            ' ToggleButton, so the toggle is driven here instead.
            AddHandler ExpanderRelease.PreviewMouseLeftButtonUp, AddressOf OnDrawerHeaderClick
            AddHandler ExpanderSnapshot.PreviewMouseLeftButtonUp, AddressOf OnDrawerHeaderClick
            AddHandler ExpanderOld.PreviewMouseLeftButtonUp, AddressOf OnDrawerHeaderClick
            AddHandler ExpanderApril.PreviewMouseLeftButtonUp, AddressOf OnDrawerHeaderClick
            AddHandler BtnModMore.Click, AddressOf OnModMoreClick
            AddHandler ModList.SelectionChanged, AddressOf OnModSelected
            AddHandler PanelModDetail.SizeChanged, AddressOf OnModDetailSizeChanged
            AddHandler BtnModInstall.Click, AddressOf OnModInstallClick
            AddHandler BtnModDetailBack.Click, AddressOf OnModDetailBackClick
            AddHandler BtnModDetailOpenModrinth.Click, AddressOf OnModDetailOpenModrinthClick
            AddHandler BtnModDetailCopy.Click, AddressOf OnModDetailCopyClick
            AddHandler BtnModDetailInstall.Click, AddressOf OnModDetailInstallClick
            AddHandler BtnModDetailRetry.Click, AddressOf OnModDetailRetryClick
            AddHandler BtnPackBrowse.Click, AddressOf OnPackBrowseClick
            AddHandler BtnPackInstall.Click, AddressOf OnPackInstallClick
        AddHandler BtnExportPack.Click, AddressOf OnExportPackClick
            AddHandler BtnLoaderQuery.Click, AddressOf OnLoaderQueryClick
            AddHandler BtnClearPickedMc.Click, AddressOf OnClearPickedMcClick
            AddHandler BtnLoaderInstall.Click, AddressOf OnLoaderInstallClick
            WireLoaderRows()
            AddHandler BtnSaveClientId.Click, AddressOf OnSaveClientIdClick
            AddHandler BtnMsLogin.Click, AddressOf OnMsLoginClick
            AddHandler BtnOfflineLogin.Click, AddressOf OnOfflineLoginClick
            AddHandler BtnSaveOfflineName.Click, AddressOf OnSaveOfflineNameClick
            AddHandler BtnSignOut.Click, AddressOf OnSignOutClick
            AddHandler BtnOpenDeviceUri.Click, AddressOf OnOpenDeviceUriClick
            AddHandler BtnCopyDeviceCode.Click, AddressOf OnCopyDeviceCodeClick
            AddHandler BtnCopyDeviceUri.Click, AddressOf OnCopyDeviceUriClick
            AddHandler BtnAzureHelp.Click, AddressOf OnAzureHelpClick
            AddHandler AccountList.SelectionChanged, AddressOf OnAccountListSelected
            AddHandler BtnAccountActivate.Click, AddressOf OnAccountActivateClick
            AddHandler BtnAccountDelete.Click, AddressOf OnAccountDeleteClick

            ' Launch-page rectangles open the two secondary pages.
            AddHandler BtnVersionSettings.Click, AddressOf OnVersionSettingsClick
            AddHandler BtnAccountManage.Click, AddressOf OnAccountManageClick
            AddHandler BtnBackToLaunch.Click, AddressOf OnBackToLaunchClick

            ' Local mod management (per-version settings page).
            AddHandler BtnModRefresh.Click, AddressOf OnLocalModRefreshClick
            AddHandler BtnModCheckUpdates.Click, AddressOf OnLocalModCheckUpdatesClick
            AddHandler LocalModList.SelectionChanged, AddressOf OnLocalModSelected
            AddHandler BtnModToggle.Click, AddressOf OnLocalModToggleClick
            AddHandler BtnModUpdate.Click, AddressOf OnLocalModUpdateClick
            AddHandler BtnModDelete.Click, AddressOf OnLocalModDeleteClick
            AddHandler BtnInstSettingsSave.Click, AddressOf OnInstanceSettingsSaveClick

            ' Category rail on the version settings page.
            AddHandler BtnCatSettings.Click, AddressOf OnCatSettingsClick
            AddHandler BtnCatMods.Click, AddressOf OnCatModsClick
            AddHandler BtnCatSaves.Click, AddressOf OnCatSavesClick
            AddHandler BtnSavesRefresh.Click, AddressOf OnSavesRefreshClick
            AddHandler BtnSavesFolder.Click, AddressOf OnSavesFolderClick

            ' External (authlib-injector) login.
            AddHandler BtnAuthlibLogin.Click, AddressOf OnAuthlibLoginClick
            AddHandler BtnAuthlibDropHint.Click, AddressOf OnAuthlibDropHintClick
            AddHandler BtnAuthlibUseProfile.Click, AddressOf OnAuthlibUseProfileClick

            ' Dropping an authlib token file anywhere on the window logs in.
            AddHandler Me.Drop, AddressOf OnWindowDrop
            AddHandler Me.DragOver, AddressOf OnWindowDragOver
        End Sub

        ' ------------------------------------------------------------------
        ' startup
        ' ------------------------------------------------------------------

        Private Sub OnWindowLoaded(sender As Object, e As RoutedEventArgs)
            _config = LauncherConfig.Load()
            TxtPlayer.Text = _config.PlayerName
            TxtGameRoot.Text = _config.GameRoot
            TxtMemory.Text = _config.MaxMemoryMb.ToString()
            TxtWidth.Text = _config.WindowWidth.ToString()
            TxtHeight.Text = _config.WindowHeight.ToString()
            ChkForceChinese.IsChecked = _config.ForceChineseLanguage
            ChkAccessibilityOff.IsChecked = _config.AccessibilityOff
            If ChkAutoJavaSetting IsNot Nothing Then ChkAutoJavaSetting.IsChecked = _config.AutoDownloadJava
            ApplyTheme(_config.Theme)
            Motion.Enabled = _config.AnimateUi
            If ChkAnimateUi IsNot Nothing Then ChkAnimateUi.IsChecked = _config.AnimateUi

            ' A saved id wins over whatever the environment supplied, because the
            ' user typed it in this window on purpose. An empty saved value leaves
            ' the environment/local route untouched.
            If Not String.IsNullOrWhiteSpace(_config.ClientId) Then
                MicrosoftAuth.ClientId = _config.ClientId
            End If
            ' Show the id that is actually in force, not just what was saved here.
            ' A local or env build already has one, so an empty box next to a
            ' "source: compiled-in" label would read as a contradiction.
            TxtClientId.Text = MicrosoftAuth.ClientId

            LoadAccountStore()
            RefreshAccountUi()

            ' Create the game root on first run so the user never lands on an
            ' empty screen that also refuses to install. A failure here is
            ' reported once, with the path and the fix, instead of surfacing
            ' later as an unexplained "download failed".
            Dim rootProblem = EnsureGameRoot(_config.GameRoot)
            If rootProblem IsNot Nothing Then
                AppendLog("[目录] " & rootProblem.Replace(Environment.NewLine, " "))
                SetStatus("游戏目录不可用，安装会被拒绝。请在设置里换一个可写目录。")
            End If
            RefreshRootWarning()

            SetStatus("正在扫描已安装版本…")
            ScanInstances()

            FillLoaderKinds()

            ' The manifest is a network call; never let it delay the first paint.
            Task.Run(Sub() LoadManifestAsync())
        End Sub

        Private Sub OnWindowClosing(sender As Object, e As System.ComponentModel.CancelEventArgs)
            Try
                ' Persist whatever is currently typed, so a user who edits and
                ' closes without pressing 保存设置 does not lose the change.
                CaptureSettingsFromUi()
                _config.Save()
            Catch
            End Try
            CancelPending()
            CancelLogin()
            Try
                If _launcher IsNot Nothing AndAlso _launcher.IsRunning Then _launcher.StopGame()
            Catch
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' instance scanning
        ' ------------------------------------------------------------------

        Private Sub ScanInstances()
            Dim root = _config.GameRoot
            Try
                Dim svc As New InstanceService()
                svc.AddRoot(root)
                _instances = svc.Scan()
            Catch ex As Exception
                _instances = New List(Of GameInstance)()
                AppendLog("[扫描失败] " & ex.Message)
            End Try

            Dim previous = TryCast(InstanceList.SelectedItem, GameInstance)

            ' Group by loader so 原版 / Forge / Fabric each collapse on their own.
            ' The view is rebuilt on every scan (not just re-bound) because
            ' PropertyGroupDescription belongs to the view; a stale view would keep
            ' showing groups that no longer exist.
            InstanceList.ItemsSource = Nothing
            Dim view As New System.Windows.Data.CollectionViewSource()
            _instanceView = view
            AddHandler view.Filter, AddressOf OnInstanceFilter
            view.Source = _instances
            view.GroupDescriptions.Add(
                New System.Windows.Data.PropertyGroupDescription("LoaderGroupLabel"))
            view.SortDescriptions.Add(
                New System.ComponentModel.SortDescription("LoaderSortOrder",
                    System.ComponentModel.ListSortDirection.Ascending))
            view.SortDescriptions.Add(
                New System.ComponentModel.SortDescription("DisplayName",
                    System.ComponentModel.ListSortDirection.Ascending))
            InstanceList.ItemsSource = view.View

            If _instances.Count = 0 Then
                TxtEmpty.Visibility = Visibility.Visible
                TxtCount.Text = "0 个版本"
                TxtInstanceTitle.Text = "未选择版本"
                TxtInstanceSub.Text = "游戏目录：" & root
            Else
                TxtEmpty.Visibility = Visibility.Collapsed
                TxtCount.Text = _instances.Count & " 个版本"

                ' Keep the user's selection across a refresh when it still exists;
                ' otherwise prefer the last launched version, then the first entry.
                Dim target As GameInstance = Nothing
                If previous IsNot Nothing Then
                    target = _instances.Find(Function(x) String.Equals(x.Name, previous.Name, StringComparison.OrdinalIgnoreCase))
                End If
                If target Is Nothing AndAlso Not String.IsNullOrEmpty(_config.LastVersionId) Then
                    target = _instances.Find(Function(x) String.Equals(x.Name, _config.LastVersionId, StringComparison.OrdinalIgnoreCase))
                End If
                If target Is Nothing Then target = _instances(0)
                InstanceList.SelectedItem = target
            End If

            UpdateJavaLabel()
        End Sub

        Private Sub OnInstanceSelected(sender As Object, e As SelectionChangedEventArgs)
            Dim inst = TryCast(InstanceList.SelectedItem, GameInstance)
            If inst Is Nothing Then
                ' Nothing to rename or delete, and leaving the buttons hot would
                ' invite a click that can only fail.
                BtnRenameInstance.IsEnabled = False
                BtnDeleteInstance.IsEnabled = False
                Return
            End If

            BtnRenameInstance.IsEnabled = Not _busy
            BtnDeleteInstance.IsEnabled = Not _busy

            TxtInstanceTitle.Text = inst.DisplayName
            Dim loaderText = If(inst.HasLoader(), inst.Loader.ToString(), "原版")
            TxtInstanceSub.Text = "版本 " & inst.VersionId & "  ·  " & loaderText & _
                                  "  ·  " & inst.RootPath

            ' The mod page installs into whatever instance is selected, so its
            ' target label has to follow the selection.
            RefreshModTarget()
            ' The popular list is filtered by this instance's loader/version, so a
            ' different instance needs a different list.
            _modPopularLoaded = False
            If DownloadTabs.SelectedIndex = 1 Then EnsurePopularModsLoaded()
            If String.IsNullOrWhiteSpace(TxtLoaderMc.Text) Then
                TxtLoaderMc.Text = MinecraftVersionOf(inst)
            End If
            ' The merged page's loader rows query against a picked Minecraft version.
            ' Selecting an instance is a strong signal of intent, so seed the picker
            ' from it: the user lands on 下载 and can immediately add a loader without
            ' hunting for the version again.
            If _pickedMc Is Nothing AndAlso TxtInstanceTitle IsNot Nothing Then
                Dim mcOfInst = MinecraftVersionOf(inst)
                If Not String.IsNullOrWhiteSpace(mcOfInst) Then
                    Dim seeded As New VersionChoice With {
                        .Id = mcOfInst,
                        .IsInstalled = True,
                        .VersionType = "release",
                        .ReleaseDate = "",
                        .InstalledVisibility = Visibility.Visible,
                        .CardOpacity = 1.0
                    }
                    PickMinecraftVersion(seeded, collapseList:=False)
                End If
            End If
            RefreshInstanceSettings(inst)
            RefreshExportSource()
            RefreshLaunchSummary(inst)
            ' The top-bar pill names the selected instance. It used to be refreshed
            ' only by SetStatus / running-state changes, so after switching from 26.4
            ' to Fabric the pill still said "26.4 · 空闲" until some unrelated action.
            UpdateStatusPill()
        End Sub

        ''' <summary>
        ''' Colour the loader badge by kind. All brushes come from the active
        ''' theme dictionary; no colour is written here.
        ''' </summary>
        Private Sub SetLoaderBadge(kind As Lodestone.Instances.LoaderKind)
            Dim bgKey As String
            Dim fgKey As String
            Select Case kind
                Case Lodestone.Instances.LoaderKind.Forge
                    bgKey = "BadgeForgeBrush" : fgKey = "BadgeForgeTextBrush"
                Case Lodestone.Instances.LoaderKind.NeoForge
                    bgKey = "BadgeNeoForgeBrush" : fgKey = "BadgeNeoForgeTextBrush"
                Case Lodestone.Instances.LoaderKind.Fabric
                    bgKey = "BadgeFabricBrush" : fgKey = "BadgeFabricTextBrush"
                Case Lodestone.Instances.LoaderKind.Quilt
                    bgKey = "BadgeQuiltBrush" : fgKey = "BadgeQuiltTextBrush"
                Case Lodestone.Instances.LoaderKind.OptiFine
                    bgKey = "BadgeOptiFineBrush" : fgKey = "BadgeOptiFineTextBrush"
                Case Else
                    bgKey = "BadgeVanillaBrush" : fgKey = "BadgeVanillaTextBrush"
            End Select
            TxtLaunchLoader.Text = kind.ToString()
            BadgeLoader.SetResourceReference(Border.BackgroundProperty, bgKey)
            TxtLaunchLoader.SetResourceReference(TextBlock.ForegroundProperty, fgKey)
        End Sub

        ''' <summary>
        ''' Show what the next launch would actually use. The values are resolved
        ''' the same way the launch path resolves them, so an instance override
        ''' appears here even though 设置 holds a different global number.
        ''' </summary>
        Private Sub RefreshLaunchSummary(inst As GameInstance)
            If inst Is Nothing Then
                TxtLaunchVersion.Text = "未选择"
                TxtLaunchLoader.Text = "先在左侧选择一个版本。"
                TxtLaunchMemory.Text = "—"
                TxtLaunchWindow.Text = "—"
                TxtLaunchKind.Text = "—"
                Return
            End If

            TxtLaunchVersion.Text = inst.DisplayName
            SetLoaderBadge(inst.Loader)

            Dim mem = If(inst.MemoryMb > 0, inst.MemoryMb, _config.MaxMemoryMb)
            Dim w = If(inst.WindowWidth > 0, inst.WindowWidth, _config.WindowWidth)
            Dim h = If(inst.WindowHeight > 0, inst.WindowHeight, _config.WindowHeight)
            ' Say where the number came from when it is not the global one: a user
            ' who edits 设置 and sees no change needs to know why.
            TxtLaunchMemory.Text = mem & " MB" & If(inst.MemoryMb > 0, "（本实例）", "")
            TxtLaunchWindow.Text = w & " × " & h & If(inst.WindowWidth > 0 OrElse inst.WindowHeight > 0, "（本实例）", "")
            TxtLaunchKind.Text = If(inst.HasLoader(), inst.Loader.ToString(), "原版")
        End Sub

        ''' <summary>
        ''' Show this instance's overrides, or the inherited globals as greyed
        ''' placeholders. An empty box means "inherit", and the placeholder is what
        ''' tells the user what inheriting currently resolves to.
        ''' </summary>
        Private Sub RefreshInstanceSettings(inst As GameInstance)
            If inst Is Nothing Then
                TxtInstMemory.Text = ""
                TxtInstWidth.Text = ""
                TxtInstHeight.Text = ""
                TxtInstMemory.IsEnabled = False
                TxtInstWidth.IsEnabled = False
                TxtInstHeight.IsEnabled = False
                BtnInstSettingsSave.IsEnabled = False
                TxtInstSettingsStatus.Text = ""
                Return
            End If

            Dim inherited = "继承全局：" & _config.MaxMemoryMb & " MB / " &
                            _config.WindowWidth & "×" & _config.WindowHeight
            TxtInstMemory.Text = If(inst.MemoryMb > 0, inst.MemoryMb.ToString(), "")
            TxtInstWidth.Text = If(inst.WindowWidth > 0, inst.WindowWidth.ToString(), "")
            TxtInstHeight.Text = If(inst.WindowHeight > 0, inst.WindowHeight.ToString(), "")
            TxtInstMemory.IsEnabled = True
            TxtInstWidth.IsEnabled = True
            TxtInstHeight.IsEnabled = True
            BtnInstSettingsSave.IsEnabled = True

            TxtInstSettingsStatus.Text = If(inst.HasSettingOverrides(),
                                            "已设置本实例覆盖值。",
                                            "当前" & inherited)
        End Sub

        Private Sub OnInstanceSettingsSaveClick(sender As Object, e As RoutedEventArgs)
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtInstSettingsStatus.Text = "先到左侧选择一个实例。"
                Return
            End If

            ' Blank clears the override rather than freezing today's global value,
            ' so a later change on 设置 still reaches this instance.
            inst.MemoryMb = ParseIntOr(TxtInstMemory.Text, 0, 256)
            inst.WindowWidth = ParseIntOr(TxtInstWidth.Text, 0, 200)
            inst.WindowHeight = ParseIntOr(TxtInstHeight.Text, 0, 200)

            Try
                Dim svc As New InstanceService()
                svc.AddRoot(inst.RootPath)
                svc.SaveSettings(inst)
                TxtInstSettingsStatus.Text = If(inst.HasSettingOverrides(),
                                                "已保存本实例设置。",
                                                "已清除覆盖，改为继承全局设置。")
            Catch ex As Exception
                TxtInstSettingsStatus.Text = "保存失败：" & ex.Message
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' version settings category rail
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' One pane at a time on the right, and the active category row filled in
        ''' the rail. Both halves change together, so a category can never look
        ''' selected while a different pane is showing.
        ''' </summary>
        Private Sub ShowVersionCategory(pane As Grid)
            For Each g In {PageCatSettings, PageCatMods, PageCatSaves}
                g.Visibility = If(Object.ReferenceEquals(g, pane), Visibility.Visible, Visibility.Collapsed)
            Next

            Dim activeBg = TryCast(FindResource("AccentPaleBrush"), System.Windows.Media.Brush)
            Dim clear = System.Windows.Media.Brushes.Transparent
            Dim activeFg = TryCast(FindResource("TextPrimaryBrush"), System.Windows.Media.Brush)
            Dim idleFg = TryCast(FindResource("TextSecondaryBrush"), System.Windows.Media.Brush)

            For Each pair In {Tuple.Create(BtnCatSettings, PageCatSettings),
                              Tuple.Create(BtnCatMods, PageCatMods),
                              Tuple.Create(BtnCatSaves, PageCatSaves)}
                Dim isActive = Object.ReferenceEquals(pair.Item2, pane)
                pair.Item1.Background = If(isActive, activeBg, clear)
                pair.Item1.Foreground = If(isActive, activeFg, idleFg)
            Next
        End Sub

        Private Sub OnCatSettingsClick(sender As Object, e As RoutedEventArgs)
            ShowVersionCategory(PageCatSettings)
            RefreshInstanceSettings(CurrentInstance())
        End Sub

        Private Sub OnCatModsClick(sender As Object, e As RoutedEventArgs)
            ShowVersionCategory(PageCatMods)
            RefreshLocalMods()
        End Sub

        Private Sub OnCatSavesClick(sender As Object, e As RoutedEventArgs)
            ShowVersionCategory(PageCatSaves)
            RefreshSaves()
        End Sub

        ' ------------------------------------------------------------------
        ' saves
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' One world folder under saves. Only what can be read cheaply is shown:
        ''' folder name, last write time, total size. Level metadata (level.dat is
        ''' NBT) or a play-time figure would require parsing each world, which is
        ''' not worth it for a list that only needs to identify a world.
        ''' </summary>
        Public Class SaveEntry
            Public Property Name As String = ""
            Public Property FullPath As String = ""
            Public Property Modified As DateTime = DateTime.MinValue
            Public Property Size As Long = 0

            Public ReadOnly Property Path As String
                Get
                    Return FullPath
                End Get
            End Property

            Public ReadOnly Property ModifiedText As String
                Get
                    If Modified = DateTime.MinValue Then Return ""
                    Return Modified.ToString("yyyy-MM-dd HH:mm")
                End Get
            End Property

            Public ReadOnly Property SizeText As String
                Get
                    If Size < 1024 Then Return Size & " B"
                    If Size < 1024 * 1024 Then
                        Return (Size / 1024.0).ToString("0.0", Globalization.CultureInfo.InvariantCulture) & " KB"
                    End If
                    If Size < 1024L * 1024 * 1024 Then
                        Return (Size / (1024.0 * 1024.0)).ToString("0.0", Globalization.CultureInfo.InvariantCulture) & " MB"
                    End If
                    Return (Size / (1024.0 * 1024 * 1024)).ToString("0.00", Globalization.CultureInfo.InvariantCulture) & " GB"
                End Get
            End Property
        End Class

        Private Sub RefreshSaves()
            Dim inst = CurrentInstance()
            Dim entries As New List(Of SaveEntry)()

            If inst Is Nothing Then
                SavesList.ItemsSource = entries
                TxtSavesSummary.Text = ""
                TxtSavesEmpty.Text = "先到左侧选择一个实例。"
                TxtSavesEmpty.Visibility = Visibility.Visible
                TxtSavesStatus.Text = ""
                Return
            End If

            Dim dir = inst.SavesDir
            If Directory.Exists(dir) Then
                For Each sub_ In Directory.GetDirectories(dir)
                    Try
                        Dim info As New DirectoryInfo(sub_)
                        ' A world folder is only useful if it holds level.dat; loose
                        ' folders here are usually a half-copied backup.
                        If Not File.Exists(Path.Combine(sub_, "level.dat")) Then Continue For
                        entries.Add(New SaveEntry With {
                            .Name = info.Name,
                            .FullPath = info.FullName,
                            .Modified = info.LastWriteTime,
                            .Size = FolderSize(info)
                        })
                    Catch
                        ' A locked or vanishing folder must not abort the listing.
                    End Try
                Next
            End If

            entries.Sort(Function(a, b) b.Modified.CompareTo(a.Modified))
            SavesList.ItemsSource = entries
            TxtSavesSummary.Text = entries.Count & " 个存档"

            If entries.Count = 0 Then
                TxtSavesEmpty.Text = "这个版本还没有存档。进入游戏创建世界后会出现在这里。"
                TxtSavesEmpty.Visibility = Visibility.Visible
            Else
                TxtSavesEmpty.Visibility = Visibility.Collapsed
            End If

            TxtSavesStatus.Text = dir
        End Sub

        Private Shared Function FolderSize(info As DirectoryInfo) As Long
            Dim total As Long = 0
            Try
                For Each f In info.GetFiles("*", SearchOption.AllDirectories)
                    total += f.Length
                Next
            Catch
                ' Report what was counted rather than failing the whole row.
            End Try
            Return total
        End Function

        Private Sub OnSavesRefreshClick(sender As Object, e As RoutedEventArgs)
            RefreshSaves()
            TxtSavesStatus.Text = "已刷新。"
        End Sub

        Private Sub OnSavesFolderClick(sender As Object, e As RoutedEventArgs)
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtSavesStatus.Text = "先到左侧选择一个实例。"
                Return
            End If
            Try
                If Not Directory.Exists(inst.SavesDir) Then Directory.CreateDirectory(inst.SavesDir)
                Diagnostics.Process.Start("explorer.exe", Convert.ToChar(34) & inst.SavesDir & Convert.ToChar(34))
            Catch ex As Exception
                TxtSavesStatus.Text = "无法打开目录：" & ex.Message
            End Try
        End Sub

        Private Sub UpdateJavaLabel()
            Try
                Dim runtimes = JavaLocator.Discover(_config.GameRoot)
                If runtimes Is Nothing OrElse runtimes.Count = 0 Then
                    TxtJava.Text = "未找到（启动时自动下载）"
                    Return
                End If
                Dim usable = runtimes.FindAll(Function(x) x.IsUsable())
                If usable.Count = 0 Then
                    TxtJava.Text = "未找到可用的 Java"
                    Return
                End If
                Dim best = usable(0)
                For Each r In usable
                    If r.MajorVersion > best.MajorVersion Then best = r
                Next
                TxtJava.Text = best.ToString()
            Catch ex As Exception
                TxtJava.Text = "检测失败"
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' manifest
        ' ------------------------------------------------------------------

        Private Sub LoadManifestAsync()
            Try
                Dim layout As New GameLayout(_config.GameRoot)
                Dim bootstrap As New VersionBootstrap(layout)
                Dim m = bootstrap.FetchManifest(CancellationToken.None)
                If m Is Nothing Then
                    RunOnUi(Sub()
                                SetStatus("无法获取版本列表，请检查网络。已安装版本仍可启动。")
                            End Sub)
                    Return
                End If
                _manifest = m
                Dim all = m.Versions
                ' Mark versions already present under the game root. Matching is
                ' by exact VersionId from the instance list, so snapshots and
                ' custom loader names keep their own identity.
                Dim installed As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                If _instances IsNot Nothing Then
                    For Each inst In _instances
                        If Not String.IsNullOrEmpty(inst.VersionId) Then installed.Add(inst.VersionId)
                    Next
                End If

                Dim choiceOf As Func(Of VersionSummary, VersionChoice) =
                    Function(rel)
                        Dim isInstalled = installed.Contains(rel.Id)
                        Return New VersionChoice With {
                            .Summary = rel,
                            .Id = rel.Id,
                            .InstalledVisibility = If(isInstalled, Visibility.Visible, Visibility.Collapsed),
                            .IsInstalled = isInstalled,
                            .VersionType = rel.Type,
                            .ReleaseTime = If(rel.ReleaseTime, ""),
                            .ReleaseDate = FormatReleaseDate(rel.ReleaseTime),
                            .CardOpacity = If(isInstalled, 0.55, 1.0)
                        }
                    End Function

                ' Bucket by Mojang's Type field: release / snapshot / old_beta /
                ' old_alpha / april_fools. Anything unrecognised falls into 远古版
                ' so no version disappears from the page.
                Dim releases As New List(Of VersionChoice)()
                Dim snapshots As New List(Of VersionChoice)()
                Dim olds As New List(Of VersionChoice)()
                Dim april As New List(Of VersionChoice)()
                For Each rel In all
                    Dim t = If(rel.Type, "").Trim().ToLowerInvariant()
                    Select Case t
                        Case "release"
                            releases.Add(choiceOf(rel))
                        Case "snapshot"
                            snapshots.Add(choiceOf(rel))
                        Case "april_fools", "aprilfools"
                            april.Add(choiceOf(rel))
                        Case Else
                            olds.Add(choiceOf(rel))
                    End Select
                Next

                ' The newest entry of each bucket seeds the 最新版本 card. The
                ' manifest is already ordered newest-first, so the first match is
                ' the newest; comparing dates as well makes that explicit.
                Dim latestRelease As Lodestone.Versioning.VersionSummary = Nothing
                Dim latestSnapshot As Lodestone.Versioning.VersionSummary = Nothing
                For Each v In all
                    If String.Equals(v.Type, "release", StringComparison.OrdinalIgnoreCase) Then
                        If latestRelease Is Nothing OrElse String.CompareOrdinal(If(v.ReleaseTime, ""), If(latestRelease.ReleaseTime, "")) > 0 Then
                            latestRelease = v
                        End If
                    ElseIf String.Equals(v.Type, "snapshot", StringComparison.OrdinalIgnoreCase) Then
                        If latestSnapshot Is Nothing OrElse String.CompareOrdinal(If(v.ReleaseTime, ""), If(latestSnapshot.ReleaseTime, "")) > 0 Then
                            latestSnapshot = v
                        End If
                    End If
                Next

                ' The combo lists every bucket in order; the drawers hold the cards.
                Dim comboItems As New List(Of VersionChoice)()
                comboItems.AddRange(releases)
                comboItems.AddRange(snapshots)
                comboItems.AddRange(olds)
                comboItems.AddRange(april)

                RunOnUi(Sub()
                            VersionCombo.ItemsSource = comboItems
                            CardsRelease.ItemsSource = releases
                            CardsSnapshot.ItemsSource = snapshots
                            CardsOld.ItemsSource = olds
                            CardsApril.ItemsSource = april
                            If VersionCombo.Items.Count > 0 Then VersionCombo.SelectedIndex = 0

                            TxtDrawerRelease.Text = "正式版（" & releases.Count & "）"
                            TxtDrawerSnapshot.Text = "预览版（" & snapshots.Count & "）"
                            TxtDrawerOld.Text = "远古版（" & olds.Count & "）"
                            TxtDrawerApril.Text = "愚人节版（" & april.Count & "）"

                            _latestRelease = latestRelease
                            _latestSnapshot = latestSnapshot
                            _allVersionChoices = comboItems
                            FillLatestCards()
                            RebuildYearGroups()

                            TxtVanillaHint.Text = "共 " & all.Count & " 个版本。" &
                                "点抽屉里的「安装」即可开始下载。"
                            SetStatus("就绪")
                        End Sub)
            Catch ex As Exception
                RunOnUi(Sub() SetStatus("获取版本列表失败：" & ex.Message))
            End Try
        End Sub

        ''' <summary>Fill the 最新版本 card and enable its install buttons.</summary>
        Private Sub FillLatestCards()
            If _latestRelease IsNot Nothing Then
                TxtLatestRelease.Text = _latestRelease.Id & "  ·  最新正式版"
                TxtLatestReleaseDate.Text = "发布于 " & FormatReleaseDate(_latestRelease.ReleaseTime)
                BtnInstallLatestRelease.IsEnabled = True
                PanelLatestRelease.Opacity = 1.0
            Else
                TxtLatestRelease.Text = "无法获取正式版"
                BtnInstallLatestRelease.IsEnabled = False
                PanelLatestRelease.Opacity = 0.5
            End If

            If _latestSnapshot IsNot Nothing Then
                TxtLatestSnapshot.Text = _latestSnapshot.Id & "  ·  最新预览版"
                TxtLatestSnapshotDate.Text = "发布于 " & FormatReleaseDate(_latestSnapshot.ReleaseTime)
                BtnInstallLatestSnapshot.IsEnabled = True
                PanelLatestSnapshot.Opacity = 1.0
            Else
                TxtLatestSnapshot.Text = "无预览版"
                BtnInstallLatestSnapshot.IsEnabled = False
                PanelLatestSnapshot.Opacity = 0.5
            End If
        End Sub

        ''' <summary>Install a specific manifest version without touching the combo.</summary>
        Private Sub InstallVersionNow(summary As Lodestone.Versioning.VersionSummary)
            If summary Is Nothing OrElse _busy Then Return
            CaptureSettingsFromUi()
            If Not RequireWritableGameRoot() Then Return
            Dim root = _config.GameRoot
            Dim versionId = summary.Id

            BeginWork()
            _cancelSource = New CancellationTokenSource()
            Dim token = _cancelSource.Token

            Task.Run(Sub()
                         Try
                             Dim layout As New GameLayout(root)
                             Dim bootstrap As New VersionBootstrap(layout)

                             Report(2, "获取版本描述 " & versionId)
                             Dim jsonPath = bootstrap.EnsureVersionJson(versionId, token,
                                 Sub(p, msg) Report(p * 0.2, msg))
                             If String.IsNullOrEmpty(jsonPath) Then
                                 FinishWork("无法获取该版本的描述文件，安装中止。")
                                 Return
                             End If

                             Dim installer As New VanillaInstaller(layout)
                             Dim installReport = installer.Install(versionId, token,
                                                                   Sub(p, msg) Report(20 + p * 0.8, msg))
                             If installReport Is Nothing OrElse Not installReport.Success Then
                                 Dim why = If(installReport Is Nothing, "未知原因", installReport.Message)
                                 FinishWork("安装未完成：" & why)
                                 Return
                             End If

                             RunOnUi(Sub()
                                         ScanInstances()
                                         Dim found = _instances.Find(Function(x) String.Equals(x.Name, versionId, StringComparison.OrdinalIgnoreCase))
                                         If found IsNot Nothing Then InstanceList.SelectedItem = found
                                     End Sub)
                             FinishWork("安装完成：" & versionId & "（库 " & installReport.LibraryCount &
                                        "，资源 " & installReport.AssetCount & "）")
                         Catch ex As OperationCanceledException
                             FinishWork("安装已取消。")
                         Catch ex As Exception
                             ReportFailure("安装失败", ex, root)
                         End Try
                     End Sub)
        End Sub

        Private Sub OnInstallLatestReleaseClick(sender As Object, e As RoutedEventArgs)
            InstallVersionNow(_latestRelease)
        End Sub

        Private Sub OnInstallLatestSnapshotClick(sender As Object, e As RoutedEventArgs)
            InstallVersionNow(_latestSnapshot)
        End Sub

        ' ------------------------------------------------------------------
        ' install
        ' ------------------------------------------------------------------

        Private Sub OnInstallClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim choice = TryCast(VersionCombo.SelectedItem, VersionChoice)
            Dim pick = If(choice IsNot Nothing, choice.Summary, TryCast(VersionCombo.SelectedItem, VersionSummary))
            If pick Is Nothing Then
                MessageBox.Show("请先在版本下拉框中选择要安装的版本。", "Lodestone",
                                MessageBoxButton.OK, MessageBoxImage.Information)
                Return
            End If

            CaptureSettingsFromUi()
            ' Refuse to start a download we already know will fail. Doing this
            ' before BeginWork means the buttons stay usable and the user can go
            ' fix the directory immediately.
            Dim okRoot = RequireWritableGameRoot()
            If Not okRoot Then Return
            Dim root = _config.GameRoot
            Dim versionId = pick.Id

            BeginWork()
            _cancelSource = New CancellationTokenSource()
            Dim token = _cancelSource.Token

            Task.Run(Sub()
                         Try
                             Dim layout As New GameLayout(root)
                             Dim bootstrap As New VersionBootstrap(layout)

                             Report(2, "获取版本描述 " & versionId)
                             Dim jsonPath = bootstrap.EnsureVersionJson(versionId, token,
                                 Sub(p, msg) Report(p * 0.2, msg))
                             If String.IsNullOrEmpty(jsonPath) Then
                                 FinishWork("无法获取该版本的描述文件，安装中止。")
                                 Return
                             End If

                             Dim installer As New VanillaInstaller(layout)
                             ' Local name must not be "report": VB is case-insensitive and
                             ' would resolve the later Report(...) call to this variable.
                             Dim installReport = installer.Install(versionId, token,
                                                                   Sub(p, msg) Report(20 + p * 0.8, msg))

                             If installReport Is Nothing OrElse Not installReport.Success Then
                                 Dim why = If(installReport Is Nothing, "未知原因", installReport.Message)
                                 FinishWork("安装未完成：" & why)
                                 Return
                             End If

                             RunOnUi(Sub()
                                         ScanInstances()
                                         Dim found = _instances.Find(Function(x) String.Equals(x.Name, versionId, StringComparison.OrdinalIgnoreCase))
                                         If found IsNot Nothing Then InstanceList.SelectedItem = found
                                     End Sub)

                             FinishWork("安装完成：" & versionId & _
                                        "（库 " & installReport.LibraryCount & "，资源 " & installReport.AssetCount & "）")
                         Catch ex As OperationCanceledException
                             FinishWork("安装已取消。")
                         Catch ex As Exception
                             ' Never let this escape: an unhandled exception on this
                             ' worker thread terminates the whole process (0xE0434352)
                             ' and the window disappears with no explanation.
                             ReportFailure("安装失败", ex, root)
                         End Try
                     End Sub)
        End Sub

        ' ------------------------------------------------------------------
        ' launch
        ' ------------------------------------------------------------------

        Private Sub OnLaunchClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = TryCast(InstanceList.SelectedItem, GameInstance)
            If inst Is Nothing Then
                MessageBox.Show("请先选择要启动的版本。", "Lodestone",
                                MessageBoxButton.OK, MessageBoxImage.Information)
                Return
            End If

            CaptureSettingsFromUi()
            If String.IsNullOrWhiteSpace(_config.PlayerName) Then
                MessageBox.Show("玩家名不能为空。", "Lodestone",
                                MessageBoxButton.OK, MessageBoxImage.Warning)
                Return
            End If

            _config.LastVersionId = inst.Name
            _config.Save()

            BeginWork()
            _cancelSource = New CancellationTokenSource()
            Dim token = _cancelSource.Token

            Dim opts As New LaunchOptions()
            opts.VersionId = inst.Name
            opts.GameDirectory = inst.GameDir
            opts.PreferredJavaMajor = 0
            ' Per-instance overrides win; zero means the instance never set one,
            ' so the global value applies. This is the only place the two scopes
            ' are combined, which keeps the merge rule in one readable spot.
            opts.MaxMemoryMb = If(inst.MemoryMb > 0, inst.MemoryMb, _config.MaxMemoryMb)
            opts.WindowWidth = If(inst.WindowWidth > 0, inst.WindowWidth, _config.WindowWidth)
            opts.WindowHeight = If(inst.WindowHeight > 0, inst.WindowHeight, _config.WindowHeight)
            opts.AutoDownloadJava = _config.AutoDownloadJava
            opts.JavaRuntimeRoot = Path.Combine(_config.GameRoot, "runtime")
            ' Crash attribution scans this folder to name the offending mod.
            opts.ModsDirectory = inst.ModsDir
            opts.StartProcess = True
            opts.WatchProcess = True

            ' Language and accessibility are re-applied before every launch
            ' because Minecraft rewrites options.txt when it exits.
            Dim wantsChinese = _config.ForceChineseLanguage
            Dim wantsA11yOff = _config.AccessibilityOff
            If wantsChinese OrElse wantsA11yOff Then
                opts.GamePreferences = New GameOptionPreferences With {
                    .Language = If(wantsChinese, "zh_cn", ""),
                    .ForceLanguage = wantsChinese,
                    .AccessibilityOff = wantsA11yOff
                }
            End If

            ' Prefer the session the account page established. Falling back to
            ' offline keeps the launcher usable without ever touching that page,
            ' which is what a first run looks like.
            If _accountSession IsNot Nothing AndAlso _accountSession.IsUsable Then
                opts.Session = _accountSession
            Else
                Dim provider As New OfflineAccountProvider(_config.PlayerName)
                opts.Session = provider.Restore()
            End If

            ' External login needs the injector on the JVM command line; without
            ' this argument the account authenticates but the game talks to
            ' Mojang's session server and the skin site identity is ignored.
            ' Done here, before BeginWork, because a failed download must show up
            ' as a launch error rather than a half-started game.
            If _authlibServer <> "" AndAlso _accountSession IsNot Nothing AndAlso
               _accountSession.IsUsable Then
                Dim injectorPath = EnsureAuthlibInjector()
                If injectorPath = "" Then
                    MessageBox.Show("外置登录需要 authlib-injector，但下载失败。" & Environment.NewLine &
                                    "可以用离线身份启动，或检查网络后重试。", "Lodestone",
                                    MessageBoxButton.OK, MessageBoxImage.Warning)
                    Return
                End If
                Dim provider As New AuthlibAccountProvider(_authlibServer)
                provider.SetSession(_accountSession)
                Dim injectArg = provider.GetInjectorArgument(injectorPath)
                If injectArg <> "" Then
                    opts.ExtraJvmArgs.Add(injectArg)
                    AppendLog("[外置登录] 注入皮肤站：" & _authlibServer)
                End If
            End If

            Task.Run(Sub()
                         Try
                             Dim layout As New GameLayout(_config.GameRoot)
                             Dim svc As New LaunchService(layout)

                             AddHandler svc.OutputLine, Sub(s, ev) AppendLog(ev.Line)
                             AddHandler svc.Exited, Sub(s, ev) OnGameExited(ev)

                             _launcher = svc
                             Dim result = svc.Launch(opts, token, Sub(p, msg) Report(p, msg))

                             If result Is Nothing OrElse Not result.Success Then
                                 Dim why = If(result Is Nothing, "未知原因", result.Message)
                                 FinishWork("启动失败：" & why)
                                 If result IsNot Nothing AndAlso Not String.IsNullOrEmpty(result.CommandLine) Then
                                     AppendLog("[命令行] " & result.CommandLine)
                                 End If
                                 Return
                             End If

                             RunOnUi(Sub()
                                         ShowRunningPanel(True)
                                         LaunchProgress.Value = 100
                                         SetStatus("游戏运行中（" & result.JavaPath & "）")
                                     End Sub)
                             AppendLog("[启动] " & result.Message)
                             AppendLog("[工作目录] " & result.WorkDir)
                             EndWork(keepStopEnabled:=True)
                         Catch ex As OperationCanceledException
                             FinishWork("启动已取消。")
                         Catch ex As Exception
                             FinishWork("启动出错：" & ex.Message)
                             AppendLog("[启动异常] " & ex.ToString())
                         End Try
                     End Sub)
        End Sub

        Private Sub OnGameExited(ev As GameExitEventArgs)
            RunOnUi(Sub()
                        ShowRunningPanel(False)
                        LaunchProgress.Value = 0
                        If ev.LooksNormal Then
                            SetStatus("游戏已退出（退出码 " & ev.ExitCode & "）")
                        Else
                            SetStatus("游戏异常退出（退出码 " & ev.ExitCode & "）")
                        End If
                    End Sub)

            Try
                If ev.CrashReport IsNot Nothing AndAlso ev.CrashReport.HasAnswer Then
                    AppendLog("")
                    AppendLog("==== 崩溃分析 ====")
                    AppendLog(ev.CrashReport.Summary())
                End If
            Catch
            End Try
            AppendLog("[退出] 退出码 " & ev.ExitCode & "，运行时长 " & ev.RanFor.ToString())

            ' A normal quit is not a crash; only an unsolicited exit earns a dialog.
            ' WasKilled is the user pressing 结束游戏, which also is not a crash.
            If ev.LooksNormal OrElse ev.WasKilled Then Return

            ' The analyzer may return Nothing (no report produced), and an Unknown
            ' verdict is still worth showing: the log tail is often the answer even
            ' when no rule matched.
            '
            ' Exited fires on the monitor's background thread, and a Window built
            ' there throws (cross-thread) into the Catch below, so the report would
            ' silently never appear. Marshal first, then construct.
            Try
                RunOnUi(Sub()
                            Try
                                Dim dlg As New CrashDialog(Me, ev.CrashReport, ev.ExitCode, ev.RanFor, ev.LogPath)
                                dlg.ShowDialog()
                            Catch ex As Exception
                                ' A failure to show the report must never mask the exit itself.
                                AppendLog("[崩溃弹窗失败] " & ex.Message)
                            End Try
                        End Sub)
            Catch ex As Exception
                AppendLog("[崩溃弹窗失败] " & ex.Message)
            End Try
        End Sub

        Private Sub OnStopClick(sender As Object, e As RoutedEventArgs)
            Dim svc = _launcher
            If svc Is Nothing Then Return
            SetStatus("正在结束游戏…")
            Task.Run(Sub()
                         Try
                             svc.StopGame()
                         Catch ex As Exception
                             AppendLog("[结束失败] " & ex.Message)
                         End Try
                     End Sub)
        End Sub

        ' ------------------------------------------------------------------
        ' rail navigation
        ' ------------------------------------------------------------------

        ' Four rail pages plus two secondary pages live as sibling Grids under
        ' PageHost; only one is Visible at a time. An earlier version hid a
        ' TabControl's strip with a custom template, which measured to the right
        ' size but rendered nothing — a template without the full part structure
        ' silently swallows content. Explicit visibility has no such failure mode.
        '
        ' PageVersionSettings is reached from the launch page rectangle, not from
        ' the rail, so it is not in the rail list below and the rail stays at four
        ' entries with 启动 always highlighted while it is open.

        Private Sub OnNavLaunchClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageLaunch)
            SetTitlePage("启动")
        End Sub

        Private Sub OnNavDownloadClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageDownload)
            SetTitlePage("下载")
        End Sub

        Private Sub OnNavMoreClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageMore)
            SetTitlePage("更多")
        End Sub

        Private Sub OnNavSettingsClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageSettings)
            SetTitlePage("设置")
            ' Open on 启动 every time: the global defaults are what this page is
            ' normally opened for, and the rail state must agree with the pane
            ' that is actually visible.
            ShowSettingsCategory(PageSetCatLaunch)
            RefreshAboutPane()
        End Sub

        Private Sub OnVersionSettingsClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageVersionSettings)
            ' Land on 设置 rather than whatever category was open last: this page is
            ' reached to change something, and the mod list is one click away.
            ShowVersionCategory(PageCatSettings)
            RefreshInstanceSettings(CurrentInstance())
        End Sub

        Private Sub OnAccountManageClick(sender As Object, e As RoutedEventArgs)
            ShowAccountPage()
        End Sub

        Private Sub OnBackToLaunchClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageLaunch)
        End Sub

        ''' <summary>
        ''' 账号管理 opens 更多 with the 账户 tab selected. Selecting the tab
        ''' explicitly matters: 更多 remembers whichever tab was last used, so
        ''' without this the rectangle would sometimes land on 日志.
        ''' </summary>
        Private Sub ShowAccountPage()
            ShowPage(PageMore)
            SetTitlePage("更多")
            ' ShowMoreTab toggles the visible PanelTabLog / PanelTabAccount and keeps
            ' the hidden MoreTabs compat control in step. Setting MoreTabs.SelectedItem
            ' alone left PanelTabLog visible, so "账号管理" landed on the log panel.
            ShowMoreTab("account")
        End Sub

        Private Sub ShowPage(page As Grid)
            Dim wasVisible = (page.Visibility = Visibility.Visible)
            For Each g In {PageLaunch, PageDownload, PageMore, PageSettings, PageVersionSettings}
                g.Visibility = If(Object.ReferenceEquals(g, page), Visibility.Visible, Visibility.Collapsed)
            Next
            ' Only animate an actual page change; re-clicking the active rail entry
            ' must not replay the entrance every time.
            If Not wasVisible Then Motion.AnimateIn(page, 0, 10, 180)

            If Object.ReferenceEquals(page, PageDownload) Then
                HighlightRail(BtnNavDownload)
            ElseIf Object.ReferenceEquals(page, PageMore) Then
                HighlightRail(BtnNavMore)
            ElseIf Object.ReferenceEquals(page, PageSettings) Then
                HighlightRail(BtnNavSettings)
            Else
                ' 启动, and 版本设置 which hangs off it.
                HighlightRail(BtnNavLaunch)
            End If
        End Sub

        ''' <summary>
        ' ------------------------------------------------------------------
        ' theme switching
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Swap the first merged dictionary (the palette) between Light and Dark.
        ''' Styles.xaml stays second and resolves everything through DynamicResource,
        ''' so the whole window restyles in place.
        ''' </summary>
        Private Sub ApplyTheme(themeName As String)
            If Resources Is Nothing OrElse Resources.MergedDictionaries.Count = 0 Then Return
            Dim isDark As Boolean = String.Equals(themeName, "Dark", StringComparison.OrdinalIgnoreCase)
            Dim uri As New Uri("/Lodestone;component/src/UI/Theme/" &
                               If(isDark, "Dark.xaml", "Light.xaml"), UriKind.Relative)
            Dim palette As New ResourceDictionary() With {.Source = uri}
            Resources.MergedDictionaries(0) = palette
            ' Keep secondary windows (CrashDialog) on the same palette.
            If Application.Current IsNot Nothing AndAlso Application.Current.Resources.MergedDictionaries.Count > 0 Then
                Application.Current.Resources.MergedDictionaries(0) = New ResourceDictionary() With {.Source = uri}
            End If
            If ComboTheme IsNot Nothing Then
                ComboTheme.SelectedIndex = If(isDark, 1, 0)
            End If
        End Sub

        Private Sub OnThemeChanged(sender As Object, e As SelectionChangedEventArgs)
            If _config Is Nothing Then Return
            Dim name As String = If(ComboTheme.SelectedIndex = 1, "Dark", "Light")
            _config.Theme = name
            _config.Save()
            ApplyTheme(name)
        End Sub
        ''' <summary>
        ''' "界面动效" checkbox: applies immediately (so the user can feel the
        ''' difference on the next click) and is persisted on 保存设置 like every
        ''' other setting.
        ''' </summary>
        Private Sub OnAnimateUiChanged(sender As Object, e As RoutedEventArgs)
            If _config Is Nothing Then Return
            Dim enabled = ChkAnimateUi IsNot Nothing AndAlso ChkAnimateUi.IsChecked = True
            _config.AnimateUi = enabled
            Motion.Enabled = enabled
            If Not enabled Then
                ' Cancel anything mid-flight so the UI snaps to its resting state.
                Motion.Reset(PageLaunch) : Motion.Reset(PageDownload) : Motion.Reset(PageMore)
                Motion.Reset(PageSettings) : Motion.Reset(PageVersionSettings)
                Motion.Reset(PanelModDetail) : Motion.Reset(ModBrowseGrid)
                Motion.Reset(PanelCommandPalette) : Motion.Reset(PanelLogDrawer)
                Motion.Reset(PanelOverlay) : Motion.Reset(PanelToast)
            End If
        End Sub

        ' ------------------------------------------------------------------
        ' more-page entry cards: jump to the existing feature, never reimplement
        ' ------------------------------------------------------------------

        Private Sub OnEntryPackImportClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageDownload)
            SetTitlePage("下载")
            ' DownloadTabs is the hidden legacy TabControl; setting its index does
            ' not change which PanelDl* grid is visible. Route through the visible
            ' sub-navigation instead so the card actually lands on 整合包.
            ShowDownloadSection("pack")
        End Sub

        Private Sub OnEntryPackExportClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageDownload)
            SetTitlePage("下载")
            ShowDownloadSection("pack")
            OnExportPackClick(sender, e)
        End Sub

        Private Sub OnEntryModSearchClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageDownload)
            SetTitlePage("下载")
            ShowDownloadSection("mod")
        End Sub

        Private Sub OnEntryAboutClick(sender As Object, e As RoutedEventArgs)
            ShowPage(PageSettings)
            SetTitlePage("设置")
            ShowSettingsCategory(PageSetCatAbout)
            RefreshAboutPane()
        End Sub

        Private Sub OnEntryCrashAnalyzeClick(sender As Object, e As RoutedEventArgs)
            ' Manual entry for the crash analyzer. The automatic path runs when a
            ' game exits abnormally; this lets a user inspect a saved log too.
            Dim dlg As New Microsoft.Win32.OpenFileDialog() With {
                .Title = "选择崩溃日志",
                .Filter = "日志文件 (*.log;*.txt)|*.log;*.txt|所有文件 (*.*)|*.*"
            }
            If dlg.ShowDialog() <> True Then Return
            Try
                Dim report = Lodestone.Crash.CrashAnalyzer.CreateDefault().AnalyzeFile(dlg.FileName)
                Dim crashDlg As New CrashDialog(Me, report, 1, TimeSpan.Zero, dlg.FileName)
                crashDlg.ShowDialog()
            Catch ex As Exception
                SetStatus("日志分析失败：" & ex.Message)
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' instance search
        ' ------------------------------------------------------------------

        Private Sub OnInstanceFilter(sender As Object, e As System.Windows.Data.FilterEventArgs)
            e.Accepted = InstanceMatches(e.Item)
        End Sub

        Private Function InstanceMatches(item As Object) As Boolean
            If TxtInstanceSearch Is Nothing Then Return True
            Dim query = TxtInstanceSearch.Text.Trim()
            If String.IsNullOrEmpty(query) Then Return True
            Dim inst = TryCast(item, GameInstance)
            If inst Is Nothing Then Return False
            Dim name = If(inst.DisplayName, inst.Name)
            Return name.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
        End Function

        Private Sub OnInstanceSearchChanged(sender As Object, e As TextChangedEventArgs)
            If _instanceView IsNot Nothing Then _instanceView.View.Refresh()
        End Sub

        ''' <summary>Trim an ISO manifest timestamp down to a readable date.</summary>
        Private Shared Function FormatReleaseDate(iso As String) As String
            If String.IsNullOrEmpty(iso) Then Return ""
            If iso.Length >= 10 Then Return iso.Substring(0, 10)
            Return iso
        End Function

        ''' <summary>A version card's 安装 button selects that version, then runs
        ''' the exact same install path as the main 安装此版本 button.</summary>
        ''' <summary>
        ''' A version card was clicked. It now SELECTS the version rather than
        ''' installing immediately, because the loader rows below depend on it:
        ''' the user picks a version, optionally a loader, then presses 开始下载.
        ''' </summary>
        Private Sub VersionCardInstall_Click(sender As Object, e As RoutedEventArgs)
            Dim btn = TryCast(sender, Button)
            If btn Is Nothing Then Return
            Dim choice = TryCast(btn.Tag, VersionChoice)
            If choice Is Nothing Then Return

            If choice.IsInstalled Then
                ' Already present: selecting it is still useful (the loader rows can
                ' add a loader on top), but say so instead of silently doing nothing.
                ShowToast("「" & choice.Id & "」已经安装，选择它可以把加载器加在上面。", "warn")
            End If
            PickMinecraftVersion(choice)
        End Sub

        ' The version the user picked on the vanilla page; drives loader queries.
        Private _pickedMc As VersionChoice = Nothing

        ''' <summary>
        ''' Select a Minecraft version: show its name in the picked row, reveal the
        ''' six loader rows, and reset their state because the previous queries were
        ''' for a different Minecraft version.
        ''' </summary>
        Private Sub PickMinecraftVersion(choice As VersionChoice, Optional collapseList As Boolean = True)
            If choice Is Nothing Then Return
            _pickedMc = choice

            If TxtPickedMc IsNot Nothing Then TxtPickedMc.Text = choice.Id
            If PanelLoaderRows IsNot Nothing Then PanelLoaderRows.Visibility = Visibility.Visible
            ' Collapse the long year list so the loader rows are reachable without
            ' scrolling past hundreds of cards. Not done when the pick was seeded
            ' from an instance: the user has not browsed yet and would lose context.
            If collapseList AndAlso PanelVersionList IsNot Nothing Then
                PanelVersionList.Visibility = Visibility.Collapsed
            End If

            ResetLoaderStates()
            UpdateLoaderSelText()
            If TxtLoaderStatus IsNot Nothing Then
                TxtLoaderStatus.Text = "已选择 Minecraft " & choice.Id &
                                       "，正在获取全部加载器版本…"
            End If
            ' PCL2 behaviour: every loader list is fetched immediately for the
            ' picked version, so the six rows show "N 个版本可选" without a click.
            FetchAllLoaderBuilds(choice.Id)
        End Sub

        ''' <summary>Restore the year list so the user can pick a different version.</summary>
        Private Sub OnClearPickedMcClick(sender As Object, e As RoutedEventArgs)
            _pickedMc = Nothing
            _loaderPickedBuild = Nothing
            _loaderRowKind = LoaderKind.Vanilla
            If TxtPickedMc IsNot Nothing Then TxtPickedMc.Text = "尚未选择，先在下面点一个版本"
            If PanelLoaderRows IsNot Nothing Then PanelLoaderRows.Visibility = Visibility.Collapsed
            If PanelVersionList IsNot Nothing Then PanelVersionList.Visibility = Visibility.Visible
            If PanelLoaderBuilds IsNot Nothing Then PanelLoaderBuilds.Visibility = Visibility.Collapsed
            UpdateLoaderSelText()
        End Sub

        ''' <summary>
        ''' Footer summary next to 开始下载, and the button's own enable state: it
        ''' needs a picked Minecraft version before anything can happen.
        ''' </summary>
        Private Sub UpdateLoaderSelText()
            If BtnLoaderInstall IsNot Nothing Then
                BtnLoaderInstall.IsEnabled = (_pickedMc IsNot Nothing) AndAlso Not _busy
            End If
            If TxtLoaderSelText Is Nothing Then Return
            If _pickedMc Is Nothing Then
                TxtLoaderSelText.Text = "当前选择：未选择版本"
                Return
            End If
            Dim text = "当前选择：Minecraft " & _pickedMc.Id
            If _loaderPickedBuild IsNot Nothing Then
                text &= " + " & _loaderPickedBuild.Kind.ToString() & " " & _loaderPickedBuild.LoaderVersion
            Else
                text &= "（不装加载器）"
            End If
            TxtLoaderSelText.Text = text
        End Sub

        ' ------------------------------------------------------------------
        ' self-drawn title bar
        ' ------------------------------------------------------------------

        Private Sub OnTitleMinClick(sender As Object, e As RoutedEventArgs)
            WindowState = WindowState.Minimized
        End Sub

        Private Sub OnTitleMaxClick(sender As Object, e As RoutedEventArgs)
            WindowState = If(WindowState = WindowState.Maximized, WindowState.Normal, WindowState.Maximized)
        End Sub

        Private Sub OnTitleCloseClick(sender As Object, e As RoutedEventArgs)
            Close()
        End Sub

        ''' <summary>
        ''' Update the page name shown next to the title in the chrome. The
        ''' prototype has no separate page label in the title bar, so this only
        ''' keeps the hidden compatibility control in sync.
        ''' </summary>
        Private Sub SetTitlePage(name As String)
            If TxtTitlePage IsNot Nothing Then TxtTitlePage.Text = name
        End Sub

        ''' <summary>
        ''' Mark the active top-nav entry. The style reads Tag="on" to paint the
        ''' teal underline, so this is a single flag rather than two brush writes.
        ''' </summary>
        Private Sub HighlightRail(active As Button)
            For Each b In {BtnNavLaunch, BtnNavDownload, BtnNavMore, BtnNavSettings}
                Dim isActive As Boolean = Object.ReferenceEquals(b, active)
                b.Tag = If(isActive, "on", Nothing)
            Next
        End Sub

        ' ------------------------------------------------------------------
        ' settings
        ' ------------------------------------------------------------------

        Private Sub OnRefreshClick(sender As Object, e As RoutedEventArgs)
            ScanInstances()
        End Sub

        Private Sub OnOpenFolderClick(sender As Object, e As RoutedEventArgs)
            Try
                Dim root = If(_config Is Nothing, LauncherConfig.DefaultGameRoot(), _config.GameRoot)
                If Not Directory.Exists(root) Then Directory.CreateDirectory(root)
                Diagnostics.Process.Start("explorer.exe", Convert.ToChar(34) & root & Convert.ToChar(34))
            Catch ex As Exception
                SetStatus("无法打开目录：" & ex.Message)
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' instance management
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Create an instance by copying an installed version.
        ''' <para>
        ''' "New instance" cannot mean "new empty folder": Scan() only lists folders
        ''' that carry a matching &lt;name&gt;.json, so an empty folder would be invisible
        ''' and unlaunchable. A new instance is therefore a copy of something already
        ''' installed, which is also what a user wants when they clone a modded setup.
        ''' </para>
        ''' </summary>
        Private Sub OnNewInstanceClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return

            If _instances.Count = 0 Then
                MessageBox.Show("还没有任何版本可以复制。请先在右侧「下载」页安装一个版本。", "Lodestone",
                                MessageBoxButton.OK, MessageBoxImage.Information)
                Return
            End If

            ' The selected instance is the natural base; a first-time user with
            ' nothing selected gets the newest listed entry instead of a dead end.
            Dim baseInst = CurrentInstance()
            If baseInst Is Nothing Then baseInst = _instances(0)

            Dim suggested = baseInst.DisplayName & " 副本"
            Dim name = PromptDialog.Ask(Me, "新建实例",
                                        "以「" & baseInst.DisplayName & "」为基础复制一个新实例",
                                        suggested, "创建",
                                        "会复制该版本的 json 与 jar，不动原来的实例。")
            If name Is Nothing Then Return

            CaptureSettingsFromUi()
            Dim root = _config.GameRoot
            Dim baseVersionId = baseInst.Name

            BeginWork()
            Task.Run(Sub()
                         Try
                             Dim svc As New InstanceService()
                             svc.AddRoot(root)
                             Dim created = svc.Create(root, name, baseVersionId)

                             RunOnUi(Sub()
                                         ScanInstances()
                                         Dim found = _instances.Find(Function(x) String.Equals(x.Name, created.Name, StringComparison.OrdinalIgnoreCase))
                                         If found IsNot Nothing Then InstanceList.SelectedItem = found
                                     End Sub)
                             SetStatus("已创建实例：" & created.Name)
                         Catch ex As Exception
                             RunOnUi(Sub()
                                         MessageBox.Show("创建实例失败：" & ex.Message, "Lodestone",
                                                         MessageBoxButton.OK, MessageBoxImage.Warning)
                                     End Sub)
                         Finally
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        Private Sub OnRenameInstanceClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = CurrentInstance()
            If inst Is Nothing Then Return

            Dim name = PromptDialog.Ask(Me, "重命名实例", "新的实例名", inst.DisplayName, "重命名",
                                        "文件夹名就是启动器里的版本 id，会一起改掉；存档与模组目录不变。")
            If name Is Nothing Then Return
            If String.Equals(name, inst.Name, StringComparison.Ordinal) Then Return

            CaptureSettingsFromUi()
            BeginWork()
            Task.Run(Sub()
                         Try
                             Dim svc As New InstanceService()
                             svc.AddRoot(inst.RootPath)
                             Dim renamed = svc.Rename(inst, name)

                             RunOnUi(Sub()
                                         ScanInstances()
                                         Dim found = _instances.Find(Function(x) String.Equals(x.Name, renamed.Name, StringComparison.OrdinalIgnoreCase))
                                         If found IsNot Nothing Then InstanceList.SelectedItem = found
                                     End Sub)
                             SetStatus("已重命名为：" & renamed.Name)
                         Catch ex As Exception
                             RunOnUi(Sub()
                                         MessageBox.Show("重命名失败：" & ex.Message, "Lodestone",
                                                         MessageBoxButton.OK, MessageBoxImage.Warning)
                                     End Sub)
                         Finally
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        Private Sub OnDeleteInstanceClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = CurrentInstance()
            If inst Is Nothing Then Return

            ' Deleting removes the whole version folder: jar, json, and anything a
            ' user put inside it. This is the most destructive button in the window,
            ' so the confirmation names the folder and defaults to Cancel.
            Dim text = "确定删除实例「" & inst.DisplayName & "」？" & Environment.NewLine & Environment.NewLine &
                       "将删除目录：" & Environment.NewLine & inst.VersionsDir & "\" & inst.Name & Environment.NewLine & Environment.NewLine &
                       "此操作不可撤销（不会进回收站）。"
            Dim answer = MessageBox.Show(text, "删除实例",
                                         MessageBoxButton.OKCancel, MessageBoxImage.Warning,
                                         MessageBoxResult.Cancel)
            If answer <> MessageBoxResult.OK Then Return

            BeginWork()
            Task.Run(Sub()
                         Try
                             Dim svc As New InstanceService()
                             svc.AddRoot(inst.RootPath)
                             svc.Delete(inst)

                             RunOnUi(Sub()
                                         ' The deleted version must not stay as LastVersionId, or
                                         ' the next scan tries to preselect a folder that is gone.
                                         If String.Equals(_config.LastVersionId, inst.Name, StringComparison.OrdinalIgnoreCase) Then
                                             _config.LastVersionId = ""
                                             _config.Save()
                                         End If
                                         ScanInstances()
                                     End Sub)
                             SetStatus("已删除实例：" & inst.Name)
                         Catch ex As Exception
                             RunOnUi(Sub()
                                         MessageBox.Show("删除失败：" & ex.Message, "Lodestone",
                                                         MessageBoxButton.OK, MessageBoxImage.Warning)
                                     End Sub)
                         Finally
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        Private Sub OnApplySettingsClick(sender As Object, e As RoutedEventArgs)
            CaptureSettingsFromUi()
            Dim saved = _config.Save()
            ScanInstances()
            RefreshLaunchSummary(CurrentInstance())
            UpdateJavaLabel()
            If saved Then
                SetStatus("设置已保存。")
                ShowToast("设置已保存", "ok")
            Else
                ' Never claim success when the file could not be written: the user
                ' would restart the launcher and find their change gone.
                Dim why = If(String.IsNullOrEmpty(_config.LastSaveError), "未知原因", _config.LastSaveError)
                SetStatus("设置保存失败：" & why)
                ShowToast("设置保存失败：" & why, "err")
                AppendLog("[设置] 保存失败：" & why & "  文件：" & _config.ConfigPath)
            End If
            RefreshRootWarning()
        End Sub

        ' ------------------------------------------------------------------
        ' launcher settings category rail
        ' ------------------------------------------------------------------

        Private Sub ShowSettingsCategory(pane As FrameworkElement)
            For Each g In {PageSetCatLaunch, PageSetCatDir, PageSetCatAbout}
                g.Visibility = If(Object.ReferenceEquals(g, pane), Visibility.Visible, Visibility.Collapsed)
            Next

            Dim activeBg = TryCast(FindResource("AccentPaleBrush"), System.Windows.Media.Brush)
            Dim clear = System.Windows.Media.Brushes.Transparent
            Dim activeFg = TryCast(FindResource("TextPrimaryBrush"), System.Windows.Media.Brush)
            Dim idleFg = TryCast(FindResource("TextSecondaryBrush"), System.Windows.Media.Brush)

            For Each pair In {Tuple.Create(BtnSetCatLaunch, CType(PageSetCatLaunch, FrameworkElement)),
                              Tuple.Create(BtnSetCatDir, CType(PageSetCatDir, FrameworkElement)),
                              Tuple.Create(BtnSetCatAbout, CType(PageSetCatAbout, FrameworkElement))}
                Dim isActive = Object.ReferenceEquals(pair.Item2, pane)
                pair.Item1.Background = If(isActive, activeBg, clear)
                pair.Item1.Foreground = If(isActive, activeFg, idleFg)
            Next
        End Sub

        Private Sub OnSetCatLaunchClick(sender As Object, e As RoutedEventArgs)
            ShowSettingsCategory(PageSetCatLaunch)
        End Sub

        Private Sub OnSetCatDirClick(sender As Object, e As RoutedEventArgs)
            ShowSettingsCategory(PageSetCatDir)
        End Sub

        Private Sub OnSetCatAboutClick(sender As Object, e As RoutedEventArgs)
            ShowSettingsCategory(PageSetCatAbout)
        End Sub

        Private Sub OnBrowseRootClick(sender As Object, e As RoutedEventArgs)
            ' WinForms is referenced only for this dialog; it is the sole folder
            ' picker on .NET Framework 4.8.
            Using dlg As New System.Windows.Forms.FolderBrowserDialog()
                dlg.Description = "选择存放 versions / mods / saves 的游戏目录"
                dlg.ShowNewFolderButton = True
                Dim current = If(TxtGameRoot.Text, "").Trim()
                If Directory.Exists(current) Then dlg.SelectedPath = current
                If dlg.ShowDialog() = System.Windows.Forms.DialogResult.OK Then
                    TxtGameRoot.Text = dlg.SelectedPath
                End If
            End Using
        End Sub

        ''' <summary>
        ''' Populate the 关于 pane. Kept in code because the values come from the
        ''' running assembly and the config location, not from markup.
        ''' </summary>
        Private Sub RefreshAboutPane()
            ' Prefer the informational version (0.9.4-beta.7) the release notes
            ' use. Assembly.GetName().Version is always 0.9.4.0, so the About pane
            ' disagreed with the exe's ProductVersion (and the prototype text).
            Dim ver = ""
            Try
                Dim asm = System.Reflection.Assembly.GetExecutingAssembly()
                For Each attr In asm.GetCustomAttributes(GetType(System.Reflection.AssemblyInformationalVersionAttribute), False)
                    Dim iv = TryCast(attr, System.Reflection.AssemblyInformationalVersionAttribute)
                    If iv IsNot Nothing AndAlso Not String.IsNullOrWhiteSpace(iv.InformationalVersion) Then
                        ver = iv.InformationalVersion
                        Exit For
                    End If
                Next
                If String.IsNullOrEmpty(ver) Then ver = asm.GetName().Version.ToString()
            Catch
                ver = "未知"
            End Try
            TxtAboutVersion.Text = "版本 " & ver
            TxtAboutConfig.Text = LauncherConfig.ConfigPath
        End Sub

        Private Sub CaptureSettingsFromUi()
            If _config Is Nothing Then Return
            Dim name = If(TxtPlayer.Text, "").Trim()
            If name.Length > 0 Then _config.PlayerName = name

            Dim root = If(TxtGameRoot.Text, "").Trim()
            If root.Length > 0 Then _config.GameRoot = root

            _config.MaxMemoryMb = ParseIntOr(TxtMemory.Text, _config.MaxMemoryMb, 256)
            _config.WindowWidth = ParseIntOr(TxtWidth.Text, _config.WindowWidth, 200)
            _config.WindowHeight = ParseIntOr(TxtHeight.Text, _config.WindowHeight, 200)

            ' These live on 设置 rather than per instance: the game has one
            ' options.txt per game directory, and a language is not a
            ' per-version choice.
            If ChkForceChinese IsNot Nothing Then
                _config.ForceChineseLanguage = ChkForceChinese.IsChecked = True
            End If
            If ChkAccessibilityOff IsNot Nothing Then
                _config.AccessibilityOff = ChkAccessibilityOff.IsChecked = True
            End If
            If ChkAutoJavaSetting IsNot Nothing Then
                _config.AutoDownloadJava = ChkAutoJavaSetting.IsChecked = True
            End If
            If ChkAnimateUi IsNot Nothing Then
                _config.AnimateUi = ChkAnimateUi.IsChecked = True
            End If
        End Sub

        Private Shared Function ParseIntOr(text As String, fallback As Integer, minimum As Integer) As Integer
            Dim value As Integer = 0
            If Integer.TryParse(If(text, "").Trim(), value) AndAlso value >= minimum Then Return value
            Return fallback
        End Function

        ' ------------------------------------------------------------------
        ' account page
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Reflect the live account state. Called after every login action so the
        ''' labels never disagree with what the next launch would actually use.
        ''' </summary>
        Private Sub RefreshAccountUi()
            Dim hasSession = _accountSession IsNot Nothing AndAlso _accountSession.IsUsable
            If hasSession Then
                TxtAccountName.Text = _accountSession.UserName
                Dim kind = If(_accountSession.UserType = "msa", "微软正版", "离线")
                TxtAccountDetail.Text = kind & " · UUID " & _accountSession.Uuid
            Else
                TxtAccountName.Text = "未登录"
                TxtAccountDetail.Text = "启动游戏时将使用上方「玩家名」作为离线身份。"
            End If

            BtnSignOut.IsEnabled = hasSession
            RefreshAccountList()
            RefreshOfflineNameUi()

            Select Case MicrosoftAuth.ClientIdSource
                Case "env"
                    TxtClientIdSource.Text = "当前来源：环境变量（LODESTONE_MS_CLIENT_ID）"
                Case "local"
                    TxtClientIdSource.Text = "当前来源：本机构建内嵌（local-secrets）"
                Case "settings"
                    TxtClientIdSource.Text = "当前来源：本窗口保存的设置"
                Case Else
                    TxtClientIdSource.Text = "尚未配置。正版登录需要你自己的 Azure 应用 ID；留空时正版登录不可用，离线登录不受影响。"
            End Select
        End Sub

        ' ------------------------------------------------------------------
        ' saved accounts
        ' ------------------------------------------------------------------

        Private Sub LoadAccountStore()
            _accountStore = AccountStore.Load()

            ' Restore the active account's session so a restart does not force a
            ' re-login. Failure here is not fatal: the page just shows 未登录.
            Try
                Dim active = _accountStore.Active
                If active IsNot Nothing Then
                    Dim provider = AccountStore.CreateProvider(active)
                    If provider IsNot Nothing Then
                        Dim session = provider.Restore()
                        If session IsNot Nothing AndAlso session.IsUsable Then
                            _accountSession = session
                            RememberAuthlibServerFor(active)
                            Dim ms = TryCast(provider, MicrosoftAccountProvider)
                            If ms IsNot Nothing AndAlso ms.HasRefreshToken Then
                                _msRefreshToken = active.RefreshToken
                            End If
                        End If
                    End If
                End If
            Catch ex As Exception
                AppendLog("[账户] 恢复会话失败：" & ex.Message)
            End Try

            If Not String.IsNullOrEmpty(_accountStore.LoadError) Then
                SetAccountMessage(_accountStore.LoadError)
            End If
        End Sub

        Private Sub RefreshAccountList()
            If _accountStore Is Nothing Then Return

            Dim rows As New List(Of SavedAccount)()
            rows.AddRange(_accountStore.Accounts)
            ' Newest-used first: the account someone wants is nearly always the
            ' one they touched last.
            rows.Sort(Function(a, b) b.LastUsedUnix.CompareTo(a.LastUsedUnix))

            AccountList.ItemsSource = Nothing
            AccountList.ItemsSource = rows
            TxtAccountListEmpty.Visibility = If(rows.Count = 0, Visibility.Visible, Visibility.Collapsed)

            Dim active = _accountStore.Active
            If active IsNot Nothing Then
                Dim hit = rows.Find(Function(a) String.Equals(a.Id, active.Id, StringComparison.Ordinal))
                If hit IsNot Nothing Then AccountList.SelectedItem = hit
            End If
            UpdateAccountButtons()
        End Sub

        Private Sub UpdateAccountButtons()
            Dim picked = TryCast(AccountList.SelectedItem, SavedAccount)
            Dim active = If(_accountStore Is Nothing, Nothing, _accountStore.Active)
            BtnAccountDelete.IsEnabled = picked IsNot Nothing
            ' Activating the account that is already current is a no-op, so the
            ' button stays off rather than inviting a pointless click.
            BtnAccountActivate.IsEnabled = picked IsNot Nothing AndAlso
                                           (active Is Nothing OrElse
                                            Not String.Equals(picked.Id, active.Id, StringComparison.Ordinal))
        End Sub

        Private Sub OnAccountListSelected(sender As Object, e As SelectionChangedEventArgs)
            UpdateAccountButtons()
        End Sub

        Private Sub OnAccountActivateClick(sender As Object, e As RoutedEventArgs)
            Dim picked = TryCast(AccountList.SelectedItem, SavedAccount)
            If picked Is Nothing OrElse _accountStore Is Nothing Then Return

            _accountStore.SetActive(picked.Id)
            _accountStore.Save()
            ApplySavedAccountAsSession(picked)
            SetAccountMessage("已切换到：" & picked.Display)
            RefreshAccountUi()
        End Sub

        Private Sub OnAccountDeleteClick(sender As Object, e As RoutedEventArgs)
            Dim picked = TryCast(AccountList.SelectedItem, SavedAccount)
            If picked Is Nothing OrElse _accountStore Is Nothing Then Return

            ' Deleting a saved account destroys its stored tokens. That is
            ' recoverable only by logging in again, so it gets a confirmation.
            Dim answer = MessageBox.Show("删除已保存的账户「" & picked.UserName & "」？\n\n只删除本机保存的登录信息，不影响微软账号本身。",
                                          "Lodestone", MessageBoxButton.OKCancel, MessageBoxImage.Warning)
            If answer <> MessageBoxResult.OK Then Return

            Dim wasActive = String.Equals(_accountStore.ActiveId, picked.Id, StringComparison.Ordinal)
            _accountStore.Remove(picked.Id)
            _accountStore.Save()

            If wasActive Then
                _accountSession = Nothing
                _msRefreshToken = ""
                Dim nextActive = _accountStore.Active
                If nextActive IsNot Nothing Then ApplySavedAccountAsSession(nextActive)
            End If

            SetAccountMessage("已删除账户：" & picked.UserName)
            RefreshAccountUi()
        End Sub

        ''' <summary>
        ''' Point the live session at a stored record without a network round trip.
        ''' Tokens may be stale, so an expired one is flagged rather than silently
        ''' used for a launch.
        ''' </summary>
        ''' <summary>
        ''' Restore the skin-server into the field the launch path checks.
        '''
        ''' _authlibServer was only assigned while logging in. After a restart the
        ''' saved account restored its token but not this field, so OnLaunchClick's
        ''' "inject the skin site" branch never ran: the game started without
        ''' -javaagent and Minecraft ignored the skin-site identity. That is what
        ''' "外置登录后进游戏没有用" was. Read the server straight off the saved
        ''' record here.
        ''' </summary>
        Private Sub RememberAuthlibServerFor(account As SavedAccount)
            If account Is Nothing Then Return
            If account.Kind = AccountKind.AuthlibInjector AndAlso Not String.IsNullOrWhiteSpace(account.Server) Then
                _authlibServer = AuthlibAuth.NormalizeServer(account.Server)
                ' Fill the password box from the remembered secret so "记住密码" is
                ' visible: a password saved without being offered back would only
                ' bloat the blob. Never overwrite something the user just typed.
                If TxtAuthlibPassword IsNot Nothing AndAlso TxtAuthlibPassword.Password.Length = 0 AndAlso
                   Not String.IsNullOrEmpty(account.Password) Then
                    TxtAuthlibPassword.Password = account.Password
                End If
            End If
        End Sub

        Private Sub ApplySavedAccountAsSession(account As SavedAccount)
            If account Is Nothing Then Return
            Try
                Dim provider = AccountStore.CreateProvider(account)
                If provider Is Nothing Then Return
                Dim session = provider.Restore()
                _accountSession = session
                RememberAuthlibServerFor(account)
                Dim ms = TryCast(provider, MicrosoftAccountProvider)
                If ms IsNot Nothing Then _msRefreshToken = account.RefreshToken
                If session Is Nothing Then
                    SetAccountMessage("账户「" & account.UserName & "」需要重新登录。")
                ElseIf account.TokenExpired() Then
                    SetAccountMessage("已切换到「" & account.UserName & "」，令牌已过期，启动时会尝试刷新。")
                End If
            Catch ex As Exception
                SetAccountMessage("切换账户失败：" & ex.Message)
            End Try
        End Sub

        ''' <summary>
        ''' Persist a freshly obtained session. Called from every login path so the
        ''' account list reflects what actually works.
        ''' </summary>
        Private Sub RememberSession(kind As AccountKind, session As AccountSession,
                                    Optional refreshToken As String = "",
                                    Optional server As String = "",
                                    Optional password As String = "")
            If session Is Nothing OrElse _accountStore Is Nothing Then Return
            Try
                Dim record = AccountStore.FromSession(kind, session, refreshToken, server)
                If record Is Nothing Then Return
                record.Password = If(password, "")
                Dim stored = _accountStore.Upsert(record)
                If Not _accountStore.Save() Then
                    SetAccountMessage("账户已在本次运行中生效，但保存失败：" & _accountStore.SaveError)
                End If
            Catch ex As Exception
                AppendLog("[账户] 保存失败：" & ex.Message)
            End Try
        End Sub


        Private Sub SetAccountMessage(text As String)
            RunOnUi(Sub() TxtAccountMessage.Text = If(text, ""))
        End Sub

        Private Sub OnSaveClientIdClick(sender As Object, e As RoutedEventArgs)
            Dim typed = If(TxtClientId.Text, "").Trim()
            _config.ClientId = typed
            _config.Save()

            If typed.Length = 0 Then
                ' Clearing the box must restore the environment fallback rather
                ' than leave the previous runtime value in place.
                MicrosoftAuth.ResetClientId()
                TxtClientId.Text = MicrosoftAuth.ClientId
                SetAccountMessage(If(MicrosoftAuth.HasClientId,
                                     "已清空本窗口设置，回到「" & MicrosoftAuth.ClientIdSource & "」来源。",
                                     "已清空，当前没有任何 Client ID。"))
            Else
                MicrosoftAuth.ClientId = typed
                If MicrosoftAuth.IsLegacyClientId Then
                    SetAccountMessage("已保存。注意：这是旧版 16 位应用 ID，登录会走 login.live.com 的旧端点。")
                Else
                    SetAccountMessage("已保存。")
                End If
            End If
            RefreshAccountUi()
        End Sub

        Private Sub OnMsLoginClick(sender As Object, e As RoutedEventArgs)
            If MicrosoftAuth.HasClientId = False Then
                ' Refusing here is the whole point: without an id the first
                ' network call returns an opaque OAuth error that reads like a
                ' network fault. Tell the user what is actually missing, and
                ' offer the page that explains how to create one.
                SetAccountMessage("未配置 Client ID。请在上方填入你的 Azure 应用 ID 并保存后再试；" &
                                  "离线登录无需此设置。" & Environment.NewLine &
                                  "获取方法见 local-secrets/README.txt，或点「如何获取 Client ID」。")
                BtnAzureHelp.Visibility = Visibility.Visible
                Return
            End If

            BtnMsLogin.IsEnabled = False
            BtnOfflineLogin.IsEnabled = False
            PanelDeviceCode.Visibility = Visibility.Collapsed
            TxtDeviceCode.Text = ""
            TxtDeviceUri.Text = ""
            SetAccountMessage("正在请求设备码…")

            CancelLogin()
            _loginCancellation = New CancellationTokenSource()
            Dim token = _loginCancellation.Token

            ' The device-code wait is minutes long. It must not run on the UI
            ' thread or the window stops repainting and looks hung.
            Task.Run(Sub()
                         Try
                             Dim prompt = MicrosoftAuth.RequestDeviceCode(token)
                             If prompt Is Nothing Then
                                 RunOnUi(Sub()
                                             If token.IsCancellationRequested Then
                                                 SetAccountMessage("登录已取消。")
                                             Else
                                                 SetAccountMessage("无法获取设备码：请确认网络可用，且 Client ID 是有效的 Azure 应用 ID。")
                                             End If
                                             EndLoginUi()
                                         End Sub)
                                 Return
                             End If

                             ' Show the code before polling, otherwise the user is
                             ' left waiting for something to type.
                             RunOnUi(Sub()
                                         ' BrowserLink() prefers Microsoft's
                                         ' verification_uri_complete and otherwise
                                         ' appends ?otc=<code> itself.
                                         _deviceBrowserLink = prompt.BrowserLink()
                                         TxtDeviceUri.Text = _deviceBrowserLink
                                         TxtDeviceCode.Text = prompt.UserCode
                                         PanelDeviceCode.Visibility = Visibility.Visible
                                         ' Copy immediately: the code expires, and
                                         ' retyping it from the screen is the part
                                         ' users get wrong.
                                         Dim copied = CopyDeviceCode(silent:=True)
                                         SetDeviceHint(If(copied,
                                             "验证码已复制。点「在浏览器中打开」即可自动填好。",
                                             "请手动复制验证码，然后点「在浏览器中打开」。"))
                                         SetAccountMessage("请在浏览器中打开上面的地址并输入代码。")
                                     End Sub)

                             Dim result = MicrosoftAuth.PollForToken(prompt, token,
                                                                    Sub(msg) RunOnUi(Sub() TxtAccountMessage.Text = msg))
                             If result Is Nothing OrElse String.IsNullOrEmpty(result.AccessToken) Then
                                 Dim why = If(result Is Nothing, "登录失败", result.ErrorMessage)
                                 RunOnUi(Sub()
                                             SetAccountMessage(why)
                                             EndLoginUi()
                                         End Sub)
                                 Return
                             End If

                             Dim chain = MicrosoftAuth.CompleteChain(result.AccessToken, result.RefreshToken, token,
                                                                     Sub(msg) RunOnUi(Sub() TxtAccountMessage.Text = msg))
                             If Not chain.Success Then
                                 RunOnUi(Sub()
                                             SetAccountMessage(If(chain.ErrorMessage, "登录失败"))
                                             EndLoginUi()
                                         End Sub)
                                 Return
                             End If

                             _accountSession = chain.Session
                             _msRefreshToken = chain.RefreshToken
                             RunOnUi(Sub()
                                         ' Persist before the UI refresh so the list already
                                         ' contains the account it is about to render.
                                         RememberSession(AccountKind.Microsoft, chain.Session, chain.RefreshToken)
                                         PanelDeviceCode.Visibility = Visibility.Collapsed
                                         SetAccountMessage("登录成功：" & chain.Session.UserName)
                                         RefreshAccountUi()
                                         EndLoginUi()
                                     End Sub)
                         Catch ex As OperationCanceledException
                             RunOnUi(Sub()
                                         SetAccountMessage("登录已取消。")
                                         EndLoginUi()
                                     End Sub)
                         Catch ex As Exception
                             RunOnUi(Sub()
                                         SetAccountMessage("登录出错：" & ex.Message)
                                         EndLoginUi()
                                     End Sub)
                         End Try
                     End Sub)
        End Sub

        Private Sub EndLoginUi()
            BtnMsLogin.IsEnabled = True
            BtnOfflineLogin.IsEnabled = True
            RefreshAccountUi()
        End Sub

        Private Sub CancelLogin()
            Try
                If _loginCancellation IsNot Nothing Then _loginCancellation.Cancel()
            Catch
            End Try
            _loginCancellation = Nothing
        End Sub

        Private Sub OnOfflineLoginClick(sender As Object, e As RoutedEventArgs)
            Dim name = If(TxtPlayer.Text, "").Trim()
            If name.Length = 0 Then
                SetAccountMessage("请先在上方「玩家名」里填一个名字。")
                Return
            End If
            ' Offline identity is derived from the name, so rebinding it here is
            ' what makes the account page agree with the launch path.
            Dim provider As New OfflineAccountProvider(name)
            _accountSession = provider.Restore()
            _msRefreshToken = ""
            ' An offline session must not inherit a previous authlib server, or the
            ' launch path would inject a skin site for an account that is not on it.
            _authlibServer = ""
            PanelDeviceCode.Visibility = Visibility.Collapsed
            RememberSession(AccountKind.Offline, _accountSession)
            SetAccountMessage("已使用离线身份：" & name)
            RefreshAccountUi()
        End Sub

        ''' <summary>
        ''' Rename the offline identity from the account page. The UUID is derived
        ''' from the name (vanilla's OfflinePlayer scheme), so it changes — that is
        ''' expected, but it means existing saves under the old UUID will not be
        ''' picked up, which the hint says explicitly.
        ''' </summary>
        Private Sub OnSaveOfflineNameClick(sender As Object, e As RoutedEventArgs)
            Dim name = If(TxtOfflineName.Text, "").Trim()
            Dim problem = ValidateOfflineName(name)
            If problem IsNot Nothing Then
                SetOfflineHint(problem)
                TxtOfflineName.Focus()
                Return
            End If

            Dim oldName = If(_config.PlayerName, "")
            Dim oldUuid = OfflineAccountProvider.GenerateOfflineUuid(oldName)
            Dim newUuid = OfflineAccountProvider.GenerateOfflineUuid(name)

            ' One config key backs both editors, so the settings page updates too.
            _config.PlayerName = name
            _config.Save()
            TxtPlayer.Text = name

            ' Rebind an offline session in place; a microsoft/authlib session is
            ' untouched because its identity does not come from this field.
            If _accountSession IsNot Nothing AndAlso IsOfflineSession() Then
                Dim provider As New OfflineAccountProvider(name)
                _accountSession = provider.Restore()
                RememberSession(AccountKind.Offline, _accountSession)
            End If

            TxtOfflineUuid.Text = "UUID：" & FormatUuid(newUuid)
            If Not String.Equals(oldName, name, StringComparison.OrdinalIgnoreCase) Then
                SetOfflineHint("已改名为「" & name & "」。UUID 由名字决定，已随之更新：" &
                               Environment.NewLine & "旧 " & FormatUuid(oldUuid) &
                               "  →  新 " & FormatUuid(newUuid) &
                               Environment.NewLine &
                               "如果你的存档是按 UUID 存的（saves/ 下以玩家 UUID 命名的目录），" &
                               "旧存档不会被自动认领，需要手动改名。")
            Else
                SetOfflineHint("名字没有变化。")
            End If
            SetAccountMessage("离线玩家名已更新为「" & name & "」。")
            RefreshAccountUi()
        End Sub

        ''' <summary>
        ''' Names Minecraft accepts in-game: 3-16 characters of [A-Za-z0-9_]. Rejecting
        ''' bad input here beats letting the server or the game do it later.
        ''' </summary>
        Private Shared Function ValidateOfflineName(name As String) As String
            If String.IsNullOrWhiteSpace(name) Then Return "名字不能为空。"
            If name.Length < 3 Then Return "名字至少 3 个字符。"
            If name.Length > 16 Then Return "名字最多 16 个字符。"
            For Each ch As Char In name
                Dim ok = Char.IsLetterOrDigit(ch) OrElse ch = "_"c
                ' Letters outside ASCII are legal in Minecraft only via a different
                ' path; the offline scheme is ASCII, so refuse them with a reason.
                ' Not AscW: it is unavailable under MyType=Empty.
                If ok AndAlso Convert.ToInt32(ch) > 127 Then ok = False
                If Not ok Then Return "名字只能用英文字母、数字和下划线（不能有空格或符号）。"
            Next
            Return Nothing
        End Function

        ''' <summary>True when the bound session came from the offline provider.</summary>
        Private Function IsOfflineSession() As Boolean
            If _accountSession Is Nothing Then Return False
            ' Offline sessions carry the "legacy" user type and a zero expiry token.
            Return String.Equals(If(_accountSession.AccessToken, ""), "0", StringComparison.Ordinal)
        End Function

        ''' <summary>Group a 32-hex uuid into the familiar 8-4-4-4-12 form.</summary>
        Private Shared Function FormatUuid(raw As String) As String
            Dim s = If(raw, "").Replace("-", "")
            If s.Length <> 32 Then Return raw
            Return s.Substring(0, 8) & "-" & s.Substring(8, 4) & "-" & s.Substring(12, 4) & "-" &
                   s.Substring(16, 4) & "-" & s.Substring(20, 12)
        End Function

        Private Sub SetOfflineHint(message As String)
            If TxtOfflineHint Is Nothing Then Return
            TxtOfflineHint.Text = If(message, "")
            ' The XAML ships this TextBlock Collapsed, and nothing ever turned it
            ' back on: every offline-name validation message ("名字不能为空",
            ' "至少 3 个字符", illegal characters) was invisible, so a bad name
            ' looked like the save button simply did nothing.
            TxtOfflineHint.Visibility = If(String.IsNullOrEmpty(message), Visibility.Collapsed, Visibility.Visible)
        End Sub

        ''' <summary>Mirror the offline name into the account-page editor.</summary>
        Private Sub RefreshOfflineNameUi()
            If TxtOfflineName Is Nothing Then Return
            Dim name = If(_config IsNot Nothing, If(_config.PlayerName, ""), "")
            If Not String.Equals(TxtOfflineName.Text, name, StringComparison.Ordinal) Then
                TxtOfflineName.Text = name
            End If
            If Not String.IsNullOrWhiteSpace(name) Then
                TxtOfflineUuid.Text = "UUID：" & FormatUuid(OfflineAccountProvider.GenerateOfflineUuid(name))
            Else
                TxtOfflineUuid.Text = ""
            End If
        End Sub

        Private Sub OnSignOutClick(sender As Object, e As RoutedEventArgs)
            CancelLogin()
            _accountSession = Nothing
            _msRefreshToken = ""
            ' Signing out has to drop the skin-site identity too, or the next
            ' offline launch would still carry an authlib-injector server.
            _authlibServer = ""
            _authlibClientToken = ""
            PanelDeviceCode.Visibility = Visibility.Collapsed
            TxtDeviceCode.Text = ""
            TxtDeviceUri.Text = ""
            SetAccountMessage("已退出登录。")
            RefreshAccountUi()
        End Sub

        ''' <summary>
        ''' Open the device-login page with the code already embedded (?otc=), so the
        ''' user authorises without typing anything. Falls back to the clipboard when
        ''' the browser cannot be launched.
        ''' </summary>
        Private Sub OnOpenDeviceUriClick(sender As Object, e As RoutedEventArgs)
            Dim targetUrl = _deviceBrowserLink
            If String.IsNullOrWhiteSpace(targetUrl) Then targetUrl = If(TxtDeviceUri.Text, "").Trim()
            If targetUrl.Length = 0 Then
                SetDeviceHint("没有可打开的地址，请重新点击「正版登录」。")
                Return
            End If

            Dim copied = CopyDeviceCode(silent:=True)
            Try
                OpenUrlInBrowser(targetUrl)
                SetDeviceHint("已在浏览器中打开 —— 地址里已带验证码，登录后直接授权即可。" &
                              If(copied, "（验证码同时已复制）", ""))
            Catch ex As Exception
                ' The full address stays selectable in TxtDeviceUri so the user can
                ' paste it manually; never fail silently.
                SetDeviceHint("无法自动打开浏览器（" & ex.Message & "）。" &
                              "请手动复制上面的地址到浏览器打开。" &
                              If(copied, "验证码已复制。", ""))
            End Try
        End Sub

        ''' <summary>
        ''' Launch a URL with the shell. Process.Start(string) alone leaves
        ''' UseShellExecute at its .NET Framework default of True, but being explicit
        ''' keeps this working if the default ever changes and makes the intent clear.
        ''' </summary>
        Private Shared Sub OpenUrlInBrowser(url As String)
            Dim psi As New Diagnostics.ProcessStartInfo(url) With {
                .UseShellExecute = True
            }
            Diagnostics.Process.Start(psi)
        End Sub

        Private Sub OnCopyDeviceCodeClick(sender As Object, e As RoutedEventArgs)
            If CopyDeviceCode(silent:=False) Then
                SetDeviceHint("验证码已复制到剪贴板。")
            End If
        End Sub

        ''' <summary>
        ''' Copy the whole authorise URL. This is the fallback when no browser can be
        ''' launched: the user still needs the exact link, otc included.
        ''' </summary>
        Private Sub OnCopyDeviceUriClick(sender As Object, e As RoutedEventArgs)
            Dim targetUrl = If(TxtDeviceUri.Text, "").Trim()
            If targetUrl.Length = 0 Then
                SetDeviceHint("还没有授权地址，请重新点击「正版登录」。")
                Return
            End If
            Try
                Clipboard.SetText(targetUrl)
                SetDeviceHint("授权地址已复制，可直接粘贴到浏览器打开。")
            Catch ex As Exception
                SetDeviceHint("复制失败：" & ex.Message & "。请手动选中地址复制。")
            End Try
        End Sub

        ''' <summary>Copy the device code; returns False and reports when that fails.</summary>
        Private Function CopyDeviceCode(silent As Boolean) As Boolean
            Dim code = If(TxtDeviceCode.Text, "").Trim()
            If code.Length = 0 Then
                If Not silent Then SetDeviceHint("还没有验证码，请重新点击「正版登录」。")
                Return False
            End If
            Try
                Clipboard.SetText(code)
                Return True
            Catch ex As Exception
                If Not silent Then SetDeviceHint("复制失败：" & ex.Message)
                Return False
            End Try
        End Function

        Private Sub SetDeviceHint(message As String)
            If TxtDeviceHint IsNot Nothing Then TxtDeviceHint.Text = If(message, "")
        End Sub

        ''' <summary>
        ''' Azure app registration page, plus the local instructions. Users who
        ''' have never made an app id do not know what "Azure 应用 ID" means, so
        ''' the hint has to name the concrete page and the local file.
        ''' </summary>
        Private Sub OnAzureHelpClick(sender As Object, e As RoutedEventArgs)
            Const PortalUrl As String = "https://portal.azure.com/#view/Microsoft_AAD_RegisteredApps/ApplicationsListBlade"
            Try
                Diagnostics.Process.Start(PortalUrl)
                SetAccountMessage("已打开 Azure 应用注册页面：" & Environment.NewLine &
                                  "1) 新建注册 → 支持账户类型选「个人 Microsoft 账户」；" & Environment.NewLine &
                                  "2) 在「认证」里启用「允许公共客户端流」；" & Environment.NewLine &
                                  "3) 把「应用程序(客户端) ID」填到上方的输入框并保存。" & Environment.NewLine &
                                  "本地也有一份说明：local-secrets/README.txt")
            Catch ex As Exception
                SetAccountMessage("无法打开浏览器（" & ex.Message & "）。请手动访问：" &
                                  Environment.NewLine & PortalUrl & Environment.NewLine &
                                  "详细步骤见 local-secrets/README.txt")
            End Try
        End Sub

        ' ------------------------------------------------------------------
        ' ui plumbing
        ' ------------------------------------------------------------------

        ' ------------------------------------------------------------------
        ' download page: shared helpers
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' The scanned instance keeps the folder name in VersionId ("1.20.1-forge-47.2.0"),
        ''' because Scan has no metadata to split it with. Modrinth and the installers
        ''' want the bare Minecraft version, which is always the first dash token.
        ''' </summary>
        Private Shared Function MinecraftVersionOf(inst As GameInstance) As String
            If inst Is Nothing Then Return ""
            Dim id = If(inst.VersionId, "")
            If String.IsNullOrWhiteSpace(id) Then Return ""
            Dim cut = id.IndexOf("-"c)
            If cut > 0 Then Return id.Substring(0, cut)
            Return id
        End Function

        Private Shared Function ParseLoaderKind(text As String) As LoaderKind
            Select Case If(text, "").Trim().ToLowerInvariant()
                Case "forge" : Return LoaderKind.Forge
                Case "neoforge" : Return LoaderKind.NeoForge
                Case "fabric" : Return LoaderKind.Fabric
                Case "quilt" : Return LoaderKind.Quilt
                Case "liteloader" : Return LoaderKind.LiteLoader
                Case "optifine" : Return LoaderKind.OptiFine
                Case Else : Return LoaderKind.Vanilla
            End Select
        End Function

        Private Sub AppendDownloadLog(line As String)
            If line Is Nothing Then Return
            ' Also go to the visible log (更多 → 日志). Installer steps and loader
            ' build counts used to land only in DownloadLog, which lives in a
            ' zero-sized compat block, so after a failed install the log page was
            ' still empty and the user had nothing to report.
            AppendLog(line)
            RunOnUi(Sub()
                        If DownloadLog.Text.Length > 20000 Then DownloadLog.Clear()
                        DownloadLog.AppendText(line & Convert.ToChar(13) & Convert.ToChar(10))
                        DownloadLog.ScrollToEnd()
                    End Sub)
        End Sub

        Private Sub FillLoaderKinds()
            Dim kinds = {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric, LoaderKind.Quilt}
            LoaderKindCombo.ItemsSource = kinds
            LoaderKindCombo.SelectedIndex = 0
        End Sub

        ''' <summary>
        ''' Make a Minecraft version launchable: fetch its description, then let
        ''' VanillaInstaller pull the jar, libraries and assets. LoaderInstaller
        ''' only overlays an existing parent, so this must run first.
        ''' </summary>
        Private Function EnsureVanillaInstalled(layout As GameLayout, mcVersion As String,
                                                token As CancellationToken,
                                                report As Action(Of Double, String)) As Boolean
            If File.Exists(layout.VersionJsonPath(mcVersion)) Then Return True

            report(2, "获取原版 " & mcVersion & " 描述")
            Dim bootstrap As New VersionBootstrap(layout)
            Dim jsonPath = bootstrap.EnsureVersionJson(mcVersion, token,
                                                       Sub(p, msg) report(2 + p * 0.1, msg))
            If String.IsNullOrEmpty(jsonPath) Then
                report(0, "无法获取原版 " & mcVersion & " 的描述文件（网络或版本号有误）")
                Return False
            End If

            report(12, "安装原版 " & mcVersion)
            Dim vanilla As New VanillaInstaller(layout)
            Dim vr = vanilla.Install(mcVersion, token, Sub(p, msg) report(12 + p * 0.45, msg))
            If vr Is Nothing OrElse Not vr.Success Then
                report(0, "原版安装失败：" & If(vr Is Nothing, "未知原因", vr.Message))
                Return False
            End If
            Return True
        End Function

        ' ------------------------------------------------------------------
        ' download page: mods
        ' ------------------------------------------------------------------

        Private Function CurrentInstance() As GameInstance
            Return TryCast(InstanceList.SelectedItem, GameInstance)
        End Function

        Private Sub RefreshModTarget()
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtModInstance.Text = "（未选择实例）"
                TxtModTarget.Text = ""
                Return
            End If
            Dim loaderText = If(inst.HasLoader(), inst.Loader.ToString(), "原版")
            TxtModInstance.Text = inst.DisplayName & " · " & loaderText
            TxtModTarget.Text = MinecraftVersionOf(inst) & " / " & loaderText
        End Sub

        Private Sub OnModSearchClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtModStatus.Text = "请先在左侧选择要安装到的实例。"
                Return
            End If
            If Not inst.HasLoader() Then
                TxtModStatus.Text = "原版没有模组加载器，装不了模组。请先装 Forge / Fabric 等加载器。"
                Return
            End If

            ' An empty box means "show me what's popular", which is the same
            ' request as opening the tab. Only a real query switches to
            ' relevance ordering.
            StartModListing(reset:=True)
        End Sub

        ''' <summary>
        ''' Load the mod list for the current search box state. Empty query →
        ''' Modrinth's popular listing sorted by downloads; non-empty → relevance.
        ''' </summary>
        Private Sub StartModListing(reset As Boolean)
            _modQueryUsed = If(TxtModQuery.Text, "").Trim()
            _modShowingPopular = (_modQueryUsed.Length = 0)
            If reset Then
                _modOffset = 0
                ModList.ItemsSource = Nothing
                _modHits.Clear()
                ' A fresh search shows the card list again, not the old mod's detail.
                If PanelModDetail IsNot Nothing Then PanelModDetail.Visibility = Visibility.Collapsed
                If ModBrowseGrid IsNot Nothing AndAlso ModBrowseGrid.Visibility <> Visibility.Visible Then
                    ModBrowseGrid.Visibility = Visibility.Visible
                    Motion.AnimateIn(ModBrowseGrid, 0, 8, 160)
                End If
                _modPickedVersion = Nothing
            End If
            RunModSearch(reset)
        End Sub

        ''' <summary>
        ''' Called when the download page's mod tab becomes visible: show the
        ''' popular list immediately so the page is never a blank prompt.
        ''' </summary>
        ''' <summary>
        ''' Show or hide the "go install a loader" shortcut on the mod page. It only
        ''' appears when installing would fail for lack of a loader.
        ''' </summary>
        Private Sub ShowGoInstallLoader(show As Boolean)
            If BtnModGoLoader Is Nothing Then Return
            BtnModGoLoader.Visibility = If(show, Visibility.Visible, Visibility.Collapsed)
        End Sub

        ''' <summary>Jump to the merged download page so the user can add a loader.</summary>
        Private Sub OnModGoLoaderClick(sender As Object, e As RoutedEventArgs)
            NavigateTo("download", "vanilla")
        End Sub

        Private Sub EnsurePopularModsLoaded()
            If _modPopularLoaded OrElse _busy Then Return
            Dim inst = CurrentInstance()

            ' Browsing does not need an instance: Modrinth's popular list is global.
            ' Requiring one left a brand-new user staring at an empty page, so the
            ' list now loads regardless and only INSTALLING is gated.
            Dim canInstall = (inst IsNot Nothing AndAlso inst.HasLoader())
            If inst Is Nothing Then
                TxtModStatus.Text = "还没有选中实例 —— 可以先浏览热门 Mod；安装前需要在「启动」页选一个带加载器的版本。"
                ShowGoInstallLoader(True)
            ElseIf Not canInstall Then
                TxtModStatus.Text = "当前实例「" & inst.DisplayName &
                    "」是原版，装不了模组。可以先去装一个加载器，或先浏览热门 Mod。"
                ShowGoInstallLoader(True)
            Else
                ShowGoInstallLoader(False)
            End If
            BtnModInstall.IsEnabled = canInstall

            _modPopularLoaded = True
            _modQueryUsed = ""
            _modShowingPopular = True
            _modOffset = 0
            RunModSearch(reset:=True)
        End Sub

        Private Sub OnModQueryChanged(sender As Object, e As TextChangedEventArgs)
            ' Clearing the box goes back to the popular list, as the user expects;
            ' otherwise leave typing alone until they press 搜索 or Enter.
            If String.IsNullOrWhiteSpace(TxtModQuery.Text) AndAlso Not _modShowingPopular Then
                _modPopularLoaded = False
                EnsurePopularModsLoaded()
            End If
        End Sub

        Private Sub OnModQueryKeyDown(sender As Object, e As System.Windows.Input.KeyEventArgs)
            If e.Key = System.Windows.Input.Key.Enter Then
                OnModSearchClick(sender, New RoutedEventArgs())
                e.Handled = True
            End If
        End Sub

        Private Sub OnModRetryClick(sender As Object, e As RoutedEventArgs)
            BtnModRetry.Visibility = Visibility.Collapsed
            _modPopularLoaded = False
            If String.IsNullOrWhiteSpace(TxtModQuery.Text) OrElse _modShowingPopular Then
                EnsurePopularModsLoaded()
            Else
                StartModListing(reset:=True)
            End If
        End Sub

        ''' <summary>
        ''' Switch the download page's sub-section. The prototype replaced the old
        ''' tab strip with this row of text buttons, so the panels are shown/hidden
        ''' here and DownloadTabs (kept for legacy handlers) is kept in step.
        ''' </summary>
        Private Sub ShowDownloadSection(section As String)
            ' "加载器" no longer has its own page: loader selection lives inside the
            ' vanilla page after a version is picked. The sub-nav keeps the entry but
            ' routes it there, so there is exactly one UI for installing a version.
            Dim effective = If(section = "loader", "vanilla", section)

            Dim shownPanel As Grid = If(effective = "vanilla", PanelDlVanilla,
                                       If(effective = "mod", PanelDlMod, PanelDlPack))
            Dim wasShown = (shownPanel.Visibility = Visibility.Visible)
            PanelDlLoader.Visibility = Visibility.Collapsed
            PanelDlVanilla.Visibility = If(effective = "vanilla", Visibility.Visible, Visibility.Collapsed)
            PanelDlMod.Visibility = If(effective = "mod", Visibility.Visible, Visibility.Collapsed)
            PanelDlPack.Visibility = If(effective = "pack", Visibility.Visible, Visibility.Collapsed)
            If Not wasShown Then Motion.AnimateIn(shownPanel, 0, 8, 160)

            BtnSubLoader.Tag = If(section = "loader", "on", Nothing)
            BtnSubVanilla.Tag = If(effective = "vanilla" AndAlso section <> "loader", "on", Nothing)
            BtnSubMod.Tag = If(effective = "mod", "on", Nothing)
            BtnSubPack.Tag = If(effective = "pack", "on", Nothing)

            ' Keep the hidden tab control aligned so OnDownloadTabChanged still fires
            ' its side effects (mod popular list, target labels).
            Dim idx = If(effective = "vanilla", 0, If(effective = "mod", 1, If(effective = "pack", 2, 3)))
            If DownloadTabs IsNot Nothing AndAlso DownloadTabs.SelectedIndex <> idx Then
                DownloadTabs.SelectedIndex = idx
            End If

            If effective = "mod" Then
                RefreshModTarget()
                EnsurePopularModsLoaded()
            ElseIf effective = "vanilla" Then
                ' The manifest load happens while the launcher page is showing, so
                ' the year ItemsControl is measured at 0x0 and never generates item
                ' containers. Assigning ItemsSource there is not enough: by the time
                ' this section becomes visible the containers were never created,
                ' which is why the sections looked expandable but always empty.
                ' Rebuilding once the section is actually on screen fixes that.
                If _allVersionChoices IsNot Nothing AndAlso _allVersionChoices.Count > 0 Then
                    Dispatcher.BeginInvoke(New Action(AddressOf RebuildYearGroups),
                                           System.Windows.Threading.DispatcherPriority.Loaded)
                End If
            End If
        End Sub

        ''' <summary>
        ''' Rebuild the vanilla version list grouped by year, matching the
        ''' prototype's yeargrp/yearhd collapsible sections. The search box filters
        ''' by id and the sort combo flips the order.
        ''' </summary>

        Private Sub RebuildYearGroups()
            If YearGroups Is Nothing OrElse _allVersionChoices Is Nothing Then Return

            Dim needle = If(TxtVersionSearch.Text, "").Trim()
            Dim newestFirst = (ComboVersionSort Is Nothing OrElse ComboVersionSort.SelectedIndex = 0)

            Dim filtered = New List(Of VersionChoice)()
            For Each c In _allVersionChoices
                If needle.Length = 0 OrElse
                   c.Id.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 Then
                    filtered.Add(c)
                End If
            Next

            ' Bucket by the year prefix of ReleaseDate ("2024-08-08" -> "2024").
            Dim years = New List(Of String)()
            Dim byYear = New Dictionary(Of String, List(Of VersionChoice))()
            For Each c In filtered
                Dim y = If(String.IsNullOrEmpty(c.ReleaseDate) OrElse c.ReleaseDate.Length < 4,
                           "未知", c.ReleaseDate.Substring(0, 4))
                If Not byYear.ContainsKey(y) Then
                    byYear(y) = New List(Of VersionChoice)()
                    years.Add(y)
                End If
                byYear(y).Add(c)
            Next
            years.Sort()
            ' Sort ascending first, then reverse for newest-first. The earlier
            ' version only reversed when the combo said so, so the default
            ' ("最新优先", SelectedIndex 0) left the list oldest-first -- 2009 sat
            ' at the top and the year the user actually wants was off-screen.
            If newestFirst Then years.Reverse()

            Dim groups = New List(Of YearGroup)()
            For Each y In years
                ' Keep a section's collapsed state across a rebuild so toggling one
                ' year does not silently re-expand everything.
                Dim expanded = (groups.Count = 0)
                If _collapsedYears.Contains(y) Then expanded = False
                groups.Add(New YearGroup With {.Year = y, .Items = byYear(y), .IsExpanded = expanded})
            Next
            YearGroups.ItemsSource = groups

            If TxtVanillaCount IsNot Nothing Then
                TxtVanillaCount.Text = "共 " & filtered.Count & " 个版本"
            End If
            If TxtVanillaHint IsNot Nothing Then
                TxtVanillaHint.Text = If(filtered.Count = 0,
                    "没有匹配的版本，换个关键词试试。",
                    "按年份折叠；点标题展开/收起，点卡片里的「安装」开始下载。")
            End If
        End Sub

        ''' <summary>
        ''' Switch between the log and account panes on the more page. The prototype
        ''' uses a segmented control instead of a tab strip, so the two panes are
        ''' plain panels toggled here and MoreTabs is kept aligned for old handlers.
        ''' </summary>
        Private Sub ShowMoreTab(tab As String)
            Dim showLog = (tab = "log")
            PanelTabLog.Visibility = If(showLog, Visibility.Visible, Visibility.Collapsed)
            PanelTabAccount.Visibility = If(showLog, Visibility.Collapsed, Visibility.Visible)
            BtnSegLog.Tag = If(showLog, "on", Nothing)
            BtnSegAccount.Tag = If(showLog, Nothing, "on")
            If MoreTabs IsNot Nothing Then MoreTabs.SelectedIndex = If(showLog, 0, 1)
        End Sub

        ' ------------------------------------------------------------------
        ' toast / command palette / log drawer
        ' ------------------------------------------------------------------

        Private _toastTimer As System.Windows.Threading.DispatcherTimer = Nothing

        ''' <summary>
        ''' Transient message at the bottom of the window. tone is "ok", "err",
        ''' "warn" or "" (neutral); the prototype tints the background per tone.
        ''' </summary>
        Private Sub ShowToast(message As String, Optional tone As String = "")
            If PanelToast Is Nothing Then Return
            TxtToast.Text = If(message, "")
            PanelToast.SetResourceReference(
                Border.BackgroundProperty,
                If(tone = "ok", "SuccessBrush",
                   If(tone = "err", "DangerBrush",
                      If(tone = "warn", "WarnBrush", "TextPrimaryBrush"))))
            PanelToast.Visibility = Visibility.Visible
            Motion.AnimateIn(PanelToast, 0, 8, 160)

            If _toastTimer Is Nothing Then
                _toastTimer = New System.Windows.Threading.DispatcherTimer()
                _toastTimer.Interval = TimeSpan.FromSeconds(2.2)
                AddHandler _toastTimer.Tick, Sub(s2, e2)
                                                 _toastTimer.Stop()
                                                 If PanelToast IsNot Nothing Then
                                                     PanelToast.Visibility = Visibility.Collapsed
                                                     Motion.Reset(PanelToast)
                                                 End If
                                             End Sub
            End If
            _toastTimer.Stop()
            _toastTimer.Start()
        End Sub

        ''' <summary>One row in the Ctrl+K palette.</summary>
        Public Class CommandItem
            Public Property Title As String = ""
            Public Property Detail As String = ""
            Public Property Action As Action = Nothing
        End Class

        Private ReadOnly _commands As New List(Of CommandItem)()

        Private Sub BuildCommands()
            _commands.Clear()
            _commands.Add(New CommandItem With {.Title = "启动游戏", .Detail = "启动当前实例", .Action = Sub() OnLaunchClick(Me, New RoutedEventArgs())})
            _commands.Add(New CommandItem With {.Title = "结束游戏", .Detail = "结束当前实例", .Action = Sub() OnStopClick(Me, New RoutedEventArgs())})
            _commands.Add(New CommandItem With {.Title = "前往 下载 / 加载器", .Detail = "页面", .Action = Sub() NavigateTo("download", "loader")})
            _commands.Add(New CommandItem With {.Title = "前往 下载 / 原版", .Detail = "页面", .Action = Sub() NavigateTo("download", "vanilla")})
            _commands.Add(New CommandItem With {.Title = "前往 下载 / 模组", .Detail = "页面", .Action = Sub() NavigateTo("download", "mod")})
            _commands.Add(New CommandItem With {.Title = "前往 更多", .Detail = "页面", .Action = Sub() NavigateTo("more")})
            _commands.Add(New CommandItem With {.Title = "前往 设置", .Detail = "页面", .Action = Sub() NavigateTo("settings")})
            _commands.Add(New CommandItem With {.Title = "打开运行日志", .Detail = "工具", .Action = Sub() ToggleLogDrawer(True)})
            _commands.Add(New CommandItem With {.Title = "刷新实例列表", .Detail = "工具", .Action = Sub() ScanInstances()})
        End Sub

        Private Sub NavigateTo(page As String, Optional section As String = "")
            Select Case page
                Case "download"
                    ShowPage(PageDownload)
                    HighlightRail(BtnNavDownload)
                    SetTitlePage("下载")
                    If section <> "" Then ShowDownloadSection(section)
                Case "more"
                    ShowPage(PageMore)
                    HighlightRail(BtnNavMore)
                    SetTitlePage("更多")
                Case "settings"
                    ShowPage(PageSettings)
                    HighlightRail(BtnNavSettings)
                    SetTitlePage("设置")
                Case Else
                    ShowPage(PageLaunch)
                    HighlightRail(BtnNavLaunch)
                    SetTitlePage("启动")
            End Select
        End Sub

        Private Sub ToggleCommandPalette(show As Boolean)
            If PanelCommandPalette Is Nothing Then Return
            If show AndAlso _commands.Count = 0 Then BuildCommands()
            PanelCommandPalette.Visibility = If(show, Visibility.Visible, Visibility.Collapsed)
            PanelOverlay.Visibility = If(show, Visibility.Visible, Visibility.Collapsed)
            If show Then
                TxtCommandQuery.Text = ""
                RenderCommands()
                Motion.AnimateIn(PanelOverlay, 0, 0, 140)
                Motion.AnimateIn(PanelCommandPalette, 0, -8, 150)
                TxtCommandQuery.Focus()
            Else
                Motion.Reset(PanelCommandPalette)
                Motion.Reset(PanelOverlay)
            End If
        End Sub

        Private Sub RenderCommands()
            If CommandList Is Nothing Then Return
            Dim needle = If(TxtCommandQuery.Text, "").Trim()
            Dim shown = New List(Of CommandItem)()
            For Each c In _commands
                If needle.Length = 0 OrElse
                   c.Title.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 OrElse
                   c.Detail.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0 Then
                    shown.Add(c)
                End If
            Next
            CommandList.ItemsSource = shown
            If shown.Count > 0 Then CommandList.SelectedIndex = 0
        End Sub

        Private Sub OnCommandKeyDown(sender As Object, e As System.Windows.Input.KeyEventArgs)
            If e.Key = System.Windows.Input.Key.Escape Then
                CloseOverlays()
                e.Handled = True
            ElseIf e.Key = System.Windows.Input.Key.Enter Then
                RunSelectedCommand()
                e.Handled = True
            ElseIf e.Key = System.Windows.Input.Key.Down AndAlso CommandList.Items.Count > 0 Then
                CommandList.SelectedIndex = Math.Min(CommandList.SelectedIndex + 1, CommandList.Items.Count - 1)
                e.Handled = True
            ElseIf e.Key = System.Windows.Input.Key.Up AndAlso CommandList.Items.Count > 0 Then
                CommandList.SelectedIndex = Math.Max(CommandList.SelectedIndex - 1, 0)
                e.Handled = True
            End If
        End Sub

        Private Sub RunSelectedCommand()
            Dim item = TryCast(CommandList.SelectedItem, CommandItem)
            If item Is Nothing OrElse item.Action Is Nothing Then Return
            CloseOverlays()
            item.Action.Invoke()
        End Sub

        Private Sub ToggleLogDrawer(show As Boolean)
            If PanelLogDrawer Is Nothing Then Return
            PanelLogDrawer.Visibility = If(show, Visibility.Visible, Visibility.Collapsed)
            PanelOverlay.Visibility = If(show, Visibility.Visible, Visibility.Collapsed)
            If show Then
                Motion.AnimateIn(PanelOverlay, 0, 0, 140)
                ' Slide in from the right edge.
                Motion.AnimateIn(PanelLogDrawer, 28, 0, 180)
                If DrawerLogBox IsNot Nothing AndAlso LogBox IsNot Nothing Then
                    DrawerLogBox.Text = LogBox.Text
                    DrawerLogBox.ScrollToEnd()
                End If
            Else
                Motion.Reset(PanelLogDrawer)
                Motion.Reset(PanelOverlay)
            End If
        End Sub

        Private Sub CloseOverlays()
            If PanelCommandPalette IsNot Nothing Then
                PanelCommandPalette.Visibility = Visibility.Collapsed
                Motion.Reset(PanelCommandPalette)
            End If
            If PanelLogDrawer IsNot Nothing Then
                PanelLogDrawer.Visibility = Visibility.Collapsed
                Motion.Reset(PanelLogDrawer)
            End If
            If PanelOverlay IsNot Nothing Then
                PanelOverlay.Visibility = Visibility.Collapsed
                Motion.Reset(PanelOverlay)
            End If
        End Sub

        ''' <summary>Ctrl+K opens the palette; Esc closes whatever overlay is open.</summary>
        Private Sub OnWindowPreviewKeyDown(sender As Object, e As System.Windows.Input.KeyEventArgs)
            If e.Key = System.Windows.Input.Key.K AndAlso
               (System.Windows.Input.Keyboard.Modifiers And System.Windows.Input.ModifierKeys.Control) = System.Windows.Input.ModifierKeys.Control Then
                ToggleCommandPalette(True)
                e.Handled = True
            ElseIf e.Key = System.Windows.Input.Key.Escape Then
                CloseOverlays()
            End If
        End Sub
        ''' <summary>Collapse or expand one year section.</summary>
        Private Sub YearGroupHeader_Click(sender As Object, e As RoutedEventArgs)
            ' Legacy path. The template now uses a two-way bound Expander, which
            ' toggles without a handler; this stays wired for the hidden compat
            ' containers so an old click cannot throw.
            Dim btn = TryCast(sender, Button)
            Dim group = TryCast(btn.Tag, YearGroup)
            If group Is Nothing Then Return
            group.IsExpanded = Not group.IsExpanded
            If group.IsExpanded Then
                _collapsedYears.Remove(group.Year)
            Else
                _collapsedYears.Add(group.Year)
            End If
        End Sub

        ''' <summary>
        ''' One collapsible year section in the vanilla list.
        '''
        ''' Raises PropertyChanged for IsExpanded: the Expander two-way binds it,
        ''' and ItemsVisibility is derived from it, so a toggle made in the view
        ''' has to reach the data and pull the body's visibility along with it.
        ''' Without the notification the section header flipped its chevron while
        ''' the body stayed collapsed.
        ''' </summary>
        Public Class YearGroup
            Implements System.ComponentModel.INotifyPropertyChanged

            Public Event PropertyChanged As System.ComponentModel.PropertyChangedEventHandler _
                Implements System.ComponentModel.INotifyPropertyChanged.PropertyChanged

            Private _expanded As Boolean = False

            Public Property Year As String = ""
            ' Friend, not Public: VersionChoice is a private nested type, and a
            ' Public property here would expose it outside the class (BC30508).
            Public Property Items As List(Of VersionChoice)

            Public Property IsExpanded As Boolean
                Get
                    Return _expanded
                End Get
                Set(value As Boolean)
                    If _expanded = value Then Return
                    _expanded = value
                    Raise(New System.ComponentModel.PropertyChangedEventArgs(NameOf(IsExpanded)))
                    Raise(New System.ComponentModel.PropertyChangedEventArgs(NameOf(ItemsVisibility)))
                End Set
            End Property

            Public ReadOnly Property HeaderText As String
                Get
                    Return If(Year, "") & " 年 · " & If(Items Is Nothing, 0, Items.Count) & " 个版本"
                End Get
            End Property

            Public ReadOnly Property ItemsVisibility As Visibility
                Get
                    Return If(_expanded, Visibility.Visible, Visibility.Collapsed)
                End Get
            End Property

            Private Sub Raise(e As System.ComponentModel.PropertyChangedEventArgs)
                RaiseEvent PropertyChanged(Me, e)
            End Sub
        End Class

        ''' <summary>
        ''' Flip a download drawer open/closed. Expander's own header ToggleButton
        ''' lives in the default template; the PCL2 drawer template replaces that
        ''' template and therefore has to drive IsExpanded from here.
        '''
        ''' Only clicks on the header row toggle: a click inside the expanded body
        ''' (a version card's 安装 button, a scrolled list) must reach the control
        ''' it landed on, otherwise the whole panel would collapse whenever the
        ''' user interacted with its content.
        ''' </summary>
        Private Sub OnDrawerHeaderClick(sender As Object, e As System.Windows.Input.MouseButtonEventArgs)
            Dim exp = TryCast(sender, Expander)
            If exp Is Nothing Then Return

            If Not IsDrawerHeaderPoint(e.GetPosition(exp)) Then Return

            exp.IsExpanded = Not exp.IsExpanded
            e.Handled = True
        End Sub

        ''' <summary>
        ''' Header band of a drawer in Expander-local coordinates. Split out from the
        ''' click handler so the rule is testable without a live mouse.
        ''' </summary>
        Friend Shared Function IsDrawerHeaderPoint(pos As Point) As Boolean
            Return pos.Y >= 0 AndAlso pos.Y <= 40
        End Function

        ''' <summary>
        ''' Opening the 模组 tab loads the popular list by itself. Without this the
        ''' page is an empty grid until the user guesses that they must search.
        ''' </summary>
        Private Sub OnDownloadTabChanged(sender As Object, e As SelectionChangedEventArgs)
            If DownloadTabs.SelectedIndex = 1 Then
                RefreshModTarget()
                EnsurePopularModsLoaded()
            End If
        End Sub

        Private Sub OnModMoreClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            If _modHits.Count = 0 Then Return
            If _modTotal > 0 AndAlso _modHits.Count >= _modTotal Then
                TxtModStatus.Text = "已经到底了（共 " & _modTotal & " 个结果）。"
                Return
            End If
            _modOffset = _modHits.Count
            RunModSearch(reset:=False)
        End Sub

        Private Sub RunModSearch(reset As Boolean)
            Dim inst = CurrentInstance()
            If inst Is Nothing Then Return

            Dim mc = MinecraftVersionOf(inst)
            Dim loaderSlug = ModrinthClient.LoaderSlug(inst.Loader.ToString())
            Dim query = _modQueryUsed
            Dim offset = _modOffset
            ' Popular browsing sorts by downloads; a typed query sorts by relevance.
            Dim sortIndex = If(_modShowingPopular, "downloads", "relevance")

            BeginWork()
            BtnModSearch.IsEnabled = False
            TxtModStatus.Text = If(_modShowingPopular, "正在加载热门模组…", "搜索中…")
            AppendDownloadLog("[模组] " & If(_modShowingPopular, "热门列表", "搜索 '" & query & "'") &
                              "  " & mc & " / " & loaderSlug & "  偏移 " & offset)

            Task.Run(Sub()
                         Try
                             Dim client As New ModrinthClient()
                             Dim r = client.Search(query, mc, loaderSlug, CancellationToken.None,
                                                   "mod", ModrinthClient.PageSize, offset, sortIndex)
                             If Not r.Success Then
                                 _modPopularLoaded = False
                                 RunOnUi(Sub()
                                             TxtModStatus.Text = r.ErrorMessage & "（可点「重试」再试一次）"
                                             BtnModRetry.Visibility = Visibility.Visible
                                         End Sub)
                                 AppendDownloadLog("[模组] 失败：" & r.ErrorMessage)
                                 Return
                             End If

                             _modTotal = r.TotalHits
                             If reset Then _modHits.Clear()
                             _modHits.AddRange(r.Hits)

                             RunOnUi(Sub()
                                         ModList.ItemsSource = Nothing
                                         ModList.ItemsSource = _modHits
                                         ' Do not auto-select the first hit: selecting a
                                         ' card opens its detail drawer now, and the list
                                         ' should stay visible until the user clicks one.
                                         ModList.SelectedItem = Nothing
                                         BtnModRetry.Visibility = Visibility.Collapsed
                                         Dim mode = If(_modShowingPopular, "按下载量降序", "按相关度")
                                         TxtModStatus.Text = mode & " · 共 " & _modTotal &
                                                             " 个结果，已显示 " & _modHits.Count & " 个。"
                                         ModVersionCombo.ItemsSource = Nothing
                                     End Sub)
                             AppendDownloadLog("[模组] " & r.Hits.Count & " 条，累计 " & _modHits.Count & "/" & _modTotal)
                         Catch ex As Exception
                             _modPopularLoaded = False
                             RunOnUi(Sub()
                                         TxtModStatus.Text = "加载出错：" & ex.Message & "（可点「重试」）"
                                         BtnModRetry.Visibility = Visibility.Visible
                                     End Sub)
                             AppendDownloadLog("[模组] 异常：" & ex.ToString())
                         Finally
                             RunOnUi(Sub() BtnModSearch.IsEnabled = True)
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        Private Sub OnModSelected(sender As Object, e As SelectionChangedEventArgs)
            Dim hit = TryCast(ModList.SelectedItem, ModSearchHit)
            If hit Is Nothing Then Return

            ShowModDetail(hit)
        End Sub

        ''' <summary>
        ''' Open the PCL2-style mod detail: title, description, author/downloads,
        ''' actions, then every published version of the mod grouped by the
        ''' Minecraft versions it targets, each group/list clickable.
        ''' </summary>
        Private Sub ShowModDetail(hit As ModSearchHit)
            If hit Is Nothing OrElse PanelModDetail Is Nothing Then Return
            _modDetailFor = hit.ProjectRef
            _modDetailTitle = hit.Title
            _modPickedVersion = Nothing
            _modDetailVersions = Nothing
            _modDetailFilter = "全部"
            _modExpandedGroups.Clear()
            _modAutoOpenDone = False
            _modFiltersExpanded = False
            _modDetailBuiltFor = hit.ProjectRef
            ' PanelModDetail sits in the same grid cell as ModBrowseGrid: hide the
            ' browse grid, not just the ListBox, or both draw on top of each other.
            If ModBrowseGrid IsNot Nothing Then ModBrowseGrid.Visibility = Visibility.Collapsed
            PanelModDetail.Visibility = Visibility.Visible
            Motion.AnimateIn(PanelModDetail, 0, 10, 180)
            ' Full-page detail like PCL2: the search box and its counters step aside.
            If ModSearchHeader IsNot Nothing Then ModSearchHeader.Visibility = Visibility.Collapsed
            TxtModDetailStatus.Text = ""
            TxtModDetailTitle.Text = hit.Title
            Dim author = If(String.IsNullOrWhiteSpace(hit.Author), "未知作者", hit.Author)
            TxtModDetailMeta.Text = author & " · 下载 " & FormatCount(hit.Downloads)
            TxtModDetailDesc.Text = hit.Description
            TxtModDetailHint.Text = ""
            If BtnModDetailRetry IsNot Nothing Then BtnModDetailRetry.Visibility = Visibility.Collapsed
            UpdateModDetailTarget()
            PanelModVersionGroups.Children.Clear()
            If PanelModFilters IsNot Nothing Then PanelModFilters.Children.Clear()
            PanelModVersionGroups.Children.Add(New TextBlock With {
                .Text = "正在获取版本列表…",
                .FontSize = 12,
                .Margin = New Thickness(4, 8, 0, 8),
                .Tag = "TextSecondaryBrush"
            })
            ApplyDetailDynamicResources(PanelModVersionGroups)
            TxtModStatus.Text = "正在读取 " & hit.Title & " 的版本…"
            LoadModDetailVersions(hit)
        End Sub

        ''' <summary>
        ''' Fetch every published version of the open mod in the background.
        ''' A network/API failure is shown as a failure with a retry button; it is
        ''' never rendered as "this mod has no versions".
        ''' </summary>
        Private Sub LoadModDetailVersions(hit As ModSearchHit)
            If hit Is Nothing Then Return
            Dim slug = hit.ProjectRef
            _modVersionToken += 1
            Dim myToken = _modVersionToken
            If BtnModDetailRetry IsNot Nothing Then BtnModDetailRetry.Visibility = Visibility.Collapsed
            _modDetailVersions = Nothing
            PanelModVersionGroups.Children.Clear()
            If PanelModFilters IsNot Nothing Then PanelModFilters.Children.Clear()
            PanelModVersionGroups.Children.Add(New TextBlock With {
                .Text = "正在获取版本列表…",
                .FontSize = 12,
                .Margin = New Thickness(4, 8, 0, 8),
                .Tag = "TextSecondaryBrush"
            })
            ApplyDetailDynamicResources(PanelModVersionGroups)
            TxtModDetailStatus.Text = "正在读取版本列表…"

            Task.Run(Sub()
                         Dim versions As List(Of ModVersion) = Nothing
                         Dim errorMessage As String = ""
                         Try
                             Dim client As New ModrinthClient()
                             ' No game-version/loader filter here: the detail list
                             ' shows all releases grouped by MC version, like PCL2.
                             versions = client.TryGetVersions(slug, "", "", CancellationToken.None)
                         Catch ex As Exception
                             errorMessage = ex.Message
                         End Try
                         RunOnUi(Sub()
                                     If myToken <> _modVersionToken OrElse _modDetailFor <> slug Then Return
                                     If versions Is Nothing AndAlso errorMessage.Length = 0 Then errorMessage = "网络请求失败或返回内容无效。"
                                     If versions Is Nothing Then
                                         ShowModDetailVersionError(errorMessage)
                                     Else
                                         PopulateModDetailVersions(versions)
                                     End If
                                 End Sub)
                     End Sub)
        End Sub

        Private Sub ShowModDetailVersionError(message As String)
            PanelModFilters.Children.Clear()
            PanelModVersionGroups.Children.Clear()
            TxtModDetailStatus.Text = "版本列表加载失败：" & message
            If BtnModDetailRetry IsNot Nothing Then BtnModDetailRetry.Visibility = Visibility.Visible
            PanelModVersionGroups.Children.Add(New TextBlock With {
                .Text = "读取版本列表失败，请点上方「重试加载」再试一次。",
                .FontSize = 13,
                .Margin = New Thickness(4, 8, 0, 8),
                .TextWrapping = TextWrapping.Wrap,
                .Tag = "TextSecondaryBrush"
            })
            ApplyDetailDynamicResources(PanelModVersionGroups)
        End Sub

        Private Sub OnModDetailRetryClick(sender As Object, e As RoutedEventArgs)
            Dim hit = FindModDetailHit()
            If hit Is Nothing Then Return
            LoadModDetailVersions(hit)
        End Sub

        ''' <summary>
        ''' The default window is 800x500. With the full description and all
        ''' action buttons the version list had only one card row of room, so
        ''' below ~600px of detail height the description collapses and the
        ''' header/footer tighten up. Resizing taller brings it back.
        ''' </summary>
        Private Sub OnModDetailSizeChanged(sender As Object, e As SizeChangedEventArgs)
            Dim compact = e.NewSize.Height < 600
            If TxtModDetailDesc IsNot Nothing Then
                TxtModDetailDesc.Visibility = If(compact, Visibility.Collapsed, Visibility.Visible)
            End If
            If ModDetailHeaderCard IsNot Nothing Then
                ModDetailHeaderCard.Padding = If(compact, New Thickness(12, 8, 12, 8), New Thickness(14, 12, 14, 12))
                ModDetailHeaderCard.Margin = If(compact, New Thickness(0, 0, 0, 6), New Thickness(0, 0, 0, 8))
            End If
            If ModDetailFilterBar IsNot Nothing Then
                ModDetailFilterBar.Padding = If(compact, New Thickness(8, 4, 8, 4), New Thickness(10, 6, 10, 6))
                ModDetailFilterBar.Margin = If(compact, New Thickness(0, 0, 0, 6), New Thickness(0, 0, 0, 8))
            End If
            If ModDetailFooterCard IsNot Nothing Then
                ModDetailFooterCard.Padding = If(compact, New Thickness(12, 6, 12, 6), New Thickness(12, 8, 12, 8))
            End If
        End Sub

        ''' <summary>The search hit whose detail page is open, even if the list
        ''' selection was cleared on return.</summary>
        Private Function FindModDetailHit() As ModSearchHit
            Dim sel = TryCast(ModList.SelectedItem, ModSearchHit)
            If sel IsNot Nothing AndAlso (String.IsNullOrEmpty(_modDetailFor) OrElse sel.ProjectRef = _modDetailFor) Then Return sel
            If Not String.IsNullOrEmpty(_modDetailFor) Then
                For Each h In _modHits
                    If h IsNot Nothing AndAlso h.ProjectRef = _modDetailFor Then Return h
                Next
            End If
            Return Nothing
        End Function

        ''' <summary>
        ''' The API reply landed: cache it and draw the filter chips and groups.
        ''' An empty list is still a real answer ("no versions"), shown as such.
        ''' </summary>
        Private Sub PopulateModDetailVersions(versions As List(Of ModVersion))
            If versions Is Nothing Then versions = New List(Of ModVersion)()
            _modDetailVersions = versions
            If BtnModDetailRetry IsNot Nothing Then BtnModDetailRetry.Visibility = Visibility.Collapsed
            If versions.Count = 0 Then
                If PanelModFilters IsNot Nothing Then PanelModFilters.Children.Clear()
                PanelModVersionGroups.Children.Clear()
                TxtModStatus.Text = "这个模组没有可列出的版本。"
                TxtModDetailStatus.Text = "这个模组在 Modrinth 上还没有发布版本。"
                PanelModVersionGroups.Children.Add(New TextBlock With {
                    .Text = "没有可列出的版本。",
                    .FontSize = 12,
                    .Margin = New Thickness(4, 8, 0, 8),
                    .Tag = "TextSecondaryBrush"
                })
                Return
            End If
            RenderModDetailVersions()
        End Sub

        ''' <summary>
        ''' Sort Minecraft version labels newest first: release ids (26.4.1, 1.21)
        ''' before snapshots (26w14a) and those before anything unknown.
        '''
        ''' Plain string ordering put "26w14a" above "26.4.1" because 'w' &gt; '.',
        ''' so the detail list opened on an old snapshot instead of the current
        ''' release. Numeric compare fixes that.
        ''' </summary>
        Private Shared Function CompareMinecraftVersionsDescending(a As String, b As String) As Integer
            Dim ra = IsReleaseLike(a)
            Dim rb = IsReleaseLike(b)
            If ra <> rb Then Return If(ra, -1, 1)
            If ra AndAlso rb Then
                Dim pa = a.Split("."c), pb = b.Split("."c)
                Dim n = Math.Min(pa.Length, pb.Length)
                For i = 0 To n - 1
                    Dim na As Long, nb As Long
                    Long.TryParse(pa(i), na)
                    Long.TryParse(pb(i), nb)
                    If na <> nb Then Return nb.CompareTo(na)
                Next
                Return pb.Length.CompareTo(pa.Length)
            End If
            Return String.Compare(b, a, StringComparison.OrdinalIgnoreCase)
        End Function

        Private Shared Function IsReleaseLike(v As String) As Boolean
            If String.IsNullOrEmpty(v) Then Return False
            For Each ch In v
                If (ch >= "0"c AndAlso ch <= "9"c) OrElse ch = "."c Then Continue For
                Return False
            Next
            Return True
        End Function

        ''' <summary>Human count: 1234 -> 1.2K, 1200000 -> 1.2M.</summary>
        Private Shared Function FormatCount(n As Long) As String
            If n >= 1000000 Then Return (n / 1000000.0).ToString("0.0") & "M"
            If n >= 1000 Then Return (n / 1000.0).ToString("0.0") & "K"
            Return n.ToString()
        End Function

        ' The version list shown in the detail drawer, plus the series-filter chip
        ' and the set of groups currently expanded. Kept as fields so the filter
        ' and the group toggles can redraw without refetching Modrinth.
        Private _modDetailVersions As List(Of ModVersion) = Nothing
        Private _modDetailFilter As String = "全部"
        Private ReadOnly _modExpandedGroups As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Private _modDetailBuiltFor As String = ""
        ' Whether the "open the newest group on first load" rule has already run
        ' for this project, so collapsing every group afterwards stays collapsed.
        Private _modAutoOpenDone As Boolean = False
        Private _modFiltersExpanded As Boolean = False

        ''' <summary>
        ''' Split a Minecraft version label into its PCL2-style series: the first
        ''' two numeric components (26.4.1 -&gt; 26.4, 1.21.4 -&gt; 1.21). Snapshots
        ''' (26w14a) and anything unusual go into 快照版.
        ''' </summary>
        Private Shared Function ModSeriesOf(gameVersion As String) As String
            If String.IsNullOrEmpty(gameVersion) Then Return "快照版"
            Dim parts = gameVersion.Split("."c)
            If parts.Length >= 2 AndAlso IsDigits(parts(0)) AndAlso IsDigits(parts(1)) Then
                Return parts(0) & "." & parts(1)
            End If
            Return "快照版"
        End Function

        Private Shared Function IsDigits(s As String) As Boolean
            If String.IsNullOrEmpty(s) Then Return False
            For Each ch In s
                If ch < "0"c OrElse ch > "9"c Then Return False
            Next
            Return True
        End Function

        ''' <summary>
        ''' Rebuild the filter chips and the grouped version list from the cached
        ''' versions, for the currently selected series (全部 by default).
        ''' </summary>
        Private Sub RenderModDetailVersions()
            RenderModFilterChips()
            RenderModVersionGroups()
        End Sub

        Private Sub RenderModFilterChips()
            If PanelModFilters Is Nothing Then Return
            PanelModFilters.Children.Clear()
            Dim versions = _modDetailVersions
            If versions Is Nothing Then Return

            ' Series that actually exist in this project, newest first. Releases
            ' first (numeric compare), then snapshots, matching PCL2's chip rail.
            Dim seriesSet As New List(Of String)()
            Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each v In versions
                Dim sv = SeriesOfVersion(v)
                If seen.Add(sv) Then seriesSet.Add(sv)
            Next
            seriesSet.Sort(Function(a, b) CompareSeriesDescending(a, b))

            Dim chips As New List(Of String) From {"全部"}
            ' Keep the rail compact: the newest series always, plus 快照版 and the
            ' selected series when they would be cut off. Everything else hides
            ' behind "更多…"; 40+ chips would push the version list off-screen.
            Const MaxSeriesChips As Integer = 10
            If seriesSet.Count <= MaxSeriesChips OrElse _modFiltersExpanded Then
                chips.AddRange(seriesSet)
            Else
                Dim shown As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                For i = 0 To MaxSeriesChips - 1
                    chips.Add(seriesSet(i))
                    shown.Add(seriesSet(i))
                Next
                For Each s In seriesSet
                    If (String.Equals(s, "快照版", StringComparison.OrdinalIgnoreCase) OrElse
                        String.Equals(s, _modDetailFilter, StringComparison.OrdinalIgnoreCase)) AndAlso Not shown.Contains(s) Then
                        chips.Add(s)
                    End If
                Next
            End If
            For Each chip In chips
                Dim c = chip
                Dim selected = String.Equals(c, _modDetailFilter, StringComparison.OrdinalIgnoreCase)
                Dim b As New Button With {
                    .Content = c,
                    .Margin = New Thickness(0, 0, 6, 4),
                    .Padding = New Thickness(12, 4, 12, 4),
                    .FontSize = 12,
                    .Style = TryCast(FindResource("PclSegButton"), Style),
                    .Tag = Nothing
                }
                If selected Then
                    b.SetResourceReference(Button.BackgroundProperty, "AccentBrush")
                    b.SetResourceReference(Button.ForegroundProperty, "OnAccentBrush")
                End If
                AddHandler b.Click, Sub(s, ev)
                                        _modDetailFilter = c
                                        _modExpandedGroups.Clear()
                                        _modAutoOpenDone = False
                                        RenderModDetailVersions()
                                    End Sub
                PanelModFilters.Children.Add(b)
            Next
            If seriesSet.Count > MaxSeriesChips Then
                Dim more As New Button With {
                    .Content = If(_modFiltersExpanded, "收起", "更多…"),
                    .Margin = New Thickness(0, 0, 6, 4),
                    .Padding = New Thickness(12, 4, 12, 4),
                    .FontSize = 12,
                    .Style = TryCast(FindResource("PclSegButton"), Style)
                }
                more.SetResourceReference(Button.ForegroundProperty, "AccentBrush")
                AddHandler more.Click, Sub(s, ev)
                                           _modFiltersExpanded = Not _modFiltersExpanded
                                           RenderModFilterChips()
                                       End Sub
                PanelModFilters.Children.Add(more)
            End If
            ApplyDetailDynamicResources(PanelModFilters)
        End Sub

        ''' <summary>
        ''' The series a version belongs to. A release can list several MC
        ''' versions; PCL2's grouped list shows it under its newest series, so
        ''' take the highest one rather than whatever Modrinth put first.
        ''' </summary>
        Private Shared Function SeriesOfVersion(v As ModVersion) As String
            If v Is Nothing OrElse v.GameVersions Is Nothing OrElse v.GameVersions.Count = 0 Then Return "快照版"
            Dim best As String = "快照版"
            For Each gv In v.GameVersions
                Dim s = ModSeriesOf(gv)
                If String.Equals(s, "快照版", StringComparison.OrdinalIgnoreCase) Then Continue For
                If String.Equals(best, "快照版", StringComparison.OrdinalIgnoreCase) OrElse CompareSeriesDescending(s, best) < 0 Then
                    best = s
                End If
            Next
            Return best
        End Function

        ''' <summary>Descending compare for series labels like 26.4 / 1.21 / 快照版.</summary>
        Private Shared Function CompareSeriesDescending(a As String, b As String) As Integer
            Dim aSnap = String.Equals(a, "快照版", StringComparison.OrdinalIgnoreCase)
            Dim bSnap = String.Equals(b, "快照版", StringComparison.OrdinalIgnoreCase)
            If aSnap <> bSnap Then Return If(aSnap, 1, -1)
            If aSnap Then Return 0
            Dim pa = a.Split("."c), pb = b.Split("."c)
            Dim n = Math.Min(pa.Length, pb.Length)
            For i = 0 To n - 1
                Dim na As Long, nb As Long
                Long.TryParse(pa(i), na)
                Long.TryParse(pb(i), nb)
                If na <> nb Then Return nb.CompareTo(na)
            Next
            Return pb.Length.CompareTo(pa.Length)
        End Function

        ''' <summary>
        ''' Rebuild the grouped version list under the panel: one collapsible
        ''' section per Minecraft series in the filter, each holding a PCL2-style
        ''' card per version (title line + filename/downloads/date line).
        ''' </summary>
        Private Sub RenderModVersionGroups()
            If PanelModVersionGroups Is Nothing Then Return
            PanelModVersionGroups.Children.Clear()
            Dim versions = _modDetailVersions
            If versions Is Nothing Then Return

            Dim visible As New List(Of ModVersion)()
            For Each v In versions
                If _modDetailFilter = "全部" OrElse String.Equals(SeriesOfVersion(v), _modDetailFilter, StringComparison.OrdinalIgnoreCase) Then
                    visible.Add(v)
                End If
            Next

            If visible.Count = 0 Then
                PanelModVersionGroups.Children.Add(New TextBlock With {
                    .Text = "这个分类下没有版本。",
                    .FontSize = 12,
                    .Margin = New Thickness(4, 8, 0, 8),
                    .Tag = "TextSecondaryBrush"
                })
                Return
            End If

            ' Group by the exact MC version label (newest first); a version is
            ' listed once, under its newest label, so counts are honest.
            Dim groups As New Dictionary(Of String, List(Of ModVersion))(StringComparer.OrdinalIgnoreCase)
            Dim order As New List(Of String)()
            For Each v In visible
                Dim mc = PrimaryGameVersionOf(v)
                If Not groups.ContainsKey(mc) Then
                    groups(mc) = New List(Of ModVersion)()
                    order.Add(mc)
                End If
                groups(mc).Add(v)
            Next
            order.Sort(Function(a, b) CompareMinecraftVersionsDescending(a, b))

            Dim expandedCount = 0
            For Each mc In order
                Dim label = mc
                Dim items As New StackPanel With {.Visibility = Visibility.Collapsed, .Margin = New Thickness(6, 2, 0, 6)}
                Dim vlist = groups(mc)
                Dim ordered = New List(Of ModVersion)(vlist)
                ordered.Sort(Function(a, b) CompareModVersionsDescending(a, b))
                For Each v In ordered
                    Dim vv = v
                    items.Children.Add(BuildModVersionCard(vv))
                Next

                Dim isOpen = _modExpandedGroups.Contains(label)
                Dim header = BuildModGroupHeader(label, vlist.Count, isOpen, items)
                items.Visibility = If(isOpen, Visibility.Visible, Visibility.Collapsed)
                If isOpen Then expandedCount += 1

                Dim section As New StackPanel With {.Margin = New Thickness(0, 0, 0, 6)}
                section.Children.Add(header)
                section.Children.Add(items)
                PanelModVersionGroups.Children.Add(section)
            Next
            ApplyDetailDynamicResources(PanelModVersionGroups)

            ' First load only: open the newest group so the panel never reads as an
            ' empty list of headers. Later the user can collapse everything.
            If Not _modAutoOpenDone AndAlso expandedCount = 0 AndAlso order.Count > 0 Then
                _modAutoOpenDone = True
                _modExpandedGroups.Add(order(0))
                RenderModVersionGroups()
                Return
            End If
            _modAutoOpenDone = True

            Dim shown = 0
            For Each g In groups.Values : shown += g.Count : Next
            Dim summary = If(_modDetailFilter = "全部",
                "共 " & versions.Count & " 个版本，" & order.Count & " 个 Minecraft 版本分组。",
                "「" & _modDetailFilter & "」系列：" & shown & " 个版本，点组展开。")
            TxtModStatus.Text = summary
            ' The footer status must stop saying "正在读取…" once the reply has
            ' rendered. When a version is already picked, keep its compatibility
            ' message (e.g. "不支持 26.3 / Fabric") instead of overwriting it.
            If _modPickedVersion Is Nothing Then SetModDetailStatus(summary & " 点选一个版本后安装。")
        End Sub

        ''' <summary>A collapsible group header with a PCL2-style chevron.</summary>
        Private Function BuildModGroupHeader(mc As String, count As Integer, isOpen As Boolean,
                                             items As StackPanel) As Button
            Dim header As New Button With {
                .Style = TryCast(FindResource("PclLoaderRow"), Style),
                .Margin = New Thickness(0, 0, 0, 0),
                .Height = 40
            }
            Dim grid As New Grid()
            grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})
            grid.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})

            Dim text As New TextBlock With {
                .Text = mc & "（" & count & " 个版本）",
                .FontSize = 14,
                .FontWeight = FontWeights.Bold,
                .VerticalAlignment = VerticalAlignment.Center,
                .Tag = "TextPrimaryBrush"
            }
            Grid.SetColumn(text, 0)
            grid.Children.Add(text)

            Dim chev As New TextBlock With {
                .Text = If(isOpen, "⌃", "⌄"),
                .FontSize = 14,
                .Margin = New Thickness(10, 0, 0, 0),
                .VerticalAlignment = VerticalAlignment.Center,
                .Tag = "TextSecondaryBrush"
            }
            Grid.SetColumn(chev, 1)
            grid.Children.Add(chev)
            header.Content = grid

            AddHandler header.Click, Sub(s, ev)
                                         If _modExpandedGroups.Contains(mc) Then
                                             _modExpandedGroups.Remove(mc)
                                         Else
                                             _modExpandedGroups.Add(mc)
                                         End If
                                         RenderModVersionGroups()
                                     End Sub
            Return header
        End Function

        ''' <summary>The newest release Minecraft version label a mod version targets.</summary>
        ''' <remarks>
        ''' Snapshot-ish labels (26.4-snapshot-8, 18w50a, 26.4.1-rc-1) are not good
        ''' group headers: Fabric API alone targets dozens of them, and the list
        ''' exploded into 377 groups. PCL2 keeps the release labels in 全部 and puts
        ''' everything else under the 快照版 chip, so do the same here.
        ''' </remarks>
        Private Shared Function PrimaryGameVersionOf(v As ModVersion) As String
            If v Is Nothing OrElse v.GameVersions Is Nothing OrElse v.GameVersions.Count = 0 Then Return "快照版"
            Dim best As String = ""
            For Each gv In v.GameVersions
                If Not IsReleaseLike(gv) Then Continue For
                If best.Length = 0 OrElse CompareMinecraftVersionsDescending(gv, best) < 0 Then best = gv
            Next
            Return If(best.Length = 0, "快照版", best)
        End Function

        Private Shared Function CompareModVersionsDescending(a As ModVersion, b As ModVersion) As Integer
            Dim da = If(a Is Nothing, "", If(a.DatePublished, ""))
            Dim db = If(b Is Nothing, "", If(b.DatePublished, ""))
            Dim c = String.Compare(db, da, StringComparison.OrdinalIgnoreCase)
            If c <> 0 Then Return c
            Return String.Compare(If(b Is Nothing, "", b.VersionNumber), If(a Is Nothing, "", a.VersionNumber), StringComparison.OrdinalIgnoreCase)
        End Function

        ''' <summary>
        ''' One PCL2-style version card: the version number in bold, a type tag,
        ''' then the filename / download count / release date line.
        ''' </summary>
        Private Function BuildModVersionCard(v As ModVersion) As Button
            Dim selected As Boolean = _modPickedVersion IsNot Nothing AndAlso
                                      String.Equals(If(_modPickedVersion.Id, ""), If(v.Id, ""), StringComparison.OrdinalIgnoreCase) AndAlso
                                      If(_modPickedVersion.Id, "").Length > 0
            Dim btn As New Button With {
                .Style = TryCast(FindResource("PclLoaderRow"), Style),
                .Margin = New Thickness(0, 0, 0, 4),
                .Padding = New Thickness(0),
                .CommandParameter = v,
                .Tag = If(selected, "on", Nothing)
            }
            Dim row As New Grid()
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = GridLength.Auto})
            row.ColumnDefinitions.Add(New ColumnDefinition With {.Width = New GridLength(1, GridUnitType.Star)})

            ' PCL2 shows a small "R" badge for release builds and a different one
            ' for betas. Use a tinted square tile with the initial (the project
            ' icon is not in the version payload).
            Dim badge As New Border With {
                .Width = 30, .Height = 30,
                .CornerRadius = New CornerRadius(6),
                .Margin = New Thickness(0, 0, 10, 0),
                .VerticalAlignment = VerticalAlignment.Center,
                .Background = TryCast(FindResource("AccentPaleBrush"), System.Windows.Media.Brush),
                .Tag = "AccentPaleBrush"
            }
            Dim initial As New TextBlock With {
                .Text = If(String.IsNullOrEmpty(v.VersionType), "?", v.VersionType.Substring(0, 1).ToUpperInvariant()),
                .FontSize = 14,
                .FontWeight = FontWeights.Bold,
                .HorizontalAlignment = HorizontalAlignment.Center,
                .VerticalAlignment = VerticalAlignment.Center,
                .Tag = "AccentBrush"
            }
            badge.Child = initial
            Grid.SetColumn(badge, 0)
            row.Children.Add(badge)

            Dim texts As New StackPanel With {.VerticalAlignment = VerticalAlignment.Center}
            Dim titleLine As New StackPanel With {.Orientation = Orientation.Horizontal}
            titleLine.Children.Add(New TextBlock With {
                .Text = "[" & PrimaryGameVersionOf(v) & "]",
                .FontSize = 13,
                .FontWeight = FontWeights.Bold,
                .Tag = "TextPrimaryBrush"
            })
            titleLine.Children.Add(New TextBlock With {
                .Text = " " & If(_modDetailTitle, "") & " " & v.VersionNumber,
                .FontSize = 13,
                .FontWeight = FontWeights.Bold,
                .Tag = "TextPrimaryBrush"
            })
            texts.Children.Add(titleLine)

            Dim primaryFile = v.PrimaryFile()
            Dim filename = If(primaryFile Is Nothing, "", If(primaryFile.Filename, ""))
            Dim subParts As New List(Of String)()
            If Not String.IsNullOrEmpty(filename) Then subParts.Add(filename)
            subParts.Add("下载 " & FormatCount(v.Downloads))
            Dim dateText = FormatPublishedDate(v.DatePublished)
            If dateText <> "" Then subParts.Add("更新于 " & dateText)
            texts.Children.Add(New TextBlock With {
                .Text = String.Join(" · ", subParts),
                .FontSize = 11,
                .Margin = New Thickness(0, 3, 0, 0),
                .TextTrimming = TextTrimming.CharacterEllipsis,
                .Tag = "TextMutedBrush"
            })
            Grid.SetColumn(texts, 1)
            row.Children.Add(texts)
            btn.Content = row
            Dim vv = v
            AddHandler btn.Click, Sub(s, ev) ChooseModVersion(vv)
            Return btn
        End Function

        ''' <summary>Repaint version cards after the selection changes.</summary>
        Private Sub UpdateModVersionSelectionStyles()
            If PanelModVersionGroups Is Nothing Then Return
            For Each sectionObj In PanelModVersionGroups.Children
                Dim section = TryCast(sectionObj, StackPanel)
                If section Is Nothing Then Continue For
                For Each childObj In section.Children
                    Dim child = TryCast(childObj, StackPanel)
                    If child Is Nothing Then Continue For
                    For Each btnObj In child.Children
                        Dim b = TryCast(btnObj, Button)
                        If b Is Nothing Then Continue For
                        Dim v = TryCast(b.CommandParameter, ModVersion)
                        If v Is Nothing Then Continue For
                        Dim selected As Boolean = _modPickedVersion IsNot Nothing AndAlso
                                                  String.Equals(If(_modPickedVersion.Id, ""), If(v.Id, ""), StringComparison.OrdinalIgnoreCase) AndAlso
                                                  If(_modPickedVersion.Id, "").Length > 0
                        b.Tag = If(selected, "on", Nothing)
                    Next
                Next
            Next
        End Sub

        ''' <summary>ISO timestamp to 2026-12-22; empty when unparseable.</summary>
        Private Shared Function FormatPublishedDate(iso As String) As String
            If String.IsNullOrWhiteSpace(iso) Then Return ""
            Dim dt As DateTime
            If DateTime.TryParse(iso, Globalization.CultureInfo.InvariantCulture,
                                 Globalization.DateTimeStyles.AdjustToUniversal Or Globalization.DateTimeStyles.AssumeUniversal, dt) Then
                Return dt.ToString("yyyy-MM-dd")
            End If
            Return ""
        End Function

        ''' <summary>A version row in the detail panel was clicked: remember it.</summary>
        Private Sub ChooseModVersion(v As ModVersion)
            If v Is Nothing Then Return
            _modPickedVersion = v
            ' Keep the legacy combo in step: it is what the browse grid shows once
            ' the user goes back, and it used to keep showing a stale selection.
            ModVersionCombo.ItemsSource = New List(Of ModVersion) From {v}
            ModVersionCombo.SelectedIndex = 0
            TxtModDetailHint.Text = "已选版本：" & v.VersionNumber
            UpdateModVersionSelectionStyles()
            UpdateModDetailTarget()
            SetModDetailStatus(DescribeSelectedVersionCompatibility())
            TxtModStatus.Text = "已选择 " & v.VersionNumber & "，点「安装到实例」安装。"
        End Sub

        ''' <summary>Whether a specific published version targets the instance's
        ''' Minecraft version and loader. Mirrors ModInstaller.IsCompatible so the
        ''' UI can warn before starting a download that would be refused.</summary>
        Private Shared Function IsModVersionCompatible(v As ModVersion, inst As GameInstance) As Boolean
            If v Is Nothing OrElse inst Is Nothing Then Return False
            Dim mc = MinecraftVersionOf(inst)
            If Not String.IsNullOrWhiteSpace(mc) Then
                Dim mcOk = False
                For Each gv In v.GameVersions
                    If String.Equals(gv, mc.Trim(), StringComparison.OrdinalIgnoreCase) Then mcOk = True : Exit For
                Next
                If Not mcOk Then Return False
            End If
            Dim slug = ModrinthClient.LoaderSlug(inst.Loader.ToString().ToLowerInvariant())
            If slug <> "" Then
                Dim loaderOk = False
                For Each l In v.Loaders
                    If String.Equals(l, slug, StringComparison.OrdinalIgnoreCase) Then loaderOk = True : Exit For
                Next
                If Not loaderOk Then Return False
            End If
            Return True
        End Function

        Private Function DescribeSelectedVersionCompatibility() As String
            Dim inst = CurrentInstance()
            Dim v = _modPickedVersion
            If v Is Nothing Then Return ""
            If inst Is Nothing Then Return "已选版本：" & v.VersionNumber & "。还没有选中实例，暂无可用目标。"
            If Not inst.HasLoader() Then Return "已选版本：" & v.VersionNumber & "。当前实例是原版，不能安装模组。"
            If IsModVersionCompatible(v, inst) Then
                Return "已选版本：" & v.VersionNumber & "，适用于 " & MinecraftVersionOf(inst) & " / " & inst.Loader.ToString() & "。"
            End If
            Return "已选版本：" & v.VersionNumber & "，但它不支持 " & MinecraftVersionOf(inst) & " / " & inst.Loader.ToString() & "，换一个版本或换目标实例。"
        End Function

        Private Sub SetModDetailStatus(text As String)
            If TxtModDetailStatus Is Nothing Then Return
            text = If(text, "")
            TxtModDetailStatus.Text = text
            TxtModDetailStatus.Visibility = If(text.Length = 0, Visibility.Collapsed, Visibility.Visible)
        End Sub

        ''' <summary>
        ''' Runtime-built TextBlocks (filter chips, group headers, version cards)
        ''' used FindResource once at construction, so switching light/dark left
        ''' them in the old palette's ink (dark text on a dark background). Tag
        ''' carries the palette key; SetResourceReference makes the brush follow
        ''' later theme swaps like XAML does.
        ''' </summary>
        Private Shared Sub ApplyDetailDynamicResources(root As DependencyObject)
            ApplyDetailDynamicResourcesCore(root, New HashSet(Of DependencyObject))
        End Sub

        ''' <remarks>
        ''' Walks the logical tree too: a Button's Content (the Grid holding a
        ''' version card's TextBlocks) is not a visual child until the template
        ''' has been applied, which is later than this call.
        ''' </remarks>
        Private Shared Sub ApplyDetailDynamicResourcesCore(root As DependencyObject, visited As HashSet(Of DependencyObject))
            If root Is Nothing OrElse visited.Contains(root) Then Return
            visited.Add(root)
            Dim tb = TryCast(root, TextBlock)
            If tb IsNot Nothing Then
                Dim key = TryCast(tb.Tag, String)
                If Not String.IsNullOrEmpty(key) AndAlso key.EndsWith("Brush", StringComparison.Ordinal) Then
                    tb.SetResourceReference(TextBlock.ForegroundProperty, key)
                End If
            End If
            Dim bd = TryCast(root, Border)
            If bd IsNot Nothing Then
                Dim key = TryCast(bd.Tag, String)
                If Not String.IsNullOrEmpty(key) AndAlso key.EndsWith("Brush", StringComparison.Ordinal) Then
                    bd.SetResourceReference(Border.BackgroundProperty, key)
                End If
            End If
            If TypeOf root Is System.Windows.Media.Visual OrElse TypeOf root Is System.Windows.Media.Media3D.Visual3D Then
                Dim n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root)
                For i = 0 To n - 1
                    ApplyDetailDynamicResourcesCore(System.Windows.Media.VisualTreeHelper.GetChild(root, i), visited)
                Next
            End If
            For Each child In LogicalTreeHelper.GetChildren(root)
                Dim dep = TryCast(child, DependencyObject)
                If dep IsNot Nothing Then ApplyDetailDynamicResourcesCore(dep, visited)
            Next
        End Sub

        ''' <summary>Footer of the detail drawer: target instance + install button state.</summary>
        Private Sub UpdateModDetailTarget()
            If TxtModDetailTarget Is Nothing Then Return
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtModDetailTarget.Text = "还没有选中实例：请先回「启动」页选一个带加载器的版本。"
            ElseIf Not inst.HasLoader() Then
                TxtModDetailTarget.Text = "目标实例「" & inst.DisplayName & "」是原版，装不了模组：请先装 Forge / Fabric 等加载器。"
            Else
                Dim selectedText = If(_modPickedVersion Is Nothing, "尚未选择版本", "已选 " & _modPickedVersion.VersionNumber)
                TxtModDetailTarget.Text = "目标实例：" & inst.DisplayName & "  ·  " & MinecraftVersionOf(inst) & " / " & inst.Loader.ToString() & "  ·  " & selectedText
            End If
            If BtnModDetailInstall IsNot Nothing Then
                BtnModDetailInstall.IsEnabled = inst IsNot Nothing AndAlso inst.HasLoader() AndAlso Not _busy
            End If
        End Sub

        Private Sub OnModDetailInstallClick(sender As Object, e As RoutedEventArgs)
            OnModInstallClick(sender, e)
        End Sub

        Private Sub OnModDetailBackClick(sender As Object, e As RoutedEventArgs)
            PanelModDetail.Visibility = Visibility.Collapsed
            If ModBrowseGrid IsNot Nothing Then
                ModBrowseGrid.Visibility = Visibility.Visible
                Motion.AnimateIn(ModBrowseGrid, 0, 8, 160)
            End If
            ' The detail page is full-page: bring the search form and counters back.
            If ModSearchHeader IsNot Nothing Then ModSearchHeader.Visibility = Visibility.Visible
            ModList.SelectedItem = Nothing
            ' The picked version belonged to the mod that was just open; a fresh
            ' detail must never inherit it (it would install the wrong jar).
            _modPickedVersion = Nothing
            _modDetailVersions = Nothing
            _modDetailFor = ""
            _modDetailTitle = ""
            _modExpandedGroups.Clear()
            _modAutoOpenDone = False
            _modFiltersExpanded = False
            ModVersionCombo.ItemsSource = Nothing
            SetModDetailStatus("")
            ' The header status is what the list shows, so restore its list text
            ' instead of leaving "已选择…点安装" (which refers to hidden controls).
            If _modHits.Count > 0 Then
                Dim mode = If(_modShowingPopular, "按下载量降序", "按相关度")
                TxtModStatus.Text = mode & " · 共 " & _modTotal & " 个结果，已显示 " & _modHits.Count & " 个。"
            ElseIf String.IsNullOrWhiteSpace(TxtModStatus.Text) OrElse TxtModStatus.Text.StartsWith("已选择") Then
                TxtModStatus.Text = ""
            End If
        End Sub

        Private Sub OnModDetailOpenModrinthClick(sender As Object, e As RoutedEventArgs)
            Dim hit = FindModDetailHit()
            If hit Is Nothing OrElse String.IsNullOrEmpty(hit.ProjectRef) Then Return
            Dim url = "https://modrinth.com/mod/" & hit.ProjectRef
            Try
                OpenUrlInBrowser(url)
            Catch ex As Exception
                TxtModDetailHint.Text = "无法打开浏览器：" & ex.Message
            End Try
        End Sub

        Private Sub OnModDetailCopyClick(sender As Object, e As RoutedEventArgs)
            Dim hit = FindModDetailHit()
            If hit Is Nothing Then Return
            Try
                Clipboard.SetText(hit.Title)
                TxtModDetailHint.Text = "已复制名称。"
            Catch ex As Exception
                TxtModDetailHint.Text = "复制失败：" & ex.Message
            End Try
        End Sub

        Private Sub OnModInstallClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = CurrentInstance()
            Dim hit = FindModDetailHit()
            If hit Is Nothing Then hit = TryCast(ModList.SelectedItem, ModSearchHit)
            Dim detailOpen = PanelModDetail IsNot Nothing AndAlso PanelModDetail.Visibility = Visibility.Visible
            If hit Is Nothing Then
                SetModDetailStatus("请先选择一个模组。")
                TxtModStatus.Text = "请先选择一个模组。"
                Return
            End If
            If inst Is Nothing Then
                SetModDetailStatus("还没有选中实例：请先回「启动」页选一个带加载器的版本。")
                Return
            End If
            If Not inst.HasLoader() Then
                SetModDetailStatus("目标实例「" & inst.DisplayName & "」是原版，装不了模组：请先装 Forge / Fabric 等加载器。")
                TxtModStatus.Text = "该实例是原版，装不了模组。"
                Return
            End If

            Dim ver = _modPickedVersion
            If ver Is Nothing Then
                ' Installing a version the user never picked used to fall back to
                ' the newest compatible build. PCL2 installs exactly the clicked
                ' row; so does Lodestone now.
                SetModDetailStatus("请先在版本列表里点选一个版本，再点「安装到实例」。")
                TxtModStatus.Text = "请先在版本列表里点选一个版本。"
                Return
            End If
            Dim mc = MinecraftVersionOf(inst)
            Dim loaderName = inst.Loader.ToString().ToLowerInvariant()
            If Not IsModVersionCompatible(ver, inst) Then
                ' ModInstaller refuses mismatched explicit versions; explain it
                ' here instead of starting a task whose only outcome is failure.
                SetModDetailStatus("已选版本 " & ver.VersionNumber & " 不支持目标实例的 " & mc & " / " & inst.Loader.ToString() &
                                   "，请换一个适用于该实例的版本。")
                TxtModStatus.Text = "所选版本不适用于当前实例。"
                Return
            End If
            Dim versionId = If(ver Is Nothing, "", If(ver.Id, ""))
            If String.IsNullOrEmpty(versionId) Then
                SetModDetailStatus("所选版本缺少 Modrinth 版本 ID，无法确定要安装的文件。请重新选择版本。")
                Return
            End If
            Dim modsDir = inst.ModsDir
            Dim slug = hit.ProjectRef
            Dim title = hit.Title

            BeginWork()
            BtnModInstall.IsEnabled = False
            If BtnModDetailInstall IsNot Nothing Then BtnModDetailInstall.IsEnabled = False
            TxtModStatus.Text = "正在安装 " & title & "…"
            If detailOpen Then SetModDetailStatus("正在解析 " & title & " " & ver.VersionNumber & " 及其必需依赖…")
            AppendDownloadLog("[模组] 安装 " & slug & " -> " & modsDir)

            Task.Run(Sub()
                         Try
                             Dim installer As New ModInstaller()
                             Dim r = installer.Install(slug, modsDir, mc, loaderName,
                                                       CancellationToken.None, versionId,
                                                       Sub(p, msg)
                                                           RunOnUi(Sub()
                                                                       TxtModStatus.Text = msg
                                                                       If detailOpen Then SetModDetailStatus("正在安装 " & ver.VersionNumber & "：" & msg)
                                                                   End Sub)
                                                       End Sub)
                             If r Is Nothing Then
                                 RunOnUi(Sub()
                                             TxtModStatus.Text = "安装没有返回结果。"
                                             If detailOpen Then SetModDetailStatus("安装没有返回结果。")
                                         End Sub)
                                 Return
                             End If

                             RunOnUi(Sub()
                                         Dim outcome = If(String.IsNullOrEmpty(r.Message), If(r.Success, "安装完成。", "没有可安装的文件。"), r.Message)
                                         TxtModStatus.Text = outcome
                                         If detailOpen Then
                                             SetModDetailStatus(outcome & If(r.Success, "  文件位置：" & r.ModsDir, ""))
                                         End If
                                     End Sub)
                             For Each i In r.Items
                                 AppendDownloadLog("  " & i.Filename & "  下载=" & i.Downloaded &
                                                   " 跳过=" & i.Skipped &
                                                   If(String.IsNullOrEmpty(i.ErrorMessage), "", "  错误=" & i.ErrorMessage))
                             Next
                             For Each issue In r.Issues
                                 AppendDownloadLog("  [依赖] " & issue.ProjectRef & "：" & issue.Reason)
                             Next
                         Catch ex As Exception
                             RunOnUi(Sub()
                                         TxtModStatus.Text = "安装出错：" & ex.Message
                                         If detailOpen Then SetModDetailStatus("安装出错：" & ex.Message)
                                     End Sub)
                             AppendDownloadLog("[模组] 异常：" & ex.ToString())
                         Finally
                             RunOnUi(Sub()
                                         ' BtnModInstall is the hidden legacy button; keep it
                                         ' in step with the same rule as the detail CTA.
                                         BtnModInstall.IsEnabled = False
                                         If BtnModDetailInstall IsNot Nothing Then
                                             ' respect the target: original instance still cannot take mods
                                             UpdateModDetailTarget()
                                         End If
                                     End Sub)
                             EndWork()
                         End Try
                     End Sub)
        End Sub
        ' ------------------------------------------------------------------
        ' download page: modpacks
        ' ------------------------------------------------------------------

        Private Sub OnPackBrowseClick(sender As Object, e As RoutedEventArgs)
            Dim dlg As New OpenFileDialog()
            dlg.Title = "选择整合包"
            dlg.Filter = "整合包 (*.mrpack;*.zip)|*.mrpack;*.zip|所有文件 (*.*)|*.*"
            If dlg.ShowDialog() <> True Then Return
            LoadPackPlan(dlg.FileName)
        End Sub

        Private Sub LoadPackPlan(path As String)
            Try
                Dim reader As New ModpackReader()
                Dim plan = reader.Read(path, CancellationToken.None)
                _packPlan = plan
                _packPlanPath = path
                TxtPackPath.Text = path

                If plan Is Nothing Then
                    TxtPackInfo.Text = "无法识别这个文件。"
                    Return
                End If

                Dim loaderText = If(String.IsNullOrWhiteSpace(plan.Loader), "原版", plan.Loader)
                TxtPackInfo.Text = plan.Name & "  " & plan.Version & _
                                   Convert.ToChar(13) & Convert.ToChar(10) &
                                   "MC " & plan.MinecraftVersion & " · " & loaderText & " " & plan.LoaderVersion & _
                                   " · " & plan.Format.ToString() & " · " & plan.FileCount & " 个文件"
                If plan.Warnings IsNot Nothing AndAlso plan.Warnings.Count > 0 Then
                    TxtPackInfo.Text &= Convert.ToChar(13) & Convert.ToChar(10) & "注意：" & plan.Warnings(0)
                End If
                TxtPackStatus.Text = "已就绪，未安装。"
                AppendDownloadLog("[整合包] 识别 " & plan.Format.ToString() & "：" & plan.Name & " " & plan.Version)
            Catch ex As Exception
                _packPlan = Nothing
                TxtPackInfo.Text = "读取失败：" & ex.Message
                AppendDownloadLog("[整合包] 读取异常：" & ex.ToString())
            End Try
        End Sub

        Private Sub OnPackInstallClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            If _packPlan Is Nothing Then
                TxtPackStatus.Text = "请先选择一个整合包文件。"
                Return
            End If

            CaptureSettingsFromUi()
            If Not RequireWritableGameRoot() Then Return
            Dim plan = _packPlan
            Dim root = _config.GameRoot
            Dim mc = If(plan.MinecraftVersion, "").Trim()
            Dim loaderKind = ParseLoaderKind(plan.Loader)
            Dim loaderVersion = If(plan.LoaderVersion, "").Trim()

            If String.IsNullOrWhiteSpace(mc) Then
                TxtPackStatus.Text = "整合包没有写明 Minecraft 版本，无法建立可启动的版本条目。"
                Return
            End If

            BeginWork()
            BtnPackInstall.IsEnabled = False
            TxtPackStatus.Text = "正在安装整合包…"
            AppendDownloadLog("[整合包] 开始安装到 " & root)

            Task.Run(Sub()
                         Try
                             Dim installer As New ModpackInstaller()
                             Dim r = installer.Install(plan, root, CancellationToken.None,
                                                       Sub(p, msg)
                                                           RunOnUi(Sub() TxtPackStatus.Text = msg)
                                                       End Sub)
                             If r Is Nothing OrElse Not r.Success Then
                                 Dim why = If(r Is Nothing, "未知原因", r.Message)
                                 RunOnUi(Sub() TxtPackStatus.Text = "整合包文件处理失败：" & why)
                                 AppendDownloadLog("[整合包] 失败：" & why)
                                 Return
                             End If

                             AppendDownloadLog("[整合包] 文件完成：" & r.FilesWritten & " 个，" & r.BytesWritten & " 字节")
                             For Each f In r.FailedItems
                                 AppendDownloadLog("  [失败] " & f)
                             Next
                             For Each b In r.BlockedMods
                                 AppendDownloadLog("  [需手动] " & b.Name & "：" & b.Reason)
                             Next

                             ' The pack installer only unpacks files. Without a
                             ' versions/<id>/<id>.json there is nothing to launch,
                             ' so the parent vanilla and the loader are installed
                             ' here and the instance then shows up in the list.
                             Dim layout As New GameLayout(root)
                             RunOnUi(Sub() TxtPackStatus.Text = "准备可启动版本 " & mc & "…")
                             If Not EnsureVanillaInstalled(layout, mc, CancellationToken.None,
                                                           Sub(p, msg) RunOnUi(Sub() TxtPackStatus.Text = msg)) Then
                                 Return
                             End If

                             Dim finalName = mc
                             If loaderKind <> LoaderKind.Vanilla AndAlso loaderVersion <> "" Then
                                 RunOnUi(Sub() TxtPackStatus.Text = "安装加载器 " & loaderKind.ToString() & " " & loaderVersion & "…")
                                 Dim li As New LoaderInstaller(layout)
                                 Dim build As New LoaderBuild With {
                                     .Kind = loaderKind,
                                     .MinecraftVersion = mc,
                                     .LoaderVersion = loaderVersion
                                 }
                                 Dim lr = li.Install(build, CancellationToken.None,
                                                     Sub(p, msg) RunOnUi(Sub() TxtPackStatus.Text = msg))
                                 If lr Is Nothing OrElse Not lr.Success Then
                                     RunOnUi(Sub() TxtPackStatus.Text = "整合包已解开，但加载器安装失败：" &
                                                                        If(lr Is Nothing, "未知原因", lr.Message))
                                     AppendDownloadLog("[整合包] 加载器失败：" & If(lr Is Nothing, "", lr.Message))
                                     Return
                                 End If
                                 finalName = If(String.IsNullOrEmpty(lr.VersionId), mc, lr.VersionId)
                             End If

                             RunOnUi(Sub()
                                         ScanInstances()
                                         Dim found = _instances.Find(Function(x) String.Equals(x.Name, finalName, StringComparison.OrdinalIgnoreCase))
                                         If found IsNot Nothing Then InstanceList.SelectedItem = found
                                         TxtPackStatus.Text = "整合包安装完成：" & plan.Name & "（版本 " & finalName & "）"
                                     End Sub)
                             AppendDownloadLog("[整合包] 完成，版本条目 " & finalName)
                         Catch ex As Exception
                             RunOnUi(Sub() TxtPackStatus.Text = "整合包安装出错：" & ex.Message)
                             AppendDownloadLog("[整合包] 异常：" & ex.ToString())
                         Finally
                             RunOnUi(Sub() BtnPackInstall.IsEnabled = True)
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        ' ------------------------------------------------------------------
        ' modpack export
        ' ------------------------------------------------------------------

        ''' <summary>Tracks what RefreshExportSource last wrote, so a user edit is distinguishable.</summary>
        Private _lastExportName As String = ""

        ''' <summary>
        ''' Pre-fills the export fields from the selected instance. Called from the
        ''' same place that refreshes every other per-instance label, so switching
        ''' instances never leaves a stale name in the box.
        ''' </summary>
        Private Sub RefreshExportSource()
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtExportSource.Text = "先到左侧选择一个实例。"
                BtnExportPack.IsEnabled = False
                Return
            End If

            BtnExportPack.IsEnabled = Not _busy
            If String.IsNullOrWhiteSpace(TxtExportName.Text) OrElse
               String.Equals(TxtExportName.Text, _lastExportName, StringComparison.Ordinal) Then
                Dim suggested = If(inst.DisplayName, inst.Name)
                TxtExportName.Text = suggested
                _lastExportName = suggested
            End If

            Dim loaderText = If(inst.HasLoader(), inst.Loader.ToString(), "原版")
            TxtExportSource.Text = "当前实例：" & inst.DisplayName & "（" & inst.VersionId &
                                   " · " & loaderText & "）"
        End Sub

        Private Sub OnExportPackClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtExportStatus.Text = "先到左侧选择一个实例。"
                Return
            End If

            ' A pack with no version id cannot be installed by anyone, so say so
            ' before asking where to save it.
            If String.IsNullOrWhiteSpace(inst.VersionId) Then
                TxtExportStatus.Text = "无法确定这个实例的 Minecraft 版本，不能导出。"
                Return
            End If

            Dim suggested = If(String.IsNullOrWhiteSpace(TxtExportName.Text), inst.Name, TxtExportName.Text.Trim())
            Dim safeName = suggested
            For Each bad In Path.GetInvalidFileNameChars()
                safeName = safeName.Replace(bad, "_"c)
            Next
            If String.IsNullOrWhiteSpace(safeName) Then safeName = "modpack"

            Dim dlg As New Microsoft.Win32.SaveFileDialog() With {
                .Title = "导出整合包",
                .Filter = "Modrinth 整合包 (*.mrpack)|*.mrpack",
                .DefaultExt = ".mrpack",
                .FileName = safeName & ".mrpack"
            }
            If dlg.ShowDialog() <> True Then Return
            If String.IsNullOrWhiteSpace(dlg.FileName) Then Return

            Dim options As New ModpackExportOptions With {
                .Name = If(String.IsNullOrWhiteSpace(TxtExportName.Text), inst.Name, TxtExportName.Text.Trim()),
                .Version = If(String.IsNullOrWhiteSpace(TxtExportVersion.Text), "1.0", TxtExportVersion.Text.Trim()),
                .Mode = If(ChkExportBundle.IsChecked = True, ModpackExportMode.Bundle, ModpackExportMode.Link),
                .IncludeSaves = ChkExportSaves.IsChecked = True
            }
            Dim outPath = dlg.FileName

            BeginWork()
            BtnExportPack.IsEnabled = False
            TxtExportStatus.Text = "正在准备导出…"
            AppendDownloadLog("[导出] 目标 " & outPath & "（" & options.Mode.ToString() & "）")

            Task.Run(Sub()
                         Try
                             Dim layout As New GameLayout(_config.GameRoot)
                             Dim exporter As New ModpackExporter(layout)
                             Dim rep = exporter.Export(inst, options, outPath, CancellationToken.None,
                                 Sub(pct, msg) RunOnUi(Sub() TxtExportStatus.Text = msg))

                             If Not rep.Success Then
                                 RunOnUi(Sub() TxtExportStatus.Text = rep.Message)
                                 AppendDownloadLog("[导出] 失败：" & rep.Message)
                                 Return
                             End If

                             RunOnUi(Sub()
                                         TxtExportStatus.Text = rep.Message & "（" & FormatSize(rep.BytesWritten) & "）"
                                     End Sub)
                             AppendDownloadLog("[导出] 完成：" & rep.Message)
                             AppendDownloadLog("  链接 " & rep.LinkedMods & " 个，打包 " & rep.BundledMods &
                                               " 个，overrides " & rep.OverrideFiles & " 个文件")

                             ' Every mod that fell back to bundling has a reason worth
                             ' surfacing: "linked 0, bundled 12" otherwise reads like a
                             ' bug rather than a network limit.
                             For Each m In rep.Mods
                                 If m.Bundled AndAlso Not String.IsNullOrEmpty(m.Note) Then
                                     AppendDownloadLog("  [打包] " & m.FileName & "：" & m.Note)
                                 End If
                             Next
                             For Each w In rep.Warnings
                                 AppendDownloadLog("  [提示] " & w)
                             Next

                         Catch ex As Exception
                             RunOnUi(Sub() TxtExportStatus.Text = "导出出错：" & ex.Message)
                             AppendDownloadLog("[导出] 异常：" & ex.ToString())
                         Finally
                             RunOnUi(Sub()
                                         BtnExportPack.IsEnabled = True
                                     End Sub)
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        Private Shared Function FormatSize(bytes As Long) As String
            If bytes < 1024 Then Return bytes & " B"
            If bytes < 1024 * 1024 Then Return (bytes / 1024.0).ToString("0.0") & " KB"
            Return (bytes / (1024.0 * 1024.0)).ToString("0.00") & " MB"
        End Function

        ' ------------------------------------------------------------------
        ' download page: loaders
        ' ------------------------------------------------------------------

        ' ------------------------------------------------------------------
        ' download page: loader panel (PCL2 linked rows)
        ' ------------------------------------------------------------------

        ' Which loader row is currently expanded, and the build the user picked
        ' for it. Nothing is installed until 开始下载 is pressed.
        Private _loaderRowKind As LoaderKind = LoaderKind.Vanilla
        Private _loaderPickedBuild As LoaderBuild = Nothing
        ' Queries the user explicitly starts. Used only by the legacy
        ' "查询加载器" entry point; the merged download page no longer needs it.
        Private _loaderQueryToken As Integer = 0

        ' Per-loader cache for the currently picked Minecraft version.
        ' PCL2 fetches every loader's list as soon as a version is chosen, so the
        ' six rows show counts ("N 个版本可选") without the user clicking each.
        Private ReadOnly _loaderBuilds As New Dictionary(Of LoaderKind, List(Of LoaderBuild))()
        Private ReadOnly _loaderErrors As New Dictionary(Of LoaderKind, String)()
        Private ReadOnly _loaderFetching As New HashSet(Of LoaderKind)()
        Private _loaderFetchedFor As String = ""

        ''' <summary>
        ''' Fetch all six loader build lists for the picked Minecraft version in
        ''' parallel. Runs once per selected version; each reply updates only its
        ''' own row, so a slow source cannot block or overwrite the others.
        ''' </summary>
        Private Sub FetchAllLoaderBuilds(mc As String)
            If String.IsNullOrEmpty(mc) Then Return
            _loaderFetchedFor = mc
            For Each k In {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric,
                           LoaderKind.Quilt, LoaderKind.OptiFine, LoaderKind.LiteLoader}
                _loaderBuilds.Remove(k)
                _loaderErrors.Remove(k)
                _loaderFetching.Remove(k)
                SetLoaderState(k, "获取中……")
            Next
            Dim layout As New GameLayout(_config.GameRoot)
            For Each kind In {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric,
                              LoaderKind.Quilt, LoaderKind.OptiFine, LoaderKind.LiteLoader}
                FetchOneLoaderBuilds(kind, mc, layout)
            Next
        End Sub

        ''' <summary>
        ''' Query one loader's builds for one Minecraft version and store/display
        ''' the result. Called six times in parallel by FetchAllLoaderBuilds and
        ''' also when a row is clicked before its automatic reply has arrived.
        ''' Marked fetching synchronously so two clicks cannot launch two requests.
        ''' </summary>
        Private Sub FetchOneLoaderBuilds(kind As LoaderKind, mc As String, layout As GameLayout)
            If _loaderFetching.Contains(kind) Then Return
            _loaderFetching.Add(kind)
            SetLoaderState(kind, "获取中……")
            Dim k = kind
            Task.Run(Sub()
                         Dim builds As List(Of LoaderBuild) = Nothing
                         Dim failure As String = Nothing
                         Try
                             Dim loader As New LoaderInstaller(layout)
                             ' 120s rather than 45s: the old watchdog fired while
                             ' HttpText was still retrying a slow official host, and
                             ' cancellation looked exactly like "no builds available".
                             Using cts As New CancellationTokenSource(TimeSpan.FromSeconds(120))
                                 builds = loader.GetLoaderBuilds(k, mc, cts.Token)
                             End Using
                         Catch ex As OperationCanceledException
                             failure = "查询超时（120 秒无响应）"
                         Catch ex As Exception
                             failure = ex.Message
                         End Try
                         RunOnUi(Sub()
                                     ' A newer Minecraft version has been picked: discard.
                                     If Not String.Equals(_loaderFetchedFor, mc, StringComparison.Ordinal) Then Return
                                     _loaderFetching.Remove(k)
                                     If failure IsNot Nothing Then
                                         _loaderErrors(k) = failure
                                         SetLoaderState(k, "查询失败")
                                         AppendDownloadLog("[加载器] " & k.ToString() & " 查询异常：" & failure)
                                         Return
                                     End If
                                     If builds Is Nothing Then builds = New List(Of LoaderBuild)()
                                     _loaderBuilds(k) = builds
                                     If builds.Count = 0 Then
                                         SetLoaderState(k, "没有可用版本")
                                         AppendDownloadLog("[加载器] " & k.ToString() & " " & mc & " -> 0 个构建")
                                     Else
                                         SetLoaderState(k, builds.Count & " 个版本可选")
                                         AppendDownloadLog("[加载器] " & k.ToString() & " " & mc & " -> " & builds.Count & " 个构建")
                                         ' If the user opened this row while we were still fetching, fill it now.
                                         If _loaderRowKind = k Then FillLoaderDrawer(k, builds)
                                     End If
                                 End Sub)
                     End Sub)
        End Sub

        ''' <summary>The inline drawer container for a loader kind.</summary>
        Private Function LoaderDrawer(kind As LoaderKind) As Border
            Select Case kind
                Case LoaderKind.Forge : Return LoaderDrawerForge
                Case LoaderKind.NeoForge : Return LoaderDrawerNeoForge
                Case LoaderKind.Fabric : Return LoaderDrawerFabric
                Case LoaderKind.Quilt : Return LoaderDrawerQuilt
                Case LoaderKind.OptiFine : Return LoaderDrawerOptiFine
                Case LoaderKind.LiteLoader : Return LoaderDrawerLiteLoader
                Case Else : Return Nothing
            End Select
        End Function

        Private Function LoaderDrawerList(kind As LoaderKind) As StackPanel
            Select Case kind
                Case LoaderKind.Forge : Return LoaderDrawerListForge
                Case LoaderKind.NeoForge : Return LoaderDrawerListNeoForge
                Case LoaderKind.Fabric : Return LoaderDrawerListFabric
                Case LoaderKind.Quilt : Return LoaderDrawerListQuilt
                Case LoaderKind.OptiFine : Return LoaderDrawerListOptiFine
                Case LoaderKind.LiteLoader : Return LoaderDrawerListLiteLoader
                Case Else : Return Nothing
            End Select
        End Function

        ''' <summary>
        ''' Fill a row's inline version drawer with one clickable button per build.
        ''' First entry is highlighted as the recommended (latest) one.
        ''' </summary>
        Private Sub FillLoaderDrawer(kind As LoaderKind, builds As List(Of LoaderBuild))
            Dim host = LoaderDrawerList(kind)
            If host Is Nothing Then Return
            host.Children.Clear()
            If builds Is Nothing Then Return
            For i = 0 To builds.Count - 1
                Dim b = builds(i)
                Dim btn As New Button With {
                    .Style = TryCast(FindResource("PclLoaderRow"), Style),
                    .Margin = New Thickness(0, 0, 0, 6),
                    .Content = BuildLoaderVersionRow(b, i = 0)
                }
                btn.Tag = If(i = 0, "on", "")
                Dim picked = b
                AddHandler btn.Click, Sub(s, e) SelectLoaderBuild(picked)
                host.Children.Add(btn)
            Next
        End Sub

        ''' <summary>Visual content of one row inside the version drawer.</summary>
        Private Function BuildLoaderVersionRow(b As LoaderBuild, isFirst As Boolean) As UIElement
            Dim panel As New StackPanel With {.Orientation = Orientation.Horizontal}
            Dim ver As New TextBlock With {
                .Text = b.LoaderVersion,
                .FontSize = 13,
                .FontWeight = FontWeights.Bold,
                .VerticalAlignment = VerticalAlignment.Center,
                .Foreground = TryCast(FindResource("TextPrimaryBrush"), System.Windows.Media.Brush)
            }
            Dim tag As New TextBlock With {
                .Text = If(isFirst, "  最新版", ""),
                .FontSize = 11,
                .Margin = New Thickness(10, 0, 0, 0),
                .VerticalAlignment = VerticalAlignment.Center,
                .Foreground = TryCast(FindResource("AccentBrush"), System.Windows.Media.Brush)
            }
            panel.Children.Add(ver)
            panel.Children.Add(tag)
            Return panel
        End Function

        ''' <summary>
        ''' A build was clicked inside an inline drawer: remember it, update the
        ''' row text and the footer, and close every drawer.
        ''
        ''' Only one loader can be installed on an instance (LoaderInstaller.Install
        ''' takes one LoaderBuild), so selecting one makes the other five read
        ''' "与 X 不兼容" the way PCL2 shows it. Clicking another row still opens its
        ''' drawer and picking from it swaps the selection.
        ''' </summary>
        Private Sub SelectLoaderBuild(build As LoaderBuild)
            If build Is Nothing Then Return
            _loaderPickedBuild = build
            _loaderRowKind = build.Kind
            For Each k In {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric,
                           LoaderKind.Quilt, LoaderKind.OptiFine, LoaderKind.LiteLoader}
                Dim d = LoaderDrawer(k)
                If d IsNot Nothing Then HideLoaderDrawer(d)
                Dim row = LoaderRowButton(k)
                If row IsNot Nothing Then row.Tag = If(k = build.Kind, "on", "")
                If k = build.Kind Then
                    SetLoaderState(k, build.LoaderVersion)
                Else
                    SetLoaderState(k, "与 " & build.Kind.ToString() & " 不兼容")
                End If
            Next
            UpdateLoaderSelText()
            TxtLoaderStatus.Text = "已选择 " & build.Kind.ToString() & " " & build.LoaderVersion &
                                   "。点「开始下载」一次装好原版 + 加载器。"
        End Sub

        Private Function LoaderRowButton(kind As LoaderKind) As Button
            Select Case kind
                Case LoaderKind.Forge : Return BtnLoaderRowForge
                Case LoaderKind.NeoForge : Return BtnLoaderRowNeoForge
                Case LoaderKind.Fabric : Return BtnLoaderRowFabric
                Case LoaderKind.Quilt : Return BtnLoaderRowQuilt
                Case LoaderKind.OptiFine : Return BtnLoaderRowOptiFine
                Case LoaderKind.LiteLoader : Return BtnLoaderRowLiteLoader
                Case Else : Return Nothing
            End Select
        End Function

        Private Sub WireLoaderRows()
            AddHandler BtnLoaderRowForge.Click, Sub(s, e) OnLoaderRowClick(LoaderKind.Forge)
            AddHandler BtnLoaderRowNeoForge.Click, Sub(s, e) OnLoaderRowClick(LoaderKind.NeoForge)
            AddHandler BtnLoaderRowFabric.Click, Sub(s, e) OnLoaderRowClick(LoaderKind.Fabric)
            AddHandler BtnLoaderRowQuilt.Click, Sub(s, e) OnLoaderRowClick(LoaderKind.Quilt)
            AddHandler BtnLoaderRowOptiFine.Click, Sub(s, e) OnLoaderRowClick(LoaderKind.OptiFine)
            AddHandler BtnLoaderRowLiteLoader.Click, Sub(s, e) OnLoaderRowClick(LoaderKind.LiteLoader)
            AddHandler BtnLoaderPick.Click, AddressOf OnLoaderPickClick
            AddHandler BtnLoaderClear.Click, AddressOf OnLoaderClearClick
            AddHandler TxtLoaderMc.TextChanged, Sub(s, e) ResetLoaderStates()
        End Sub

        ''' <summary>The status TextBlock that belongs to a loader row.</summary>
        Private Function LoaderStateLabel(kind As LoaderKind) As TextBlock
            Select Case kind
                Case LoaderKind.Forge : Return TxtLoaderStateForge
                Case LoaderKind.NeoForge : Return TxtLoaderStateNeoForge
                Case LoaderKind.Fabric : Return TxtLoaderStateFabric
                Case LoaderKind.Quilt : Return TxtLoaderStateQuilt
                Case LoaderKind.OptiFine : Return TxtLoaderStateOptiFine
                Case LoaderKind.LiteLoader : Return TxtLoaderStateLiteLoader
                Case Else : Return Nothing
            End Select
        End Function

        Private Sub SetLoaderState(kind As LoaderKind, text As String)
            Dim label = LoaderStateLabel(kind)
            If label IsNot Nothing Then label.Text = text
            ApplyLoaderSignal(kind, text)
        End Sub

        ''' <summary>
        ''' Paint the three signal bars for a loader row. The prototype encodes the
        ''' four states by how many bars light up and in which colour:
        '''   ok    (就绪)     all three, green
        '''   info (获取中)   two, blue
        '''   err  (失败)     one, red
        '''   off  (可添加)   none, grey
        ''' The row's state is derived from its status text so the two never disagree.
        ''' </summary>
        Private Sub ApplyLoaderSignal(kind As LoaderKind, text As String)
            Dim bars = LoaderSignalBars(kind)
            If bars Is Nothing Then Return

            Dim tone As String
            Dim lit As Integer
            Dim label As String
            Dim t = If(text, "")
            ' Order matters. The old code first checked "anything that is not a known
            ' status word is a picked build version", so 「与 Fabric 不兼容」 and
            ' 「请先选版本」 fell through to the selected branch and every locked row
            ' showed three green bars and 「已选」. Only text that is NOT one of the
            ' known states can be a picked build version number.
            If t.Length = 0 OrElse t = "可以添加" OrElse t = "请先选版本" Then
                tone = "NeutralBrush" : lit = 0 : label = "可添加"
            ElseIf t.Contains("不兼容") Then
                ' Compatible-locking, not an error: grey, no bars. This row cannot
                ' be picked while another loader is selected.
                tone = "NeutralBrush" : lit = 0 : label = "不可用"
            ElseIf t.Contains("获取中") Then
                tone = "InfoBrush" : lit = 2 : label = "获取中"
            ElseIf t.Contains("失败") OrElse t.Contains("没有可用") Then
                tone = "DangerBrush" : lit = 1 : label = "失败"
            ElseIf t.StartsWith("已安装") OrElse t.StartsWith("就绪") OrElse t.Contains("个版本可选") Then
                tone = "SuccessBrush" : lit = 3 : label = "就绪"
            Else
                ' A picked build shows just its version (e.g. "66.0.2").
                tone = "SuccessBrush" : lit = 3 : label = "已选"
            End If

            For i = 0 To 2
                If bars(i) IsNot Nothing Then
                    bars(i).SetResourceReference(
                        Panel.BackgroundProperty,
                        If(i < lit, tone, "NeutralBrush"))
                End If
            Next
            Dim lbl = LoaderSigLabel(kind)
            If lbl IsNot Nothing Then
                lbl.Text = label
                lbl.SetResourceReference(TextBlock.ForegroundProperty,
                                         If(lit = 0, "TextMutedBrush", tone))
            End If
        End Sub

        Private Function LoaderSignalBars(kind As LoaderKind) As Border()
            Select Case kind
                Case LoaderKind.Forge : Return {SigForge1, SigForge2, SigForge3}
                Case LoaderKind.NeoForge : Return {SigNeoForge1, SigNeoForge2, SigNeoForge3}
                Case LoaderKind.Fabric : Return {SigFabric1, SigFabric2, SigFabric3}
                Case LoaderKind.Quilt : Return {SigQuilt1, SigQuilt2, SigQuilt3}
                Case LoaderKind.OptiFine : Return {SigOptiFine1, SigOptiFine2, SigOptiFine3}
                Case LoaderKind.LiteLoader : Return {SigLiteLoader1, SigLiteLoader2, SigLiteLoader3}
                Case Else : Return Nothing
            End Select
        End Function

        Private Function LoaderSigLabel(kind As LoaderKind) As TextBlock
            Select Case kind
                Case LoaderKind.Forge : Return TxtSigForge
                Case LoaderKind.NeoForge : Return TxtSigNeoForge
                Case LoaderKind.Fabric : Return TxtSigFabric
                Case LoaderKind.Quilt : Return TxtSigQuilt
                Case LoaderKind.OptiFine : Return TxtSigOptiFine
                Case LoaderKind.LiteLoader : Return TxtSigLiteLoader
                Case Else : Return Nothing
            End Select
        End Function

        ''' <summary>
        ''' Back to the idle state: every row says 可以添加 and any expanded picker
        ''' closes. Called when the Minecraft version changes, because builds from
        ''' the old version are no longer valid.
        ''' </summary>
        ''' <summary>
        ''' Show a loader's inline drawer with a short drop-in; the element is made
        ''' visible first so IsLoaded/measurement are valid for the animation.
        ''' </summary>
        Private Sub ShowLoaderDrawer(drawer As Border)
            If drawer Is Nothing Then Return
            Dim wasVisible = (drawer.Visibility = Visibility.Visible)
            drawer.Visibility = Visibility.Visible
            If Not wasVisible Then Motion.AnimateIn(drawer, 0, -6, 150)
            RotateLoaderChevron(drawer, True)
        End Sub

        Private Sub HideLoaderDrawer(drawer As Border)
            If drawer Is Nothing Then Return
            drawer.Visibility = Visibility.Collapsed
            Motion.Reset(drawer)
            RotateLoaderChevron(drawer, False)
        End Sub

        ''' <summary>The "›" chevron on a loader row turns 90° down while its drawer is open.</summary>
        Private Sub RotateLoaderChevron(drawer As Border, expanded As Boolean)
            If drawer Is Nothing Then Return
            Dim chev As TextBlock = Nothing
            If Object.ReferenceEquals(drawer, LoaderDrawerForge) Then
                chev = TxtChevronForge
            ElseIf Object.ReferenceEquals(drawer, LoaderDrawerNeoForge) Then
                chev = TxtChevronNeoForge
            ElseIf Object.ReferenceEquals(drawer, LoaderDrawerFabric) Then
                chev = TxtChevronFabric
            ElseIf Object.ReferenceEquals(drawer, LoaderDrawerQuilt) Then
                chev = TxtChevronQuilt
            ElseIf Object.ReferenceEquals(drawer, LoaderDrawerOptiFine) Then
                chev = TxtChevronOptiFine
            ElseIf Object.ReferenceEquals(drawer, LoaderDrawerLiteLoader) Then
                chev = TxtChevronLiteLoader
            End If
            If chev Is Nothing Then Return
            Dim rot = TryCast(chev.RenderTransform, System.Windows.Media.RotateTransform)
            If rot Is Nothing Then
                rot = New System.Windows.Media.RotateTransform()
                chev.RenderTransform = rot
                chev.RenderTransformOrigin = New Point(0.5, 0.5)
            End If
            Dim target = If(expanded, 90.0, 0.0)
            If Motion.Enabled AndAlso chev.IsLoaded Then
                rot.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
                    New System.Windows.Media.Animation.DoubleAnimation(rot.Angle, target,
                        New Duration(TimeSpan.FromMilliseconds(150))) With {
                            .EasingFunction = New System.Windows.Media.Animation.CubicEase With {
                                .EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut}})
            Else
                rot.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, Nothing)
                rot.Angle = target
            End If
        End Sub
        Private Sub ResetLoaderStates()
            _loaderPickedBuild = Nothing
            _loaderRowKind = LoaderKind.Vanilla
            _loaderFetchedFor = ""
            _loaderBuilds.Clear()
            _loaderErrors.Clear()
            _loaderFetching.Clear()
            If PanelLoaderBuilds IsNot Nothing Then PanelLoaderBuilds.Visibility = Visibility.Collapsed
            If LoaderBuildCombo IsNot Nothing Then LoaderBuildCombo.ItemsSource = Nothing
            For Each k In {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric,
                           LoaderKind.Quilt, LoaderKind.OptiFine, LoaderKind.LiteLoader}
                Dim d = LoaderDrawer(k)
                If d IsNot Nothing Then HideLoaderDrawer(d)
                Dim row = LoaderRowButton(k)
                If row IsNot Nothing Then row.Tag = ""
                SetLoaderState(k, "可以添加")
            Next
        End Sub

        ''' <summary>
        ''' A loader row was clicked: open that row's inline version drawer. If the
        ''' per-loader list has not arrived yet, ask for it (the six lists are
        ''' normally fetched automatically once a Minecraft version is picked).
        '''
        ''' Clicking the same row again closes the drawer.
        ''' </summary>
        Private Sub OnLoaderRowClick(kind As LoaderKind)
            If _busy Then Return

            Dim drawer = LoaderDrawer(kind)
            If drawer IsNot Nothing AndAlso drawer.Visibility = Visibility.Visible Then
                HideLoaderDrawer(drawer)
                If _loaderRowKind = kind Then _loaderRowKind = LoaderKind.Vanilla
                Return
            End If

            Dim mc = If(_pickedMc IsNot Nothing, _pickedMc.Id, "").Trim()
            If mc.Length = 0 Then
                ' The merged page hides the loader rows until a version is picked, so
                ' this is a defensive branch rather than a normal path.
                If TxtLoaderMc IsNot Nothing Then mc = If(TxtLoaderMc.Text, "").Trim()
            End If
            If mc.Length = 0 Then
                SetLoaderState(kind, "请先选版本")
                If TxtLoaderStatus IsNot Nothing Then
                    TxtLoaderStatus.Text = "先在下面的列表里点一个 Minecraft 版本。"
                End If
                Return
            End If

            For Each k In {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric,
                           LoaderKind.Quilt, LoaderKind.OptiFine, LoaderKind.LiteLoader}
                Dim other = LoaderDrawer(k)
                If other IsNot Nothing AndAlso k <> kind Then HideLoaderDrawer(other)
            Next
            _loaderRowKind = kind
            TxtLoaderStatus.Text = "正在获取 " & kind.ToString() & " 可用版本…"

            ' Data already there: open straight away.
            If _loaderBuilds.ContainsKey(kind) Then
                FillLoaderDrawer(kind, _loaderBuilds(kind))
                SetLoaderState(kind, _loaderBuilds(kind).Count & " 个版本可选")
                ShowLoaderDrawer(drawer)
                TxtLoaderStatus.Text = kind.ToString() & " 有 " & _loaderBuilds(kind).Count & " 个版本，点一个即可选中。"
                Return
            End If

            ' Still in flight or not started: fetch this version's six lists.
            If Not String.Equals(_loaderFetchedFor, mc, StringComparison.Ordinal) Then
                FetchAllLoaderBuilds(mc)
            End If
            If Not _loaderFetching.Contains(kind) AndAlso Not _loaderBuilds.ContainsKey(kind) AndAlso
               Not _loaderErrors.ContainsKey(kind) Then
                FetchOneLoaderBuilds(kind, mc, New GameLayout(_config.GameRoot))
            End If
            ' Show the drawer at once with a placeholder, so the click visibly does
            ' something while the request is still running. The reply fills it in.
            FillLoaderDrawerWaiting(kind)
            ShowLoaderDrawer(drawer)
            SetLoaderState(kind, "获取中……")
        End Sub

        ''' <summary>Placeholder inside a drawer whose build list is still loading.</summary>
        Private Sub FillLoaderDrawerWaiting(kind As LoaderKind)
            Dim host = LoaderDrawerList(kind)
            If host Is Nothing Then Return
            host.Children.Clear()
            Dim wait As New TextBlock With {
                .Text = "正在获取 " & kind.ToString() & " 的可用版本…",
                .FontSize = 12,
                .Margin = New Thickness(4, 6, 0, 6),
                .Foreground = TryCast(FindResource("TextSecondaryBrush"), System.Windows.Media.Brush)
            }
            host.Children.Add(wait)
        End Sub

        ''' <summary>Confirm the highlighted build; the row then shows its version.</summary>
        Private Sub OnLoaderPickClick(sender As Object, e As RoutedEventArgs)
            Dim build = TryCast(LoaderBuildCombo.SelectedItem, LoaderBuild)
            If build Is Nothing Then
                TxtLoaderStatus.Text = "先在下拉框里选一个版本。"
                Return
            End If
            SelectLoaderBuild(build)
        End Sub

        Private Sub OnLoaderClearClick(sender As Object, e As RoutedEventArgs)
            ' Clear whichever loader the user picked (inline drawer or legacy combo).
            If _loaderPickedBuild IsNot Nothing Then
                SetLoaderState(_loaderPickedBuild.Kind, "可以添加")
                Dim row = LoaderRowButton(_loaderPickedBuild.Kind)
                If row IsNot Nothing Then row.Tag = ""
            End If
            _loaderPickedBuild = Nothing
            _loaderRowKind = LoaderKind.Vanilla
            PanelLoaderBuilds.Visibility = Visibility.Collapsed
            LoaderBuildCombo.ItemsSource = Nothing
            For Each k In {LoaderKind.Forge, LoaderKind.NeoForge, LoaderKind.Fabric,
                           LoaderKind.Quilt, LoaderKind.OptiFine, LoaderKind.LiteLoader}
                Dim row = LoaderRowButton(k)
                If row IsNot Nothing Then row.Tag = ""
                Dim d = LoaderDrawer(k)
                If d IsNot Nothing Then HideLoaderDrawer(d)
            Next
            UpdateLoaderSelText()
            TxtLoaderStatus.Text = "已清除加载器选择，将只安装原版。"
        End Sub

        ' ------------------------------------------------------------------
        ' legacy loader entry points (kept working for the hidden controls)
        ' ------------------------------------------------------------------

        Private Sub OnLoaderQueryClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim mc = If(TxtLoaderMc.Text, "").Trim()
            If mc.Length = 0 Then
                Dim inst = CurrentInstance()
                If inst IsNot Nothing Then mc = MinecraftVersionOf(inst)
                TxtLoaderMc.Text = mc
            End If
            If mc.Length = 0 Then
                TxtLoaderStatus.Text = "请填写 Minecraft 版本，例如 1.20.1。"
                Return
            End If

            Dim kind = LoaderKind.Forge
            If TypeOf LoaderKindCombo.SelectedItem Is LoaderKind Then kind = CType(LoaderKindCombo.SelectedItem, LoaderKind)

            BeginWork()
            BtnLoaderQuery.IsEnabled = False
            LoaderBuildCombo.ItemsSource = Nothing
            TxtLoaderStatus.Text = "查询 " & kind.ToString() & " 可用版本…"

            Task.Run(Sub()
                         Try
                             Dim layout As New GameLayout(_config.GameRoot)
                             Dim li As New LoaderInstaller(layout)
                             Dim builds = li.GetLoaderBuilds(kind, mc, CancellationToken.None)
                             RunOnUi(Sub()
                                         LoaderBuildCombo.ItemsSource = builds
                                         If builds Is Nothing OrElse builds.Count = 0 Then
                                             TxtLoaderStatus.Text = kind.ToString() & " 没有适配 " & mc & " 的版本。"
                                         Else
                                             LoaderBuildCombo.SelectedIndex = 0
                                             TxtLoaderStatus.Text = builds.Count & " 个可用版本（已选最新）。"
                                         End If
                                     End Sub)
                             AppendDownloadLog("[加载器] " & kind.ToString() & " " & mc & " -> " &
                                               If(builds Is Nothing, 0, builds.Count) & " 个构建")
                         Catch ex As Exception
                             RunOnUi(Sub() TxtLoaderStatus.Text = "查询失败：" & ex.Message)
                             AppendDownloadLog("[加载器] 查询异常：" & ex.ToString())
                         Finally
                             RunOnUi(Sub() BtnLoaderQuery.IsEnabled = True)
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        ''' <summary>
        ''' The single 开始下载 action on the merged page: install the picked
        ''' Minecraft version, then the chosen loader if there is one.
        '''
        ''' No loader chosen is the normal case, not an error — the button must still
        ''' install vanilla. ReportFailure covers the crash path so a bad directory
        ''' surfaces as text instead of killing the process.
        ''' </summary>
        Private Sub OnLoaderInstallClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return

            If _pickedMc Is Nothing Then
                If TxtLoaderStatus IsNot Nothing Then
                    TxtLoaderStatus.Text = "先在下面的列表里点一个 Minecraft 版本。"
                End If
                ShowToast("请先选择一个 Minecraft 版本", "warn")
                Return
            End If

            ' A build can come from a row pick, or from the combo when the picker is
            ' open but 使用此版本 was never pressed.
            Dim build = _loaderPickedBuild
            If build Is Nothing AndAlso PanelLoaderBuilds IsNot Nothing AndAlso
               PanelLoaderBuilds.Visibility = Visibility.Visible Then
                build = TryCast(LoaderBuildCombo.SelectedItem, LoaderBuild)
            End If

            CaptureSettingsFromUi()
            If Not RequireWritableGameRoot() Then Return

            Dim root = _config.GameRoot
            Dim mc = _pickedMc.Id
            Dim loaderLabel = If(build Is Nothing, "", build.Kind.ToString() & " " & build.LoaderVersion)

            BeginWork()
            BtnLoaderInstall.IsEnabled = False
            If TxtLoaderStatus IsNot Nothing Then
                TxtLoaderStatus.Text = If(build Is Nothing,
                    "正在安装原版 " & mc & "…",
                    "正在安装原版 " & mc & "，随后安装 " & loaderLabel & "…")
            End If
            AppendDownloadLog("[下载] 开始：" & mc & If(build Is Nothing, "", " + " & loaderLabel))

            ' Progress must be visible: drive the shared status line and progress bar
            ' directly. An earlier build hid them in a zero-sized container and the
            ' install looked like it did nothing.
            Report(2, "准备安装 " & mc)

            Task.Run(Sub()
                         Try
                             Dim layout As New GameLayout(root)
                             Dim bootstrap As New VersionBootstrap(layout)

                             Report(5, "获取版本描述 " & mc)
                             Dim jsonPath = bootstrap.EnsureVersionJson(mc, CancellationToken.None,
                                 Sub(p, msg) Report(5 + p * 0.15, msg))
                             If String.IsNullOrEmpty(jsonPath) Then
                                 FinishWork("无法获取 " & mc & " 的描述文件，安装中止。")
                                 RunOnUi(Sub() ShowToast("无法获取版本描述，请检查网络", "err"))
                                 Return
                             End If

                             Report(20, "安装原版 " & mc)
                             Dim installer As New VanillaInstaller(layout)
                             Dim vanilla = installer.Install(mc, CancellationToken.None,
                                                             Sub(p, msg) Report(20 + p * 0.5, msg))
                             If vanilla Is Nothing OrElse Not vanilla.Success Then
                                 Dim why = If(vanilla Is Nothing, "未知原因", vanilla.Message)
                                 FinishWork("原版安装失败：" & why)
                                 RunOnUi(Sub() ShowToast("原版安装失败：" & why, "err"))
                                 Return
                             End If
                             AppendDownloadLog("[下载] 原版完成：库 " & vanilla.LibraryCount &
                                               "，资源 " & vanilla.AssetCount)

                             Dim finalName = mc
                             If build IsNot Nothing Then
                                 Report(72, "安装 " & loaderLabel)
                                 Dim li As New LoaderInstaller(layout)
                                 Dim r = li.Install(build, CancellationToken.None,
                                                    Sub(p, msg) Report(72 + p * 0.26, msg))
                                 If r Is Nothing OrElse Not r.Success Then
                                     Dim why = If(r Is Nothing, "未知原因", r.Message)
                                     FinishWork("加载器安装失败：" & why)
                                     RunOnUi(Sub()
                                                 If TxtLoaderStatus IsNot Nothing Then
                                                     TxtLoaderStatus.Text = "加载器安装失败：" & why
                                                 End If
                                                 ShowToast("加载器安装失败：" & why, "err")
                                             End Sub)
                                     Return
                                 End If
                                 If Not String.IsNullOrEmpty(r.VersionId) Then finalName = r.VersionId
                                 AppendDownloadLog("[下载] 加载器完成：" & r.Message)
                             End If

                             RunOnUi(Sub()
                                         ScanInstances()
                                         Dim found = _instances.Find(
                                             Function(x) String.Equals(x.Name, finalName, StringComparison.OrdinalIgnoreCase))
                                         If found IsNot Nothing Then InstanceList.SelectedItem = found
                                     End Sub)

                             Dim done = "安装完成：" & finalName
                             If build Is Nothing Then done &= "（原版，未装加载器）"
                             FinishWork(done)
                             ' Keep the inline loader status in step: it used to stay
                             ' on "正在安装原版 ..." after a successful install, which
                             ' reads as if the loader step never happened.
                             RunOnUi(Sub()
                                         If TxtLoaderStatus IsNot Nothing Then
                                             TxtLoaderStatus.Text = done
                                         End If
                                         ShowToast(done, "ok")
                                     End Sub)
                         Catch ex As OperationCanceledException
                             FinishWork("安装已取消。")
                         Catch ex As Exception
                             ReportFailure("安装失败", ex, root)
                             RunOnUi(Sub() ShowToast("安装失败：" & ex.Message, "err"))
                         Finally
                             RunOnUi(Sub()
                                         BtnLoaderInstall.IsEnabled = (_pickedMc IsNot Nothing)
                                     End Sub)
                             EndWork()
                         End Try
                     End Sub)
        End Sub

        ''' <summary>
        ''' Make sure the game root exists and is writable before any install or
        ''' launch touches it. Returns Nothing when the folder is usable, or a
        ''' ready-to-display Chinese explanation when it is not.
        '''
        ''' The failure that motivated this was UnauthorizedAccessException from
        ''' Directory.CreateDirectory deep inside the download path: it surfaced
        ''' as "installation failed" with no path and no reason, which is
        ''' impossible for a user to act on.
        ''' </summary>
        Private Function EnsureGameRoot(ByRef root As String) As String
            If String.IsNullOrWhiteSpace(root) Then
                Return "游戏目录为空。" & Environment.NewLine &
                       "请到「设置 → 目录与身份」里点「浏览…」选一个目录，例如 D:\Minecraft。"
            End If
            Try
                If Not Directory.Exists(root) Then Directory.CreateDirectory(root)
            Catch ex As UnauthorizedAccessException
                Return DescribeUnwritableRoot(root, "拒绝访问")
            Catch ex As IOException
                Return "无法创建游戏目录：" & root & "（" & ex.Message & "）。" & Environment.NewLine &
                       "请检查磁盘空间，或到「设置 → 目录与身份」换一个目录，例如 D:\Minecraft。"
            Catch ex As Exception
                Return "无法创建游戏目录：" & root & "（" & ex.Message & "）。" & Environment.NewLine &
                       "请到「设置 → 目录与身份」换一个目录。"
            End Try

            ' Creating the folder is not enough: a read-only or policy-restricted
            ' location can exist yet refuse new files. Prove writability with a
            ' throwaway probe so the failure is reported here, with a path, rather
            ' than halfway through a multi-hundred-megabyte download.
            ' Use a unique name per check: two launcher windows (or a security scanner
            ' watching the folder) touching one fixed name could make Delete fail
            ' and falsely mark a working directory as read-only. What matters is
            ' whether WE can create and write a new file; failing to remove our own
            ' probe afterwards is not a reason to refuse the directory.
            Dim probe = IO.Path.Combine(root, ".lode-write-test-" & Guid.NewGuid().ToString("N").Substring(0, 8))
            Try
                Using fs = IO.File.Open(probe, IO.FileMode.CreateNew, IO.FileAccess.Write, IO.FileShare.None)
                    Dim bytes = Text.Encoding.UTF8.GetBytes("ok")
                    fs.Write(bytes, 0, bytes.Length)
                    fs.Flush()
                End Using
            Catch ex As UnauthorizedAccessException
                Return DescribeUnwritableRoot(root, "目录存在但不可写")
            Catch ex As Exception
                Return "游戏目录不可写：" & root & "（" & ex.Message & "）。" & Environment.NewLine &
                       "请到「设置 → 目录与身份」换一个目录，例如 D:\Minecraft。"
            End Try
            Try
                IO.File.Delete(probe)
            Catch
                ' Cleanup is best-effort; the write above already proved writability.
            End Try

            Return Nothing
        End Function

        ''' <summary>
        ''' Explain a rejected directory in terms the user can act on: what failed,
        ''' the exact path, the concrete next click, and a suggested alternative.
        ''' A bare "access denied" plus a path leaves people stuck.
        ''' </summary>
        Private Shared Function DescribeUnwritableRoot(root As String, reason As String) As String
            Dim suggestion = SuggestedGameRoot(root)
            Return "无法使用游戏目录（" & reason & "）：" & Environment.NewLine &
                   "  " & root & Environment.NewLine & Environment.NewLine &
                   "怎么办：" & Environment.NewLine &
                   "  1) 打开「设置 → 目录与身份」，点「浏览…」选一个你自己有写权限的目录；" & Environment.NewLine &
                   "  2) 或者直接点下面的「用推荐目录」，改成 " & suggestion & "；" & Environment.NewLine &
                   "  3) 也常见于：OneDrive/受控文件夹访问 把这个目录锁了，或该目录属于别的用户。" & Environment.NewLine &
                   "改完再点一次安装即可，不需要重启启动器。"
        End Function

        ''' <summary>
        ''' A writable-looking default next to the user profile. Chosen over a
        ''' second location under AppData because AppData is exactly what policy
        ''' and OneDrive protection tend to block.
        ''' </summary>
        Private Shared Function SuggestedGameRoot(currentRoot As String) As String
            Try
                Dim drive = "D:"
                If Not String.IsNullOrEmpty(currentRoot) AndAlso currentRoot.Length >= 2 Then
                    Dim candidate = Char.ToUpperInvariant(currentRoot(0)) & ":"
                    If candidate <> "C:" Then drive = candidate
                End If
                Return drive & "\Minecraft"
            Catch
                Return "D:\Minecraft"
            End Try
        End Function

        ''' <summary>
        ''' Shared entry guard for install/download paths: checks the root, and on
        ''' failure reports it through the UI instead of letting an exception
        ''' escape a worker thread and kill the process.
        ''' </summary>
        Private Function RequireWritableGameRoot() As Boolean
            Dim root = _config.GameRoot
            Dim problem = EnsureGameRoot(root)
            If problem Is Nothing Then Return True

            AppendLog("[目录] " & problem.Replace(Environment.NewLine, " "))
            FinishWork("安装未开始：" & problem.Split(Environment.NewLine.ToCharArray())(0))
            MessageBox.Show(problem, "无法使用游戏目录",
                            MessageBoxButton.OK, MessageBoxImage.Warning)
            Return False
        End Function

        ''' <summary>
        ''' Show or hide the 结束游戏 row. Collapsed (not merely disabled) while
        ''' nothing is running: a permanent dead button reads as a defect, and the
        ''' Auto-sized row gives the space back when hidden.
        ''' </summary>
        Private Sub ShowRunningPanel(show As Boolean)
            If PanelRunning Is Nothing Then Return
            _gameRunning = show
            PanelRunning.Visibility = If(show, Visibility.Visible, Visibility.Collapsed)
            UpdateStatusPill()
            If show Then
                StartRunTimer()
            Else
                StopRunTimer()
            End If
        End Sub

        ' True between a successful launch and the game exit. Drives the status pill.
        Private _gameRunning As Boolean = False

        ''' <summary>When the running game was started, for the elapsed-time label.</summary>
        Private _runStartedAt As DateTime = DateTime.MinValue
        Private _runTimer As System.Windows.Threading.DispatcherTimer = Nothing

        Private Sub StartRunTimer()
            _runStartedAt = DateTime.Now
            If TxtRunTime IsNot Nothing Then TxtRunTime.Text = "已运行 00:00"
            If _runTimer Is Nothing Then
                _runTimer = New System.Windows.Threading.DispatcherTimer()
                _runTimer.Interval = TimeSpan.FromSeconds(1)
                AddHandler _runTimer.Tick, AddressOf OnRunTimerTick
            End If
            _runTimer.Start()
        End Sub

        Private Sub StopRunTimer()
            If _runTimer IsNot Nothing Then _runTimer.Stop()
            If TxtRunTime IsNot Nothing Then TxtRunTime.Text = "已运行 00:00"
        End Sub

        Private Sub OnRunTimerTick(sender As Object, e As EventArgs)
            If TxtRunTime Is Nothing Then Return
            If _runStartedAt = DateTime.MinValue Then Return
            Dim elapsed = DateTime.Now - _runStartedAt
            If elapsed.TotalHours >= 1 Then
                TxtRunTime.Text = "已运行 " & CInt(elapsed.TotalHours).ToString("00") & ":" &
                                  elapsed.Minutes.ToString("00") & ":" & elapsed.Seconds.ToString("00")
            Else
                TxtRunTime.Text = "已运行 " & elapsed.Minutes.ToString("00") & ":" &
                                  elapsed.Seconds.ToString("00")
            End If
        End Sub

        Private Sub BeginWork()
            _busy = True
            BtnLaunch.IsEnabled = False
            BtnInstall.IsEnabled = False
            BtnRefresh.IsEnabled = False
            ' Instance edits move and copy version folders, so they must not run
            ' while an install or launch owns those paths.
            BtnNewInstance.IsEnabled = False
            BtnRenameInstance.IsEnabled = False
            BtnDeleteInstance.IsEnabled = False
            LaunchProgress.Value = 0
        End Sub

        Private Sub EndWork(Optional keepStopEnabled As Boolean = False)
            _busy = False
            RunOnUi(Sub()
                        BtnLaunch.IsEnabled = True
                        BtnInstall.IsEnabled = True
                        BtnRefresh.IsEnabled = True
                        BtnNewInstance.IsEnabled = True
                        Dim hasSelection = InstanceList.SelectedItem IsNot Nothing
                        BtnRenameInstance.IsEnabled = hasSelection
                        BtnDeleteInstance.IsEnabled = hasSelection
                        If Not keepStopEnabled Then ShowRunningPanel(False)
                    End Sub)
        End Sub

        Private Sub FinishWork(message As String)
            EndWork()
            RunOnUi(Sub()
                        SetStatus(message)
                        LaunchProgress.Value = 0
                    End Sub)
        End Sub

        Private Sub CancelPending()
            Try
                If _cancelSource IsNot Nothing Then _cancelSource.Cancel()
            Catch
            End Try
        End Sub

        ''' <summary>Progress from the core library, always off the UI thread.</summary>
        Private Sub Report(percent As Double, message As String)
            RunOnUi(Sub()
                        If percent >= 0 AndAlso percent <= 100 Then LaunchProgress.Value = percent
                        If Not String.IsNullOrEmpty(message) Then TxtStatus.Text = message
                        ' TxtStatus and LaunchProgress live in a zero-sized compat block,
                        ' so writing only to them made an in-progress download look like
                        ' nothing happened. Mirror the state onto the visible status
                        ' pill and add a real progress bar to it while work runs.
                        If TxtStatusPill IsNot Nothing Then
                            Dim label = If(String.IsNullOrEmpty(message), "处理中", message)
                            If percent > 0 AndAlso percent < 100 Then
                                label &= "（" & Math.Round(percent) & "%）"
                            End If
                            TxtStatusPill.Text = label
                        End If
                        If InlineProgress IsNot Nothing Then
                            Dim running = percent > 0 AndAlso percent < 100
                            InlineProgress.Visibility =
                                If(running, Visibility.Visible, Visibility.Collapsed)
                            If running Then InlineProgress.Value = percent
                        End If
                    End Sub)
        End Sub

        Private Sub SetStatus(text As String)
            TxtStatus.Text = If(text, "")
            UpdateStatusPill()
        End Sub

        ''' <summary>
        ''' Keep the top-bar status pill in sync: the dot is green while something is
        ''' running, neutral otherwise, and the text names the instance plus state.
        ''' </summary>
        Private Sub UpdateStatusPill()
            If TxtStatusPill Is Nothing Then Return
            ' While an install runs the pill belongs to the progress readout, not
            ' to the idle instance label. Without this guard SetStatus (called from
            ' the download code) would immediately overwrite the percentage and the
            ' operation looked like it never started.
            If _busy AndAlso Not String.IsNullOrEmpty(TxtStatus.Text) Then
                TxtStatusPill.Text = TxtStatus.Text
                If EllipseStatusDot IsNot Nothing Then
                    EllipseStatusDot.SetResourceReference(
                        System.Windows.Shapes.Shape.FillProperty, "AccentBrush")
                End If
                Return
            End If
            Dim inst = CurrentInstance()
            Dim name = If(inst IsNot Nothing, inst.DisplayName, "未选择版本")
            Dim state = If(_gameRunning, "运行中", "空闲")
            TxtStatusPill.Text = name & " · " & state
            If EllipseStatusDot IsNot Nothing Then
                EllipseStatusDot.SetResourceReference(
                    System.Windows.Shapes.Shape.FillProperty,
                    If(_gameRunning, "SuccessBrush", "NeutralBrush"))
                If _gameRunning Then
                    StartDotPulse()
                Else
                    StopDotPulse()
                End If
            End If
        End Sub

        ' The prototype pulses the status dot while a game runs; a still dot reads
        ' as "nothing happening" even when the label says 运行中.
        Private _dotPulse As System.Windows.Media.Animation.Storyboard = Nothing

        Private Sub StartDotPulse()
            If EllipseStatusDot Is Nothing Then Return
            If _dotPulse IsNot Nothing Then Return
            Dim anim As New System.Windows.Media.Animation.DoubleAnimation(1.0, 0.4,
                New Duration(TimeSpan.FromSeconds(0.8))) With {
                .AutoReverse = True,
                .RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever
            }
            System.Windows.Media.Animation.Storyboard.SetTarget(anim, EllipseStatusDot)
            System.Windows.Media.Animation.Storyboard.SetTargetProperty(anim,
                New PropertyPath(UIElement.OpacityProperty))
            _dotPulse = New System.Windows.Media.Animation.Storyboard()
            _dotPulse.Children.Add(anim)
            _dotPulse.Begin()
        End Sub

        Private Sub StopDotPulse()
            If _dotPulse IsNot Nothing Then
                _dotPulse.Stop()
                _dotPulse = Nothing
            End If
            If EllipseStatusDot IsNot Nothing Then EllipseStatusDot.Opacity = 1.0
        End Sub

        ''' <summary>
        ''' Surface a rejected game directory in the settings pane, right next to the
        ''' box that owns it, instead of only when an install is attempted.
        ''' </summary>
        Private Sub RefreshRootWarning()
            If PanelRootWarning Is Nothing Then Return
            Dim root = If(TxtGameRoot.Text, "").Trim()
            Dim problem = EnsureGameRoot(root)
            If problem Is Nothing Then
                PanelRootWarning.Visibility = Visibility.Collapsed
                TxtRootWarning.Visibility = Visibility.Collapsed
                TxtGameRoot.ClearValue(TextBox.BorderBrushProperty)
                TxtGameRoot.ClearValue(TextBox.BackgroundProperty)
                Return
            End If
            ' Collapse the multi-line explanation to the first line in the inline
            ' label; the full guidance sits in the blue info box below it.
            Dim firstLine = problem.Split(Environment.NewLine.ToCharArray())(0)
            TxtRootWarning.Text = firstLine
            TxtRootWarning.Visibility = Visibility.Visible
            PanelRootWarning.Visibility = Visibility.Visible
            ' Red frame on the box itself, like .bad in the prototype.
            TxtGameRoot.SetResourceReference(TextBox.BorderBrushProperty, "DangerBrush")
            TxtGameRoot.SetResourceReference(TextBox.BackgroundProperty, "DangerPaleBrush")
        End Sub

        Private Sub OnGameRootLostFocus(sender As Object, e As RoutedEventArgs)
            RefreshRootWarning()
        End Sub

        Private Sub OnUseSuggestedRootClick(sender As Object, e As RoutedEventArgs)
            Dim suggested = SuggestedGameRoot(If(TxtGameRoot.Text, "").Trim())
            TxtGameRoot.Text = suggested
            _config.GameRoot = suggested
            _config.Save()
            RefreshRootWarning()
            If PanelRootWarning.Visibility = Visibility.Collapsed Then
                SetStatus("游戏目录已改为 " & suggested & "。")
            Else
                SetStatus("推荐目录也不可写，请手动选一个目录。")
            End If
        End Sub

        ''' <summary>Open the parent folder so the user can see the permissions.</summary>
        Private Sub OnOpenParentDirClick(sender As Object, e As RoutedEventArgs)
            Dim root = If(TxtGameRoot.Text, "").Trim()
            If root.Length = 0 Then Return
            Try
                Dim parent = IO.Path.GetDirectoryName(root)
                If String.IsNullOrEmpty(parent) Then parent = root
                If Not IO.Directory.Exists(parent) Then
                    SetStatus("父目录不存在：" & parent)
                    Return
                End If
                Diagnostics.Process.Start(New Diagnostics.ProcessStartInfo(parent) With {.UseShellExecute = True})
            Catch ex As Exception
                SetStatus("无法打开目录：" & ex.Message)
            End Try
        End Sub

        ''' <summary>Copy the whole log; clipboard failures are shown, not ignored.</summary>
        Private Sub OnCopyLogClick(sender As Object, e As RoutedEventArgs)
            Try
                Dim text = If(LogBox.Text, "")
                If String.IsNullOrEmpty(text) Then
                    TxtLogHint.Text = "日志为空。"
                    Return
                End If
                Clipboard.SetText(text)
                ShowLogHint("已复制 " & text.Length & " 个字符到剪贴板。")
            Catch ex As Exception
                ShowLogHint("复制失败：" & ex.Message)
            End Try
        End Sub

        Private Sub OnSaveLogClick(sender As Object, e As RoutedEventArgs)
            Dim dlg As New Microsoft.Win32.SaveFileDialog() With {
                .Title = "保存运行日志",
                .FileName = "lodestone-log-" & DateTime.Now.ToString("yyyyMMdd-HHmmss") & ".txt",
                .Filter = "文本文件 (*.txt)|*.txt|所有文件 (*.*)|*.*"
            }
            If dlg.ShowDialog() <> True Then Return
            Try
                IO.File.WriteAllText(dlg.FileName, If(LogBox.Text, ""), New Text.UTF8Encoding(False))
                ShowLogHint("已保存到 " & dlg.FileName)
            Catch ex As Exception
                ShowLogHint("保存失败：" & ex.Message)
            End Try
        End Sub

        Private Sub ShowLogHint(message As String)
            If TxtLogHint Is Nothing Then Return
            TxtLogHint.Text = message
        End Sub

        Private Sub OnClearLogClick(sender As Object, e As RoutedEventArgs)
            If LogBox IsNot Nothing Then LogBox.Clear()
            If LaunchLogBox IsNot Nothing Then LaunchLogBox.Clear()
            If DrawerLogBox IsNot Nothing Then DrawerLogBox.Clear()
            ShowLogHint("日志已清空。")
        End Sub

        ' Follow new lines automatically; the prototype exposes this as a toggle so
        ' a user reading an old stack trace is not dragged to the bottom.
        Private _autoScroll As Boolean = True

        Private Sub OnToggleAutoScrollClick(sender As Object, e As RoutedEventArgs)
            _autoScroll = Not _autoScroll
            If BtnAutoScroll IsNot Nothing Then
                BtnAutoScroll.Content = If(_autoScroll, "自动滚动：开", "自动滚动：关")
            End If
            ShowLogHint(If(_autoScroll, "新日志会自动滚动到末尾。", "已停止自动滚动。"))
        End Sub

        ''' <summary>
        ''' Turn a failed background operation into something the user can act on.
        ''' The raw exception goes to the log; the status line gets a short Chinese
        ''' explanation, and well-known failure modes name the likely fix.
        ''' </summary>
        Private Sub ReportFailure(action As String, ex As Exception, root As String)
            Dim hint As String
            If TypeOf ex Is UnauthorizedAccessException Then
                hint = "拒绝访问 —— 游戏目录不可写。请在「设置 → 目录与身份」里换一个可写目录。" &
                       Environment.NewLine & "当前目录：" & root
            ElseIf TypeOf ex Is IO.IOException Then
                hint = "磁盘读写失败（" & ex.Message & "）。请检查空间、是否只读，或换一个目录。" &
                       Environment.NewLine & "当前目录：" & root
            ElseIf TypeOf ex Is Net.WebException Then
                hint = "网络请求失败（" & ex.Message & "）。请检查网络或稍后重试。"
            Else
                hint = ex.Message
            End If

            AppendLog("[" & action & "] " & hint.Replace(Environment.NewLine, " "))
            AppendLog("[" & action & "] 技术细节：" & ex.ToString())
            FinishWork(action & "：" & hint.Split(Environment.NewLine.ToCharArray())(0))
            ShowToast(action & "失败：" & hint.Split(Environment.NewLine.ToCharArray())(0), "err")
        End Sub

        Private Sub AppendLog(line As String)
            If line Is Nothing Then Return
            RunOnUi(Sub()
                        LogBox.AppendText(line & Convert.ToChar(13) & Convert.ToChar(10))
                        If _autoScroll Then LogBox.ScrollToEnd()
                        ' Mirror into the collapsible launch-page log so users can
                        ' watch progress without switching to the 更多 page.
                        If LaunchLogBox IsNot Nothing Then
                            LaunchLogBox.AppendText(line & Convert.ToChar(13) & Convert.ToChar(10))
                            If _autoScroll Then LaunchLogBox.ScrollToEnd()
                        End If
                        ' And into the right-hand drawer when it is open.
                        If DrawerLogBox IsNot Nothing AndAlso
                           PanelLogDrawer IsNot Nothing AndAlso
                           PanelLogDrawer.Visibility = Visibility.Visible Then
                            DrawerLogBox.AppendText(line & Convert.ToChar(13) & Convert.ToChar(10))
                            DrawerLogBox.ScrollToEnd()
                        End If
                    End Sub)
        End Sub

        ''' <summary>
        ''' Marshal onto the dispatcher. Called from worker threads; falls back to
        ''' a direct call when already on the UI thread so ordering is preserved.
        ''' </summary>
        Private Sub RunOnUi(action As Action)
            If action Is Nothing Then Return
            If Dispatcher.CheckAccess() Then
                action()
            Else
                Dispatcher.BeginInvoke(action)
            End If
        End Sub

        ' ------------------------------------------------------------------
        ' local mod management (per-version settings page)
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Rebuilds the list from disk. Called whenever the page is opened and
        ''' after every mutation, because a rename or delete invalidates every
        ''' row in the list and re-reading is cheaper than patching rows.
        ''' </summary>
        Private Sub RefreshLocalMods()
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                _localMods = New List(Of LocalMod)()
                LocalModList.ItemsSource = _localMods
                TxtModHeader.Text = "版本设置"
                TxtModSummary.Text = ""
                TxtLocalModEmpty.Text = "先到左侧选择一个实例。"
                TxtLocalModEmpty.Visibility = Visibility.Visible
                UpdateLocalModButtons()
                Return
            End If

            _localMods = _localModService.Scan(inst.ModsDir)
            _localModsFor = inst.Name
            LocalModList.ItemsSource = _localMods

            Dim loaderText = If(inst.HasLoader(), inst.Loader.ToString(), "原版")
            ' The header names the instance, not the category: switching to 存档管理
            ' used to leave "模组 · <name>" sitting above the saves list.
            TxtModHeader.Text = inst.DisplayName
            TxtModSummary.Text = MinecraftVersionOf(inst) & " / " & loaderText &
                                 " · " & _localMods.Count.ToString() & " 个文件"

            ' A vanilla instance has no loader, so a jar in mods would never load.
            ' Saying so is more useful than showing an empty list with no reason.
            If _localMods.Count = 0 Then
                TxtLocalModEmpty.Text = If(inst.HasLoader(),
                                           "这个版本的 mods 目录是空的。到「下载」页安装模组。",
                                           "原版实例不能加载模组。先安装 Forge / Fabric 等加载器。")
                TxtLocalModEmpty.Visibility = Visibility.Visible
            Else
                TxtLocalModEmpty.Visibility = Visibility.Collapsed
            End If

            UpdateLocalModButtons()
        End Sub

        Private Sub UpdateLocalModButtons()
            Dim pick = TryCast(LocalModList.SelectedItem, LocalMod)
            Dim has = pick IsNot Nothing
            BtnModToggle.IsEnabled = has AndAlso Not _busy
            BtnModDelete.IsEnabled = has AndAlso Not _busy
            BtnModUpdate.IsEnabled = has AndAlso pick.HasUpdate AndAlso Not _busy
            If has Then
                BtnModToggle.Content = If(pick.Enabled, "禁用", "启用")
            Else
                BtnModToggle.Content = "禁用"
            End If
        End Sub

        Private Sub OnLocalModRefreshClick(sender As Object, e As RoutedEventArgs)
            RefreshLocalMods()
            TxtLocalModStatus.Text = "已刷新。"
        End Sub

        Private Sub OnLocalModSelected(sender As Object, e As SelectionChangedEventArgs)
            UpdateLocalModButtons()
        End Sub

        Private Sub OnLocalModToggleClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim pick = TryCast(LocalModList.SelectedItem, LocalMod)
            If pick Is Nothing Then Return

            Dim want = Not pick.Enabled
            If Not _localModService.SetEnabled(pick, want) Then
                TxtLocalModStatus.Text = "无法改名：目标文件名已被占用，或文件不可写。"
                Return
            End If
            TxtLocalModStatus.Text = If(want, "已启用：", "已禁用：") & pick.FileName
            RefreshLocalMods()
        End Sub

        Private Sub OnLocalModDeleteClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim pick = TryCast(LocalModList.SelectedItem, LocalMod)
            If pick Is Nothing Then Return

            ' Corner brackets: VB treats the full-width quotes U+201C/U+201D as
            ' string delimiters, so a name wrapped in those writes the
            ' concatenation syntax into the message instead of the file name.
            Dim answer = MessageBox.Show("要卸载 「" & pick.FileName & "」 吗？文件会被删除。",
                                         "Lodestone", MessageBoxButton.YesNo,
                                         MessageBoxImage.Warning)
            If answer <> MessageBoxResult.Yes Then Return

            If Not _localModService.Uninstall(pick) Then
                TxtLocalModStatus.Text = "删除失败：文件可能被游戏占用。"
                Return
            End If
            TxtLocalModStatus.Text = "已卸载：" & pick.FileName
            RefreshLocalMods()
        End Sub

        Private Sub OnLocalModCheckUpdatesClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim inst = CurrentInstance()
            If inst Is Nothing Then
                TxtLocalModStatus.Text = "先选择一个实例。"
                Return
            End If
            If _localMods.Count = 0 Then
                TxtLocalModStatus.Text = "没有可检查的模组。"
                Return
            End If

            BeginWork()
            TxtLocalModStatus.Text = "正在向 Modrinth 核对…"
            Dim gameVersion = MinecraftVersionOf(inst)
            Dim loaderName = inst.Loader.ToString()
            Dim mods = _localMods
            Dim token = If(_cancelSource Is Nothing, CancellationToken.None, _cancelSource.Token)

            Task.Run(Sub()
                         Try
                             _localModService.CheckUpdates(mods, gameVersion, loaderName, token,
                                                           Sub(done, total)
                                                               RunOnUi(Sub()
                                                                           TxtLocalModStatus.Text =
                                                                               "正在核对 " & done.ToString() &
                                                                               " / " & total.ToString()
                                                                       End Sub)
                                                           End Sub)
                             Dim updates = 0
                             For Each m In mods
                                 If m.HasUpdate Then updates += 1
                             Next
                             Dim unknown = 0
                             For Each m In mods
                                 If m.Enabled AndAlso Not m.KnownOnModrinth Then unknown += 1
                             Next
                             RunOnUi(Sub()
                                         RefreshLocalMods()
                                         Dim text = "核对完成：" & updates.ToString() & " 个可更新"
                                         If unknown > 0 Then
                                             text &= "，" & unknown.ToString() & " 个在 Modrinth 上查不到"
                                         End If
                                         TxtLocalModStatus.Text = text
                                     End Sub)
                         Catch ex As Exception
                             RunOnUi(Sub() TxtLocalModStatus.Text = "检查失败：" & ex.Message)
                         Finally
                             RunOnUi(Sub() FinishWork("就绪"))
                         End Try
                     End Sub)
        End Sub

        Private Sub OnLocalModUpdateClick(sender As Object, e As RoutedEventArgs)
            If _busy Then Return
            Dim pick = TryCast(LocalModList.SelectedItem, LocalMod)
            If pick Is Nothing OrElse Not pick.HasUpdate Then Return

            BeginWork()
            TxtLocalModStatus.Text = "正在下载 " & pick.UpdateVersionNumber & "…"
            Dim token = If(_cancelSource Is Nothing, CancellationToken.None, _cancelSource.Token)
            Dim target = pick

            Task.Run(Sub()
                         Try
                             Dim err = _localModService.ApplyUpdate(target, token)
                             RunOnUi(Sub()
                                         If err = "" Then
                                             RefreshLocalMods()
                                             TxtLocalModStatus.Text = "已更新：" & target.FileName
                                         Else
                                             TxtLocalModStatus.Text = "更新失败：" & err
                                         End If
                                     End Sub)
                         Catch ex As Exception
                             RunOnUi(Sub() TxtLocalModStatus.Text = "更新失败：" & ex.Message)
                         Finally
                             RunOnUi(Sub() FinishWork("就绪"))
                         End Try
                     End Sub)
        End Sub

        ' ------------------------------------------------------------------
        ' external (authlib-injector) login
        ' ------------------------------------------------------------------

        ''' <summary>
        ''' Third-party login. The password is used for this call only and is
        ''' never written anywhere; what gets saved is the resulting access
        ''' token, through AccountStore's DPAPI path.
        ''' </summary>
        ''' <summary>
        ''' External (skin-site) login.
        '''
        ''' Uses AuthlibAuth.Login, not Authenticate: an account owning more than
        ''' one character authenticates with an UNBOUND token, which the session
        ''' server then rejects — the game shows "Invalid session" rather than the
        ''' login failing, so it looks like a launcher bug in game. Login binds the
        ''' character as part of signing in.
        '''
        ''' When the account owns several characters and the user has not picked
        ''' one, the picker is filled and the user is asked to choose instead of
        ''' silently taking the first: logging someone in as the wrong character
        ''' is worse than one extra click.
        ''' </summary>
        Private Sub OnAuthlibLoginClick(sender As Object, e As RoutedEventArgs)
            Dim server = If(TxtAuthlibServer.Text, "").Trim()
            ' The account box is its own field now. It used to read TxtPlayer (the
            ' offline player name, which lives on the Settings page), so there was
            ' nowhere on this panel to type an email -- the visible form only had
            ' server and password and the login silently used the offline name.
            Dim name = If(TxtAuthlibAccount.Text, "").Trim()
            Dim password = If(TxtAuthlibPassword.Password, "")
            Dim picked = TryCast(ComboAuthlibProfile.SelectedItem, AuthlibProfile)
            Dim wantedName = If(picked Is Nothing, "", picked.UserName)

            If server.Length = 0 Then
                TxtAuthlibStatus.Text = "请填写服务器地址。"
                Return
            End If
            If name.Length = 0 Then
                TxtAuthlibStatus.Text = "请填写账号（邮箱）。"
                TxtAuthlibAccount.Focus()
                Return
            End If
            If password.Length = 0 Then
                TxtAuthlibStatus.Text = "请填写密码。"
                TxtAuthlibPassword.Focus()
                Return
            End If

            BeginWork()
            BtnAuthlibLogin.IsEnabled = False
            TxtAuthlibStatus.Text = "正在登录 " & server & "…"

            Task.Run(Sub()
                         Try
                             Dim res = AuthlibAuth.Login(server, name, password, "",
                                                         If(wantedName = "", Nothing, wantedName),
                                                         CancellationToken.None)

                             If res Is Nothing OrElse Not res.Success Then
                                 Dim why = If(res Is Nothing, "没有响应",
                                              If(res.ErrorMessage, res.ErrorCode))
                                 Dim multi = res IsNot Nothing AndAlso res.AvailableProfiles IsNot Nothing AndAlso
                                             res.AvailableProfiles.Count > 1

                                 RunOnUi(Sub()
                                             TxtAuthlibStatus.Text = "登录失败：" & why
                                             ' Offer the character list so the user can pick one and
                                             ' retry, instead of being told only that it failed.
                                             If multi Then ShowProfilePicker(res.AvailableProfiles, res.UserName)
                                         End Sub)
                                 Return
                             End If

                             ' A single-character account needs no choice; a multi one
                             ' that the server bound on its own is fine too.
                             Dim needsChoice = res.AvailableProfiles IsNot Nothing AndAlso
                                               res.AvailableProfiles.Count > 1 AndAlso
                                               wantedName = ""

                             Dim session As New AccountSession(
                                 res.UserName, res.Uuid, res.AccessToken,
                                 If(_authlibServer = "", "mojang", "mojang"),
                                 SessionState.Valid)

                             RunOnUi(Sub()
                                         _accountSession = session
                                         _authlibServer = AuthlibAuth.NormalizeServer(server)
                                         _authlibClientToken = If(res.ClientToken, "")
                                         _msRefreshToken = ""
                                         ' Opt-in password memory: the checkbox defaults on, and
                                         ' the password rides inside the DPAPI account blob.
                                         Dim rememberedPw = If(ChkRememberPassword.IsChecked.GetValueOrDefault(True), password, "")
                                         TxtAuthlibPassword.Password = ""
                                         PanelDeviceCode.Visibility = Visibility.Collapsed
                                         RememberSession(AccountKind.AuthlibInjector, session, "", _authlibServer, rememberedPw)

                                         If needsChoice Then
                                             ShowProfilePicker(res.AvailableProfiles, res.UserName)
                                             TxtAuthlibStatus.Text = "已登录，但这个账号有 " &
                                                 res.AvailableProfiles.Count & " 个角色。当前是 " &
                                                 res.UserName & "，要换请在下方选择后用这个角色登录。"
                                         Else
                                             If PanelAuthlibProfile.Visibility = Visibility.Visible Then
                                                 ShowProfilePicker(res.AvailableProfiles, res.UserName)
                                             End If
                                             TxtAuthlibStatus.Text = "已登录：" & session.UserName
                                         End If
                                         SetAccountMessage("外置登录成功，启动时会自动注入皮肤站。")
                                         RefreshAccountUi()
                                     End Sub)
                         Catch ex As Exception
                             RunOnUi(Sub() TxtAuthlibStatus.Text = "登录失败：" & ex.Message)
                         Finally
                             RunOnUi(Sub()
                                         BtnAuthlibLogin.IsEnabled = True
                                     End Sub)
                             FinishWork("就绪")
                         End Try
                     End Sub)
        End Sub

        ''' <summary>
        ''' Fills the character combo and reveals it. Called on success (so the user
        ''' can switch) and on failure with several characters (so the user can pick
        ''' one and retry).
        ''' </summary>
        Private Sub ShowProfilePicker(profiles As List(Of AuthlibProfile), selectedName As String)
            If profiles Is Nothing OrElse profiles.Count = 0 Then
                PanelAuthlibProfile.Visibility = Visibility.Collapsed
                Return
            End If

            ComboAuthlibProfile.ItemsSource = profiles
            ComboAuthlibProfile.DisplayMemberPath = "UserName"

            Dim match As AuthlibProfile = Nothing
            For Each p In profiles
                If String.Equals(p.UserName, selectedName, StringComparison.OrdinalIgnoreCase) Then
                    match = p
                    Exit For
                End If
            Next
            If match Is Nothing Then match = profiles(0)
            ComboAuthlibProfile.SelectedItem = match

            PanelAuthlibProfile.Visibility = Visibility.Visible

            ' The picker is only useful with a name to switch to.
            BtnAuthlibUseProfile.IsEnabled = profiles.Count > 1
        End Sub

        ''' <summary>
        ''' Switches the active character without asking for the password again:
        ''' the stored token plus a bound refresh is enough for the server.
        ''' </summary>
        Private Sub OnAuthlibUseProfileClick(sender As Object, e As RoutedEventArgs)
            Dim picked = TryCast(ComboAuthlibProfile.SelectedItem, AuthlibProfile)
            If picked Is Nothing Then
                TxtAuthlibStatus.Text = "请先选择一个角色。"
                Return
            End If
            If _accountSession Is Nothing OrElse String.IsNullOrEmpty(_authlibServer) Then
                TxtAuthlibStatus.Text = "请先完成外置登录。"
                Return
            End If

            BeginWork()
            BtnAuthlibUseProfile.IsEnabled = False
            TxtAuthlibStatus.Text = "正在切换到 " & picked.UserName & "…"

            Dim server = _authlibServer
            Dim token = _accountSession.AccessToken
            Dim clientToken = If(_authlibClientToken, "")
            Dim target = picked

            Task.Run(Sub()
                         Try
                             Dim res = AuthlibAuth.Refresh(server, token, clientToken,
                                                           CancellationToken.None,
                                                           target.Uuid, target.UserName)
                             If res Is Nothing OrElse Not res.Success Then
                                 Dim why = If(res Is Nothing, "没有响应",
                                              If(res.ErrorMessage, res.ErrorCode))
                                 RunOnUi(Sub() TxtAuthlibStatus.Text = "切换失败：" & why)
                                 Return
                             End If

                             Dim session As New AccountSession(
                                 res.UserName, res.Uuid, res.AccessToken, "mojang", SessionState.Valid)

                             RunOnUi(Sub()
                                         _accountSession = session
                                         _authlibClientToken = res.ClientToken
                                         RememberSession(AccountKind.AuthlibInjector, session, "", server)
                                         TxtAuthlibStatus.Text = "已切换到：" & session.UserName
                                         SetAccountMessage("当前角色：" & session.UserName)
                                         RefreshAccountUi()
                                     End Sub)
                         Catch ex As Exception
                             RunOnUi(Sub() TxtAuthlibStatus.Text = "切换失败：" & ex.Message)
                         Finally
                             RunOnUi(Sub()
                                         BtnAuthlibUseProfile.IsEnabled = True
                                     End Sub)
                             FinishWork("就绪")
                         End Try
                     End Sub)
        End Sub

        ''' <summary>
        ''' Opens a file picker for a token JSON and imports it through the same
        ''' path as a dropped file. Before this the button only printed "drag a
        ''' file here" — there was no way to open anything, which made the
        ''' feature look broken on a desktop that does not drag files.
        ''' </summary>
        Private Sub OnAuthlibDropHintClick(sender As Object, e As RoutedEventArgs)
            Dim dlg As New Microsoft.Win32.OpenFileDialog()
            dlg.Title = "选择令牌 JSON 文件"
            dlg.Filter = "令牌 JSON (*.json)|*.json|所有文件 (*.*)|*.*"
            dlg.CheckFileExists = True
            dlg.Multiselect = False
            If dlg.ShowDialog(Me) <> True Then Return
            ImportAuthlibTokenFile(dlg.FileName)
        End Sub

        Private Sub OnWindowDragOver(sender As Object, e As DragEventArgs)
            If e.Data Is Nothing Then Return
            If e.Data.GetDataPresent(DataFormats.FileDrop) Then
                e.Effects = DragDropEffects.Copy
                e.Handled = True
            End If
        End Sub

        ''' <summary>
        ''' Accepts a dropped token JSON: either an authlib response
        ''' ({accessToken, selectedProfile:{name,id}}) or a launcher export with
        ''' the same fields nested one level down. Both shapes carry everything
        ''' needed to build a session without a password.
        ''' </summary>
        Private Sub OnWindowDrop(sender As Object, e As DragEventArgs)
            If e.Data Is Nothing Then Return
            If Not e.Data.GetDataPresent(DataFormats.FileDrop) Then Return
            e.Handled = True

            Dim paths = TryCast(e.Data.GetData(DataFormats.FileDrop), String())
            If paths Is Nothing OrElse paths.Length = 0 Then Return
            ImportAuthlibTokenFile(paths(0))
        End Sub

        ''' <summary>
        ''' Imports an authlib token JSON: either an authlib response
        ''' ({accessToken, selectedProfile:{name,id}}) or a launcher export with
        ''' the same fields nested one level down. Both shapes carry everything
        ''' needed to build a session without a password. Shared by the file
        ''' picker and the window drop handler.
        ''' </summary>
        Private Sub ImportAuthlibTokenFile(droppedPath As String)
            If Not File.Exists(droppedPath) Then Return

            Try
                Dim text = File.ReadAllText(droppedPath)
                Dim node = Json.Parse(text)
                If node Is Nothing Then
                    TxtAuthlibStatus.Text = "这个文件不是有效的 JSON。"
                    Return
                End If

                ' A launcher export wraps the same fields under one key; unwrap
                ' rather than duplicate the reader.
                If String.IsNullOrEmpty(JsonAccess.StrPath(node, "accessToken")) Then
                    For Each key In JsonAccess.Keys(node)
                        Dim inner = JsonAccess.Obj(JsonAccess.Path(node, key))
                        If inner IsNot Nothing AndAlso
                           Not String.IsNullOrEmpty(JsonAccess.StrPath(inner, "accessToken")) Then
                            node = inner
                            Exit For
                        End If
                    Next
                End If

                Dim token = JsonAccess.StrPath(node, "accessToken")
                If token.Length = 0 Then
                    TxtAuthlibStatus.Text = "文件里找不到 accessToken。"
                    Return
                End If

                Dim userName = JsonAccess.StrPath(node, "selectedProfile", "name")
                Dim uuid = JsonAccess.StrPath(node, "selectedProfile", "id")
                If userName.Length = 0 Then userName = JsonAccess.StrPath(node, "name")
                If uuid.Length = 0 Then uuid = JsonAccess.StrPath(node, "uuid")
                Dim server = JsonAccess.StrPath(node, "server")
                If server.Length = 0 Then server = If(TxtAuthlibServer.Text, "").Trim()

                If userName.Length = 0 OrElse uuid.Length = 0 Then
                    TxtAuthlibStatus.Text = "文件里缺少玩家名或 UUID。"
                    Return
                End If

                Dim session As New AccountSession(userName, uuid, token, "mojang",
                                                  SessionState.Valid)
                _accountSession = session
                _authlibServer = If(server.Length > 0, AuthlibAuth.NormalizeServer(server), "")
                _msRefreshToken = ""
                TxtAuthlibStatus.Text = "已从文件登录：" & userName
                SetAccountMessage("已导入令牌文件：" & Path.GetFileName(droppedPath))
                RememberSession(AccountKind.AuthlibInjector, session, "", _authlibServer)
                RefreshAccountUi()
            Catch ex As Exception
                TxtAuthlibStatus.Text = "读取失败：" & ex.Message
            End Try
        End Sub

        ''' <summary>
        ''' Path to the injector jar, downloading it once when missing. The jar is
        ''' a separate artifact from the skin server itself, so it is fetched from
        ''' the project's own release channel rather than the user's site.
        ''' </summary>
        Private Function EnsureAuthlibInjector() As String
            Dim root = If(_config Is Nothing, LauncherConfig.DefaultGameRoot(), _config.GameRoot)
            Dim dir = Path.Combine(root, "authlib-injector")
            Dim jar = Path.Combine(dir, "authlib-injector.jar")
            If File.Exists(jar) Then Return jar

            Try
                Directory.CreateDirectory(dir)
                Dim url = ResolveInjectorDownloadUrl()
                If url = "" Then
                    AppendLog("[外置登录] 找不到可下载的 authlib-injector。")
                    Return ""
                End If
                AppendLog("[外置登录] 下载 " & url)
                Dim dl As New Downloader()
                Dim item As New DownloadItem(url, jar)
                Dim res = dl.Download(item, CancellationToken.None, Nothing)
                If res IsNot Nothing AndAlso res.Success AndAlso File.Exists(jar) Then
                    AppendLog("[外置登录] 已下载 authlib-injector：" & jar)
                    Return jar
                End If
                AppendLog("[外置登录] authlib-injector 下载失败：" &
                          If(res Is Nothing, "未知原因", res.ErrorMessage))
            Catch ex As Exception
                AppendLog("[外置登录] authlib-injector 下载异常：" & ex.Message)
            End Try
            Return ""
        End Function

        ''' <summary>
        ''' The release asset is named authlib-injector-<version>.jar, so the
        ''' convenient releases/latest/download/authlib-injector.jar path 404s.
        ''' Ask the API for the asset that actually exists, and fall back to the
        ''' tag-derived name in case the API is rate-limited from this machine.
        ''' </summary>
        Private Shared Function ResolveInjectorDownloadUrl() As String
            Const api As String = "https://api.github.com/repos/yushijinhun/authlib-injector/releases/latest"
            Try
                Dim req = DirectCast(System.Net.WebRequest.Create(api), System.Net.HttpWebRequest)
                req.UserAgent = "Lodestone-Launcher"
                req.Timeout = 15000
                req.Accept = "application/vnd.github+json"
                Using resp = req.GetResponse()
                    Using sr As New IO.StreamReader(resp.GetResponseStream())
                        Dim node = Json.Parse(sr.ReadToEnd())
                        Dim tag = JsonAccess.StrPath(node, "tag_name")
                        Dim assets = JsonAccess.ArrPath(node, "assets")
                        If assets IsNot Nothing Then
                            For Each a In assets
                                Dim name = JsonAccess.StrPath(a, "name")
                                Dim dl = JsonAccess.StrPath(a, "browser_download_url")
                                If name.EndsWith(".jar", StringComparison.OrdinalIgnoreCase) AndAlso dl <> "" Then
                                    Return dl
                                End If
                            Next
                        End If
                        If tag <> "" Then
                            Return "https://github.com/yushijinhun/authlib-injector/releases/download/" &
                                   tag & "/authlib-injector-" & tag.TrimStart("v"c) & ".jar"
                        End If
                    End Using
                End Using
            Catch ex As Exception
                ' Falling through keeps launch working when only the API is blocked.
            End Try
            Return "https://github.com/yushijinhun/authlib-injector/releases/latest/download/authlib-injector.jar"
        End Function

    End Class

End Namespace
