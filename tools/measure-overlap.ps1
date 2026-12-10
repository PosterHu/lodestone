param([Parameter(Mandatory=$true)][string]$Exe)

# Measure one build's collision points and print them as key=value lines.
#
# Deliberately a single-build, single-process script: the pre-fix and post-fix
# assemblies share the identity "Lodestone", so loading both into one AppDomain
# makes WPF's pack-URI resource lookup resolve to whichever was loaded first and
# the second window fails with "does not have a resource identified by the URI".
# The caller therefore runs this twice, in two processes, and diffs the output.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$dir = Split-Path $Exe
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Join-Path $dir "Lodestone.Core.dll")))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$script:ca = $coreAsm
$script:ea = $asm
$h = [ResolveEventHandler] {
    param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($n -eq "Lodestone.Core") { return $script:ca }
    if ($n -eq "Lodestone") { return $script:ea }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($h)

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.Show()
$w.Width = 700
$w.Height = 520
$w.UpdateLayout()

# Named Get-Bounds, not R: "r" is a built-in alias for Invoke-History and would
# silently shadow the function.
function Get-Bounds([string]$name) {
    $c = $w.FindName($name)
    if (-not $c) { return $null }
    if ($c.ActualWidth -le 0 -or $c.ActualHeight -le 0) { return $null }
    return $c.TransformToAncestor($w).TransformBounds(
        (New-Object System.Windows.Rect(0, 0, $c.ActualWidth, $c.ActualHeight)))
}
function Click([string]$name) {
    $b = $w.FindName($name)
    if ($b) { $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))) }
    $w.UpdateLayout()
}
function Emit($k, $v) {
    if ($null -eq $v) { "$k=n/a" } else { "$k=$v" }
}

# --- 1. top bar pill vs Ctrl+K
$w.FindName("TxtStatusPill").Text = "超级无敌长的一个整合包实例名字 · 运行中（下载中 47%）"
$w.UpdateLayout()
$p = Get-Bounds "PanelStatusPill"
$k = Get-Bounds "BtnCommandPalette"
Emit "pillGap" $(if ($p -and $k) { [math]::Round($k.Left - $p.Right, 1) } else { $null })

# --- 2. launch page: version name vs loader badge
Click "BtnNavLaunch"
$w.FindName("TxtLaunchVersion").Text = "1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier"
$w.UpdateLayout()
$v = Get-Bounds "TxtLaunchVersion"
$b = Get-Bounds "BadgeLoader"
Emit "versionGap" $(if ($v -and $b) { [math]::Round($b.Left - $v.Right, 1) } else { $null })

# --- 3. account row
$w.FindName("TxtAccountSummary").Text = "Steve_With_An_Absurdly_Long_Mojang_Account_Name_2024"
$w.UpdateLayout()
$a = Get-Bounds "TxtAccountSummary"
$row = $w.FindName("BtnAccountManage")
$lbl = $null
if ($row -and $row.Content -and $row.Content.Children) {
    foreach ($c in $row.Content.Children) {
        if ($c -is [System.Windows.Controls.TextBlock] -and $c.Text -like "*账号管理*") { $lbl = $c }
    }
}
if ($a -and $lbl -and $lbl.ActualWidth -gt 0) {
    $lr = $lbl.TransformToAncestor($w).TransformBounds(
        (New-Object System.Windows.Rect(0, 0, $lbl.ActualWidth, $lbl.ActualHeight)))
    Emit "accountGap" ([math]::Round($a.Left - $lr.Right, 1))
} else { Emit "accountGap" $null }

# --- 4. download footer vs install button
Click "BtnNavDownload"
$w.FindName("TxtLoaderSelText").Text = "当前选择：Minecraft 1.20.1 + NeoForge 21.1.80（这是故意写得很长的一句话）"
$w.UpdateLayout()
$s = Get-Bounds "TxtLoaderSelText"
$i = Get-Bounds "BtnLoaderInstall"
Emit "footerGap" $(if ($s -and $i) { [math]::Round($i.Left - $s.Right, 1) } else { $null })

# --- 5. loader state wrapping
$tb = $w.FindName("TxtLoaderStateForge")
$h0 = $tb.ActualHeight
$tb.Text = "查询超时（45 秒无响应），请检查网络后重试。这是一段故意加长的文字用来强制换行测试布局是否真的生效。"
$w.UpdateLayout()
Emit "wrapGrowth" ([math]::Round($tb.ActualHeight - $h0, 1))
$st = Get-Bounds "TxtLoaderStateForge"
$sig = Get-Bounds "SigForge1"
Emit "loaderGap" $(if ($st -and $sig) { [math]::Round($sig.Left - $st.Right, 1) } else { $null })

# --- 6. more page card width
Click "BtnNavMore"
$card = $w.FindName("BtnEntryPackImport")
Emit "cardWidth" $(if ($card) { [math]::Round($card.ActualWidth, 1) } else { $null })

# --- 7. settings page right edge
Click "BtnNavSettings"
$br = Get-Bounds "BtnBrowseRoot"
Emit "settingsRight" $(if ($br) { [math]::Round($br.Right, 1) } else { $null })

# --- 8. idle progress visibility
Click "BtnNavLaunch"
$ip = $w.FindName("InlineProgress")
Emit "idleProgress" $(if ($ip) { $ip.Visibility.ToString() } else { "missing" })

$w.Close()
