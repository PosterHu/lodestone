param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe")
)

# Asserts LauncherConfig.ClientId round-trips through the real save/load path.
# The live config file is backed up and restored, because a test must not be
# allowed to permanently overwrite whatever the user actually had saved.
#
# LauncherConfig lives in Lodestone.exe, not Lodestone.Core.dll; loading the
# core assembly here fails with TYPE_NOT_FOUND for that reason.
Add-Type -AssemblyName System.Core, PresentationFramework
$dir = [System.IO.Path]::GetDirectoryName($Exe)
$onResolve = [System.ResolveEventHandler]{
    param($s, $e)
    $name = ([System.Reflection.AssemblyName]$e.Name).Name
    $candidate = [System.IO.Path]::Combine($dir, $name + ".dll")
    if (Test-Path $candidate) { return [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($candidate)) }
    return $null
}
[System.AppDomain]::CurrentDomain.add_AssemblyResolve($onResolve)
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$t = $asm.GetType("Lodestone.UI.LauncherConfig")
if (-not $t) { "TYPE_NOT_FOUND"; exit 1 }

$cfgType = $asm.GetType("Lodestone.UI.LauncherConfig")
$pathProp = $cfgType.GetProperty("ConfigPath", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static)
$cfgPath = $pathProp.GetValue($null, $null)
"config path: $cfgPath"

$backup = $null
if (Test-Path $cfgPath) {
    $backup = [System.IO.File]::ReadAllBytes($cfgPath)
    "  existing config backed up: $($backup.Length) bytes"
}

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}

$loadM = $cfgType.GetMethod("Load", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static)
$saveM = $cfgType.GetMethod("Save", [System.Reflection.BindingFlags]::Instance -bor [System.Reflection.BindingFlags]::Public)
$idProp = $cfgType.GetProperty("ClientId")

try {
    # 1) round trip a real-looking id
    $c = $loadM.Invoke($null, $null)
    $idProp.SetValue($c, "11111111-2222-3333-4444-555555555555", $null)
    $saveM.Invoke($c, $null)

    $c2 = $loadM.Invoke($null, $null)
    Check "saved id reads back" ($idProp.GetValue($c2, $null) -eq "11111111-2222-3333-4444-555555555555") $idProp.GetValue($c2, $null)

    # 2) surrounding whitespace is trimmed on the way in
    $idProp.SetValue($c2, "  11111111-2222-3333-4444-555555555555  ", $null)
    $saveM.Invoke($c2, $null)
    $c3 = $loadM.Invoke($null, $null)
    Check "whitespace trimmed" ($idProp.GetValue($c3, $null) -eq "11111111-2222-3333-4444-555555555555") ("[" + $idProp.GetValue($c3, $null) + "]")

    # 3) clearing persists as empty rather than silently keeping the old value
    $idProp.SetValue($c3, "", $null)
    $saveM.Invoke($c3, $null)
    $c4 = $loadM.Invoke($null, $null)
    Check "clear persists as empty" ($idProp.GetValue($c4, $null) -eq "") ("[" + $idProp.GetValue($c4, $null) + "]")

    # 4) an unrelated setting survives alongside it
    $c4.PlayerName = "RoundTripName"
    $saveM.Invoke($c4, $null)
    $c5 = $loadM.Invoke($null, $null)
    Check "other settings unaffected" ($c5.PlayerName -eq "RoundTripName") $c5.PlayerName

    # 5) UI theme round-trips; an absent key must default to Light
    $themeProp = $cfgType.GetProperty("Theme")
    $c5.Theme = "Dark"
    $saveM.Invoke($c5, $null)
    $c6 = $loadM.Invoke($null, $null)
    Check "dark theme reads back" ($themeProp.GetValue($c6, $null) -eq "Dark") $themeProp.GetValue($c6, $null)
    $themeProp.SetValue($c6, "Light", $null)
    $saveM.Invoke($c6, $null)
    $c7 = $loadM.Invoke($null, $null)
    Check "light theme reads back" ($themeProp.GetValue($c7, $null) -eq "Light") $themeProp.GetValue($c7, $null)
    # 6) interface motion preference round-trips; default is on
    $animProp = $cfgType.GetProperty("AnimateUi")
    Check "motion default is on for an old config" ($animProp.GetValue($c7, $null) -eq $true) $animProp.GetValue($c7, $null)
    $animProp.SetValue($c7, $false, $null)
    $saveM.Invoke($c7, $null)
    $c8 = $loadM.Invoke($null, $null)
    Check "motion off reads back" ($animProp.GetValue($c8, $null) -eq $false) $animProp.GetValue($c8, $null)
    $animProp.SetValue($c8, $true, $null)
    $saveM.Invoke($c8, $null)
    $c9 = $loadM.Invoke($null, $null)
    Check "motion on reads back" ($animProp.GetValue($c9, $null) -eq $true) $animProp.GetValue($c9, $null)
}
finally {
    if ($backup -ne $null) {
        [System.IO.File]::WriteAllBytes($cfgPath, $backup)
        "  original config restored"
    } elseif (Test-Path $cfgPath) {
        Remove-Item $cfgPath -Force
        "  test config removed (there was none before)"
    }
}

"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
