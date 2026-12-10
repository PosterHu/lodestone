param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Round-5 acceptance: no text may paint over its neighbour.
#
# The beta.2/3/4 rounds all shipped layout that compiled fine and looked fine in
# the designer, then collided the moment real data arrived: a long version id, a
# long account name, a loader timeout message. So every check here does the same
# thing a user would do -- shove a deliberately long string into the control,
# re-layout, and compare real pixel rectangles. A check passes only when the
# left element's right edge stops at or before the right element's left edge.
#
# Nothing here asserts "the control exists"; existence was never the bug.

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
$w.Show()
$w.Width = 700      # the MinWidth declared on the window
$w.Height = 520
$w.UpdateLayout()

function Rect($name) {
    $c = $w.FindName($name)
    if (-not $c) { return $null }
    if (-not $c.IsVisible) { return $null }
    if ($c.ActualWidth -le 0 -or $c.ActualHeight -le 0) { return $null }
    return $c.TransformToAncestor($w).TransformBounds(
        (New-Object System.Windows.Rect(0, 0, $c.ActualWidth, $c.ActualHeight)))
}

# Assert that `left` does not reach past `right`, and that both were laid out.
function NoOverlap($label, $leftName, $rightName) {
    $l = Rect $leftName
    $r = Rect $rightName
    if (-not $l) { Check $label $false "$leftName was not laid out (zero size or hidden)"; return }
    if (-not $r) { Check $label $false "$rightName was not laid out (zero size or hidden)"; return }
    $ok = $l.Right -le ($r.Left + 0.5)     # 0.5px for DPI rounding
    Check $label $ok ("{0}.Right={1:N1} vs {2}.Left={3:N1} (gap {4:N1}px)" -f `
        $leftName, $l.Right, $rightName, $r.Left, ($r.Left - $l.Right))
}

"=== 1. top bar status pill does not reach the Ctrl+K button ==="
$pill = $w.FindName("TxtStatusPill")
$pill.Text = "超级无敌长的一个整合包实例名字 · 运行中（下载中 47%）"
$w.UpdateLayout()
NoOverlap "status pill stops before Ctrl+K" "PanelStatusPill" "BtnCommandPalette"
Check "status pill text is capped" ($pill.ActualWidth -le 221) `
    ("ActualWidth={0:N1} (MaxWidth 220)" -f $pill.ActualWidth)

"=== 2. launch page: version name does not reach the loader badge ==="
$w.FindName("BtnNavLaunch").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$ver = $w.FindName("TxtLaunchVersion")
$ver.Text = "1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier-25w14craftmine"
$w.UpdateLayout()
NoOverlap "version name stops before badge" "TxtLaunchVersion" "BadgeLoader"

"=== 3. launch page: account name does not reach the label ==="
$acct = $w.FindName("TxtAccountSummary")
$acct.Text = "Steve_With_An_Absurdly_Long_Mojang_Account_Name_2024"
$w.UpdateLayout()
$row = $w.FindName("BtnAccountManage")
$label = $null
foreach ($c in $row.Content.Children) {
    if ($c -is [System.Windows.Controls.TextBlock] -and $c.Text -like "*账号管理*") { $label = $c }
}
if (-not $label) { Check "account row split into columns" $false "could not find the 账号管理 label" }
else {
    $lr = $label.TransformToAncestor($w).TransformBounds(
        (New-Object System.Windows.Rect(0, 0, $label.ActualWidth, $label.ActualHeight)))
    $ar = Rect "TxtAccountSummary"
    if (-not $ar) { Check "account row split into columns" $false "TxtAccountSummary was not laid out" }
    else {
        Check "account name stops before 账号管理" ($ar.Left -ge ($lr.Right - 0.5)) `
            ("summary.Left={0:N1} vs label.Right={1:N1}" -f $ar.Left, $lr.Right)
    }
}

"=== 4. download page: footer text does not reach the install button ==="
$w.FindName("BtnNavDownload").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$sel = $w.FindName("TxtLoaderSelText")
$sel.Text = "当前选择：Minecraft 1.20.1 + NeoForge 21.1.80（这是故意写得很长的一句话）"
$w.UpdateLayout()
NoOverlap "footer summary stops before 开始下载" "TxtLoaderSelText" "BtnLoaderInstall"

"=== 5. loader rows: status wraps instead of running into the signal bars ==="
$stateNames = @("TxtLoaderStateForge", "TxtLoaderStateNeoForge", "TxtLoaderStateFabric",
                "TxtLoaderStateQuilt", "TxtLoaderStateOptiFine", "TxtLoaderStateLiteLoader")
$sigNames = @("SigForge1", "SigNeoForge1", "SigFabric1", "SigQuilt1", "SigOptiFine1", "SigLiteLoader1")
$wrapOk = 0
for ($i = 0; $i -lt $stateNames.Count; $i++) {
    $tb = $w.FindName($stateNames[$i])
    if (-not $tb) { Check $stateNames[$i] $false "control missing"; continue }
    if ($tb.TextWrapping -ne [System.Windows.TextWrapping]::Wrap) {
        Check $stateNames[$i] $false "TextWrapping is $($tb.TextWrapping), long text cannot wrap"
        continue
    }
    $wrapOk++
}
Check "all six loader status labels wrap" ($wrapOk -eq 6) "$wrapOk / 6"
# A long status must make the row taller, not wider.
$before = (Rect "TxtLoaderStateForge")
$w.FindName("TxtLoaderStateForge").Text = "查询超时（45 秒无响应），请检查网络后重试。这是一段故意加长的文字用来强制换行测试布局是否真的生效。"
$w.UpdateLayout()
$after = (Rect "TxtLoaderStateForge")
if (-not $before -or -not $after) { Check "long loader status grows vertically" $false "row not laid out" }
else {
    Check "long loader status grows vertically, not horizontally" `
        ($after.Height -ge $before.Height) `
        ("height {0:N1} -> {1:N1}, width {2:N1} -> {3:N1}" -f $before.Height, $after.Height, $before.Width, $after.Width)
    NoOverlap "Forge status stops before its signal bars" "TxtLoaderStateForge" "SigForge1"
}

"=== 6. command palette: title does not reach the detail text ==="
$w.FindName("BtnCommandPalette").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$list = $w.FindName("CommandList")
$okPalette = $false
if ($list -and $list.Items.Count -gt 0) {
    $item = $list.ItemContainerGenerator.ContainerFromIndex(0)
    if ($item) {
        $item.ApplyTemplate() | Out-Null
        $grid = $null
        $stack = New-Object System.Collections.Stack
        $stack.Push($item)
        while ($stack.Count -gt 0 -and -not $grid) {
            $n = $stack.Pop()
            if ($n -is [System.Windows.Controls.Grid] -and $n.ColumnDefinitions.Count -eq 2) { $grid = $n; break }
            for ($k = 0; $k -lt [System.Windows.Media.VisualTreeHelper]::GetChildrenCount($n); $k++) {
                $stack.Push([System.Windows.Media.VisualTreeHelper]::GetChild($n, $k))
            }
        }
        if (-not $grid) { Check "command row split into two columns" $false "no 2-column grid in the row template" }
        else {
            $title = $null; $detail = $null
            foreach ($c in $grid.Children) {
                if ($c -is [System.Windows.Controls.TextBlock]) {
                    if ([System.Windows.Controls.Grid]::GetColumn($c) -eq 0) { $title = $c } else { $detail = $c }
                }
            }
            if (-not $title -or -not $detail) { Check "command row split into two columns" $false "missing title or detail" }
            else {
                $title.Text = "前往 下载 / 加载器（一个非常非常长的命令标题用来测试重叠）"
                $w.UpdateLayout()
                $tr = $title.TransformToAncestor($w).TransformBounds(
                    (New-Object System.Windows.Rect(0, 0, $title.ActualWidth, $title.ActualHeight)))
                $dr = $detail.TransformToAncestor($w).TransformBounds(
                    (New-Object System.Windows.Rect(0, 0, $detail.ActualWidth, $detail.ActualHeight)))
                Check "command title stops before its detail" ($tr.Right -le ($dr.Left + 0.5)) `
                    ("title.Right={0:N1} vs detail.Left={1:N1}" -f $tr.Right, $dr.Left)
                $okPalette = $true
            }
        }
    }
}
if (-not $okPalette) { Check "command palette has rows to measure" $false "list was empty" }
$w.FindName("BtnCommandPalette").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()

