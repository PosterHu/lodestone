Add-Type -AssemblyName System.Drawing

# Mockup renderer: GDI+ can paint here even though the WPF pipeline cannot.
# Every colour and metric below is copied from src/UI/Theme/Light.xaml and
# MainWindow.xaml so the picture matches the real XAML values.
$OutDir = "C:\Users\Administrator\Desktop\Deepseek Harness工作区\_ui-mockups"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function C([string]$hex) {
    $h = $hex.TrimStart('#')
    return [System.Drawing.Color]::FromArgb(255,
        [Convert]::ToInt32($h.Substring(0,2),16),
        [Convert]::ToInt32($h.Substring(2,2),16),
        [Convert]::ToInt32($h.Substring(4,2),16))
}
$WindowBg = C '#F0F2F5'; $Card = C '#FFFFFF'; $CardAlt = C '#F7F8FA'
$Rail = C '#E8EBEF'; $NavBg = C '#E4E7EB'; $Border = C '#E3E6EA'
$Accent = C '#0FBFA8'; $AccentPale = C '#E2F7F3'; $OnAccent = C '#FFFFFF'
$Ink = C '#2C2F33'; $Ink2 = C '#7A828C'; $Ink3 = C '#9AA1A9'
$Danger = C '#E5484D'; $InputBg = C '#FFFFFF'; $InputBorder = C '#D9DEE4'
$LogBg = C '#F7F8FA'; $LogInk = C '#5A626B'; $Scroll = C '#B8BEC6'
$BadgeForge = C '#FDE9D6'; $BadgeForgeInk = C '#A85A00'
$BadgeFabric = C '#E6EAFA'; $BadgeFabricInk = C '#3949A8'
$BadgeVanilla = C '#E8EAED'; $BadgeVanillaInk = C '#5F666F'
$BadgeNeo = C '#FFE0E0'; $BadgeNeoInk = C '#B02A2A'

$W = 1100; $H = 720
$fTitle = New-Object System.Drawing.Font("Microsoft YaHei UI", 9.5, [System.Drawing.FontStyle]::Bold)
$fBody  = New-Object System.Drawing.Font("Microsoft YaHei UI", 8.5)
$fSmall = New-Object System.Drawing.Font("Microsoft YaHei UI", 7.5)
$fBig   = New-Object System.Drawing.Font("Microsoft YaHei UI", 15, [System.Drawing.FontStyle]::Bold)
$fBtn   = New-Object System.Drawing.Font("Microsoft YaHei UI", 10.5, [System.Drawing.FontStyle]::Bold)
$fMono  = New-Object System.Drawing.Font("Consolas", 7.5)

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
    Txt $g $text $fSmall $fg ($x + 6) ($y + 2)
}

function New-Canvas($title) {
    $bmp = New-Object System.Drawing.Bitmap($W, $H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $g.Clear($WindowBg)
    return @($bmp, $g)
}

# ---------- shared chrome: title bar + rail ----------
function Draw-Chrome($g, $activeNav) {
    # self-drawn title bar, 36px
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Rail)), 0, 0, $W, 36)
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 0, 35, $W, 35)
    Txt $g "Lodestone" $fTitle $Ink 16 9
    Txt $g $activeNav $fSmall $Ink2 92 11
    # min / close glyphs
    Txt $g ([char]0x2014) $fBody $Ink2 ($W - 92) 8
    Txt $g ([char]0x2715) $fBody $Ink2 ($W - 46) 8

    # left rail, 60px
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Rail)), 0, 36, 60, ($H - 36))
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 59, 36, 59, $H)
    $items = @("启动", "下载", "更多", "设置")
    $y = 56
    foreach ($it in $items) {
        $isOn = ($it -eq $activeNav)
        if ($isOn) {
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($AccentPale)), 0, $y, 60, 46)
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($Accent)), 0, $y, 3, 46)
            Txt $g $it $fBody $Ink 18 ($y + 14)
        } else {
            Txt $g $it $fBody $Ink2 18 ($y + 14)
        }
        $y += 52
    }
}

# =====================================================================
# 1) LAUNCH PAGE
# =====================================================================
$r = New-Canvas "launch"; $bmp = $r[0]; $g = $r[1]
Draw-Chrome $g "启动"

# version drawer 216px
$g.FillRectangle((New-Object System.Drawing.SolidBrush($Card)), 60, 36, 216, ($H - 36))
$g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 275, 36, 275, $H)
Txt $g "LODESTONE" $fTitle $Ink 76 52
Txt $g "3 个版本" $fSmall $Ink2 76 70
# buttons row
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 76 88 52 24 6
Txt $g "刷新" $fSmall $Ink 86 92
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 134 88 64 24 6
Txt $g "打开目录" $fSmall $Ink 142 92
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 76 116 66 24 6
Txt $g "新建实例" $fSmall $Ink 82 120
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) 148 116 50 24 6
Txt $g "重命名" $fSmall $Ink3 154 120
# search box
RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) 76 148 184 28 6
Txt $g "搜索版本…" $fSmall $Ink3 86 154
# version cards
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
    Txt $g $c.n $fBody $Ink 90 ($y + 8)
    Badge $g $c.b $c.bc $c.bf 90 ($y + 27) 46
    $y += 58
}

