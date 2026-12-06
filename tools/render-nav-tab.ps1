param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$Out = (Join-Path $PSScriptRoot "..\_shots\lodestone-download.png"),
    [string]$NavButton = "BtnNavDownload",
    [int]$TabIndex = 0,
    [string]$Tab = "",
    [int]$Width = 1180,
    [int]$Height = 860
)

# Renders a page that needs BOTH navigation and a tab selection. The existing
# scripts do one or the other: render-page.ps1 raises a nav Button's Click (which
# the window handles), and render-tab.ps1 sets MainTabs.SelectedIndex but leaves
# the launch page showing. Raising ClickEvent on a TabItem does not select it,
# so the tab is set directly here.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -AssemblyName System.Drawing

New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null

# Byte-load avoids the 0x80131515 remote-path refusal; the resolver serves
# the embedded Core.dll to MainWindow's constructor.
$corePath = Join-Path (Split-Path $Exe) "Lodestone.Core.dll"
$coreAsm = $null
if (Test-Path $corePath) {
    $coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
}
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$resolveHandler = [ResolveEventHandler] {
    param($sender, $e)
    $name = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($name -eq "Lodestone.Core" -and $script:coreAsm) { return $script:coreAsm }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolveHandler)

$type = $asm.GetType("Lodestone.UI.MainWindow")
if (-not $type) { "TYPE_NOT_FOUND"; exit 1 }

$win = [System.Activator]::CreateInstance($type)
$win.Width = $Width
$win.Height = $Height
$win.Show()
$win.UpdateLayout()

# Navigate first: the tab strip only exists on the download page.
if ($NavButton -ne "") {
    # Accept either a button name or a page name from the spec.
    $pageToButton = @{ "launch" = "BtnNavLaunch"; "download" = "BtnNavDownload";
                       "more" = "BtnNavMore"; "settings" = "BtnNavSettings" }
    if ($pageToButton.ContainsKey($NavButton)) { $NavButton = $pageToButton[$NavButton] }
    $nav = $win.FindName($NavButton)
    if ($nav) {
        $nav.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
        $win.UpdateLayout()
        Start-Sleep -Milliseconds 300
    } else {
        Write-Output "MISSING_NAV=$NavButton"
    }
}

$tabs = $win.FindName("DownloadTabs")
if ($tabs) {
    # Accept a friendly tab name as well as a numeric index.
    if ($Tab -ne "") {
        $names = @("原版", "模组", "整合包", "加载器")
        $found = [Array]::IndexOf($names, $Tab)
        if ($found -ge 0) { $TabIndex = $found }
    }
    if ($TabIndex -ge 0 -and $TabIndex -lt $tabs.Items.Count) {
        $tabs.SelectedIndex = $TabIndex
        $win.UpdateLayout()
        Start-Sleep -Milliseconds 500
    } else {
        Write-Output ("TAB_INDEX_OUT_OF_RANGE count=" + $tabs.Items.Count)
    }
} else {
    Write-Output "DOWNLOADTABS_NOT_FOUND"
}

$root = $win.Content
$root.Measure([System.Windows.Size]::new([double]$Width, [double]$Height))
$root.Arrange([System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$root.UpdateLayout()

$dv = New-Object System.Windows.Media.DrawingVisual
$dc = $dv.RenderOpen()
$bg = $win.Background
if ($bg -eq $null) { $bg = [System.Windows.Media.Brushes]::Black }
$dc.DrawRectangle($bg, $null, [System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$dc.DrawRectangle((New-Object System.Windows.Media.VisualBrush($root)), $null,
                  [System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$dc.Close()

$rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap(
    $Width, $Height, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
$rtb.Render($dv)

$enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
$enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($rtb))
$fs = [System.IO.File]::Create($Out)
$enc.Save($fs)
$fs.Close()
$win.Close()

"SAVED=$Out"
