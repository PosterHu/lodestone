param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$Out = (Join-Path $PSScriptRoot "..\_shots\lodestone-render.png"),
    [int]$Width = 1080,
    [int]$Height = 700
)

# Renders the window's visual tree offscreen. Screen capture depends on the
# window actually being foreground, which fails under this session; measuring
# and arranging the visual directly needs no focus and no visible desktop.
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -AssemblyName System.Drawing

$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$type = $asm.GetType("Lodestone.UI.MainWindow")
if (-not $type) { "TYPE_NOT_FOUND"; exit 1 }

$win = [System.Activator]::CreateInstance($type)
$win.Width = $Width
$win.Height = $Height

$root = $win.Content
if (-not $root) { "NO_CONTENT"; exit 1 }

$root.Measure([System.Windows.Size]::new([double]$Width, [double]$Height))
$root.Arrange([System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$root.UpdateLayout()

# Render into a DrawingVisual that first paints the Window's own Background.
# Rendering $root alone leaves transparent areas, which come out white in the
# PNG and misrepresent a dark-themed window.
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

"SAVED=$Out"
"SIZE=" + (Get-Item $Out).Length + "B"