# centre card
$cx = 288; $cy = 48; $cw = 520; $ch = 360
Card $g $cx $cy $cw $ch
Txt $g "当前版本" $fSmall $Ink2 ($cx + 20) ($cy + 18)
Txt $g "1.20.1-forge" $fBig $Ink ($cx + 20) ($cy + 36)
Badge $g "Forge" $BadgeForge $BadgeForgeInk ($cx + 200) ($cy + 42) 52
Txt $g "版本 1.20.1 · Forge 49.2.13" $fSmall $Ink2 ($cx + 20) ($cy + 70)

# big launch button 48px, full width
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($cx + 20) ($cy + 96) ($cw - 40) 48 6
Txt $g "启动游戏" $fBtn $OnAccent ($cx + 20 + 200) ($cy + 108)

# summary strip
RoundRect $g (New-Object System.Drawing.SolidBrush($CardAlt)) $null ($cx + 20) ($cy + 160) ($cw - 40) 92 8
Txt $g "最大内存" $fSmall $Ink2 ($cx + 34) ($cy + 174)
Txt $g "4096 MB（本实例）" $fSmall $Ink ($cx + 330) ($cy + 174)
Txt $g "窗口尺寸" $fSmall $Ink2 ($cx + 34) ($cy + 200)
Txt $g "1280 × 720" $fSmall $Ink ($cx + 330) ($cy + 200)
Txt $g "加载器" $fSmall $Ink2 ($cx + 34) ($cy + 226)
Txt $g "Forge" $fSmall $Ink ($cx + 330) ($cy + 226)

# stop button
RoundRect $g (New-Object System.Drawing.SolidBrush($Danger)) $null ($cx + 20) ($cy + 264) 96 32 6
Txt $g "结束游戏" $fSmall $OnAccent ($cx + 36) ($cy + 272)

# quick entry cards (right column 216)
$qx = 824; $qw = 216
Card $g $qx 48 $qw 82
Txt $g "版本设置" $fBody $Ink ($qx + 16) 64
Txt $g "模组管理 · 内存 · 窗口" $fSmall $Ink2 ($qx + 16) 88
Card $g $qx 140 $qw 82
Txt $g "账号管理" $fBody $Ink ($qx + 16) 156
Txt $g "离线 · Player" $fSmall $Ink2 ($qx + 16) 180
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) $qx 232 96 32 6
Txt $g "打开目录" $fSmall $Ink ($qx + 10) 239
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($qx + 104) 232 72 32 6
Txt $g "刷新" $fSmall $Ink ($qx + 124) 239

# java row + collapsible log
Txt $g "自动选择 Java 21" $fSmall $Ink2 ($cx + 2) ($cy + $ch + 12)
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($cx + 150) ($cy + $ch + 10) 14 14 3
Txt $g "缺少 Java 时自动下载" $fSmall $Ink2 ($cx + 172) ($cy + $ch + 11)

Txt $g "▸ 运行日志" $fSmall $Ink2 ($cx + 2) ($cy + $ch + 42)
RoundRect $g (New-Object System.Drawing.SolidBrush($LogBg)) (New-Object System.Drawing.Pen($Border,1)) ($cx + 2) ($cy + $ch + 62) ($cw - 4) 120 6
Txt $g "[12:04:01] 正在扫描已安装版本…" $fMono $LogInk ($cx + 12) ($cy + $ch + 72)
Txt $g "[12:04:02] 找到 3 个实例" $fMono $LogInk ($cx + 12) ($cy + $ch + 88)
Txt $g "[12:04:05] Java 21.0.5 · 4096 MB · 1280×720" $fMono $LogInk ($cx + 12) ($cy + $ch + 104)

