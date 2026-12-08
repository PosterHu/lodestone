param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the actionable-directory-error work: the settings pane warns in place,
# offers 用推荐目录 / 打开父目录, and the message itself names the next step.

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

# --- settings-pane controls ---------------------------------------------
foreach ($n in @("PanelRootWarning", "TxtRootWarning", "BtnUseSuggestedRoot", "BtnOpenParentDir")) {
    $c = $w.FindName($n)
    Check "$n exists" ($c -ne $null) $(if ($c) { $c.GetType().Name } else { "missing" })
}
$panel = $w.FindName("PanelRootWarning")
Check "warning hidden when the root is fine" ($panel.Visibility -eq [System.Windows.Visibility]::Collapsed) $panel.Visibility

# --- the message must tell the user what to do --------------------------
$describe = $t.GetMethod("DescribeUnwritableRoot", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static)
if (-not $describe) { $describe = $t.GetMethod("DescribeUnwritableRoot", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static) }
if (-not $describe) {
    Check "DescribeUnwritableRoot exists" $false "not found"
} else {
    $arr = New-Object 'System.Object[]' 2
    $arr[0] = "C:\Users\test\AppData\Roaming\.lodestone"
    $arr[1] = "拒绝访问"
    $msg = $describe.Invoke($null, $arr)
    Check "message names the path" ($msg.Contains("C:\Users\test\AppData\Roaming\.lodestone")) "path present"
    Check "message says where to fix" ($msg.Contains("设置")) "mentions settings"
    Check "message names a concrete suggestion" ($msg.Contains("D:\Minecraft") -or $msg.Contains("Minecraft")) "suggestion present"
    Check "message explains why" ($msg.Contains("OneDrive") -or $msg.Contains("权限") -or $msg.Contains("拒绝访问")) "cause present"
}

# --- suggested root is not under AppData --------------------------------
$suggest = $t.GetMethod("SuggestedGameRoot", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static)
if (-not $suggest) { $suggest = $t.GetMethod("SuggestedGameRoot", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static) }
if ($suggest) {
    $arr = New-Object 'System.Object[]' 1
    $arr[0] = "C:\Users\test\AppData\Roaming\.lodestone"
    $s = $suggest.Invoke($null, $arr)
    Check "suggested root avoids AppData" (-not $s.Contains("AppData")) $s
} else {
    Check "SuggestedGameRoot exists" $false "not found"
}

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
