Add-Type -AssemblyName System.Drawing

# Launch page, drawn from the CURRENT XAML (post round-3): the auto-download-Java
# checkbox is gone from this page and 结束游戏 is collapsed until a game runs.
# GDI+ is used because this host's WPF pipeline renders to a transparent bitmap.

$OutDir = "C:\Users\Administrator\Desktop\Deepseek Harness工作区\Lodestone\_shots"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function C([string]$hex) {
    $h = $hex.TrimStart('#')
    return [System.Drawing.Color]::FromArgb(255,
        [Convert]::ToInt32($h.Substring(0,2),16),
        [Convert]::ToInt32($h.Substring(2,2),16),
        [Convert]::ToInt32($h.Substring(4,2),16))
}
$WindowBg = C '#F0F2F5'; $Card = C '#FFFFFF'; $CardAlt = C '#F7F8FA'
$Rail = C '#E8EBEF'; $Border = C '#E3E6EA'
$Accent = C '#0FBFA8'; $AccentPale = C '#E2F7F3'; $OnAccent = C '#FFFFFF'
$Ink = C '#2C2F33'; $Ink2 = C '#7A828C'; $Ink3 = C '#9AA1A9'; $Ink4 = C '#5F666F'
$InputBg = C '#FFFFFF'; $InputBorder = C '#D9DEE4'
$Danger = C '#E5484D'
$LogBg = C '#F7F8FA'; $LogInk = C '#5A626B'
$BadgeForge = C '#FDE9D6'; $BadgeForgeInk = C '#A85A00'
$BadgeFabric = C '#E6EAFA'; $BadgeFabricInk = C '#3949A8'
$BadgeVanilla = C '#E8EAED'; $BadgeVanillaInk = C '#5F666F'

$W = 1180; $H = 720
$fTitle = New-Object System.Drawing.Font("Microsoft YaHei UI", 9.5, [System.Drawing.FontStyle]::Bold)
$fBody  = New-Object System.Drawing.Font("Microsoft YaHei UI", 8.5)
$fSmall = New-Object System.Drawing.Font("Microsoft YaHei UI", 7.5)
$fTiny  = New-Object System.Drawing.Font("Microsoft YaHei UI", 6.8)
$fBig   = New-Object System.Drawing.Font("Microsoft YaHei UI", 16, [System.Drawing.FontStyle]::Bold)
$fBtn   = New-Object System.Drawing.Font("Microsoft YaHei UI", 10.5, [System.Drawing.FontStyle]::Bold)
$fMono  = New-Object System.Drawing.Font("Consolas", 7.2)

function RoundRect($g, $brush, $pen, $x, $y, $w, $h, $r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    if ($brush) { $g.FillPath($brush, $path) }
    if ($pen) { $g.DrawPath($pen, $path) }
    $path.Dispose()
}
function Txt($g, $text, $font, $color, $x, $y) {
    $b = New-Object System.Drawing.SolidBrush($color)
    $g.DrawString($text, $font, $b, [float]$x, [float]$y)
    $b.Dispose()
}
function Card($g, $x, $y, $w, $h) {
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border, 1)) $x $y $w $h 8
}
function Badge($g, $text, $bg, $fg, $x, $y, $w) {
    RoundRect $g (New-Object System.Drawing.SolidBrush($bg)) $null $x $y $w 18 4
    Txt $g $text $fTiny $fg ($x + 6) ($y + 3)
}

