param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Round-4 gap check: does clicking a loader ROW actually produce a visible change?
#
# The earlier round-4 verifier only asserted the rows were enabled/hit-testable,
# which is the same "exists but maybe dead" trap beta.3/beta.4 fell into. This
# raises a real Click on each row and requires the row's status text to change
# away from "可以添加" — either to 获取中…… (query started) or to a terminal
# state. A row whose handler never runs keeps its text and fails.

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

# go to the merged page and pick a version so the loader rows exist
$w.FindName("BtnNavDownload").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
Click "BtnSubVanilla" | Out-Null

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

Check "loader rows visible after pick" (($w.FindName("PanelLoaderRows")).Visibility -eq [System.Windows.Visibility]::Visible) "visible"

# --- click each row; the status label must change ------------------------
$rows = @(
    @{ btn = "BtnLoaderRowForge";      lbl = "TxtLoaderStateForge";      name = "Forge" },
    @{ btn = "BtnLoaderRowNeoForge";   lbl = "TxtLoaderStateNeoForge";   name = "NeoForge" },
    @{ btn = "BtnLoaderRowFabric";     lbl = "TxtLoaderStateFabric";     name = "Fabric" },
    @{ btn = "BtnLoaderRowQuilt";      lbl = "TxtLoaderStateQuilt";      name = "Quilt" },
    @{ btn = "BtnLoaderRowOptiFine";   lbl = "TxtLoaderStateOptiFine";   name = "OptiFine" },
    @{ btn = "BtnLoaderRowLiteLoader"; lbl = "TxtLoaderStateLiteLoader"; name = "LiteLoader" }
)

foreach ($r in $rows) {
    $lbl = $w.FindName($r.lbl)
    $drawer = $w.FindName("LoaderDrawer" + $r.name)
    $before = $lbl.Text
    Click $r.btn | Out-Null
    # Give the synchronous part of the handler a chance; the query itself is async
    # and its outcome does not matter — what matters is that the click was handled.
    for ($i = 0; $i -lt 3; $i++) { $w.Dispatcher.Invoke([System.Action] { }) | Out-Null }
    $after = $lbl.Text
    # beta.6: picking a Minecraft version starts fetching every loader at once, so
    # the row is already on 获取中…… before the click. What the click must do now
    # is open that row's own inline drawer (the PCL2-style version list).
    $drawerVisible = ($drawer -ne $null -and $drawer.Visibility -eq [System.Windows.Visibility]::Visible)
    Check "$($r.name) click opens its inline drawer" $drawerVisible "drawer=$($drawer.Visibility)"
    Check "$($r.name) click leaves a real status" (-not [string]::IsNullOrWhiteSpace($after)) "'$before' -> '$after'"
    # Clicking the same row again closes that drawer.
    Click $r.btn | Out-Null
    $w.UpdateLayout()
    Check "$($r.name) second click closes the drawer" ($drawer.Visibility -eq [System.Windows.Visibility]::Collapsed) $drawer.Visibility
}

# --- a picked loader must update the footer summary ----------------------
$pickBuild = $t.GetMethod("OnLoaderPickClick", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$loaderKindType = $coreAsm.GetType("Lodestone.Installer.LoaderKind")
$buildType = $coreAsm.GetType("Lodestone.Installer.LoaderBuild")
$combo = $w.FindName("LoaderBuildCombo")
if ($buildType -and $loaderKindType) {
    $b = [System.Activator]::CreateInstance($buildType)
    $buildType.GetProperty("Kind").SetValue($b, [Enum]::Parse($loaderKindType, "Forge"), $null)
    $buildType.GetProperty("LoaderVersion").SetValue($b, "49.2.13", $null)
    $buildType.GetProperty("MinecraftVersion").SetValue($b, "1.20.1", $null)
    $list = New-Object System.Collections.ArrayList
    [void]$list.Add($b)
    $combo.ItemsSource = $list
    $combo.SelectedIndex = 0
    # Click the real button instead of reflecting into its handler.
    $w.FindName("PanelLoaderBuilds").Visibility = [System.Windows.Visibility]::Visible
    Click "BtnLoaderPick" | Out-Null
    $w.UpdateLayout()
    $sel = $w.FindName("TxtLoaderSelText").Text
    Check "footer shows the chosen loader" ($sel -like "*Forge*49.2.13*") "sel='$sel'"
    Check "row shows the chosen version" ($w.FindName("TxtLoaderStateForge").Text -eq "49.2.13") "TxtLoaderStateForge=$($w.FindName('TxtLoaderStateForge').Text)"
} else {
    Check "LoaderBuild type found" $false "missing"
}

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
