param([string]$Exe = "C:\Lodestone\bin\Release\Lodestone.exe")

# Verifies the rewritten mod detail drawer:
#  - filter chip filtering (all / series)
#  - group collapse stays collapsed after user collapses it
#  - version row click sets the picked version and lets detail install button work
#  - combo shows "Lodestone.Mods.ModVersion" no more (ContentTemplateSelector fix)
# ASCII-only for Windows PowerShell 5.1.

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

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.Width = 1400; $w.Height = 900
$w.Show(); $w.UpdateLayout()
$w.FindName("BtnNavDownload").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$w.FindName("BtnSubMod").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()

$vType = $coreAsm.GetType("Lodestone.Mods.ModVersion")
$listType = [System.Collections.Generic.List``1].MakeGenericType($vType)
$versions = [System.Activator]::CreateInstance($listType)
$specs = @(
  @{ n="0.170.1+26.4.1"; gv=@("26.4.1","26.4"); t="release"; d=1113400; date="2026-12-22T14:27:32Z" },
  @{ n="0.170.0+26.4.1"; gv=@("26.4.1","26.4"); t="release"; d=778966; date="2026-12-18T10:57:32Z" },
  @{ n="0.170.0+26.3";   gv=@("26.3"); t="release"; d=1446766; date="2026-12-18T10:49:23Z" },
  @{ n="0.169.5+26.4.1"; gv=@("26.4","26.4.1"); t="release"; d=84138; date="2026-12-17T13:02:49Z" },
  @{ n="0.169.4+26.3";   gv=@("26.3"); t="beta"; d=440000; date="2026-12-13T12:20:37Z" },
  @{ n="0.167.0+26.3";   gv=@("26.3"); t="beta"; d=480000; date="2026-12-08T12:00:00Z" }
)
foreach ($spec in $specs) {
    $v = [System.Activator]::CreateInstance($vType)
    $vType.GetProperty("VersionNumber").SetValue($v, $spec.n)
    $vType.GetProperty("VersionType").SetValue($v, $spec.t)
    $vType.GetProperty("Downloads").SetValue($v, [long]$spec.d)
    $vType.GetProperty("DatePublished").SetValue($v, $spec.date)
    $gv = $vType.GetProperty("GameVersions").GetValue($v)
    foreach ($g in $spec.gv) { $gv.Add($g) }
    $ldrs = $vType.GetProperty("Loaders").GetValue($v); $ldrs.Add("fabric")
    $vType.GetProperty("Id").SetValue($v, "id" + $spec.n)
    $files = $vType.GetProperty("Files").GetValue($v)
    $fType = $coreAsm.GetType("Lodestone.Mods.ModFile")
    $fObj = [System.Activator]::CreateInstance($fType)
    $fType.GetProperty("Filename").SetValue($fObj, "fabric-api-" + $spec.n + ".jar")
    $fType.GetProperty("IsPrimary").SetValue($fObj, $true)
    $files.Add($fObj)
    $versions.Add($v)
}

$m = $t.GetMethod("PopulateModDetailVersions", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$argArr = New-Object object[] 1; $argArr[0] = $versions; $m.Invoke($w, $argArr)
$w.FindName("PanelModDetail").Visibility = 'Visible'
$w.FindName("ModBrowseGrid").Visibility = 'Collapsed'
$w.UpdateLayout()
$root = $w.Content
$root.Measure([System.Windows.Size]::new(1400.0,900.0)); $root.Arrange([System.Windows.Rect]::new(0,0,1400.0,900.0)); $root.UpdateLayout()

# --- filter chips ---
$filters = $w.FindName("PanelModFilters")
Check "filter chips built" ($filters.Children.Count -ge 3) "chips=$($filters.Children.Count)"
$labels = @(); foreach ($c in $filters.Children) { $labels += [string]$c.Content }
Check "chips include 全部 and series" (($labels -contains "全部") -and ($labels -contains "26.4") -and ($labels -contains "26.3")) ($labels -join ",")
$chip26_3 = $null; foreach ($c in $filters.Children) { if ([string]$c.Content -eq "26.3") { $chip26_3 = $c } }
$chip26_3.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$groups = $w.FindName("PanelModVersionGroups")
Check "filter 26.3 shows only 26.3 groups" ($groups.Children.Count -eq 1) "groups=$($groups.Children.Count)"

# --- collapse group and ensure it stays collapsed after toggle ---
$section = $groups.Children[0]
$header = $section.Children[0]
$items = $section.Children[1]
"first group items visible: $($items.Visibility)"
$header.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$groups = $w.FindName("PanelModVersionGroups")
$itemsAfter = $groups.Children[0].Children[1]
Check "collapse stays collapsed" ($itemsAfter.Visibility -eq [System.Windows.Visibility]::Collapsed) "$($itemsAfter.Visibility)"

# --- expand again and pick a version ---
$groups.Children[0].Children[0].RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$groups = $w.FindName("PanelModVersionGroups")
$btn = $groups.Children[0].Children[1].Children[0]
$btn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$hint = $w.FindName("TxtModDetailHint").Text
Check "clicking a version sets the picked version" ($hint -like "已选版本：*") $hint
$install = $w.FindName("BtnModDetailInstall")
Check "detail install button exists" ($install -ne $null) "Button"

# --- combo no longer shows the CLR type name ---
$combo = $w.FindName("ModVersionCombo")
"combo selection box text: " + $combo.SelectionBoxItem
function WalkText($el) {
    if ($el -is [System.Windows.Controls.TextBlock]) { return @($el.Text) }
    $acc = @()
    $n = [System.Windows.Media.VisualTreeHelper]::GetChildrenCount($el)
    for ($i=0; $i -lt $n; $i++) { $acc += WalkText ([System.Windows.Media.VisualTreeHelper]::GetChild($el,$i)) }
    return $acc
}
$comboTexts = WalkText $combo
Check "combo text is not a CLR type name" (-not ($comboTexts -contains "Lodestone.Mods.ModVersion")) ($comboTexts -join "|")

# ---------- compatibility gating and picked version rules (offline) ----------
function PumpUntil([scriptblock]$cond, [int]$timeoutMs = 15000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not (& $cond) -and $sw.ElapsedMilliseconds -lt $timeoutMs) {
        $frame = New-Object System.Windows.Threading.DispatcherFrame
        $timer = New-Object System.Windows.Threading.DispatcherTimer
        $timer.Interval = [TimeSpan]::FromMilliseconds(120)
        $timer.add_Tick({ $timer.Stop(); $frame.Continue = $false })
        $timer.Start()
        [System.Windows.Threading.Dispatcher]::PushFrame($frame)
    }
}