$p1 = Join-Path $OutDir "01-launch-light.png"; $bmp.Save($p1, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# 2) DOWNLOAD PAGE
# =====================================================================
$r = New-Canvas "download"; $bmp = $r[0]; $g = $r[1]
Draw-Chrome $g "下载"

# side category rail (132px per PclSideTabControl)
$sx = 76; $sw = 132
RoundRect $g (New-Object System.Drawing.SolidBrush($Rail)) $null $sx 48 $sw 300 8
$cats = @("原版", "模组", "整合包", "加载器")
$y = 56
foreach ($c in $cats) {
    $on = ($c -eq "原版")
    if ($on) {
        RoundRect $g (New-Object System.Drawing.SolidBrush($AccentPale)) $null ($sx + 6) $y ($sw - 12) 38 6
        $g.FillRectangle((New-Object System.Drawing.SolidBrush($Accent)), ($sx + 6), ($y + 8), 3, 22)
    }
    $txtColor = $Ink2
    if ($on) { $txtColor = $Ink }
    Txt $g $c $fBody $txtColor ($sx + 26) ($y + 11)
    $y += 44
}

# right content
$dx = 224; $dw = 816
Card $g $dx 48 $dw 88
Txt $g "安装一个纯原版版本（不带任何加载器）。" $fSmall $Ink2 ($dx + 16) 60
RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) ($dx + 16) 84 240 32 6
Txt $g "1.21.1" $fBody $Ink ($dx + 26) 91
Txt $g "▼" $fSmall $Ink2 ($dx + 232) 93
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($dx + 266) 84 110 32 6
Txt $g "安装此版本" $fSmall $OnAccent ($dx + 288) 91

# version card grid
$vy = 148; $vx = $dx; $cw2 = 190; $i = 0
$vers = @(
    @{n="1.21.1"; t="release"; d="2024-08-08"; inst=$true},
    @{n="1.21";   t="release"; d="2024-06-13"; inst=$false},
    @{n="1.20.6"; t="release"; d="2024-04-29"; inst=$false},
    @{n="1.20.1"; t="release"; d="2023-06-12"; inst=$true},
    @{n="1.19.4"; t="release"; d="2023-03-14"; inst=$false},
    @{n="1.18.2"; t="release"; d="2022-02-28"; inst=$false}
)
foreach ($v in $vers) {
    $px = $vx + ($i % 4) * ($cw2 + 8)
    $py = $vy + [Math]::Floor($i / 4) * 94
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) $px $py $cw2 86 8
    Txt $g $v.n $fBody $Ink ($px + 12) ($py + 10)
    Badge $g $v.t $BadgeVanilla $BadgeVanillaInk ($px + 128) ($py + 10) 52
    Txt $g $v.d $fSmall $Ink3 ($px + 12) ($py + 34)
    if ($v.inst) { Txt $g "已安装" $fSmall $Accent ($px + 12) ($py + 60) }
    RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($px + 128) ($py + 54) 50 24 6
    Txt $g "安装" $fSmall $OnAccent ($px + 142) ($py + 58)
    $i++
}

# download log strip
RoundRect $g (New-Object System.Drawing.SolidBrush($LogBg)) (New-Object System.Drawing.Pen($Border,1)) $dx 560 $dw 120 6
Txt $g "[下载] 正在获取版本清单…" $fMono $LogInk ($dx + 12) 572
Txt $g "[下载] Mojang → BMCLAPI 镜像回退就绪" $fMono $LogInk ($dx + 12) 590
Txt $g "[就绪] SHA-1 校验已启用" $fMono $LogInk ($dx + 12) 608

