param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
if([System.Windows.Application]::Current -eq $null){ $app = New-Object System.Windows.Application }
$corePath = Join-Path (Split-Path $Exe) "Lodestone.Core.dll"
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$script:exeAsm = $asm
$handler = [ResolveEventHandler]{
    param($s,$e)
    $name = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if($name -eq "Lodestone.Core"){ return $script:coreAsm }
    if($name -eq "Lodestone"){ return $script:exeAsm }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($handler)

$type = $asm.GetType("Lodestone.UI.MainWindow")
$win = [System.Activator]::CreateInstance($type)
$win.Show()
$win.UpdateLayout()

$winDict = $win.Resources.MergedDictionaries
"WIN_DICT_COUNT=$($winDict.Count)"
"WIN_DICT_0_BEFORE=$($winDict[0].Source)"

$method = $type.GetMethod("ApplyTheme", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
if(-not $method){ "APPLY_THEME_NOT_FOUND"; exit 1 }
$method.Invoke($win, @("Dark"))
"WIN_DICT_0_DARK=$($win.Resources.MergedDictionaries[0].Source)"
$combo = $win.FindName("ComboTheme")
"COMBO_DARK=$($combo.SelectedIndex)"
$method.Invoke($win, @("Light"))
"WIN_DICT_0_LIGHT=$($win.Resources.MergedDictionaries[0].Source)"
"COMBO_LIGHT=$($combo.SelectedIndex)"
$win.Close()
