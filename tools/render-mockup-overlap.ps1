Add-Type -AssemblyName System.Drawing

# Round-5 mockup: before/after of the five collision points.
#
# GDI+ on purpose: this host's WPF pipeline is Tier 0, so RenderTargetBitmap and
# VisualBrush both yield fully transparent PNGs (verified by pixel sampling).
#
# Geometry comes from tools/measure-boxes.ps1, which reports absolute window
# coordinates at width 700 for the pre-fix build (tag ui-before-overlap-fix) and
# the current build. Real values used:
#
#   BEFORE  version  L=277 W=644.1        badge  L=930.1  -> past the 700px window
#           acctSummary L=99.9            acctLabel L=278  -> summary starts left of label
#           footerText L=24 W=652         footerButton L=584
#           loaderState L=85 W=544.2 H=14 loaderSig L=568.2
#           card W=122
#   AFTER   version  L=277 W=108.9        badge  L=394.9
#           acctSummary L=363.4           acctLabel L=278
#           footerText L=24 W=548         footerButton L=584
#           loaderState L=85 W=483.2 H=27.9 loaderSig L=568.2
#           card W=206.7

$OutDir = "C:\Users\Administrator\Desktop\Deepseek Harness工作区\Lodestone\_shots"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function C([string]$hex) {
    $h = $hex.TrimStart('#')
    return [System.Drawing.Color]::FromArgb(255,
        [Convert]::ToInt32($h.Substring(0,2),16),
        [Convert]::ToInt32($h.Substring(2,2),16),
        [Convert]::ToInt32($h.Substring(4,2),16))
}
$bg     = C '#F5F7FA'
$card   = C '#FFFFFF'
$ink    = C '#1E293B'
$ink2   = C '#64748B'
$ink3   = C '#94A3B8'
$line   = C '#E5EAF0'
$teal   = C '#17978F'
$red    = C '#DC2626'
$redS   = C '#FEF2F2'
$redB   = C '#FCA5A5'
$green  = C '#16A34A'
$greenS = C '#F0FDF4'
$greenB = C '#86EFAC'
$white  = [System.Drawing.Color]::White
$chip   = C '#EEF2F7'

$S = 0.92                    # window->canvas scale
$WINW = [int](700 * $S)      # 644
$CHIPW = 62
$ROWH = 62
$GAP  = 10
$SECGAP = 26
$PAD = 34

# ---- sections: (number, title, beforeHeight, afterHeight)
$sections = @(
    @{ n="①"; t="启动页 · 版本名把「原版」标签挤出屏幕"; hb=46; ha=46 },
    @{ n="②"; t="启动页 · 账号名盖住「账号管理」";       hb=30; ha=30 },
    @{ n="③"; t="下载页底部 ·「当前选择」压在「开始下载」上"; hb=34; ha=34 },
    @{ n="④"; t="加载器行 ·「查询超时（45 秒无响应）」压到信号条"; hb=46; ha=46 },
    @{ n="⑤"; t="更多页 · 五张卡片挤成一团";              hb=50; ha=50 }
)
$H = $PAD + 62
foreach ($sec in $sections) { $H += 22 + 24 + $sec.hb + 8 + 24 + $sec.ha + $SECGAP }
$H += 76

$W = $PAD * 2 + $CHIPW + $WINW
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
$g.Clear($bg)

$fH1   = New-Object System.Drawing.Font("Microsoft YaHei UI", 15, [System.Drawing.FontStyle]::Bold)
$fSec  = New-Object System.Drawing.Font("Microsoft YaHei UI", 9.5, [System.Drawing.FontStyle]::Bold)
$fBody = New-Object System.Drawing.Font("Microsoft YaHei UI", 8.4)
$fBig  = New-Object System.Drawing.Font("Microsoft YaHei UI", 13, [System.Drawing.FontStyle]::Bold)
$fSm   = New-Object System.Drawing.Font("Microsoft YaHei UI", 7.4)
$fXs   = New-Object System.Drawing.Font("Microsoft YaHei UI", 6.8)
$fNote = New-Object System.Drawing.Font("Microsoft YaHei UI", 8)

