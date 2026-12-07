Add-Type -AssemblyName System.Drawing

# Round-3 mockups. GDI+ again, because this host's WPF pipeline renders to a
# transparent bitmap. Colours come from src/UI/Theme/Light.xaml.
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
$Danger = C '#E5484D'; $DangerPale = C '#FDECEC'
$LogBg = C '#F7F8FA'; $LogInk = C '#5A626B'

$W = 1180; $H = 780
$fTitle = New-Object System.Drawing.Font("Microsoft YaHei UI", 9.5, [System.Drawing.FontStyle]::Bold)
$fBody  = New-Object System.Drawing.Font("Microsoft YaHei UI", 8.5)
$fSmall = New-Object System.Drawing.Font("Microsoft YaHei UI", 7.5)
$fTiny  = New-Object System.Drawing.Font("Microsoft YaHei UI", 6.8)
$fBtn   = New-Object System.Drawing.Font("Microsoft YaHei UI", 10.5, [System.Drawing.FontStyle]::Bold)
$fMono  = New-Object System.Drawing.Font("Consolas", 7.5)
$fCode  = New-Object System.Drawing.Font("Consolas", 17, [System.Drawing.FontStyle]::Bold)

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
function Draw-Chrome($g, $activeNav) {
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Rail)), 0, 0, $W, 36)
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 0, 35, $W, 35)
    Txt $g "Lodestone" $fTitle $Ink 16 9
    Txt $g $activeNav $fSmall $Ink2 92 11
    Txt $g ([char]0x2014) $fBody $Ink2 ($W - 92) 8
    Txt $g ([char]0x2715) $fBody $Ink2 ($W - 46) 8
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($Rail)), 0, 36, 60, ($H - 36))
    $g.DrawLine((New-Object System.Drawing.Pen($Border, 1)), 59, 36, 59, $H)
    $y = 56
    foreach ($it in @("启动","下载","更多","设置")) {
        $on = ($it -eq $activeNav)
        if ($on) {
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($AccentPale)), 0, $y, 60, 46)
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($Accent)), 0, $y, 3, 46)
            Txt $g $it $fBody $Ink 18 ($y + 14)
        } else { Txt $g $it $fBody $Ink2 18 ($y + 14) }
        $y += 52
    }
}
function Draw-SideCats($g, $active) {
    $sx = 76; $sw = 132
    RoundRect $g (New-Object System.Drawing.SolidBrush($Rail)) $null $sx 48 $sw 240 8
    $y = 54
    foreach ($c in @("原版","模组","整合包","加载器")) {
        $on = ($c -eq $active)
        if ($on) {
            RoundRect $g (New-Object System.Drawing.SolidBrush($AccentPale)) $null ($sx + 6) $y ($sw - 12) 34 6
            $g.FillRectangle((New-Object System.Drawing.SolidBrush($Accent)), ($sx + 6), ($y + 7), 3, 20)
            Txt $g $c $fBody $Ink ($sx + 26) ($y + 9)
        } else { Txt $g $c $fBody $Ink2 ($sx + 26) ($y + 9) }
        $y += 40
    }
}

# =====================================================================
# 1) LOADER PANEL (task 1) — the round's headline
# =====================================================================
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
$g.Clear($WindowBg)
Draw-Chrome $g "下载"
Draw-SideCats $g "加载器"

$dx = 224; $dw = 920
Txt $g "安装加载器" $fSmall $Ink2 $dx 50
Txt $g "加载器覆盖在原版之上。若该原版还没装，会先自动装好原版。" $fTiny $Ink4 $dx 68

# version row
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) $dx 90 $dw 48 8
Txt $g "Minecraft" $fSmall $Ink2 ($dx + 14) 106
RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) ($dx + 90) 100 220 30 6
Txt $g "1.20.1" $fBody $Ink ($dx + 100) 106

