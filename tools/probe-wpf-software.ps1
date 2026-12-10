# WPF paints nothing on this host while WinForms paints fine, so the desktop and
# the display pipeline are healthy and the problem is WPF's hardware layer.
#
# WPF decides between hardware and software rendering at startup. The two switches
# that force software rendering are:
#   HKCU\SOFTWARE\Microsoft\Avalon.Graphics\DisableHWAcceleration = 1
#   WPF's own "DisableHWAcceleration" registry value, or the
#   RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly setting.
#
# This script sets RenderMode.SoftwareOnly on the process before the first window
# is shown, then repeats the magenta test.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

Add-Type -TypeDefinition @"
using System;
using System.Drawing;
using System.Runtime.InteropServices;
public class Px2
{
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

# Force software rendering BEFORE any window exists.
[System.Windows.Media.RenderOptions]::ProcessRenderMode = [System.Windows.Interop.RenderMode]::SoftwareOnly
"ProcessRenderMode set to: $([System.Windows.Media.RenderOptions]::ProcessRenderMode)"

$w = New-Object System.Windows.Window
$w.WindowStartupLocation = [System.Windows.WindowStartupLocation]::Manual
$w.Left = 250; $w.Top = 250
$w.Width = 380; $w.Height = 280
$w.WindowStyle = [System.Windows.WindowStyle]::None
$w.Background = [System.Windows.Media.Brushes]::Orange
$w.Topmost = $true
$w.Show()
$w.UpdateLayout()
Start-Sleep -Milliseconds 1800

$cx = 250 + 190
$cy = 250 + 140
"centre pixel ($cx,$cy) = $([Px2]::At($cx, $cy))   (expect #FFA500 orange)"
"render tier = $([System.Windows.Media.RenderCapability]::Tier)"
"$([System.Windows.Media.RenderCapability]::Tier.ToString())"

$w.Close()
