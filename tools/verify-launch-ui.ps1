param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies task 5 (结束游戏 hidden until running, with elapsed time) and task 6
# (auto-download-Java switch moved to settings and defaulting on).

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

# --- task 5: running panel ----------------------------------------------
$panel = $w.FindName("PanelRunning")
Check "PanelRunning exists" ($panel -ne $null) $(if ($panel) { $panel.GetType().Name } else { "missing" })
if ($panel) {
    Check "hidden before launch" ($panel.Visibility -eq [System.Windows.Visibility]::Collapsed) $panel.Visibility
}

$stop = $w.FindName("BtnStop")
Check "BtnStop exists" ($stop -ne $null) $(if ($stop) { "found" } else { "missing" })

$runTime = $w.FindName("TxtRunTime")
Check "TxtRunTime exists" ($runTime -ne $null) $(if ($runTime) { $runTime.Text } else { "missing" })

# Drive the same method the launch path uses.
$show = $t.GetMethod("ShowRunningPanel", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
if (-not $show) {
    Check "ShowRunningPanel exists" $false "not found"
} else {
    $show.Invoke($w, @($true))
    $w.UpdateLayout()
    Check "visible while running" ($panel.Visibility -eq [System.Windows.Visibility]::Visible) $panel.Visibility
    $show.Invoke($w, @($false))
    $w.UpdateLayout()
    Check "hidden after exit" ($panel.Visibility -eq [System.Windows.Visibility]::Collapsed) $panel.Visibility
}

# --- task 6: auto-java switch moved -------------------------------------
$chk = $w.FindName("ChkAutoJavaSetting")
Check "ChkAutoJavaSetting exists" ($chk -ne $null) $(if ($chk) { "IsChecked=$($chk.IsChecked)" } else { "missing" })
if ($chk) {
    Check "defaults to checked" ($chk.IsChecked -eq $true) "IsChecked=$($chk.IsChecked)"
}

# The old homepage checkbox must be gone.
$old = $w.FindName("ChkAutoJava")
Check "homepage checkbox removed" ($old -eq $null) $(if ($old) { "still present" } else { "gone" })

# --- config key ----------------------------------------------------------
$cfgType = $asm.GetType("Lodestone.UI.LauncherConfig")
$prop = $cfgType.GetProperty("AutoDownloadJava")
Check "LauncherConfig.AutoDownloadJava exists" ($prop -ne $null) $(if ($prop) { "found" } else { "missing" })
if ($prop) {
    $cfg = [System.Activator]::CreateInstance($cfgType)
    Check "config default is True" ($prop.GetValue($cfg, $null) -eq $true) $prop.GetValue($cfg, $null)
}


# --- task 4: the device panel must offer a copyable address --------------
foreach ($n in @("TxtDeviceUri", "BtnOpenDeviceUri", "BtnCopyDeviceUri", "BtnCopyDeviceCode", "TxtDeviceCode")) {
    $c = $w.FindName($n)
    Check "$n exists" ($c -ne $null) $(if ($c) { $c.GetType().Name } else { "missing" })
}
$uriBox = $w.FindName("TxtDeviceUri")
Check "address box is selectable (read-only, not disabled)" ($uriBox.IsReadOnly -and $uriBox.IsEnabled) "IsReadOnly=$($uriBox.IsReadOnly)"

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