# loader rows
$rows = @(
    @{n="Forge";      s="49.2.13";      sel=$true},
    @{n="NeoForge";   s="获取中……";     sel=$false},
    @{n="Fabric";     s="可以添加";      sel=$false},
    @{n="Quilt";      s="可以添加";      sel=$false},
    @{n="OptiFine";   s="没有可用版本";  sel=$false},
    @{n="LiteLoader"; s="可以添加";      sel=$false}
)
$y = 152
foreach ($r in $rows) {
    $pen = New-Object System.Drawing.Pen($Border,1)
    if ($r.sel) { $pen = New-Object System.Drawing.Pen($Accent,1) }
    RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) $pen $dx $y $dw 44 8
    Txt $g $r.n $fBody $Ink ($dx + 14) ($y + 13)
    $sc = $Ink4
    if ($r.sel) { $sc = $Accent }
    if ($r.s -eq "获取中……") { $sc = $Ink3 }
    if ($r.s -eq "没有可用版本") { $sc = $Danger }
    Txt $g $r.s $fSmall $sc ($dx + 124) ($y + 15)
    Txt $g ">" $fBody $Ink2 ($dx + $dw - 20) ($y + 12)
    $y += 52
}

# expanded picker
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) $dx ($y + 4) $dw 110 8
Txt $g "Forge 版本（12 个可用）" $fTiny $Ink2 ($dx + 14) ($y + 14)
RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) ($dx + 14) ($y + 32) 260 30 6
Txt $g "49.2.13" $fBody $Ink ($dx + 24) ($y + 38)
Txt $g "▼" $fTiny $Ink2 ($dx + 254) ($y + 40)
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($dx + 14) ($y + 72) 96 28 6
Txt $g "使用此版本" $fTiny $OnAccent ($dx + 24) ($y + 78)
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($dx + 118) ($y + 72) 84 28 6
Txt $g "清除选择" $fTiny $Ink ($dx + 128) ($y + 78)

Txt $g "已选择 Forge 49.2.13。点「开始下载」安装。" $fTiny $Ink4 $dx ($y + 124)

# main button centred
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($dx + 360) ($y + 146) 200 44 6
Txt $g "开始下载" $fBtn $OnAccent ($dx + 432) ($y + 158)

