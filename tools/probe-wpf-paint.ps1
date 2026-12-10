# Decisive experiment: can ANY WPF window paint to this host's screen?
#
# Shows a plain window with a large solid red block at a known position, then
# reads those screen pixels back. If the red is not there, the problem is the
# host's display pipeline, not the Lodestone XAML, and no amount of layout work
# will produce a real screenshot.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

Add-Type -TypeDefinition @"
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
public class Pix
{
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    public static Color At(int x, int y)
    {
        using (Bitmap b = new Bitmap(1, 1))
        {
            using (Graphics g = Graphics.FromImage(b))
                g.CopyFromScreen(x, y, 0, 0, new Size(1, 1));
            return b.GetPixel(0, 0);
        }
    }
    public static string Hex(Color c) { return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B); }
}
"@ -ReferencedAssemblies System.Drawing

$w = New-Object System.Windows.Window
$w.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
$w.Left = 200; $w.Top = 200
$w.Width = 400; $w.Height = 300
$w.WindowStyle = [System.Windows.WindowStyle]::None
$w.Background = [System.Windows.Media.Brushes]::Magenta
$w.Topmost = $true
$w.Show()
$w.UpdateLayout()
Start-Sleep -Milliseconds 1500

$hwnd = (New-Object System.Windows.Interop.WindowInteropHelper($w)).Handle
[Pix]::SetForegroundWindow($hwnd) | Out-Null
Start-Sleep -Milliseconds 800

$r = New-Object Pix+RECT
[Pix]::GetWindowRect($hwnd, [ref]$r) | Out-Null
"window rect = ($($r.Left),$($r.Top))-($($r.Right),$($r.Bottom))"

# Sample the centre of the window: a magenta window must show magenta there.
$cx = [int](($r.Left + $r.Right) / 2)
$cy = [int](($r.Top + $r.Bottom) / 2)
$c = [Pix]::At($cx, $cy)
"centre pixel ($cx,$cy) = $([Pix]::Hex($c))"
if ($c.R -gt 200 -and $c.B -gt 200 -and $c.G -lt 60) {
    "RESULT: MAGENTA FOUND -- this host does paint WPF windows"
} else {
    "RESULT: NOT MAGENTA -- this host does not paint WPF windows to the screen"
}

# Also sample a few points to describe what is actually there.
foreach ($p in @(@(210,210), @(300,300), @(500,400))) {
    "  sample ($($p[0]),$($p[1])) = $([Pix]::Hex([Pix]::At($p[0],$p[1])))"
}

$w.Close()
