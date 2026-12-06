param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$Out = (Join-Path $PSScriptRoot "..\_shots\lodestone-account.png"),
    [int]$TabIndex = 2,
    [int]$Width = 1080,
    [int]$Height = 700
)

# Same offscreen technique as render-offscreen.ps1, but selects a tab by header
# first: rendering the default tab proves nothing about the page under test.
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -AssemblyName System.Drawing

$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$type = $asm.GetType("Lodestone.UI.MainWindow")
if (-not $type) { "TYPE_NOT_FOUND"; exit 1 }

$win = [System.Activator]::CreateInstance($type)
$win.Width = $Width
$win.Height = $Height

$win.Show()
$win.UpdateLayout()

# Select by index, not by header text: a .ps1 saved without a BOM is read as
# ANSI by PowerShell 5.1, so a Chinese literal parameter arrives mangled and
# matches nothing even though the tab is present.
$tabs = $win.FindName("DownloadTabs")
if (-not $tabs) { "DOWNLOADTABS_NOT_FOUND"; exit 1 }

if ($TabIndex -lt 0 -or $TabIndex -ge $tabs.Items.Count) {
    "TAB_INDEX_OUT_OF_RANGE count=" + $tabs.Items.Count
    $win.Close()
    exit 1
}
$tabs.SelectedIndex = $TabIndex

$win.UpdateLayout()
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
"SIZE=" + (Get-Item $Out).Length + "B"