$giType = $coreAsm.GetType("Lodestone.Instances.GameInstance")
$loaderType = $coreAsm.GetType("Lodestone.Instances.LoaderKind")
$fabric = [Enum]::Parse($loaderType, "Fabric")
$fake = [System.Activator]::CreateInstance($giType)
$giType.GetProperty("Name").SetValue($fake, "zz-verify-fabric")
$giType.GetProperty("DisplayName").SetValue($fake, "zz-verify-fabric")
$giType.GetProperty("VersionId").SetValue($fake, "26.3")
$giType.GetProperty("RootPath").SetValue($fake, (Join-Path $env:TEMP "lodestone-verify-nothing"))
$giType.GetProperty("Loader").SetValue($fake, $fabric)
$busyField = $t.GetField("_busy", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$listType0 = [System.Collections.Generic.List``1].MakeGenericType($giType)
$fakeList = [System.Activator]::CreateInstance($listType0)
$fakeList.Add($fake)
$w.FindName("InstanceList").ItemsSource = $fakeList
$w.FindName("InstanceList").SelectedItem = $fake
$w.UpdateLayout()
# Selecting an instance reloads the popular list asynchronously; wait for it.
PumpUntil { -not [bool]$busyField.GetValue($w) } 20000
# Force a clean browsing state first (the reload may have run a real search).
$hits = $t.GetField("_modHits", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance).GetValue($w)
$hits.Clear()
$hitType = $coreAsm.GetType("Lodestone.Mods.ModSearchHit")
$hit = [System.Activator]::CreateInstance($hitType)
$hitType.GetProperty("Slug").SetValue($hit, "fixture-mod")
$hitType.GetProperty("Title").SetValue($hit, "Fabric API")
$hitType.GetProperty("Description").SetValue($hit, "Fixture")
$hitType.GetProperty("Author").SetValue($hit, "fixture")
$hitType.GetProperty("Downloads").SetValue($hit, [long]123)
$hits.Add($hit)
$modList = $w.FindName("ModList")
$modList.ItemsSource = $hits
$modList.SelectedItem = $hit
# Selecting the hit starts a live fetch for slug fixture-mod (will fail). Open our synthetic set right away and wait for that fetch to settle.
PumpUntil { -not [bool]$busyField.GetValue($w) } 1000
$t.GetField("_modDetailFor", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance).SetValue($w, "fixture-mod")
$t.GetField("_modDetailTitle", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance).SetValue($w, "Fabric API")
$t.GetField("_modPickedVersion", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance).SetValue($w, $null)
$w.FindName("PanelModDetail").Visibility = 'Visible'
$w.FindName("ModBrowseGrid").Visibility = 'Collapsed'
$w.FindName("ModSearchHeader").Visibility = 'Collapsed'
$pop = $t.GetMethod("PopulateModDetailVersions", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$argArr2 = New-Object object[] 1; $argArr2[0] = $versions; $pop.Invoke($w, $argArr2)
$w.UpdateLayout()
Start-Sleep -Milliseconds 800
# The failed live fetch for fixture-mod may have replaced the list with an error. Repopulate after it settles (same token check already applied).
$pop.Invoke($w, $argArr2)
$w.UpdateLayout()

# Ensure our synthetic instance is still the selected one.
$curInst = $t.GetMethod("CurrentInstance", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance).Invoke($w, $null)
Check "fixture fabric instance is selected" ($curInst -ne $null -and $curInst.Loader.ToString() -eq "Fabric") "loader=$($curInst.Loader)"

$choose = $t.GetMethod("ChooseModVersion", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$v26_3 = $versions[2]    # 26.3, compatible with fabric 26.3 instance
$choose.Invoke($w, @($v26_3))
$w.UpdateLayout()
$target = $w.FindName("TxtModDetailTarget").Text
$st = $w.FindName("TxtModDetailStatus").Text
Check "target footer names picked version and fabric" ($target -like "*26.3 / Fabric*") $target
Check "compatible picked version reported as usable" ($st -like "*适用于 26.3 / Fabric*") $st
$instBtn = $w.FindName("BtnModDetailInstall")
Check "install button enabled for fabric instance" $instBtn.IsEnabled "enabled=$($instBtn.IsEnabled)"
$groups2 = $w.FindName("PanelModVersionGroups")
$hasOn = $false
foreach ($sec in $groups2.Children) { foreach ($ch in $sec.Children) { if ($ch -is [System.Windows.Controls.StackPanel]) { foreach ($b in $ch.Children) { if ($b.Tag -eq 'on') { $hasOn = $true } } } } }
Check "picked version card is highlighted" $hasOn "Tag=on present=$hasOn"

# incompatible version
$v26_4 = $versions[1]
$choose.Invoke($w, @($v26_4))
$w.UpdateLayout()
$st2 = $w.FindName("TxtModDetailStatus").Text
Check "incompatible picked version warns instead of claiming ok" ($st2 -like "*不支持*") $st2
Check "busy is false before install attempt" ($busyField.GetValue($w) -eq $false) "busy=$($busyField.GetValue($w))"
$instBtn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
Start-Sleep -Milliseconds 300
$busy = $busyField.GetValue($w)
Check "install of incompatible version is refused immediately" ($busy -eq $false) "busy=$busy"
$instBtn2 = $w.FindName("BtnModDetailInstall")
Check "install button remains enabled after refusal (so user can pick another)" ($instBtn2.IsEnabled -eq $true) "enabled=$($instBtn2.IsEnabled)"

# no version picked -> install must refuse
$chooseField = $t.GetField("_modPickedVersion", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$chooseField.SetValue($w, $null)
$instBtn2.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
Start-Sleep -Milliseconds 300
$st3 = $w.FindName("TxtModDetailStatus").Text
$busy3 = $busyField.GetValue($w)
Check "install with no picked version asks to pick one" (($st3 -like "*请先在版本列表里点选一个版本*") -and ($busy3 -eq $false)) $st3

# back returns search header and clears stale picked version
$back = $w.FindName("BtnModDetailBack")
$back.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
Check "back restores search header" ($w.FindName("ModSearchHeader").Visibility -eq [System.Windows.Visibility]::Visible) "visible"
Check "back clears picked version" ($chooseField.GetValue($w) -eq $null) "null"
Check "back returns to browse grid" ($w.FindName("ModBrowseGrid").Visibility -eq [System.Windows.Visibility]::Visible) "visible"
$statusBack = $w.FindName("TxtModStatus").Text
Check "back does not leave stale install prompt" (-not ($statusBack -like "已选择*")) $statusBack

# ---------- TryGetVersions: live API distinguishes no-result vs failure ----------
$client = [System.Activator]::CreateInstance($coreAsm.GetType("Lodestone.Mods.ModrinthClient"))
$good = $client.TryGetVersions("fabric-api", "", "", [System.Threading.CancellationToken]::None)
Check "TryGetVersions returns list for a real project" ($good -ne $null -and $good.Count -gt 100) "count=$($good.Count)"
$bad = $client.TryGetVersions("zz-this-project-does-not-exist-000001", "", "", [System.Threading.CancellationToken]::None)
Check "TryGetVersions returns null for a failed fetch (404)" ($bad -eq $null) "null=$($bad -eq $null)"
# ---------- failure path shows retry, not "no versions" ----------
$errMethod = $t.GetMethod("ShowModDetailVersionError", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$errMethod.Invoke($w, @("模拟网络中断"))
$w.UpdateLayout()
$stFail = $w.FindName("TxtModDetailStatus").Text
$retryBtn = $w.FindName("BtnModDetailRetry")
Check "version fetch failure is reported as failure" ($stFail -like "*版本列表加载失败*") $stFail
Check "failure reveals retry button" ($retryBtn.Visibility -eq [System.Windows.Visibility]::Visible) "visible"
$groupsErr = $w.FindName("PanelModVersionGroups")
$hasNoVersionsFalse = $false
$errTexts = ""
foreach ($ch in $groupsErr.Children) { if ($ch -is [System.Windows.Controls.TextBlock]) { $errTexts += $ch.Text + "|"; if ($ch.Text -like "*没有可列出的版本*") { $hasNoVersionsFalse = $true } } }
Check "failure message does not claim there are no versions" (-not $hasNoVersionsFalse) $errTexts

$w.Close()
"FAILURES=$fail"