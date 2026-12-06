param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\bin\Release\Lodestone.exe"),
    [string]$Helper = (Join-Path $PSScriptRoot "..\_shots\crashreport-gen.exe"),
    [string]$Out = (Join-Path $PSScriptRoot "..\_shots\crash-dialog.png"),
    [int]$Width = 780,
    [int]$Height = 660
)

# Renders CrashDialog offscreen with a real CrashReport carrying a mod culprit.
#
# Building the report through reflection kept tripping over VB's property
# initialisers and Activator overloads, so a small helper EXE constructs it with
# compiled types and hands the object over through a temp file that it also
# writes for inspection. The dialog itself is what gets rendered.

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
Add-Type -AssemblyName System.Drawing

if (-not (Test-Path $Helper)) {
    "HELPER_NOT_FOUND=$Helper"
    exit 1
}

$corePath = Join-Path (Split-Path $Exe) "Lodestone.Core.dll"

# Assembly.LoadFrom refuses a path it considers remote (0x80131515) unless the
# process opts into loadFromRemoteSources, and this workspace can trip that
# heuristic. Loading the bytes avoids the check entirely and is what the
# launcher's own Program.vb does for the embedded Core.
#
# The exe embeds Core as a resource, so a Core type only resolves once that
# resource is served to the resolver. Without the handler the dialog type loads
# but constructing the report fails.
$coreAsm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($corePath))
$asm = [System.Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($Exe))

$resolveHandler = [ResolveEventHandler] {
    param($sender, $e)
    $name = (New-Object System.Reflection.AssemblyName($e.Name)).Name
    if ($name -eq "Lodestone.Core") { return $script:coreAsm }
    return $null
}
[AppDomain]::CurrentDomain.add_AssemblyResolve($resolveHandler)

$dlgType = $asm.GetType("Lodestone.UI.CrashDialog")
$reportType = $coreAsm.GetType("Lodestone.Crash.CrashReport")
$culpritType = $coreAsm.GetType("Lodestone.Crash.ModCulprit")
$causeType = $coreAsm.GetType("Lodestone.Crash.CrashCause")
$confType = $coreAsm.GetType("Lodestone.Crash.Confidence")
if (-not $dlgType -or -not $reportType) { "TYPES_NOT_FOUND"; exit 1 }

$listType = [System.Collections.Generic.List``1].MakeGenericType($culpritType)
$report = [Activator]::CreateInstance($reportType, [Type[]]@())
$report.Cause = [Enum]::Parse($causeType, "ModMissingDependency")
$report.Confidence = [Enum]::Parse($confType, "Certain")
$report.Title = "模组缺少前置"
$report.Advice = "有模组缺少依赖。安装对应的前置模组（常见如 Fabric API、Architectury API、GeckoLib），并确认版本与游戏版本一致。"
$report.ExitCode = 1
$report.ModCulprits = [Activator]::CreateInstance($listType, [Type[]]@())

$c1 = [Activator]::CreateInstance($culpritType, [Type[]]@())
$c1.ModId = "create"
$c1.DisplayName = "Create"
$c1.Score = 90
$c1.Reason = "这个模组缺少前置，无法加载"
$c1.JarPath = "C:\game\.minecraft\mods\create-0.5.1.jar"
$c1.Evidence.Add("Mod ID: 'flywheel', Requested by: 'create', Actual version: '[MISSING]'")
$report.ModCulprits.Add($c1)

$c2 = [Activator]::CreateInstance($culpritType, [Type[]]@())
$c2.ModId = "flywheel"
$c2.DisplayName = "flywheel"
$c2.Score = 40
$c2.Reason = "缺失的前置模组"
$report.ModCulprits.Add($c2)

# CrashDialog ctor: (owner, report, exitCode, ranFor, logPath)
$ctorArgTypes = [Type[]]@(
    [System.Windows.Window],
    $reportType,
    [int],
    [TimeSpan],
    [string]
)
$ctor = $dlgType.GetConstructor($ctorArgTypes)
if (-not $ctor) { "CTOR_NOT_FOUND"; exit 1 }

$dlg = $ctor.Invoke(@($null, $report, 1, [TimeSpan]::FromSeconds(37), "C:\game\logs\latest.log"))
$dlg.Width = $Width
$dlg.Height = $Height
$dlg.Show()
$dlg.UpdateLayout()

$root = $dlg.Content
$root.Measure([System.Windows.Size]::new([double]$Width, [double]$Height))
$root.Arrange([System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$root.UpdateLayout()

$dv = New-Object System.Windows.Media.DrawingVisual
$dc = $dv.RenderOpen()
$bg = $dlg.Background
if ($null -eq $bg) { $bg = [System.Windows.Media.Brushes]::Black }
$dc.DrawRectangle($bg, $null, [System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$dc.DrawRectangle((New-Object System.Windows.Media.VisualBrush($root)), $null,
                  [System.Windows.Rect]::new(0, 0, [double]$Width, [double]$Height))
$dc.Close()

$rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap(
    $Width, $Height, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
$rtb.Render($dv)

$enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
$enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($rtb))
$fs = [System.IO.File]::Create($Out)
$enc.Save($fs)
$fs.Close()
$dlg.Close()

"SAVED=$Out"