function New-Canvas {
    $bmp = New-Object System.Drawing.Bitmap($W, $H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $g.Clear($WindowBg)
    return @($bmp, $g)
}

function Draw-Chrome($g) {
    # title bar
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Rail)), 0, 0, $W, 36)
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 0, 35, $W, 35)
    Txt $g "Lodestone" $fTitle $Ink 16 9
    Txt $g "启动" $fSmall $Ink2 92 11
    Txt $g ([char]0x2014) $fBody $Ink2 ($W - 92) 8
    Txt $g ([char]0x2715) $fBody $Ink2 ($W - 46) 8

    # nav rail
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Rail)), 0, 36, 60, ($H - 36))
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 59, 36, 59, $H)
    $y = 56
    foreach ($it in @("启动","下载","更多","设置")) {
        $on = ($it -eq "启动")
        if ($on) {
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($AccentPale)), 0, $y, 60, 46)
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($Accent)), 0, $y, 3, 46)
            Txt $g $it $fBody $Ink 18 ($y + 14)
        } else { Txt $g $it $fBody $Ink2 18 ($y + 14) }
        $y += 52
    }

    # version drawer (216 wide, starts at x=60)
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Card)), 60, 36, 216, ($H - 36))
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 275, 36, 275, $H)
    Txt $g "LODESTONE" $fTitle $Ink 76 52
    Txt $g "3 个版本" $fTiny $Ink2 76 70
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 76 88 52 24 6
    Txt $g "刷新" $fTiny $Ink 86 93
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 134 88 64 24 6
    Txt $g "打开目录" $fTiny $Ink 142 93
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 76 116 66 24 6
    Txt $g "新建实例" $fTiny $Ink 82 121
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 148 116 50 24 6
    Txt $g "重命名" $fTiny $Ink3 154 121
    RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) 76 148 184 28 6
    Txt $g "搜索版本…" $fTiny $Ink3 86 156

    $cards = @(
        @{n="1.20.1"; b="Forge"; bc=$BadgeForge; bf=$BadgeForgeInk; on=$true},
        @{n="1.21.1"; b="Fabric"; bc=$BadgeFabric; bf=$BadgeFabricInk; on=$false},
        @{n="1.12.2"; b="原版"; bc=$BadgeVanilla; bf=$BadgeVanillaInk; on=$false}
    )
    $y = 186
    foreach ($c in $cards) {
        if ($c.on) {
            RoundRect $g (New-Object System.Drawing.SolidBrush($AccentPale)) (New-Object System.Drawing.Pen($Accent,1)) 76 $y 184 52 6
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($Accent)), 76, $y + 6, 3, 40)
        } else {
            RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 76 $y 184 52 6
        }
        Txt $g $c.n $fBody $Ink 90 ($y + 9)
        Badge $g $c.b $c.bc $c.bf 90 ($y + 28) 46
        $y += 58
    }
}

function Draw-LaunchCard($g, [bool]$running) {
    # centre card, mirrors the real Grid rows
    $cx = 288; $cy = 48; $cw = 548
    $ch = if ($running) { 400 } else { 372 }
    Card $g $cx $cy $cw $ch

    Txt $g "当前版本" $fTiny $Ink2 ($cx + 20) ($cy + 18)
    Txt $g "1.20.1-forge" $fBig $Ink ($cx + 20) ($cy + 34)
    Badge $g "Forge" $BadgeForge $BadgeForgeInk ($cx + 236) ($cy + 42) 52

    # big launch button
    RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($cx + 20) ($cy + 84) ($cw - 40) 48 6
    Txt $g "启动游戏" $fBtn $OnAccent ($cx + 20 + 210) ($cy + 96)

    # summary strip
    $sy = $cy + 146
    RoundRect $g (New-Object System.Drawing.SolidBrush($CardAlt)) $null ($cx + 20) $sy ($cw - 40) 84 8
    Txt $g "最大内存" $fTiny $Ink2 ($cx + 34) ($sy + 12)
    Txt $g "4096 MB（本实例）" $fTiny $Ink ($cx + 320) ($sy + 12)
    Txt $g "窗口尺寸" $fTiny $Ink2 ($cx + 34) ($sy + 36)
    Txt $g "1280 × 720" $fTiny $Ink ($cx + 320) ($sy + 36)
    Txt $g "加载器" $fTiny $Ink2 ($cx + 34) ($sy + 60)
    Txt $g "Forge" $fTiny $Ink ($cx + 320) ($sy + 60)

    if ($running) {
        # PanelRunning: Visible only while a game runs
        RoundRect $g (New-Object System.Drawing.SolidBrush($Danger)) $null ($cx + 20) ($sy + 100) 96 32 6
        Txt $g "结束游戏" $fSmall $OnAccent ($cx + 34) ($sy + 109)
        Txt $g "已运行 03:42" $fSmall $Ink2 ($cx + 128) ($sy + 110)
    }
    return $ch
}

