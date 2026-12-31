param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the prototype-specific pieces added on top of the earlier restyle:
# dark title bar, top nav, status pill, signal bars on every loader row, the
# right-column entry cards, log tool buttons, and the global overlays.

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
function Has($n) { return ($w.FindName($n) -ne $null) }

# --- 1. title bar + top nav ---------------------------------------------
foreach ($n in @("BtnTitleMin", "BtnTitleMax", "BtnTitleClose")) {
    Check "title-bar $n" (Has $n) "present"
}
foreach ($n in @("BtnNavLaunch", "BtnNavDownload", "BtnNavMore", "BtnNavSettings")) {
    Check "top nav $n" (Has $n) "present"
}
Check "status pill" (Has "PanelStatusPill") "present"
Check "status dot" (Has "EllipseStatusDot") "present"
Check "command palette hint button" (Has "BtnCommandPalette") "present"

# nav highlight uses Tag="on" (the style paints the underline from it)
$launchBtn = $w.FindName("BtnNavLaunch")
Check "active nav tagged on" ($launchBtn.Tag -eq "on") "Tag=$($launchBtn.Tag)"

# --- 2. launch page columns ---------------------------------------------
foreach ($n in @("InstanceList", "TxtLaunchVersion", "BtnLaunch", "PanelRunning",
                 "TxtMemNow", "TxtFpsNow", "SparkLine", "BtnVersionSettings", "BtnAccountManage")) {
    Check "launch page $n" (Has $n) "present"
}
foreach ($n in @("BtnQuickVersionSettings", "BtnQuickAccount", "BtnQuickOpenFolder", "BtnQuickRefresh")) {
    Check "quick entry $n" (Has $n) "present"
}
$quickVer = $w.FindName("BtnQuickVersionSettings")
Check "quick 版本设置 hit-testable" ($quickVer -ne $null -and $quickVer.IsHitTestVisible) "ok"

# --- 3. loader rows carry the signal bars -------------------------------
foreach ($k in @("Forge", "NeoForge", "Fabric", "Quilt", "OptiFine", "LiteLoader")) {
    $bars = 0
    foreach ($i in 1..3) { if (Has "Sig$k$i") { $bars++ } }
    Check "$k signal bars" ($bars -eq 3) "$bars/3"
    Check "$k signal label" (Has "TxtSig$k") "present"
}

# setLoaderState must repaint the bars (state -> colour/count)
$setState = $t.GetMethod("SetLoaderState", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$lk = $coreAsm.GetType("Lodestone.Installer.LoaderKind")
if ($setState -and $lk) {
    $forge = [Enum]::Parse($lk, "Forge")
    # Real state strings as SetLoaderState is called in MainWindow: a picked
    # build shows just its version; "已安装 …" and "可以安装" were from the old
    # prototype and matched no live code path, so this test used to compare a
    # hard-coded success fill against itself and fail.
    $setState.Invoke($w, @($forge, "66.0.2"))
    $sig3 = $w.FindName("SigForge3")
    $okFill = $sig3.Background.ToString()
    $setState.Invoke($w, @($forge, "与 Fabric 不兼容"))
    $idleFill = $w.FindName("SigForge3").Background.ToString()
    Check "signal repaints per state" ($okFill -ne $idleFill) "$okFill vs $idleFill"
    $lbl = $w.FindName("TxtSigForge").Text
    Check "incompatible row is not shown as selected" ($lbl -ne "已选" -and $lbl -ne "就绪") $lbl
} else {
    Check "SetLoaderState exists" $false "not found"
}

# --- 4. log tools --------------------------------------------------------
foreach ($n in @("BtnCopyLog", "BtnSaveLog", "BtnClearLog", "BtnAutoScroll", "LogBox")) {
    Check "log tool $n" (Has $n) "present"
}
$auto = $w.FindName("BtnAutoScroll")
Check "auto-scroll starts on" ($auto.Content -eq "自动滚动：开") $auto.Content

# --- 5. global overlays --------------------------------------------------
foreach ($n in @("PanelOverlay", "PanelCommandPalette", "TxtCommandQuery",
                 "CommandList", "PanelLogDrawer", "BtnCloseLogDrawer", "PanelToast", "TxtToast")) {
    Check "overlay $n" (Has $n) "present"
}

$palette = $w.FindName("PanelCommandPalette")
Check "palette starts hidden" ($palette.Visibility -eq [System.Windows.Visibility]::Collapsed) $palette.Visibility

$toggle = $t.GetMethod("ToggleCommandPalette", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
if ($toggle) {
    $toggle.Invoke($w, @($true))
    $w.UpdateLayout()
    Check "palette opens" ($palette.Visibility -eq [System.Windows.Visibility]::Visible) $palette.Visibility
    $list = $w.FindName("CommandList")
    Check "palette populated" ($list.Items.Count -gt 0) "$($list.Items.Count) commands"
    $toggle.Invoke($w, @($false))
    $w.UpdateLayout()
    Check "palette closes" ($palette.Visibility -eq [System.Windows.Visibility]::Collapsed) $palette.Visibility
} else {
    Check "ToggleCommandPalette exists" $false "not found"
}

$toast = $t.GetMethod("ShowToast", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
if ($toast) {
    $panelToast = $w.FindName("PanelToast")
    $toast.Invoke($w, @("测试提示", "ok"))
    $w.UpdateLayout()
    Check "toast shows" ($panelToast.Visibility -eq [System.Windows.Visibility]::Visible) $panelToast.Visibility
    Check "toast text" ($w.FindName("TxtToast").Text -eq "测试提示") "打对了"
} else {
    Check "ShowToast exists" $false "not found"
}

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
