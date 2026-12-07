# 截取 Launcher 各页面的实机截图
# 用法: powershell -NoProfile -ExecutionPolicy Bypass -File tools\capture-pages.ps1
Add-Type -AssemblyName System.Drawing, System.Windows.Forms, UIAutomationClient, UIAutomationTypes

Add-Type @"
using System;
using System.Runtime.InteropServices;
public class Cap {
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out X r);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr a, int x, int y, int cx, int cy, uint f);
  public struct X { public int L, T, R, B; }
}
"@

$outDir = Join-Path $PSScriptRoot "..\_shots\live"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

$proc = Get-Process Lodestone -ErrorAction Stop | Select-Object -First 1
$h = $proc.MainWindowHandle

# 居中放大
[void][Cap]::ShowWindow($h, 9)
$wa = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$w = [Math]::Min(1280, [int]($wa.Width * 0.82))
$ht = [Math]::Min(820, [int]($wa.Height * 0.86))
$x = $wa.X + [int](($wa.Width - $w) / 2)
$y = $wa.Y + [int](($wa.Height - $ht) / 2)
[void][Cap]::SetWindowPos($h, [IntPtr]::Zero, $x, $y, $w, $ht, 0x0044)
[void][Cap]::SetForegroundWindow($h)
Start-Sleep -Milliseconds 900

$root = [System.Windows.Automation.AutomationElement]::FromHandle($h)

function Grab([string]$name) {
    $r = New-Object Cap+X
    [void][Cap]::GetWindowRect($h, [ref]$r)
    $ww = $r.R - $r.L; $hh = $r.B - $r.T
    $bmp = New-Object System.Drawing.Bitmap($ww, $hh)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($r.L, $r.T, 0, 0, (New-Object System.Drawing.Size($ww, $hh)))
    $path = Join-Path $outDir $name
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $g.Dispose(); $bmp.Dispose()
    "  saved $name"
}

function ClickById([string]$id) {
    $cond = New-Object System.Windows.Automation.PropertyCondition(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $id)
    $el = $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if ($null -eq $el) { "  !! not found: $id"; return $false }
    $pat = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pat.Invoke()
    Start-Sleep -Milliseconds 1200
    return $true
}

"=== 启动页 ==="
if (ClickById "BtnNavLaunch") { Grab "page-launch.png" }

"=== 下载页 ==="
if (ClickById "BtnNavDownload") { Grab "page-download.png" }

"=== 更多页 ==="
if (ClickById "BtnNavMore") { Grab "page-more.png" }

"=== 设置页 ==="
if (ClickById "BtnNavSettings") { Grab "page-settings.png" }

"=== 回到启动页 ==="
[void](ClickById "BtnNavLaunch")
"done"
