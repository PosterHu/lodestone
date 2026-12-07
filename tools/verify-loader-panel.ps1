param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the PCL2-style loader panel: six rows exist and are clickable, each has
# a status label, the version picker exists, and the status wording follows the
# four documented states.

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

# --- six loader rows, each clickable ------------------------------------
$rows = @(
    @{ btn = "BtnLoaderRowForge";      lbl = "TxtLoaderStateForge";      name = "Forge" },
    @{ btn = "BtnLoaderRowNeoForge";   lbl = "TxtLoaderStateNeoForge";   name = "NeoForge" },
    @{ btn = "BtnLoaderRowFabric";     lbl = "TxtLoaderStateFabric";     name = "Fabric" },
    @{ btn = "BtnLoaderRowQuilt";      lbl = "TxtLoaderStateQuilt";      name = "Quilt" },
    @{ btn = "BtnLoaderRowOptiFine";   lbl = "TxtLoaderStateOptiFine";   name = "OptiFine" },
    @{ btn = "BtnLoaderRowLiteLoader"; lbl = "TxtLoaderStateLiteLoader"; name = "LiteLoader" }
)
foreach ($r in $rows) {
    $b = $w.FindName($r.btn)
    $l = $w.FindName($r.lbl)
    Check "$($r.name) row exists" ($b -ne $null) $(if ($b) { "Button" } else { "missing" })
    Check "$($r.name) row hit-testable" ($b -ne $null -and $b.IsHitTestVisible) $(if ($b) { "IsHitTestVisible=$($b.IsHitTestVisible)" } else { "missing" })
    Check "$($r.name) status label" ($l -ne $null) $(if ($l) { $l.Text } else { "missing" })
}

# --- version input + picker + main button -------------------------------
Check "TxtLoaderMc exists" ($w.FindName("TxtLoaderMc") -ne $null) "version input"
Check "PanelLoaderBuilds exists" ($w.FindName("PanelLoaderBuilds") -ne $null) "collapsible picker"
$panel = $w.FindName("PanelLoaderBuilds")
Check "picker starts collapsed" ($panel.Visibility -eq [System.Windows.Visibility]::Collapsed) $panel.Visibility
Check "LoaderBuildCombo exists" ($w.FindName("LoaderBuildCombo") -ne $null) "build list"
Check "BtnLoaderPick exists" ($w.FindName("BtnLoaderPick") -ne $null) "confirm build"
Check "BtnLoaderClear exists" ($w.FindName("BtnLoaderClear") -ne $null) "clear selection"

$install = $w.FindName("BtnLoaderInstall")
Check "BtnLoaderInstall exists" ($install -ne $null) $(if ($install) { $install.Content } else { "missing" })
Check "main button says 开始下载" ($install -ne $null -and $install.Content -eq "开始下载") $(if ($install) { $install.Content } else { "missing" })

# --- status wording follows the four states -----------------------------
$setState = $t.GetMethod("SetLoaderState", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$reset = $t.GetMethod("ResetLoaderStates", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
if ($setState -and $reset) {
    $lk = $coreAsm.GetType("Lodestone.Installer.LoaderKind")
    $forge = [Enum]::Parse($lk, "Forge")
    foreach ($state in @("获取中……", "可以添加", "49.2.13", "没有可用版本")) {
        $setState.Invoke($w, @($forge, $state))
        $lbl = $w.FindName("TxtLoaderStateForge")
        Check "status shows '$state'" ($lbl.Text -eq $state) $lbl.Text
    }
    $reset.Invoke($w, @())
    $lbl = $w.FindName("TxtLoaderStateForge")
    Check "reset back to 可以添加" ($lbl.Text -eq "可以添加") $lbl.Text
} else {
    Check "SetLoaderState/ResetLoaderStates exist" $false "not found"
}

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
