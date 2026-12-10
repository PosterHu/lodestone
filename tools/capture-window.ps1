param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$OutDir = (Join-Path $PSScriptRoot "..\_shots")
)

# Real screenshots of the running Lodestone window.
#
# Root cause of the earlier blank captures (tools/probe-wpf-paint.ps1 and
# tools/probe-gui-paint.ps1): on this host WPF's default hardware layer renders
# NOTHING -- a plain magenta window read back as pure white, while an identical
# WinForms window read back correctly. Forcing software rendering before the
# first window is created fixes it (tools/probe-wpf-software.ps1):
#
#     [System.Windows.Media.RenderOptions]::ProcessRenderMode =
#         [System.Windows.Interop.RenderMode]::SoftwareOnly
#
# With that set, RenderCapability.Tier reports 2 and the window paints for real,
# so this script can grab true screen pixels via CopyFromScreen.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

Add-Type -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public class Cap
{
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern bool BringWindowToTop(IntPtr h);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int c);
    [DllImport("user32.dll")] public static extern IntPtr SetActiveWindow(IntPtr h);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, IntPtr p);
    [DllImport("user32.dll")] public static extern bool AttachThreadInput(uint a, uint b, bool at);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public static void Focus(IntPtr h)
    {
        IntPtr fg = GetForegroundWindow();
        uint ft = GetWindowThreadProcessId(fg, IntPtr.Zero);
        uint mt = GetCurrentThreadId();
        if (ft != mt) AttachThreadInput(mt, ft, true);
        ShowWindow(h, 9);
        BringWindowToTop(h);
        SetForegroundWindow(h);
        SetActiveWindow(h);
        if (ft != mt) AttachThreadInput(mt, ft, false);
    }

    public static Bitmap Grab(IntPtr h)
    {
        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        if (w <= 0 || ht <= 0) return null;
        Bitmap bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
            g.CopyFromScreen(r.Left, r.Top, 0, 0, new Size(w, ht), CopyPixelOperation.SourceCopy);
        return bmp;
    }

    public static int Distinct(Bitmap b, int s)
    {
        System.Collections.Generic.HashSet<int> set = new System.Collections.Generic.HashSet<int>();
        for (int y = 0; y < b.Height; y += s)
            for (int x = 0; x < b.Width; x += s)
                set.Add(b.GetPixel(x, y).ToArgb());
        return set.Count;
    }
}
"@ -ReferencedAssemblies System.Drawing

# Must happen before any Window is constructed.
[System.Windows.Media.RenderOptions]::ProcessRenderMode = [System.Windows.Interop.RenderMode]::SoftwareOnly

$dir = Split-Path $Exe
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes((Join-Path $dir "Lodestone.Core.dll")))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$script:ca = $coreAsm; $script:ea = $asm
$h = [ResolveEventHandler] {
    param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($n -eq "Lodestone.Core") { return $script:ca }
    if ($n -eq "Lodestone") { return $script:ea }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($h)

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
$w.Left = 20
$w.Top = 10
$w.Width = 1200
$w.Height = 740
$w.Show()
$w.Topmost = $true
$w.UpdateLayout()
Start-Sleep -Milliseconds 1200

$hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($w)).Handle
Write-Output "hwnd=$hwnd  tier=$([System.Windows.Media.RenderCapability]::Tier)"

function Pump([int]$ms = 260) {
    $frame = New-Object System.Windows.Threading.DispatcherFrame
    $timer = New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval = [TimeSpan]::FromMilliseconds($ms)
    $timer.add_Tick({ $timer.Stop(); $frame.Continue = $false })
    $timer.Start()
    [System.Windows.Threading.Dispatcher]::PushFrame($frame)
}

function Shot([string]$name) {
    $w.UpdateLayout()
    [Cap]::Focus($hwnd) | Out-Null
    Pump 320
    Pump 220
    $bmp = [Cap]::Grab($hwnd)
    if (-not $bmp) { Write-Output "  $name FAILED"; return }
    $n = [Cap]::Distinct($bmp, 5)
    $p = Join-Path $OutDir "$name.png"
    $bmp.Save($p, [System.Drawing.Imaging.ImageFormat]::Png)
    Write-Output ("  {0,-22} {1}x{2}  {3} colours  {4} bytes" -f $name, $bmp.Width, $bmp.Height, $n, (Get-Item $p).Length)
    $bmp.Dispose()
}

function Click([string]$n) {
    $b = $w.FindName($n)
    if ($b) { $b.RaiseEvent((New-Object System.Windows.RoutedEventArgs([System.Windows.Controls.Button]::ClickEvent))) }
    $w.UpdateLayout()
    Pump 200
}

Write-Output "capturing..."
Shot "22-launch"

Click "BtnNavDownload"
Shot "23-download"

# Drive the visible strings directly: these are the exact labels that used to
# collide, and this proves the fix holds with real long data rather than with the
# short ids this machine happens to have installed.
$w.FindName("TxtLoaderSelText").Text = "当前选择：Minecraft 1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier + NeoForge 21.1.80"
$w.UpdateLayout(); Pump 250
Shot "24-download-long-footer"

Click "BtnNavLaunch"
$w.FindName("TxtLaunchVersion").Text = "1.21.1-fabric-0.16.10-a-very-long-snapshot"
$w.FindName("TxtAccountSummary").Text = "Steve_With_An_Absurdly_Long_Mojang_Account_Name_2024"
$w.UpdateLayout(); Pump 300
Shot "30-launch-long-text"

Click "BtnNavMore"
Shot "25-more"

Click "BtnNavSettings"
Shot "26-settings"

# Minimum width, where the old layout broke.
$w.Width = 700
$w.Height = 560
$w.UpdateLayout(); Pump 320
Click "BtnNavLaunch"
Shot "27-launch-narrow"
Click "BtnNavDownload"
Shot "28-download-narrow"
Click "BtnNavMore"
Shot "29-more-narrow"

$w.Topmost = $false
$w.Close()
Write-Output "done"
