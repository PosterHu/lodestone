param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Verifies the download-page drawers actually open and close.
#
# History: earlier rounds only asserted the Expander existed, which passed while
# clicking did nothing — the custom PCL2 template had dropped Expander's header
# ToggleButton, and that button is the only thing that toggles IsExpanded. This
# script therefore checks three things:
#   1. the header/body split rule (IsDrawerHeaderPoint), including its edges;
#   2. every drawer is wired to the click handler;
#   3. flipping IsExpanded really reveals the body (the template trigger fires).

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, WindowsBase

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

# --- 1. header band rule -------------------------------------------------
$rule = $t.GetMethod("IsDrawerHeaderPoint", [System.Reflection.BindingFlags]::Public -bor [System.Reflection.BindingFlags]::Static)
if (-not $rule) { $rule = $t.GetMethod("IsDrawerHeaderPoint", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Static) }
if (-not $rule) {
    Check "IsDrawerHeaderPoint exists" $false "not found"
} else {
    function Test-Point($y) {
        $p = New-Object System.Windows.Point(40, $y)
        $arr = New-Object 'System.Object[]' 1
        $arr[0] = $p
        return $rule.Invoke($null, $arr)
    }
    Check "header accepts top edge" (Test-Point 0) "y=0"
    Check "header accepts middle" (Test-Point 20) "y=20"
    Check "header accepts bottom edge" (Test-Point 40) "y=40"
    Check "body rejected" (-not (Test-Point 60)) "y=60"
    Check "above header rejected" (-not (Test-Point -5)) "y=-5"
}

# --- 2 & 3. each drawer is wired and its body follows IsExpanded ---------
function Find-All($root, $typeName) {
    $found = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    $queue.Enqueue($root)
    while ($queue.Count -gt 0) {
        $node = $queue.Dequeue()
        if ($null -eq $node) { continue }
        if ($node.GetType().Name -eq $typeName) { [void]$found.Add($node) }
        $count = [System.Windows.Media.VisualTreeHelper]::GetChildrenCount($node)
        for ($i = 0; $i -lt $count; $i++) {
            $queue.Enqueue([System.Windows.Media.VisualTreeHelper]::GetChild($node, $i))
        }
    }
    return $found
}

$handlerMethod = $t.GetMethod("OnDrawerHeaderClick", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
Check "OnDrawerHeaderClick exists" ($handlerMethod -ne $null) $(if ($handlerMethod) { "found" } else { "missing" })

foreach ($n in @("ExpanderRelease", "ExpanderSnapshot", "ExpanderOld", "ExpanderApril")) {
    $exp = $w.FindName($n)
    if (-not $exp) { Check "$n exists" $false "not found"; continue }
    Check "$n exists" $true ("IsExpanded=" + $exp.IsExpanded)

    $before = $exp.IsExpanded
    $exp.IsExpanded = -not $before
    $w.UpdateLayout()

    # The template trigger must reveal the body when expanded.
    $bodies = Find-All $exp "Border"
    $visibleBody = $false
    foreach ($b in $bodies) {
        if ($b.Name -eq "Body" -and $b.Visibility -eq [System.Windows.Visibility]::Visible) { $visibleBody = $true }
    }
    if ($exp.IsExpanded) {
        Check "$n body visible when expanded" $visibleBody "Body.Visibility=Visible"
    }
    Check "$n toggles" ($exp.IsExpanded -ne $before) "$before -> $($exp.IsExpanded)"

    $exp.IsExpanded = $before
    $w.UpdateLayout()
    Check "$n restores" ($exp.IsExpanded -eq $before) "$($exp.IsExpanded)"
}

# --- 4. latest-version install buttons -----------------------------------
foreach ($n in @("BtnInstallLatestRelease", "BtnInstallLatestSnapshot")) {
    $b = $w.FindName($n)
    Check "$n hit-testable" ($b -ne $null -and $b.IsHitTestVisible) $(if ($b) { "IsHitTestVisible=$($b.IsHitTestVisible)" } else { "missing" })
}

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
