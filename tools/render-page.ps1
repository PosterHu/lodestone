param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$Out = (Join-Path $PSScriptRoot "..\_shots\lode-shot.png"),
    [string]$NavButton = "",
    [string]$Click1 = "",
    [string]$Click2 = "",
    [int]$Width = 1080,
    [int]$Height = 700
)

# Renders a page offscreen. Screen capture needs the window foreground, which
# this session cannot guarantee; measuring and arranging the visual directly
# needs neither focus nor a visible desktop.
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

New-Item -ItemType Directory -Force -Path (Split-Path $Out) | Out-Null

# The exe embeds Lodestone.Core as a resource. Loading by bytes avoids the
# 0x80131515 remote-path refusal, and the resolve handler serves Core to the
# CLR when MainWindow's constructor needs it.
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

function Press($name) {
    if ($name -eq "") { return }
    $b = $win.FindName($name)
    if ($b) {
        $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent)))
        $win.UpdateLayout()
        Start-Sleep -Milliseconds 250
    } else {
        Write-Output "MISSING=$name"
    }
}

Press $NavButton
Press $Click1
Press $Click2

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
