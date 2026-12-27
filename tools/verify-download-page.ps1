param([string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"))
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$corePath = Join-Path (Split-Path $Exe) "Lodestone.Core.dll"
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))
$script:exeAsm = $asm
$h = [ResolveEventHandler]{ param($s,$e); $n=(New-Object System.Reflection.AssemblyName($e.Name)).Name; if($n -eq "Lodestone.Core"){return $script:coreAsm}; if($n -eq "Lodestone"){return $script:exeAsm}; return $null }
[AppDomain]::CurrentDomain.add_AssemblyResolve($h)
$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.Show(); $w.UpdateLayout()
$names = @("ExpanderRelease","ExpanderSnapshot","ExpanderOld","ExpanderApril","CardsRelease","CardsSnapshot","CardsOld","CardsApril","TxtLatestRelease","TxtLatestSnapshot","BtnInstallLatestRelease","VersionCombo","BtnInstall")
foreach($n in $names){
  $c = $w.FindName($n)
  if($c){ "OK   $n  ($($c.GetType().Name))" } else { "MISS $n" }
}
$w.Close()
