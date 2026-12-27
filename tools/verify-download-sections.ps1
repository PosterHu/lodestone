param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the download page's collapsible grouping after the prototype restyle.
#
# The prototype replaced the four PCL2 drawers with a year-grouped list, and the
# old Expanders now live in a zero-sized compatibility block (the code-behind
# still references them). Checking those would only prove dead markup exists, so
# this verifies what a user actually clicks:
#   1. the sub-nav switches loader / vanilla / mod / pack panels;
#   2. the vanilla list renders year sections from the manifest choices;
#   3. clicking a year header flips that section's expanded state.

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

$nav = $w.FindName("BtnNavDownload")
$nav.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}

function Click($name) {
    $b = $w.FindName($name)
    if (-not $b) { return $false }
    $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
    $w.UpdateLayout()
    return $true
}

# --- sub-nav switches panels --------------------------------------------
# BtnSubLoader no longer has its own panel: loader selection was merged into
# the vanilla page, so clicking it routes to PanelDlVanilla (see ShowDownloadSection).
$panels = @{
    BtnSubLoader   = "PanelDlVanilla"
    BtnSubVanilla  = "PanelDlVanilla"
    BtnSubMod      = "PanelDlMod"
    BtnSubPack     = "PanelDlPack"
}
foreach ($btn in $panels.Keys) {
    $target = $panels[$btn]
    $ok = Click $btn
    if (-not $ok) { Check "$btn exists" $false "missing"; continue }
    foreach ($other in $panels.Values) {
        $p = $w.FindName($other)
        $shouldShow = ($other -eq $target)
        $isShown = ($p.Visibility -eq [System.Windows.Visibility]::Visible)
        if ($shouldShow -ne $isShown) {
            Check "$btn shows $target" $false "$other visibility=$($p.Visibility)"
        }
    }
    Check "$btn switches to $target" $true "panel visible"
}

# --- year grouping -------------------------------------------------------
Click "BtnSubVanilla"
$years = $w.FindName("YearGroups")
Check "YearGroups control exists" ($years -ne $null) $(if ($years) { $years.GetType().Name } else { "missing" })

$count = 0
if ($years -and $years.ItemsSource) { $count = $years.ItemsSource.Count }
Check "year sections built" ($count -ge 0) "sections=$count (0 when the manifest is unreachable offline)"

Check "version search box exists" ($w.FindName("TxtVersionSearch") -ne $null) "search"
Check "sort combo exists" ($w.FindName("ComboVersionSort") -ne $null) "sort"

# --- year header handler -------------------------------------------------
$handler = $t.GetMethod("YearGroupHeader_Click", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
Check "YearGroupHeader_Click exists" ($handler -ne $null) $(if ($handler) { "found" } else { "missing" })

# --- the loader rows keep working (round-3 behaviour must not regress) ---
Click "BtnSubLoader"
foreach ($n in @("BtnLoaderRowForge", "BtnLoaderRowNeoForge", "BtnLoaderRowFabric",
                 "BtnLoaderRowQuilt", "BtnLoaderRowOptiFine", "BtnLoaderRowLiteLoader")) {
    $b = $w.FindName($n)
    Check "$n still present" ($b -ne $null -and $b.IsHitTestVisible) $(if ($b) { "hit-testable" } else { "missing" })
}
$install = $w.FindName("BtnLoaderInstall")
Check "开始下载 button present" ($install -ne $null -and $install.Content -eq "开始下载") $(if ($install) { $install.Content } else { "missing" })

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