"=== 7. more page: feature grid is three columns, so captions have room ==="
$w.FindName("BtnNavMore").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$card = $w.FindName("BtnEntryPackImport")
if (-not $card) { Check "feature cards keep a usable width" $false "BtnEntryPackImport missing" }
else {
    # Five columns at 700px left ~120px per card; three leaves >200px.
    Check "feature cards keep a usable width" ($card.ActualWidth -ge 180) `
        ("ActualWidth={0:N1} at window width 700" -f $card.ActualWidth)
}

"=== 8. settings page: game-root box no longer overflows its card ==="
$w.FindName("BtnNavSettings").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$box = $w.FindName("TxtGameRoot")
$browse = $w.FindName("BtnBrowseRoot")
if (-not $box -or -not $browse) { Check "game root row fits the card" $false "controls missing" }
else {
    $br = Rect "BtnBrowseRoot"
    Check "game root row fits inside the window" ($br.Right -le ($w.ActualWidth - 8)) `
        ("browse button right edge={0:N1}, window width={1:N1}" -f $br.Right, $w.ActualWidth)
    NoOverlap "game root box stops before 浏览" "TxtGameRoot" "BtnBrowseRoot"
}

"=== 9. install progress is actually visible ==="
$w.FindName("BtnNavLaunch").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$ip = $w.FindName("InlineProgress")
if (-not $ip) { Check "inline progress exists" $false "InlineProgress missing" }
else {
    # Idle: the bar should be out of the way, not a permanent grey stub.
    Check "inline progress hidden while idle" ($ip.Visibility -ne [System.Windows.Visibility]::Visible) `
        "Visibility=$($ip.Visibility)"
    # Drive the code-behind's progress reporter the way a download does.
    $report = $t.GetMethod("Report", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
    if (-not $report) { Check "progress reaches the visible bar" $false "Report() not found" }
    else {
        $report.Invoke($w, @([double]42, "正在下载 1.20.1.json")) | Out-Null
        $w.UpdateLayout()
        $vis = $ip.Visibility -eq [System.Windows.Visibility]::Visible
        Check "progress bar becomes visible mid-download" $vis "Visibility=$($ip.Visibility)"
        Check "progress bar has real height" ($ip.ActualHeight -gt 0) ("ActualHeight={0:N1}" -f $ip.ActualHeight)
        Check "progress value reached the bar" ([math]::Abs($ip.Value - 42) -lt 0.01) ("Value={0}" -f $ip.Value)
        $pillText = $w.FindName("TxtStatusPill").Text
        Check "status pill shows the percentage" ($pillText -like "*42*") "TxtStatusPill.Text='$pillText'"
        # Completion must put it away again.
        $report.Invoke($w, @([double]100, "完成")) | Out-Null
        $w.UpdateLayout()
        Check "progress bar hides when finished" ($ip.Visibility -ne [System.Windows.Visibility]::Visible) `
            "Visibility=$($ip.Visibility)"
    }
}

$w.Close()

""
if ($fail -eq 0) { "ALL CHECKS PASSED"; exit 0 }
else { "FAILURES=$fail"; exit 1 }
