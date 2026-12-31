# Regression checks for the issues found during the 2027-01-01 self-walkthrough:
#  1) loader signal rows: incompatible/empty states must not paint as green "已选"
#  2) About pane must show the informational version (0.9.4-beta.X), not 0.9.4.0
#  3) selecting another instance must refresh the top-bar status pill immediately
#  4) EnsureGameRoot: writable dir OK; empty path gives actionable message
# ASCII comments only; expected UI strings are Chinese literals (file saved as UTF-8 BOM).

param([string]$Exe = "C:\Lodestone\bin\Release\Lodestone.exe")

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

$fail = 0
function Check($name, $cond, $detail) {
    if ($cond) { "  [PASS] $name  -> $detail" }
    else { "  [FAIL] $name  -> $detail"; $script:fail++ }
}
function Pump([int]$ms) {
    $frame = New-Object System.Windows.Threading.DispatcherFrame
    $timer = New-Object System.Windows.Threading.DispatcherTimer
    $timer.Interval = [TimeSpan]::FromMilliseconds($ms)
    $timer.add_Tick({ $timer.Stop(); $frame.Continue = $false })
    $timer.Start()
    [System.Windows.Threading.Dispatcher]::PushFrame($frame)
}
function PumpUntil([scriptblock]$cond, [int]$timeoutMs = 15000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    while (-not (& $cond) -and $sw.ElapsedMilliseconds -lt $timeoutMs) { Pump 120 }
}

$t = $asm.GetType("Lodestone.UI.MainWindow")
$w = [System.Activator]::CreateInstance($t)
$w.Width = 800; $w.Height = 500
$w.Show(); $w.UpdateLayout()
Pump 2500

# ---- 1. loader signal state classification -------------------------------
$setState = $t.GetMethod("SetLoaderState", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$lk = $coreAsm.GetType("Lodestone.Installer.LoaderKind")
$forge = [Enum]::Parse($lk, "Forge")
$cases = @(
    @{ s = "可以添加";       expect = "可添加" },
    @{ s = "请先选版本";     expect = "可添加" },
    @{ s = "与 Fabric 不兼容"; expect = "不可用" },
    @{ s = "获取中……";      expect = "获取中" },
    @{ s = "查询失败";       expect = "失败" },
    @{ s = "没有可用版本";   expect = "失败" },
    @{ s = "255 个版本可选"; expect = "就绪" },
    @{ s = "0.20.1";         expect = "已选" },
    @{ s = "已安装 49.2.13"; expect = "就绪" }
)
foreach ($c in $cases) {
    $setState.Invoke($w, @($forge, $c.s))
    $lbl = $w.FindName("TxtSigForge").Text
    Check ("loader state '" + $c.s + "' -> label") ($lbl -eq $c.expect) "$lbl (expected $($c.expect))"
}
# an incompatible row must be grey (not the success green a selected row has)
$setState.Invoke($w, @($forge, "0.20.1"))
$selFill = $w.FindName("SigForge3").Background.ToString()
$setState.Invoke($w, @($forge, "与 Fabric 不兼容"))
$incompatFill = $w.FindName("SigForge3").Background.ToString()
Check "incompatible row is not painted in success colour" ($selFill -ne $incompatFill) "$selFill vs $incompatFill"

# ---- 2. About pane shows informational version ---------------------------
$refreshAbout = $t.GetMethod("RefreshAboutPane", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$refreshAbout.Invoke($w, $null)
$about = $w.FindName("TxtAboutVersion").Text
$expectedVer = (Get-Item $Exe).VersionInfo.ProductVersion
Check "About pane shows informational version" ($about -eq ("版本 " + $expectedVer)) "$about (exe ProductVersion=$expectedVer)"
Check "About pane no longer shows bare assembly version 0.9.4.0" ($about -ne "版本 0.9.4.0") $about

# ---- 3. selecting an instance refreshes the status pill -------------------
$giType = $coreAsm.GetType("Lodestone.Instances.GameInstance")
$loaderType = $coreAsm.GetType("Lodestone.Instances.LoaderKind")
$fabric = [Enum]::Parse($loaderType, "Fabric")
$fake = [System.Activator]::CreateInstance($giType)
$giType.GetProperty("Name").SetValue($fake, "zz-walkthrough-fabric")
$giType.GetProperty("DisplayName").SetValue($fake, "zz-walkthrough-fabric")
$giType.GetProperty("VersionId").SetValue($fake, "26.4")
$giType.GetProperty("RootPath").SetValue($fake, (Join-Path $env:TEMP "lodestone-walkthrough-nothing"))
$giType.GetProperty("Loader").SetValue($fake, $fabric)
$listType = [System.Collections.Generic.List``1].MakeGenericType($giType)
$fakeList = [System.Activator]::CreateInstance($listType)
$fakeList.Add($fake)
$w.FindName("InstanceList").ItemsSource = $fakeList
$w.FindName("InstanceList").SelectedItem = $fake
Pump 600
$pill = $w.FindName("TxtStatusPill").Text
$launchVer = $w.FindName("TxtLaunchVersion").Text
Check "status pill follows the newly selected instance" ($pill -like "*zz-walkthrough-fabric*空闲*") $pill
Check "launch card follows the newly selected instance" ($launchVer -eq "zz-walkthrough-fabric") $launchVer

# ---- 4. EnsureGameRoot ----------------------------------------------------
$ensure = $t.GetMethod("EnsureGameRoot", [System.Reflection.BindingFlags]::NonPublic -bor [System.Reflection.BindingFlags]::Instance)
$tmp = Join-Path $env:TEMP ("lodestone-walkthrough-root-" + [Guid]::NewGuid().ToString("N").Substring(0, 6))
$a1 = New-Object object[] 1; $a1[0] = [string]$tmp
$r1 = $ensure.Invoke($w, $a1)
Check "writable temp dir is accepted by EnsureGameRoot" ($null -eq $r1 -and (Test-Path -LiteralPath $tmp)) "result=[$r1]"
$leftovers = @(Get-ChildItem -LiteralPath $tmp -Force -Filter ".lode-write-test*" -ErrorAction SilentlyContinue)
Check "write probe leaves no leftover file behind" ($leftovers.Count -eq 0) "leftovers=$($leftovers.Count)"
$a2 = New-Object object[] 1; $a2[0] = [string]""
$r2 = $ensure.Invoke($w, $a2)
Check "empty game root returns an actionable message" ($r2 -like "*游戏目录为空*") "$r2"
Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue

$w.Close()
"FAILURES=$fail"
if ($fail -ne 0) { exit 1 }
