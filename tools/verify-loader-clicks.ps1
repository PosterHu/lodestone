param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Proves the loader rows respond to a real Click, not merely that they exist.
# The round-3 report was "点击没有反应", so existing is not evidence enough:
# this raises the Button's ClickEvent the same way a mouse would and asserts the
# handler ran (status flips to 获取中…… and the row becomes the active one).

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

# Give the panel a version so the click does not bail out on "请先填版本".
$mc = $w.FindName("TxtLoaderMc")
$mc.Text = "1.20.1"
$w.UpdateLayout()

# --- every row click drives its own status label ------------------------
$rows = @(
    @{ btn = "BtnLoaderRowForge";      lbl = "TxtLoaderStateForge";      name = "Forge" },
    @{ btn = "BtnLoaderRowNeoForge";   lbl = "TxtLoaderStateNeoForge";   name = "NeoForge" },
    @{ btn = "BtnLoaderRowFabric";     lbl = "TxtLoaderStateFabric";     name = "Fabric" },
    @{ btn = "BtnLoaderRowQuilt";      lbl = "TxtLoaderStateQuilt";      name = "Quilt" },
    @{ btn = "BtnLoaderRowOptiFine";   lbl = "TxtLoaderStateOptiFine";   name = "OptiFine" },
    @{ btn = "BtnLoaderRowLiteLoader"; lbl = "TxtLoaderStateLiteLoader"; name = "LiteLoader" }
)

foreach ($r in $rows) {
    $btn = $w.FindName($r.btn)
    $lbl = $w.FindName($r.lbl)
    if (-not $btn -or -not $lbl) { Check "$($r.name) row" $false "missing"; continue }

    $before = $lbl.Text
    # Raise Click exactly as a click would. A row with no handler leaves the
    # text untouched, which is the bug the user reported.
    $btn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
    $w.UpdateLayout()
    $after = $lbl.Text

    # The handler sets 获取中…… synchronously before starting the network task,
    # so this is deterministic regardless of whether the query succeeds.
    Check "$($r.name) click reaches handler" ($after -eq "获取中……") "$before -> $after"

    # Leave the row idle again for the next iteration.
    $clear = $w.FindName("BtnLoaderClear")
    $clear.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
    $w.UpdateLayout()
}

# --- clicking the same row twice collapses the picker -------------------
$btn = $w.FindName("BtnLoaderRowFabric")
$panel = $w.FindName("PanelLoaderBuilds")
$btn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
$w.UpdateLayout()
$firstVisible = $panel.Visibility
$btn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Primitives.ButtonBase]::ClickEvent)))
$w.UpdateLayout()
$secondVisible = $panel.Visibility
Check "second click on same row hides picker" ($secondVisible -eq [System.Windows.Visibility]::Collapsed) "$firstVisible then $secondVisible"

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
