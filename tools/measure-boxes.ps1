param([Parameter(Mandatory=$true)][string]$Exe)

# Absolute pixel boxes (relative to the window) for every element the round-5
# mockup draws. Everything is reported at window width 700, the declared MinWidth,
# with deliberately long strings pushed into the controls.
#
# Output is one "key=value" pair per line so the renderer can read exact numbers
# instead of approximating from a screenshot.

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

function Box([string]$name) {
    $c = $w.FindName($name)
    if (-not $c) { return $null }
    if ($c.ActualWidth -le 0 -or $c.ActualHeight -le 0) { return $null }
    return $c.TransformToAncestor($w).TransformBounds(
        (New-Object System.Windows.Rect(0, 0, $c.ActualWidth, $c.ActualHeight)))
}
function EmitBox([string]$k, $b) {
    if ($null -eq $b) { "$k=n/a" }
    else { "$k={0},{1},{2},{3}" -f [math]::Round($b.Left,1), [math]::Round($b.Top,1), [math]::Round($b.Width,1), [math]::Round($b.Height,1) }
}
function Click([string]$n) {
    $b = $w.FindName($n)
    if ($b) { $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))) }
    $w.UpdateLayout()
}

"window=$($w.ActualWidth),$($w.ActualHeight)"

# ---- launch page
Click "BtnNavLaunch"
$w.FindName("TxtLaunchVersion").Text = "1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier"
$w.UpdateLayout()
EmitBox "version" (Box "TxtLaunchVersion")
EmitBox "badge"   (Box "BadgeLoader")

# ---- account row
$w.FindName("TxtAccountSummary").Text = "Steve_With_An_Absurdly_Long_Mojang_Account_Name_2024"
$w.UpdateLayout()
EmitBox "acctSummary" (Box "TxtAccountSummary")
$row = $w.FindName("BtnAccountManage")
if ($row) {
    EmitBox "acctButton" (Box "BtnAccountManage")
    foreach ($c in $row.Content.Children) {
        if ($c -is [System.Windows.Controls.TextBlock] -and $c.Text -like "*账号管理*") {
            if ($c.ActualWidth -gt 0) {
                EmitBox "acctLabel" ($c.TransformToAncestor($w).TransformBounds(
                    (New-Object System.Windows.Rect(0, 0, $c.ActualWidth, $c.ActualHeight))))
            } else { "acctLabel=n/a" }
        }
    }
} else { "acctButton=n/a"; "acctLabel=n/a" }

# ---- download footer
Click "BtnNavDownload"
$w.FindName("TxtLoaderSelText").Text = "当前选择：Minecraft 1.20.1 + NeoForge 21.1.80（这是故意写得很长的一句话）"
$w.UpdateLayout()
EmitBox "footerText"   (Box "TxtLoaderSelText")
EmitBox "footerButton" (Box "BtnLoaderInstall")

# ---- loader row
$tb = $w.FindName("TxtLoaderStateForge")
$tb.Text = "查询超时（45 秒无响应），请检查网络后重试。这是一段故意加长的文字用来强制换行测试布局是否真的生效。"
$w.UpdateLayout()
EmitBox "loaderState" (Box "TxtLoaderStateForge")
EmitBox "loaderSig"   (Box "SigForge1")

# ---- more page
Click "BtnNavMore"
EmitBox "card" (Box "BtnEntryPackImport")

# ---- settings page
Click "BtnNavSettings"
EmitBox "settingsBox"    (Box "TxtGameRoot")
EmitBox "settingsBrowse" (Box "BtnBrowseRoot")

$w.Close()