$p1 = Join-Path $OutDir "09-loader-panel.png"
$bmp.Save($p1, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# 2) LAUNCH PAGE with hidden 结束游戏 (task 5) + no auto-java switch (task 6)
# =====================================================================
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
$g.Clear($WindowBg)
Draw-Chrome $g "启动"

# idle state (button absent)
Card $g 76 48 220 120
Txt $g "当前版本" $fTiny $Ink2 90 60
Txt $g "1.20.1-forge" (New-Object System.Drawing.Font("Microsoft YaHei UI", 14, [System.Drawing.FontStyle]::Bold)) $Ink 90 78
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null 90 116 190 44 6
Txt $g "启动游戏" $fBtn $OnAccent 140 128
Txt $g "（未启动时不显示「结束游戏」）" $fTiny $Ink4 90 176

# running state (button present + timer)
Card $g 320 48 220 120
Txt $g "运行中" $fTiny $Ink2 334 60
Txt $g "1.20.1-forge" (New-Object System.Drawing.Font("Microsoft YaHei UI", 14, [System.Drawing.FontStyle]::Bold)) $Ink 334 78
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null 334 116 190 44 6
Txt $g "启动游戏" $fBtn $OnAccent 384 128
RoundRect $g (New-Object System.Drawing.SolidBrush($Danger)) $null 334 176 96 32 6
Txt $g "结束游戏" $fSmall $OnAccent 348 184
Txt $g "已运行 03:42" $fSmall $Ink2 442 186

$p2 = Join-Path $OutDir "10-launch-stop-button.png"
$bmp.Save($p2, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# 3) ACCOUNT PAGE offline rename (task 3)
# =====================================================================
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
$g.Clear($WindowBg)
Draw-Chrome $g "更多"

$dx = 76; $dw = 1060
Txt $g "账户" $fSmall $Ink2 $dx 50
Card $g $dx 68 $dw 210
Txt $g "当前账户" $fTiny $Ink2 ($dx + 16) 82
Txt $g "Steve" (New-Object System.Drawing.Font("Microsoft YaHei UI", 14, [System.Drawing.FontStyle]::Bold)) $Ink ($dx + 16) 100
Txt $g "离线 · UUID 10920508-d5d8-3eed-93d2-f193afe7d7" $fTiny $Ink4 ($dx + 16) 128

RoundRect $g (New-Object System.Drawing.SolidBrush($CardAlt)) (New-Object System.Drawing.Pen($Border,1)) ($dx + 16) 148 520 112 8
Txt $g "离线玩家名" $fTiny $Ink2 ($dx + 30) 160
RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) ($dx + 30) 178 240 30 6
Txt $g "Steve_2024" $fBody $Ink ($dx + 40) 184
RoundRect $g (New-Object System.Drawing.SolidBrush($Accent)) $null ($dx + 278) 178 76 30 6
Txt $g "保存" $fSmall $OnAccent ($dx + 300) 186
Txt $g "UUID：1092-…（随名字更新）" $fTiny $Ink3 ($dx + 30) 214
Txt $g "已改名为「Steve_2024」。旧存档按 UUID 存，不会被自动认领。" $fTiny $Ink4 ($dx + 30) 232

$p3 = Join-Path $OutDir "11-offline-rename.png"
$bmp.Save($p3, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

# =====================================================================
# 4) SETTINGS root warning (task 6 附带)
# =====================================================================
$bmp = New-Object System.Drawing.Bitmap($W, $H)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
$g.Clear($WindowBg)
Draw-Chrome $g "设置"

$dx = 76; $dw = 1060
Txt $g "游戏目录" $fSmall $Ink2 $dx 50
RoundRect $g (New-Object System.Drawing.SolidBrush($InputBg)) (New-Object System.Drawing.Pen($InputBorder,1)) $dx 68 620 30 6
Txt $g "C:\Users\18236\AppData\Roaming\.lodestone" $fBody $Ink ($dx + 10) 74
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($dx + 628) 68 76 30 6
Txt $g "浏览…" $fSmall $Ink ($dx + 644) 76

# red warning panel
RoundRect $g (New-Object System.Drawing.SolidBrush($DangerPale)) (New-Object System.Drawing.Pen($Danger,1)) $dx 106 $dw 96 6
Txt $g "无法使用游戏目录（拒绝访问）：C:\Users\18236\AppData\Roaming\.lodestone" $fSmall $Danger ($dx + 12) 118
Txt $g "怎么办：打开「设置 → 目录与身份」换一个你有写权限的目录，或直接点下面的「用推荐目录」。" $fTiny $Ink4 ($dx + 12) 140
Txt $g "常见原因：OneDrive 受控文件夹访问锁了该目录，或该目录属于别的用户。" $fTiny $Ink3 ($dx + 12) 158
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($dx + 12) 176 96 26 6
Txt $g "用推荐目录" $fTiny $Ink ($dx + 22) 181
RoundRect $g (New-Object System.Drawing.SolidBrush($Card)) (New-Object System.Drawing.Pen($Border,1)) ($dx + 116) 176 96 26 6
Txt $g "打开父目录" $fTiny $Ink ($dx + 126) 181

$p4 = Join-Path $OutDir "12-root-warning.png"
$bmp.Save($p4, [System.Drawing.Imaging.ImageFormat]::Png)
$g.Dispose(); $bmp.Dispose()

"SAVED:"
foreach ($p in @($p1,$p2,$p3,$p4)) { "  " + (Split-Path $p -Leaf) + "  " + (Get-Item $p).Length + " B" }
