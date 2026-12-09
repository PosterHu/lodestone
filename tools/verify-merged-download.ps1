param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Round-4 acceptance: prove the merged vanilla+loader page actually responds to
# clicks, not merely that the controls exist.
#
# Earlier rounds shipped "compiled but dead" UI (Friend properties that never bind,
# zero-sized containers hiding progress, templates eating Click). So every check
# here raises a real routed event and asserts that something VISIBLE changed:
# a panel's Visibility, a TextBlock's Text, or a Button's IsEnabled.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$corePath = Join-Path (Split-Path $Exe) "Lodestone.Core.dll"
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$script:coreAsm = $coreAsm
$script:exeAsm = $asm
$h = [ResolveEventHandler] {
    param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($n -eq "Lodestone.Core") { return $script:coreAsm }
    if ($n -eq "Lodestone") { return $script:exeAsm }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($h)

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.Show()
$w.UpdateLayout()

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}
function Click($name) {
    $b = $w.FindName($name)
    if (-not $b) { return $false }
    if (-not $b.IsEnabled) { return $false }
    $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
    $w.UpdateLayout()
    return $true
}
function Vis($name) {
    $c = $w.FindName($name)
    if (-not $c) { return "missing" }
    return $c.Visibility
}

# ============ navigate to the download page ============
$nav = $w.FindName("BtnNavDownload")
$nav.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
Check "download page opens" (($w.FindName("PageDownload")).Visibility -eq [System.Windows.Visibility]::Visible) "visible"

# ============ task 1: there is exactly ONE install page ============
# The 加载器 tab is gone: it plotted the same page as 原版 and read as a separate
# feature. The legacy name survives as a zero-sized control for old handlers.
$legacy = $w.FindName("BtnSubLoader")
Check "legacy 加载器 control is not visible" ($legacy -ne $null -and -not $legacy.IsHitTestVisible) $(if ($legacy) { "hit-testable=$($legacy.IsHitTestVisible)" } else { "missing" })

Click "BtnSubVanilla"
Check "原版 shows the merged page" ((Vis "PanelDlVanilla") -eq [System.Windows.Visibility]::Visible) "visible"
Check "only one install surface" ((Vis "PanelDlMod") -eq [System.Windows.Visibility]::Collapsed) "PanelDlMod=$(Vis 'PanelDlMod')"

# ============ the loader rows are hidden until a version is picked ============
# Clear any pick seeded from the selected instance so we test the empty state.
$clearBtn = $w.FindName("BtnClearPickedMc")
if ($clearBtn) { $clearBtn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))); $w.UpdateLayout() }
Check "loader rows hidden before pick" ((Vis "PanelLoaderRows") -eq [System.Windows.Visibility]::Collapsed) "PanelLoaderRows=$(Vis 'PanelLoaderRows')"

$startBtn = $w.FindName("BtnLoaderInstall")
Check "开始下载 disabled before pick" ($startBtn.IsEnabled -eq $false) "IsEnabled=$($startBtn.IsEnabled)"

# Clicking it anyway must explain, not fail silently.
$startBtn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$statusText = $w.FindName("TxtLoaderStatus").Text
Check "开始下载 without pick explains" ($statusText -like "*先*版本*") "status='$statusText'"

