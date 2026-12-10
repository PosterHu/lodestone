# Compare the pre-fix and post-fix builds at the same six collision points.
#
# Runs measure-overlap.ps1 twice, in two separate PowerShell processes, because
# both builds produce an assembly named "Lodestone" and WPF pack URIs resolve to
# the first one loaded in a process. Sharing a process made the second window
# throw "does not have a resource identified by the URI".

param(
    [string]$Before = "C:\Users\Administrator\Desktop\Deepseek Harness工作区\_before-wt\bin\Release\Lodestone.exe",
    [string]$After  = "C:\Users\Administrator\Desktop\Deepseek Harness工作区\Lodestone\bin\Release\Lodestone.exe"
)

$measure = Join-Path $PSScriptRoot "measure-overlap.ps1"

function Invoke-Measure([string]$exe) {
    $lines = & powershell -NoProfile -ExecutionPolicy Bypass -File $measure -Exe $exe 2>&1
    $map = @{}
    foreach ($l in $lines) {
        if ($l -match '^(\w+)=(.*)$') { $map[$Matches[1]] = $Matches[2] }
    }
    return $map
}

$b = Invoke-Measure $Before
$af = Invoke-Measure $After

$rows = @(
    @{ k = "pillGap";       n = "顶栏胶囊 → Ctrl+K 间距";     good = "> 0" },
    @{ k = "versionGap";    n = "版本名 → 加载器标签间距";    good = "> 0" },
    @{ k = "accountGap";    n = "账号名 → 「账号管理」间距";  good = "> 0" },
    @{ k = "footerGap";     n = "底部文字 → 「开始下载」间距"; good = "> 0" },
    @{ k = "wrapGrowth";    n = "加载器长状态增高(px)";       good = "> 0" },
    @{ k = "loaderGap";     n = "加载器状态 → 信号条间距";    good = ">= 0" },
    @{ k = "cardWidth";     n = "更多页卡片宽度(px)";         good = ">= 180" },
    @{ k = "settingsRight"; n = "设置页浏览按钮右边界";       good = "<= 692" },
    @{ k = "idleProgress";  n = "空闲时进度条";               good = "Collapsed" }
)

$fmt = "{0,-26} {1,14} {2,14}   {3}"
$fmt -f "测量点", "改之前", "改之后", "期望"
"-" * 74
foreach ($r in $rows) {
    $bv = if ($b.ContainsKey($r.k)) { $b[$r.k] } else { "n/a" }
    $av = if ($af.ContainsKey($r.k)) { $af[$r.k] } else { "n/a" }
    $fmt -f $r.n, $bv, $av, $r.good
}