# =====================================================================
# A) launch page, idle (what the user sees on open)
# =====================================================================
$r = New-Canvas; $bmp = $r[0]; $g = $r[1]
Draw-Chrome $g
$ch = Draw-LaunchCard $g $false

# quick entry cards (right column)
$qx = 848; $qw = 216
Card $g $qx 48 $qw 82
Txt $g "版本设置" $fBody $Ink ($qx + 16) 66
Txt $g "模组管理 · 内存 · 窗口" $fTiny $Ink2 ($qx + 16) 90
Card $g $qx 140 $qw 82
Txt $g "账号管理" $fBody $Ink ($qx + 16) 158
Txt $g "离线 · Player" $fTiny $Ink2 ($qx + 16) 182
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) $qx 232 96 32 6
Txt $g "打开目录" $fTiny $Ink ($qx + 10) 241
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($qx + 104) 232 72 32 6
Txt $g "刷新" $fTiny $Ink ($qx + 126) 241

# java row: only the auto-selected runtime label now, no checkbox
$jy = 48 + $ch + 12
Txt $g "自动选择 Java 21" $fTiny $Ink2 288 $jy
Txt $g "（自动下载开关在「设置 → 启动设置」）" $fTiny $Ink3 400 $jy

# collapsible log
Txt $g ([char]0x25B8) $fTiny $Ink2 288 ($jy + 26)
Txt $g "运行日志" $fTiny $Ink2 302 ($jy + 26)
RoundRect $g (New-Object System.Drawing.SolidBrush($LogBg)) (New-Object System.Drawing.Pen($Border,1)) 288 ($jy + 44) 776 110 6
$log = @(
    "[12:04:01] 正在扫描已安装版本…",
    "[12:04:02] 找到 3 个实例",
    "[12:04:05] Java 21.0.5 · 4096 MB · 1280×720"
)
$ly = $jy + 54
foreach ($l in $log) { Txt $g $l $fMono $LogInk 300 $ly; $ly += 17 }

$p1 = Join-Path $OutDir "01-launch-light.png"
$bmp.Save($p1, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# B) launch page, game running (结束游戏 appears with the elapsed timer)
# =====================================================================
$r = New-Canvas; $bmp = $r[0]; $g = $r[1]
Draw-Chrome $g
$ch2 = Draw-LaunchCard $g $true

$qx = 848; $qw = 216
Card $g $qx 48 $qw 82
Txt $g "版本设置" $fBody $Ink ($qx + 16) 66
Txt $g "模组管理 · 内存 · 窗口" $fTiny $Ink2 ($qx + 16) 90
Card $g $qx 140 $qw 82
Txt $g "账号管理" $fBody $Ink ($qx + 16) 158
Txt $g "离线 · Player" $fTiny $Ink2 ($qx + 16) 182
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) $qx 232 96 32 6
Txt $g "打开目录" $fTiny $Ink ($qx + 10) 241
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($qx + 104) 232 72 32 6
Txt $g "刷新" $fTiny $Ink ($qx + 126) 241

$p2 = Join-Path $OutDir "13-launch-running.png"
$bmp.Save($p2, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

"SAVED:"
"  01-launch-light.png  " + (Get-Item $p1).Length + " B"
"  13-launch-running.png  " + (Get-Item $p2).Length + " B"
