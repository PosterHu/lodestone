param([string]$Exe = "C:\Lodestone\bin\Release\Lodestone.exe")

# Verifies the beta.9 interface motion and the navigation bugs found while wiring it:
#  - active top-nav entry gets the teal foreground + underline (Tag=on trigger)
#  - More-page entry cards actually switch the visible download sub-section
#  - 账号管理 opens the visible account panel, not the log panel
#  - with motion ON, entrance animations are created (opacity < 1 right after switch)
#    and settle at opacity 1; loader chevron rotates 90 deg and back
#  - with motion OFF (ChkAnimateUi unchecked), switches are instant (opacity 1)
#  - config round-trip covered in verify-config; here UI checkbox <-> Motion.Enabled
# Save as UTF-8 with BOM for Windows PowerShell 5.1 Chinese literals.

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

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}
function Pump([int]$ms) {
    $frame = New-Object System.Windows.Threading.DispatcherFrame
    $timer = New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval = [TimeSpan]::FromMilliseconds($ms)
    $timer.add_Tick({ $timer.Stop(); $frame.Continue = $false })
    $timer.Start()
    [System.Windows.Threading.Dispatcher]::PushFrame($frame)
}

$flags = [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance
$t = $asm.GetType("Lodestone.UI.MainWindow")
$motionType = $asm.GetType("Lodestone.UI.Motion")
$motionEnabled = $motionType.GetProperty("Enabled", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static)

$w = [System.Activator]::CreateInstance($t)
$w.Width = 800; $w.Height = 500
$w.Show(); $w.UpdateLayout()
Pump 2500

function Click($name) {
    $b = $w.FindName($name)
    if ($b) { $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))) }
    $w.UpdateLayout()
}

# ---------- 1. motion is on by default ----------
Check "motion enabled by default" ($motionEnabled.GetValue($null) -eq $true) $motionEnabled.GetValue($null)

# ---------- 2. active top-nav has teal underline via Tag=on ----------
Click "BtnNavMore"
Pump 250
$nav = $w.FindName("BtnNavMore"); $nav.ApplyTemplate() | Out-Null
$ul = $nav.Template.FindName("Underline", $nav)
Check "active nav entry turns accent-coloured" ($nav.Foreground.ToString() -eq "#FF17978F") $nav.Foreground.ToString()
Check "active nav entry has accent underline" ($ul -ne $null -and $ul.Background.ToString() -eq "#FF17978F") $(if ($ul) { $ul.Background.ToString() } else { "missing" })
$idleNav = $w.FindName("BtnNavLaunch"); $idleNav.ApplyTemplate() | Out-Null
$idleUl = $idleNav.Template.FindName("Underline", $idleNav)
Check "inactive nav entry has no underline" ($idleUl.Background.ToString() -ne "#FF17978F") $idleUl.Background.ToString()

# ---------- 3. More entry cards actually switch visible sub-section ----------
Click "BtnEntryModSearch"
Check "More → Mod search lands on visible mod panel" ($w.FindName("PageDownload").Visibility -eq 'Visible' -and $w.FindName("PanelDlMod").Visibility -eq 'Visible' -and $w.FindName("PanelDlVanilla").Visibility -ne 'Visible') "mod=$($w.FindName('PanelDlMod').Visibility) vanilla=$($w.FindName('PanelDlVanilla').Visibility)"
Pump 400
Click "BtnNavMore"
Click "BtnEntryPackImport"
Check "More → Pack import lands on visible pack panel" ($w.FindName("PanelDlPack").Visibility -eq 'Visible' -and $w.FindName("PanelDlMod").Visibility -ne 'Visible') "pack=$($w.FindName('PanelDlPack').Visibility)"
Pump 400

# ---------- 4. 账号管理 opens the visible account panel ----------
Click "BtnNavLaunch"
Pump 300
Click "BtnQuickAccount"
Pump 300
Check "quick 账号管理 shows account panel" ($w.FindName("PageMore").Visibility -eq 'Visible' -and $w.FindName("PanelTabAccount").Visibility -eq 'Visible' -and $w.FindName("PanelTabLog").Visibility -ne 'Visible') "account=$($w.FindName('PanelTabAccount').Visibility) log=$($w.FindName('PanelTabLog').Visibility)"
Check "account segment button is highlighted" ($w.FindName("BtnSegAccount").Tag -eq "on") "tag=$($w.FindName('BtnSegAccount').Tag)"

# ---------- 5. page switch starts a fade and settles ----------
# Invoke ShowPage directly without UpdateLayout so the animation clock has not
# already elapsed while the big page was being laid out.
$showPageM = $t.GetMethod("ShowPage", $flags)
$pg = $w.FindName("PageDownload")
$showPageM.Invoke($w, @($pg))
Check "page change starts a fade-in" ($pg.HasAnimatedProperties -and $pg.RenderTransform -is [System.Windows.Media.TranslateTransform]) "animated=$($pg.HasAnimatedProperties) transform=$($pg.RenderTransform.GetType().Name)"
Pump 450
Check "page fade settles at opacity 1" ([math]::Abs($pg.Opacity - 1.0) -lt 0.001) "opacity=$($pg.Opacity)"
Check "page transform settled at rest" ($pg.RenderTransform -is [System.Windows.Media.TranslateTransform] -and [math]::Abs($pg.RenderTransform.Y) -lt 0.01) "Y=$($pg.RenderTransform.Y)"

