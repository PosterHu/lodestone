param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$Out = (Join-Path $PSScriptRoot "..\_shots\lode-version.png"),
    [string]$Category = "",
    [int]$Width = 1080,
    [int]$Height = 700
)

# Renders the version settings page offscreen. Screen capture needs the window
# foreground, which this session cannot guarantee; measuring and arranging the
# visual directly needs neither focus nor a visible desktop.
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

# Reached through the window's own method so the category rail and the pane
# visibility are set exactly as a click would set them.
$nav = $win.FindName("BtnVersionSettings")
if ($nav) { $nav.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))) }
$win.UpdateLayout()

if ($Category -ne "") {
    $btn = $win.FindName($Category)
    if ($btn) { $btn.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))) }
    $win.UpdateLayout()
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
