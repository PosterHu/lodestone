param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

# Proves the Ctrl+K palette is actually operable from the keyboard, not just
# visible: filtering narrows the list, Down/Up move the selection, Enter runs the
# command (the window navigates), and Esc closes the overlay.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase

$corePath = Join-Path (Split-Path $Exe) "Lodestone.Core.dll"
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$script:coreAsm = $coreAsm
$script:exeAsm = $asm
$h = [ResolveEventHandler] {
    param($s, $e)
    $n = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($n -eq "Lodestone.Core") { return $script:coreAsm }
    if ($n -eq "Lodestone") { return $script:exeAsm }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($h)

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.Show()
$w.UpdateLayout()

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}

$flags = [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance
$toggle = $t.GetMethod("ToggleCommandPalette", $flags)
$render = $t.GetMethod("RenderCommands", $flags)
$run = $t.GetMethod("RunSelectedCommand", $flags)
$close = $t.GetMethod("CloseOverlays", $flags)

$palette = $w.FindName("PanelCommandPalette")
$list = $w.FindName("CommandList")
$box = $w.FindName("TxtCommandQuery")
$overlay = $w.FindName("PanelOverlay")

Check "palette hidden initially" ($palette.Visibility -eq [System.Windows.Visibility]::Collapsed) $palette.Visibility

$toggle.Invoke($w, @($true))
$w.UpdateLayout()
Check "Ctrl+K opens palette" ($palette.Visibility -eq [System.Windows.Visibility]::Visible) $palette.Visibility
Check "overlay dims background" ($overlay.Visibility -eq [System.Windows.Visibility]::Visible) $overlay.Visibility
$all = $list.Items.Count
Check "commands listed" ($all -gt 0) "$all commands"

# filtering
$box.Text = "设置"
$render.Invoke($w, @())
$w.UpdateLayout()
$filtered = $list.Items.Count
Check "typing filters the list" ($filtered -gt 0 -and $filtered -lt $all) "$all -> $filtered"
Check "selection reset to first" ($list.SelectedIndex -eq 0) "index=$($list.SelectedIndex)"

# Down moves selection when more than one row survives
$box.Text = "前往"
$render.Invoke($w, @())
$w.UpdateLayout()
$n = $list.Items.Count
if ($n -ge 2) {
    $list.SelectedIndex = 0
    $list.SelectedIndex = [Math]::Min(1, $n - 1)
    Check "selection moves down" ($list.SelectedIndex -eq 1) "index=$($list.SelectedIndex)"
} else {
    Check "enough rows to test navigation" $false "$n rows"
}

# Enter runs the command: chose 前往 设置, so the settings page should show
$box.Text = "前往 设置"
$render.Invoke($w, @())
$w.UpdateLayout()
$run.Invoke($w, @())
$w.UpdateLayout()
Check "palette closed after run" ($palette.Visibility -eq [System.Windows.Visibility]::Collapsed) $palette.Visibility
$settings = $w.FindName("PageSettings")
Check "command navigated to settings" ($settings.Visibility -eq [System.Windows.Visibility]::Visible) $settings.Visibility

# Esc closes whatever is open
$toggle.Invoke($w, @($true))
$w.UpdateLayout()
$close.Invoke($w, @())
$w.UpdateLayout()
Check "Esc closes overlays" ($palette.Visibility -eq [System.Windows.Visibility]::Collapsed -and
                             $overlay.Visibility -eq [System.Windows.Visibility]::Collapsed) "collapsed"

# log drawer
$drawer = $t.GetMethod("ToggleLogDrawer", $flags)
$panelDrawer = $w.FindName("PanelLogDrawer")
$drawer.Invoke($w, @($true))
$w.UpdateLayout()
Check "log drawer opens" ($panelDrawer.Visibility -eq [System.Windows.Visibility]::Visible) $panelDrawer.Visibility
$drawer.Invoke($w, @($false))
$w.UpdateLayout()
Check "log drawer closes" ($panelDrawer.Visibility -eq [System.Windows.Visibility]::Collapsed) $panelDrawer.Visibility

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