# ---------- 6. loader drawer animates and chevron rotates ----------
$showPageM.Invoke($w, @($w.FindName("PageDownload")))
$w.UpdateLayout()
$w.FindName("BtnSubVanilla").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout(); Pump 400
# The mod search kicked off by the entry-card test may still be fetching; wait for it.
$busyField = $t.GetField("_busy", $flags)
$sw = [System.Diagnostics.Stopwatch]::StartNew()
while ([bool]$busyField.GetValue($w) -and $sw.ElapsedMilliseconds -lt 20000) { Pump 150 }
Check "loader drawer test starts when not busy" (-not [bool]$busyField.GetValue($w)) "busy=$($busyField.GetValue($w))"
# open Fabric drawer programmatically through its private handler (cached or waiting path)
$openLoader = $t.GetMethod("OnLoaderRowClick", $flags)
$lk = $coreAsm.GetType("Lodestone.Installer.LoaderKind")
$fabric = [Enum]::Parse($lk, "Fabric")
$openLoader.Invoke($w, @($fabric))
$w.UpdateLayout()
$drawer = $w.FindName("LoaderDrawerFabric")
$chev = $w.FindName("TxtChevronFabric")
$rot = $chev.RenderTransform
Check "opening Fabric drawer makes it visible" ($drawer.Visibility -eq 'Visible') $drawer.Visibility
Check "drawer starts a slide-in animation" ($drawer.Opacity -lt 1.0 -or ($drawer.RenderTransform -and $drawer.RenderTransform.Y -ne 0)) "opacity=$($drawer.Opacity)"
Check "loader chevron rotation animation starts" ($rot -is [System.Windows.Media.RotateTransform] -and $rot.HasAnimatedProperties) "animated=$($rot.HasAnimatedProperties) angle=$($rot.Angle)"
Pump 450
Check "drawer settles visible at opacity 1" ([math]::Abs($drawer.Opacity - 1.0) -lt 0.001 -and [math]::Abs($rot.Angle - 90.0) -lt 1.0) "opacity=$($drawer.Opacity) angle=$($rot.Angle)"
$openLoader.Invoke($w, @($fabric))
$w.UpdateLayout(); Pump 300
Check "clicking the row again closes the drawer" ($drawer.Visibility -eq 'Collapsed') $drawer.Visibility
Check "chevron returns to 0° on close" ([math]::Abs($rot.Angle) -lt 1.0) "angle=$($rot.Angle)"

# ---------- 7. command palette fade in/out ----------
$toggle = $t.GetMethod("ToggleCommandPalette", $flags)
$toggle.Invoke($w, @($true)); $w.UpdateLayout()
$pal = $w.FindName("PanelCommandPalette")
Check "palette starts a fade-in" ($pal.Opacity -lt 1.0) "opacity=$($pal.Opacity)"
Pump 350
Check "palette settles at opacity 1" ([math]::Abs($pal.Opacity - 1.0) -lt 0.001) "opacity=$($pal.Opacity)"
$toggle.Invoke($w, @($false)); $w.UpdateLayout()
Check "palette hidden immediately on close" ($pal.Visibility -eq 'Collapsed' -and [math]::Abs($pal.Opacity - 1.0) -lt 0.001) "vis=$($pal.Visibility) opacity=$($pal.Opacity)"

# ---------- 8. turning the preference off makes switches instant ----------
$chk = $w.FindName("ChkAnimateUi")
Check "settings checkbox exists and is checked by default" ($chk -ne $null -and $chk.IsChecked -eq $true) "checked=$($chk.IsChecked)"
$chk.IsChecked = $false
$w.UpdateLayout()
Check "unchecking 界面动效 disables Motion.Enabled" ($motionEnabled.GetValue($null) -eq $false) $motionEnabled.GetValue($null)
Click "BtnNavLaunch"
$pgLaunch = $w.FindName("PageLaunch")
Check "with motion off page switch is instant (opacity 1)" ([math]::Abs($pgLaunch.Opacity - 1.0) -lt 0.001) "opacity=$($pgLaunch.Opacity)"
Click "BtnNavMore"
$pgMore = $w.FindName("PageMore")
Check "with motion off second page switch is instant too" ([math]::Abs($pgMore.Opacity - 1.0) -lt 0.001) "opacity=$($pgMore.Opacity)"
$chk.IsChecked = $true
$w.UpdateLayout()
Check "re-checking 界面动效 re-enables Motion.Enabled" ($motionEnabled.GetValue($null) -eq $true) $motionEnabled.GetValue($null)

# ---------- 9. toast shows and can be reset ----------
$toastM = $t.GetMethod("ShowToast", $flags)
$toastM.Invoke($w, @("动效测试", "ok"))
$w.UpdateLayout()
$toast = $w.FindName("PanelToast")
Check "toast visible after ShowToast" ($toast.Visibility -eq 'Visible') $toast.Visibility
Check "toast starts a fade/slide-in" ($toast.Opacity -lt 1.0) "opacity=$($toast.Opacity)"
Pump 350
Check "toast settles at opacity 1" ([math]::Abs($toast.Opacity - 1.0) -lt 0.001) "opacity=$($toast.Opacity)"

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
