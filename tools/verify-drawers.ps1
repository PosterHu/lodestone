param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the beta.6 download-page drawer work:
#   1. each loader row has its own inline version drawer (LoaderDrawer<Kind>);
#   2. clicking a row opens that drawer (before this the version list was one
#      shared panel pinned at the bottom of the page);
#   3. the mod page has its detail overlay (title/description/versions) and a
#      "back to list" button.
#
# Written in ASCII so Windows PowerShell 5.1's script reader can not mangle it.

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
    $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
    $w.UpdateLayout()
    return $true
}

# --- loader inline drawers ------------------------------------------------
$kinds = @("Forge", "NeoForge", "Fabric", "Quilt", "OptiFine", "LiteLoader")
foreach ($k in $kinds) {
    $drawer = $w.FindName("LoaderDrawer" + $k)
    $list = $w.FindName("LoaderDrawerList" + $k)
    $group = $w.FindName("LoaderGroup" + $k)
    Check "$k group exists" ($group -ne $null) $(if ($group) { "StackPanel" } else { "missing" })
    Check "$k inline drawer exists" ($drawer -ne $null) $(if ($drawer) { $drawer.GetType().Name } else { "missing" })
    Check "$k drawer list exists" ($list -ne $null) $(if ($list) { $list.GetType().Name } else { "missing" })
    Check "$k drawer starts collapsed" ($drawer -ne $null -and $drawer.Visibility -eq [System.Windows.Visibility]::Collapsed) "$($drawer.Visibility)"
}

# --- the legacy shared picker is still around for compatibility -----------
Check "PanelLoaderBuilds legacy control kept" ($w.FindName("PanelLoaderBuilds") -ne $null) "compat"
Check "LoaderBuildCombo legacy control kept" ($w.FindName("LoaderBuildCombo") -ne $null) "compat"

# --- mod detail overlay --------------------------------------------------
$detail = $w.FindName("PanelModDetail")
$browse = $w.FindName("ModBrowseGrid")
Check "PanelModDetail exists" ($detail -ne $null) $(if ($detail) { "Grid" } else { "missing" })
Check "ModBrowseGrid exists" ($browse -ne $null) $(if ($browse) { "Grid" } else { "missing" })
Check "mod detail starts collapsed" ($detail -ne $null -and $detail.Visibility -eq [System.Windows.Visibility]::Collapsed) "collapsed"
Check "mod detail group host exists" ($w.FindName("PanelModVersionGroups") -ne $null) "StackPanel"
Check "mod detail title exists" ($w.FindName("TxtModDetailTitle") -ne $null) "TextBlock"
Check "mod detail back button exists" ($w.FindName("BtnModDetailBack") -ne $null) "Button"
Check "mod detail Modrinth button exists" ($w.FindName("BtnModDetailOpenModrinth") -ne $null) "Button"
Check "mod detail copy button exists" ($w.FindName("BtnModDetailCopy") -ne $null) "Button"

# --- a real click on a loader row must reveal its drawer ------------------
$click = [System.Windows.Input.Mouse]::PrimaryDevice
# need a picked Minecraft version, otherwise OnLoaderRowClick bails with 请先选版本
$pick = $t.GetMethod("PickMinecraftVersion", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$choiceType = $t.GetNestedType("VersionChoice", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::NonPublic)
$vc = [System.Activator]::CreateInstance($choiceType)
$choiceType.GetProperty("Id").SetValue($vc, "1.20.1", $null)
$choiceType.GetProperty("IsInstalled").SetValue($vc, $false, $null)
$choiceType.GetProperty("VersionType").SetValue($vc, "release", $null)
$choiceType.GetProperty("ReleaseDate").SetValue($vc, "", $null)
$choiceType.GetProperty("InstalledVisibility").SetValue($vc, [System.Windows.Visibility]::Collapsed, $null)
$choiceType.GetProperty("CardOpacity").SetValue($vc, 1.0, $null)
$pick.Invoke($w, @($vc, $true))
$w.UpdateLayout()

$row = $w.FindName("BtnLoaderRowForge")
$drawer = $w.FindName("LoaderDrawerForge")
Click "BtnLoaderRowForge" | Out-Null
for ($i = 0; $i -lt 3; $i++) { $w.Dispatcher.Invoke([System.Action] { }) | Out-Null }
Check "clicking Forge opens its inline drawer" ($drawer.Visibility -eq [System.Windows.Visibility]::Visible) "$($drawer.Visibility)"
Click "BtnLoaderRowForge" | Out-Null
$w.UpdateLayout()
Check "second click closes the drawer" ($drawer.Visibility -eq [System.Windows.Visibility]::Collapsed) "$($drawer.Visibility)"

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
