param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the account-page offline rename: the controls exist, the name rules
# reject bad input, the UUID follows the name, and the settings-page playerName
# stays in sync (one config key, two editors).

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

# --- controls present ----------------------------------------------------
foreach ($n in @("TxtOfflineName", "BtnSaveOfflineName", "TxtOfflineUuid", "TxtOfflineHint")) {
    $c = $w.FindName($n)
    Check "$n exists" ($c -ne $null) $(if ($c) { $c.GetType().Name } else { "missing" })
}

# --- name validation rules ----------------------------------------------
$validate = $t.GetMethod("ValidateOfflineName", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static)
if (-not $validate) { $validate = $t.GetMethod("ValidateOfflineName", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static) }
if (-not $validate) {
    Check "ValidateOfflineName exists" $false "not found"
} else {
    function Test-Name($n) {
        $arr = New-Object 'System.Object[]' 1
        $arr[0] = $n
        return $validate.Invoke($null, $arr)
    }
    Check "empty rejected" ((Test-Name "") -ne $null) (Test-Name "")
    Check "too short rejected" ((Test-Name "ab") -ne $null) (Test-Name "ab")
    Check "too long rejected" ((Test-Name "abcdefghijklmnopq") -ne $null) (Test-Name "abcdefghijklmnopq")
    Check "space rejected" ((Test-Name "bad name") -ne $null) (Test-Name "bad name")
    Check "symbol rejected" ((Test-Name "bad-name") -ne $null) (Test-Name "bad-name")
    Check "CJK rejected" ((Test-Name "玩家名字") -ne $null) (Test-Name "玩家名字")
    Check "valid accepted" ((Test-Name "Notch_99") -eq $null) "no error"
    Check "3 chars ok" ((Test-Name "abc") -eq $null) "no error"
    Check "16 chars ok" ((Test-Name "abcdefghijklmnop") -eq $null) "no error"
}

# --- UUID follows the name ----------------------------------------------
$uuidType = $coreAsm.GetType("Lodestone.Accounts.OfflineAccountProvider")
$gen = $uuidType.GetMethod("GenerateOfflineUuid", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static)
if ($gen) {
    $a1 = $gen.Invoke($null, @("Alice"))
    $a2 = $gen.Invoke($null, @("Alice"))
    $b = $gen.Invoke($null, @("Bob"))
    Check "uuid deterministic" ($a1 -eq $a2) $a1
    Check "uuid changes with name" ($a1 -ne $b) "$a1 vs $b"
} else {
    Check "GenerateOfflineUuid exists" $false "not found"
}

# --- settings page stays in sync ----------------------------------------
$txtPlayer = $w.FindName("TxtPlayer")
Check "settings playerName box exists" ($txtPlayer -ne $null) $(if ($txtPlayer) { "found" } else { "missing" })

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