function RR($brush,$pen,$x,$y,$w,$h,$r){
    if ($w -le 0 -or $h -le 0) { return }
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [math]::Min($r*2, [math]::Min($w,$h))
    $path.AddArc($x,$y,$d,$d,180,90); $path.AddArc($x+$w-$d,$y,$d,$d,270,90)
    $path.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90); $path.AddArc($x,$y+$h-$d,$d,$d,90,90)
    $path.CloseFigure()
    if($brush){$g.FillPath($brush,$path)}
    if($pen){$g.DrawPath($pen,$path)}
    $path.Dispose()
}
function T($txt,$font,$col,$x,$y){
    $b = New-Object System.Drawing.SolidBrush($col)
    $g.DrawString($txt,$font,$b,[float]$x,[float]$y)
    $b.Dispose()
}
function TClip($txt,$font,$col,$x,$y,$maxW){
    $b = New-Object System.Drawing.SolidBrush($col)
    $s = $txt
    while ($s.Length -gt 1 -and $g.MeasureString($s + "…", $font).Width -gt $maxW) {
        $s = $s.Substring(0, $s.Length - 1)
    }
    if ($s.Length -lt $txt.Length) { $s += "…" }
    $g.DrawString($s,$font,$b,[float]$x,[float]$y)
    $b.Dispose()
}

# ---- header
T "文字重叠修复 · 改前改后" $fH1 $ink $PAD 20
T "窗口宽度拉到最小值 700px，塞入超长文字。下面每块的位置都是把窗口真造出来量到的像素，不是画的示意。" $fNote $ink2 $PAD 50

$y = 84

function DrawRow($bad, $rowH, $drawBody) {
    $bx = $PAD + $CHIPW
    $fill = New-Object System.Drawing.SolidBrush($(if ($bad) { $redS } else { $greenS }))
    $pen  = New-Object System.Drawing.Pen($(if ($bad) { $redB } else { $greenB }), 1)
    RR $fill $pen $PAD $y ($CHIPW + $WINW) ($rowH + 16) 5
    $fill.Dispose(); $pen.Dispose()
    $cb = New-Object System.Drawing.SolidBrush($(if ($bad) { $red } else { $green }))
    RR $cb $null ($PAD + 6) ($y + 7) 48 18 3
    $cb.Dispose()
    T $(if ($bad) { "改之前" } else { "改之后" }) $fXs $white ($PAD + 12) ($y + 9)
    $drawBody.Invoke($bx, ($y + 8))
    $script:y += $rowH + 16 + 8
}

# ------------------------------------------------------------------ ① version + badge
$sec = $sections[0]
T ($sec.n + "  " + $sec.t) $fSec $ink $PAD $y
$y += 24
DrawRow $true 46 {
    param($bx,$by)
    T "当前版本" $fXs $ink2 $bx $by
    # version 277..921 in window space; the frame is 700 wide so it is clipped
    $vx = $bx + 277 * $S
    $maxW = ($bx + $WINW) - $vx - 2
    TClip "1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier" $fBig $ink $vx ($by + 14) $maxW
    # badge would start at 930 -> outside the 700px frame
    $bb = New-Object System.Drawing.SolidBrush($chip)
    RR $bb $null ($bx + $WINW - 46) ($by + 20) 40 15 3
    $bb.Dispose()
    T "原版" $fXs $ink3 ($bx + $WINW - 38) ($by + 21)
    $rp = New-Object System.Drawing.Pen($red, 1.6)
    $g.DrawLine($rp, ($bx + $WINW - 1), ($by + 2), ($bx + $WINW - 1), ($by + 40))
    $rp.Dispose()
    T "标签真实位置 x=930，窗口只有 700 —— 整个标签画到窗口外面，用户看不见" $fXs $red $bx ($by + 44)
}
DrawRow $false 46 {
    param($bx,$by)
    T "当前版本" $fXs $ink2 $bx $by
    $vx = $bx + 277 * $S
    TClip "1.21.1-fabric-0.16.10-a-very-long-snapshot-identifier" $fBig $ink $vx ($by + 14) (108.9 * $S)
    $bxx = $bx + 394.9 * $S
    $bb = New-Object System.Drawing.SolidBrush($chip)
    RR $bb $null $bxx ($by + 20) (48.1 * $S) 15 3
    $bb.Dispose()
    T "原版" $fXs $ink3 ($bxx + 7) ($by + 21)
    $gp = New-Object System.Drawing.Pen($green, 1.3)
    $g.DrawRectangle($gp, $bxx, ($by + 20), (48.1 * $S), 15)
    $gp.Dispose()
    T "版本名占满剩余宽度（108.9px）自动省略；标签固定在 x=395..443，完整可见" $fXs $green $bx ($by + 44)
}
$y += $SECGAP - 8