$p2 = Join-Path $OutDir "02-download-light.png"; $bmp.Save($p2, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# 3) MORE PAGE
# =====================================================================
$r = New-Canvas "more"; $bmp = $r[0]; $g = $r[1]
Draw-Chrome $g "更多"

$mx = 76; $mw = 964
$entries = @(
    @{t="整合包导入"; s="mrpack / CurseForge / MultiMC"},
    @{t="整合包导出"; s="导出当前实例为 mrpack"},
    @{t="Mod 搜索"; s="Modrinth 模组搜索与安装"},
    @{t="关于"; s="版本与配置文件位置"},
    @{t="崩溃日志分析"; s="分析 latest.log 并归因到模组"}
)
$ew = [Math]::Floor(($mw - 32) / 5)
$i = 0
foreach ($e in $entries) {
    $ex = $mx + $i * ($ew + 8)
    Card $g $ex 48 $ew 76
    Txt $g $e.t $fBody $Ink ($ex + 12) 62
    Txt $g $e.s $fSmall $Ink2 ($ex + 12) 84
    $i++
}

# tab strip (日志 / 账户)
RoundRect $g (New-Object System.Drawing.SolidBrush($AccentPale)) $null $mx 140 64 32 6
Txt $g "日志" $fSmall $Ink ($mx + 18) 148
Txt $g "账户" $fSmall $Ink2 ($mx + 84) 148

# log pane
RoundRect $g (New-Object System.Drawing.SolidBrush($LogBg)) (New-Object System.Drawing.Pen($Border,1)) $mx 184 $mw 460 8
$lines = @(
    "[12:04:01] [扫描] 找到 3 个实例",
    "[12:04:02] [Java] 检测到 runtime\jdk-21.0.5",
    "[12:04:05] [启动] 构建命令行 1.20.1-forge",
    "[12:04:06] [启动] 最大内存 4096 MB · 窗口 1280×720",
    "[12:04:07] [游戏] 进程已启动 pid=4820",
    "[12:04:09] [日志] 正在写入 options.txt（简体中文）",
    "[12:04:11] [游戏] OpenGL 4.6 · 已进入主菜单",
    "[12:04:12] [就绪] 运行中"
)
$ly = 196
foreach ($l in $lines) { Txt $g $l $fMono $LogInk ($mx + 14) $ly; $ly += 20 }

$p3 = Join-Path $OutDir "03-more-light.png"; $bmp.Save($p3, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# 4) SETTINGS PAGE (dark variant, proves the theme swap)
# =====================================================================
$DarkBg = C '#1B1D21'; $DCard = C '#24272C'; $DCardAlt = C '#2B2F35'
$DRail = C '#17191C'; $DBorder = C '#343940'
$DInk = C '#EFF1F3'; $DInk2 = C '#A4ABB4'; $DInk3 = C '#767D86'
$DAccentPale = C '#183B37'; $DAccent = C '#0FBFA8'

$r = New-Canvas "settings"; $bmp = $r[0]; $g = $r[1]
$g.Clear($DarkBg)
$g.FillRectangle((New-Object System.Drawing.SolidBrush($DRail)), 0, 0, $W, 36)
$g.DrawLine((New-Object System.Drawing.Pen($DBorder,1)), 0, 35, $W, 35)
Txt $g "Lodestone" $fTitle $DInk 16 9
Txt $g "设置" $fSmall $DInk2 92 11
Txt $g ([char]0x2014) $fBody $DInk2 ($W - 92) 8
Txt $g ([char]0x2715) $fBody $DInk2 ($W - 46) 8
$g.FillRectangle((New-Object System.Drawing.SolidBrush($DRail)), 0, 36, 60, ($H - 36))
$g.DrawLine((New-Object System.Drawing.Pen($DBorder,1)), 59, 36, 59, $H)
$y = 56
foreach ($it in @("启动","下载","更多","设置")) {
    $on = ($it -eq "设置")
    if ($on) {
        $g.FillRectangle((New-Object System.Drawing.SolidBrush($DAccentPale)), 0, $y, 60, 46)
        $g.FillRectangle((New-Object System.Drawing.SolidBrush($DAccent)), 0, $y, 3, 46)
        Txt $g $it $fBody $DInk 18 ($y + 14)
    } else { Txt $g $it $fBody $DInk2 18 ($y + 14) }
    $y += 52
}
# settings category column
$sx = 76; $sw = 132
$cats = @("启动", "目录与身份", "关于")
$y = 56
foreach ($c in $cats) {
    $on = ($c -eq "关于")
    if ($on) {
        RoundRect $g (New-Object System.Drawing.SolidBrush($DAccentPale)) $null $sx $y $sw 36 6
        Txt $g $c $fBody $DInk ($sx + 14) ($y + 9)
    } else { Txt $g $c $fBody $DInk2 ($sx + 14) ($y + 9) }
    $y += 42
}
# about pane with theme switch
$dx = 224; $dw = 816
RoundRect $g (New-Object System.Drawing.SolidBrush($DCard)) (New-Object System.Drawing.Pen($DBorder,1)) $dx 48 $dw 110 8
Txt $g "外观主题" $fSmall $DInk2 ($dx + 16) 62
RoundRect $g (New-Object System.Drawing.SolidBrush($DCardAlt)) (New-Object System.Drawing.Pen($DBorder,1)) ($dx + 16) 84 180 32 6
Txt $g "深色" $fBody $DInk ($dx + 26) 91
Txt $g "▼" $fSmall $DInk2 ($dx + 172) 93
Txt $g "切换后立即生效，并保存到配置文件。" $fSmall $DInk3 ($dx + 16) 126

RoundRect $g (New-Object System.Drawing.SolidBrush($DCard)) (New-Object System.Drawing.Pen($DBorder,1)) $dx 170 $dw 150 8
Txt $g "LODESTONE" $fBody $DInk ($dx + 16) 184
Txt $g "版本 1.0.0.0" $fSmall $DInk2 ($dx + 16) 206
$g.DrawLine((New-Object System.Drawing.Pen($DBorder,1)), ($dx + 16), 226, ($dx + $dw - 16), 226)
Txt $g "配置文件" $fSmall $DInk2 ($dx + 16) 236
Txt $g "%APPDATA%\Lodestone\config.json" $fSmall $DInk ($dx + 16) 254
Txt $g "设置保存在这里，不写入游戏目录。" $fSmall $DInk3 ($dx + 16) 274

$p4 = Join-Path $OutDir "04-settings-dark.png"; $bmp.Save($p4, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

"SAVED:"
Get-ChildItem $OutDir -Filter *.png | ForEach-Object { "  $($_.Name)  $($_.Length) B" }