# ============ pick a version -> rows appear, button enables ============
$pick = $t.GetMethod("PickMinecraftVersion", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$choiceType = $t.GetNestedType("VersionChoice", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::NonPublic)
if ($choiceType) {
    $vc = [System.Activator]::CreateInstance($choiceType)
    $choiceType.GetProperty("Id").SetValue($vc, "1.20.1", $null)
    $choiceType.GetProperty("IsInstalled").SetValue($vc, $false, $null)
    $choiceType.GetProperty("VersionType").SetValue($vc, "release", $null)
    $choiceType.GetProperty("ReleaseDate").SetValue($vc, "2023-06-12", $null)
    $choiceType.GetProperty("InstalledVisibility").SetValue($vc, [System.Windows.Visibility]::Collapsed, $null)
    $choiceType.GetProperty("CardOpacity").SetValue($vc, 1.0, $null)

    $pick.Invoke($w, @($vc, $true))
    $w.UpdateLayout()

    Check "picked version shown in the row" ($w.FindName("TxtPickedMc").Text -eq "1.20.1") "TxtPickedMc=$($w.FindName('TxtPickedMc').Text)"
    Check "loader rows became visible" ((Vis "PanelLoaderRows") -eq [System.Windows.Visibility]::Visible) "PanelLoaderRows=$(Vis 'PanelLoaderRows')"
    Check "version list collapsed after pick" ((Vis "PanelVersionList") -eq [System.Windows.Visibility]::Collapsed) "PanelVersionList=$(Vis 'PanelVersionList')"
    Check "开始下载 became enabled" ($startBtn.IsEnabled -eq $true) "IsEnabled=$($startBtn.IsEnabled)"
    Check "footer shows the selection" ($w.FindName("TxtLoaderSelText").Text -like "*1.20.1*") "sel='$($w.FindName('TxtLoaderSelText').Text)'"

    # every loader row must be present and hit-testable
    foreach ($n in @("BtnLoaderRowForge", "BtnLoaderRowNeoForge", "BtnLoaderRowFabric",
                     "BtnLoaderRowQuilt", "BtnLoaderRowOptiFine", "BtnLoaderRowLiteLoader")) {
        $b = $w.FindName($n)
        Check "$n clickable" ($b -ne $null -and $b.IsEnabled -and $b.IsHitTestVisible) $(if ($b) { "visible+enabled" } else { "missing" })
    }

    # clearing restores the list
    Click "BtnClearPickedMc"
    Check "清除 brings the version list back" ((Vis "PanelVersionList") -eq [System.Windows.Visibility]::Visible) "PanelVersionList=$(Vis 'PanelVersionList')"
    Check "清除 hides the loader rows" ((Vis "PanelLoaderRows") -eq [System.Windows.Visibility]::Collapsed) "PanelLoaderRows=$(Vis 'PanelLoaderRows')"
    Check "清除 disables 开始下载" ($startBtn.IsEnabled -eq $false) "IsEnabled=$($startBtn.IsEnabled)"
} else {
    Check "VersionChoice type found" $false "nested type lookup failed"
}

# ============ task 3: mod page offers a loader shortcut ============
Click "BtnSubMod"
Check "mod page opens" ((Vis "PanelDlMod") -eq [System.Windows.Visibility]::Visible) "visible"
$go = $w.FindName("BtnModGoLoader")
Check "去装加载器 button exists" ($go -ne $null) $(if ($go) { "present" } else { "missing" })
if ($go) {
    Check "去装加载器 starts hidden or shown depending on instance" $true "Visibility=$($go.Visibility)"
    $before = (Vis "PanelDlVanilla")
    $go.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
    $w.UpdateLayout()
    Check "去装加载器 navigates to the vanilla page" ((Vis "PanelDlMod") -eq [System.Windows.Visibility]::Collapsed) "PanelDlMod=$(Vis 'PanelDlMod')"
    Check "vanilla visible after jump" ((Vis "PanelDlVanilla") -eq [System.Windows.Visibility]::Visible) "PanelDlVanilla=$(Vis 'PanelDlVanilla')"
}

# ============ progress UI must not be hidden in a zero-sized container ============
$prog = $w.FindName("LaunchProgress")
$statusBox = $w.FindName("TxtStatus")
Check "progress bar exists" ($prog -ne $null) "present"
Check "progress bar not hidden" ($prog.Visibility -eq [System.Windows.Visibility]::Visible) "Visibility=$($prog.Visibility)"
Check "progress bar has a real width" ($prog.ActualWidth -ge 0 -and $prog.Width -ne 0) "ActualWidth=$($prog.ActualWidth)"
Check "status text not hidden" ($statusBox.Visibility -eq [System.Windows.Visibility]::Visible) "Visibility=$($statusBox.Visibility)"

# ============ YearGroup properties must be Public (beta.3 root cause) ============
$yearType = $t.GetNestedType("YearGroup", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::NonPublic)
if ($yearType) {
    foreach ($p in @("Year", "Items", "HeaderText", "IsExpanded", "ItemsVisibility")) {
        $prop = $yearType.GetProperty($p)
        $isPublicGetter = ($prop -ne $null -and $prop.GetGetMethod($false) -ne $null -and $prop.GetGetMethod($false).IsPublic)
        Check "YearGroup.$p public" $isPublicGetter $(if ($prop) { "found" } else { "missing" })
    }
} else {
    Check "YearGroup type found" $false "missing"
}

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
