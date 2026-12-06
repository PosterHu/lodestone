Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$procId = [int]$args[0]
$p = Get-Process -Id $procId -ErrorAction SilentlyContinue
if (-not $p) { "NO_PROCESS"; exit 1 }

$root = [System.Windows.Automation.AutomationElement]::RootElement
$cond = New-Object System.Windows.Automation.PropertyCondition(
    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $procId)
$win = $root.FindFirst([System.Windows.Automation.TreeScope]::Children, $cond)
if (-not $win) { "NO_UIA_WINDOW"; exit 1 }

"WINDOW: " + $win.Current.Name + " | class=" + $win.Current.ClassName

$all = $win.FindAll([System.Windows.Automation.TreeScope]::Descendants,
    [System.Windows.Automation.Condition]::TrueCondition)
"DESCENDANTS=" + $all.Count

$texts = @()
foreach ($e in $all) {
    $c = $e.Current
    $name = $c.Name
    $type = $c.ControlType.ProgrammaticName -replace 'ControlType\.', ''
    if (-not [string]::IsNullOrWhiteSpace($name)) {
        $texts += ("  [" + $type + "] " + $name)
    }
}
"=== 有名字的元素 ==="
$texts | Select-Object -First 40