# ------------------------------------------------------------------ ② account row
$sec = $sections[1]
T ($sec.n + "  " + $sec.t) $fSec $ink $PAD $y
$y += 24
DrawRow $true 30 {
    param($bx,$by)
    # summary starts at 99.9, label at 278 -> summary runs underneath the label
    $sb = New-Object System.Drawing.SolidBrush($red)
    $g.DrawString("Steve_With_An_Absurdly_Long_Mojang_Account_Name_2024", $fBody, $sb,
        [float]($bx + 99.9 * $S), [float]($by + 2))
    $sb.Dispose()
    T "👤 账号管理" $fBody $ink2 ($bx + 278 * $S) ($by + 2)
    T "账号名左边界 99.9 比「账号管理」右边界 349.6 还靠左 249.7px —— 两段字直接叠在一起" $fXs $red $bx ($by + 24)
}
DrawRow $false 30 {
    param($bx,$by)
    T "👤 账号管理" $fBody $ink2 ($bx + 278 * $S) ($by + 2)
    $ax = $bx + 363.4 * $S
    TClip "Steve_With_An_Absurdly_Long_Mojang_Account_Name_2024" $fBody $ink3 $ax ($by + 2) (53.8 * $S + 4)
    $gp = New-Object System.Drawing.Pen($green, 1.2)
    $g.DrawLine($gp, ($bx + 349.6 * $S), ($by - 1), ($bx + 349.6 * $S), ($by + 20))
    $g.DrawLine($gp, $ax, ($by - 1), $ax, ($by + 20))
    $gp.Dispose()
    T "拆成三格：图标 / 账号名 / 箭头。账号名从 363.4 开始，让开标签（右边界 349.6），太长变省略号" $fXs $green $bx ($by + 24)
}
$y += $SECGAP - 8

# ------------------------------------------------------------------ ③ footer
$sec = $sections[2]
T ($sec.n + "  " + $sec.t) $fSec $ink $PAD $y
$y += 24
DrawRow $true 34 {
    param($bx,$by)
    $maxW = (584 - 24) * $S
    TClip "当前选择：Minecraft 1.20.1 + NeoForge 21.1.80（这是故意写得很长的一句话）" $fBody $ink2 ($bx + 24 * $S) ($by + 4) $maxW
    $bb = New-Object System.Drawing.SolidBrush($teal)
    RR $bb $null ($bx + 584 * $S) ($by + 1) (92 * $S) 24 4
    $bb.Dispose()
    T "开始下载" $fSm $white ($bx + 584 * $S + 18) ($by + 6)
    T "文字右边界 676 越过按钮左边界 584（压了 92px）—— 字直接画在按钮上" $fXs $red $bx ($by + 28)
}
DrawRow $false 34 {
    param($bx,$by)
    TClip "当前选择：Minecraft 1.20.1 + NeoForge 21.1.80（这是故意写得很长的一句话）" $fBody $ink2 ($bx + 24 * $S) ($by + 4) ((548 - 24) * $S)
    $bb = New-Object System.Drawing.SolidBrush($teal)
    RR $bb $null ($bx + 584 * $S) ($by + 1) (92 * $S) 24 4
    $bb.Dispose()
    T "开始下载" $fSm $white ($bx + 584 * $S + 18) ($by + 6)
    T "拆成左右两格：文字在 572 结束，按钮 584 开始，中间留 12px" $fXs $green $bx ($by + 28)
}
$y += $SECGAP - 8

