param([Parameter(Mandatory=$true)][string]$Exe)

# For the two rows where the pre-fix build did NOT overlap but pushed content
# outward, report where the trailing element actually landed relative to the
# window. A badge whose right edge is past the window width is invisible, which
# looks the same to a user as an overlap: the label is simply gone.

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

function Get-Bounds([string]$name) {
    $c = $w.FindName($name)
    if (-not $c) { return $null }
    if ($c.ActualWidth -le 0 -or $c.ActualHeight -le 0) { return $null }
    return $c.TransformToAncestor($w).TransformBounds(
        (New-Object System.Windows.Rect(0, 0, $c.ActualWidth, $c.ActualHeight)))
}

"window width = $($w.ActualWidth)"

"--- launch page: long version id ---"
$w.FindName("BtnNavLaunch").RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
$w.UpdateLayout()
$w.FindName("TxtLaunchVersion").Text = "1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier"
$w.UpdateLayout()
$v = Get-Bounds "TxtLaunchVersion"
$b = Get-Bounds "BadgeLoader"
"  version  L={0,7:N1} R={1,7:N1}" -f $v.Left, $v.Right
"  badge    L={0,7:N1} R={1,7:N1}  (window 700 -> {2})" -f $b.Left, $b.Right, $(if ($b.Right -gt 700) { "OFF SCREEN" } else { "visible" })

"--- top bar: very long instance name ---"
$w.FindName("TxtStatusPill").Text = "这是一个特别特别特别特别特别特别特别特别长的整合包实例名字用来测试 · 运行中"
$w.UpdateLayout()
$p = Get-Bounds "PanelStatusPill"
$s = Get-Bounds "BtnNavSettings"
"  pill     L={0,7:N1} R={1,7:N1}" -f $p.Left, $p.Right
"  settings L={0,7:N1} R={1,7:N1}  (pill left vs settings right -> {2})" -f $s.Left, $s.Right, $(if ($p.Left -lt $s.Right) { "OVERLAPS" } else { "clear" })

$w.Close()
