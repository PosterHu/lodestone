param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Diagnose why the window did not appear in the BitBlt capture: report the
# window rectangle, whether it is visible, whether it is topmost, and whether
# PrintWindow produces any content at all.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

Add-Type -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public class Dbg
{
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public static string Describe(IntPtr h)
    {
        RECT wr, cr;
        GetWindowRect(h, out wr);
        GetClientRect(h, out cr);
        int ex = GetWindowLong(h, -20);   // GWL_EXSTYLE
        bool topmost = (ex & 0x00000008) != 0;
        bool layered = (ex & 0x00080000) != 0;
        bool transparent = (ex & 0x00000020) != 0;
        return string.Format(
            "rect=({0},{1})-({2},{3}) {4}x{5}  client={6}x{7}  visible={8} iconic={9} topmost={10} layered={11} transparent={12}",
            wr.Left, wr.Top, wr.Right, wr.Bottom, wr.Right-wr.Left, wr.Bottom-wr.Top,
            cr.Right, cr.Bottom, IsWindowVisible(h), IsIconic(h), topmost, layered, transparent);
    }

    // Count distinct colours so a blank PrintWindow result is obvious.
    public static int DistinctColors(Bitmap b, int stride)
    {
        System.Collections.Generic.HashSet<int> set = new System.Collections.Generic.HashSet<int>();
        for (int y = 0; y < b.Height; y += stride)
            for (int x = 0; x < b.Width; x += stride)
                set.Add(b.GetPixel(x, y).ToArgb());
        return set.Count;
    }

    public static Bitmap Print(IntPtr h, uint flags)
    {
        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        if (w <= 0 || ht <= 0) return null;
        Bitmap bmp = new Bitmap(w, ht, PixelFormat.Format32bppArgb);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            IntPtr dc = g.GetHdc();
            PrintWindow(h, dc, flags);
            g.ReleaseHdc(dc);
        }
        return bmp;
    }
}
"@ -ReferencedAssemblies System.Drawing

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

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
$w.Left = 40; $w.Top = 40
$w.Width = 1180; $w.Height = 760
$w.Show()
$w.UpdateLayout()
Start-Sleep -Milliseconds 1200

$hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($w)).Handle
"hwnd        = $hwnd"
"WPF state   = Visible=$($w.IsVisible) Loaded=$($w.IsLoaded) ActualW/H=$($w.ActualWidth)x$($w.ActualHeight)"
"WPF Left/Top= $($w.Left),$($w.Top)"
"win32       = $([Dbg]::Describe($hwnd))"
"foreground  = $([Dbg]::GetForegroundWindow())  (ours? $(([Dbg]::GetForegroundWindow()) -eq $hwnd))"

foreach ($f in @(0, 2)) {
    $b = [Dbg]::Print($hwnd, [uint32]$f)
    if ($b) {
        "PrintWindow(flags=$f) -> $($b.Width)x$($b.Height), distinct colours = $([Dbg]::DistinctColors($b, 4))"
        $b.Dispose()
    } else { "PrintWindow(flags=$f) -> null" }
}

$w.Close()