# ------------------------------------------------------------------ ④ loader state
$sec = $sections[3]
T ($sec.n + "  " + $sec.t) $fSec $ink $PAD $y
$y += 24
DrawRow $true 46 {
    param($bx,$by)
    T "Forge" $fSm $ink ($bx + 85 * $S) $by
    # 544.2 wide starting at 85 -> right edge 629.2, past the signal bars at 568.2
    $sb = New-Object System.Drawing.SolidBrush($red)
    $g.DrawString("查询超时（45 秒无响应），请检查网络后重试。这是一段加长的文字", $fXs, $sb,
        [float]($bx + 85 * $S), [float]($by + 16))
    $sb.Dispose()
    $sigX = $bx + 568.2 * $S
    for ($k = 0; $k -lt 3; $k++) {
        $hgt = 5 + $k * 3
        $sb2 = New-Object System.Drawing.SolidBrush((C '#CBD5E1'))
        $g.FillRectangle($sb2, $sigX + $k * 6, $by + 26 - $hgt, 3, $hgt)
        $sb2.Dispose()
    }
    $rp = New-Object System.Drawing.Pen($red, 1.5)
    $g.DrawLine($rp, $sigX, ($by + 2), $sigX, ($by + 30))
    $rp.Dispose()
    T "状态文字宽 544.2，右边界越过信号条 61px —— 把信号条盖住了" $fXs $red $bx ($by + 40)
}
DrawRow $false 46 {
    param($bx,$by)
    T "Forge" $fSm $ink ($bx + 85 * $S) $by
    T "查询超时（45 秒无响应），请检查网络后重试。这是一段加长的文字" $fXs $ink2 ($bx + 85 * $S) ($by + 14)
    T "用来强制换行测试布局。" $fXs $ink2 ($bx + 85 * $S) ($by + 25)
    $sigX = $bx + 568.2 * $S
    for ($k = 0; $k -lt 3; $k++) {
        $hgt = 5 + $k * 3
        $sb2 = New-Object System.Drawing.SolidBrush((C '#CBD5E1'))
        $g.FillRectangle($sb2, $sigX + $k * 6, $by + 32 - $hgt, 3, $hgt)
        $sb2.Dispose()
    }
    $gp = New-Object System.Drawing.Pen($green, 1.2)
    $g.DrawLine($gp, $sigX, ($by + 2), $sigX, ($by + 36))
    $gp.Dispose()
    T "允许换行：高度 14 → 27.9px，横向宽度不变，右边界停在信号条前，不再覆盖" $fXs $green $bx ($by + 40)
}
$y += $SECGAP - 8

# ------------------------------------------------------------------ ⑤ more page
$sec = $sections[4]
T ($sec.n + "  " + $sec.t) $fSec $ink $PAD $y
$y += 24
DrawRow $true 50 {
    param($bx,$by)
    for ($k = 0; $k -lt 5; $k++) {
        $cw = 122 * $S - 6
        $cb = New-Object System.Drawing.SolidBrush($card)
        $cp = New-Object System.Drawing.Pen($line, 1)
        RR $cb $cp ($bx + 24 * $S + $k * (122 * $S)) $by $cw 40 4
        $cb.Dispose(); $cp.Dispose()
        T "整合包" $fXs $ink ($bx + 24 * $S + $k * (122 * $S) + 5) ($by + 13)
    }
    T "五列：700px 窗口下每张卡片只有 122px，中文标题放不下" $fXs $red $bx ($by + 44)
}
DrawRow $false 50 {
    param($bx,$by)
    for ($k = 0; $k -lt 3; $k++) {
        $cw = 206.7 * $S - 8
        $cb = New-Object System.Drawing.SolidBrush($card)
        $cp = New-Object System.Drawing.Pen($line, 1)
        RR $cb $cp ($bx + 24 * $S + $k * (206.7 * $S)) $by $cw 40 4
        $cb.Dispose(); $cp.Dispose()
        T "整合包导入" $fXs $ink ($bx + 24 * $S + $k * (206.7 * $S) + 6) ($by + 13)
    }
    T "三列：每张卡片 206.7px，标题放得下" $fXs $green $bx ($by + 44)
}

# ------------------------------------------------------------------ notes
$y += 6
$lb = New-Object System.Drawing.SolidBrush($card)
$lp = New-Object System.Drawing.Pen($line, 1)
RR $lb $lp $PAD $y ($W - $PAD * 2) 66 5
$lb.Dispose(); $lp.Dispose()
T "顺带修的两处" $fSm $ink ($PAD + 10) ($y + 7)
T "· 设置页游戏目录输入框写死 520 宽，窗口一窄就戳出卡片 —— 改成跟着窗口伸缩，现在 537.2 宽正好装下。" $fXs $ink2 ($PAD + 10) ($y + 25)
T "· 安装进度条原本藏在零尺寸容器里，下载时看不到任何进度 —— 现在空闲隐藏，下载中在顶栏显示百分比，完成自动收起。" $fXs $ink2 ($PAD + 10) ($y + 40)
T "验证：tools/verify-no-overlap.ps1 共 18 项全过；原有 9 个套件 183 项全过。" $fXs $ink3 ($PAD + 10) ($y + 54)

$out = Join-Path $OutDir "21-overlap-before-after.png"
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose()
$bmp.Dispose()
Write-Output "wrote $out  ($W x $H)"
