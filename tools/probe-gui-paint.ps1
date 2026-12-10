# Is the problem WPF-specific, or does this host paint no GUI windows at all?
#
# Same experiment as probe-wpf-paint.ps1 but with WinForms and with a raw Win32
# window that paints in WM_PAINT. If none of them appear, the display pipeline
# itself is off (headless / disconnected session) and screenshots are impossible
# by any route.

Add-Type -AssemblyName System.Windows.Forms, System.Drawing

Add-Type -TypeDefinition @"
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public class Px
{
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }
    public static string At(int x, int y)
    {
        using (Bitmap b = new Bitmap(1, 1))
        using (Graphics g = Graphics.FromImage(b))
        {
            g.CopyFromScreen(x, y, 0, 0, new Size(1, 1));
            Color c = b.GetPixel(0, 0);
            return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B);
        }
    }
}
"@ -ReferencedAssemblies System.Drawing

# ---------- WinForms ----------
$f = New-Object System.Windows.Forms.Form
$f.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
$f.Location = New-Object System.Drawing.Point(120, 120)
$f.Size = New-Object System.Drawing.Size(420, 320)
$f.BackColor = [System.Drawing.Color]::Lime
$f.TopMost = $true
$f.Show()
$f.Refresh()
[System.Windows.Forms.Application]::DoEvents()
Start-Sleep -Milliseconds 1500
[System.Windows.Forms.Application]::DoEvents()

$h1 = $f.Handle
[Px]::SetForegroundWindow($h1) | Out-Null
Start-Sleep -Milliseconds 700
$r1 = New-Object Px+RECT
[Px]::GetWindowRect($h1, [ref]$r1) | Out-Null
$c1x = [int](($r1.Left + $r1.Right) / 2)
$c1y = [int](($r1.Top + $r1.Bottom) / 2)
"WinForms window rect = ($($r1.Left),$($r1.Top))-($($r1.Right),$($r1.Bottom))"
"WinForms centre pixel  = $([Px]::At($c1x, $c1y))   (expect #00FF00 lime)"
$f.Close()

# ---------- screen geometry ----------
Add-Type -AssemblyName System.Windows.Forms
"--- displays ---"
foreach ($s in [System.Windows.Forms.Screen]::AllScreens) {
    "  $($s.DeviceName)  bounds=$($s.Bounds)  working=$($s.WorkingArea)  primary=$($s.Primary)"
}
"--- system metrics ---"
"  VirtualScreen = $([System.Windows.Forms.SystemInformation]::VirtualScreen)"
"  UserInteractive = $([System.Environment]::UserInteractive)"
"  SessionId = $((Get-Process -Id $PID).SessionId)"
