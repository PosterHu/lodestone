Add-Type -AssemblyName System.Drawing

# Renders the restyled UI from the CURRENT XAML values (teal #17978F, dark title
# bar, top nav, three-column launch page). GDI+ because this host's WPF pipeline
# writes a transparent bitmap.
$OutDir = "C:\Users\Administrator\Desktop\Deepseek Harness工作区\Lodestone\_shots"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function C([string]$hex) {
    $h = $hex.TrimStart('#')
    return [System.Drawing.Color]::FromArgb(255,
        [Convert]::ToInt32($h.Substring(0,2),16),
        [Convert]::ToInt32($h.Substring(2,2),16),
        [Convert]::ToInt32($h.Substring(4,2),16))
}
$bg = C '#F5F7FA'; $card = C '#FFFFFF'; $cardAlt = C '#FAFBFC'
$ink = C '#1E293B'; $ink2 = C '#64748B'; $ink3 = C '#94A3B8'
$line = C '#E5EAF0'; $teal = C '#17978F'; $tealD = C '#0F7D76'; $tealS = C '#E7F5F3'
$white = C '#FFFFFF'; $ok = C '#16A34A'; $okS = C '#E8F7EE'
$info = C '#2563EB'; $infoS = C '#EFF6FF'
$err = C '#DC2626'; $warn = C '#F59E0B'
$forge = C '#D97706'; $forgeS = C '#FEF3E2'
$fabric = C '#2563EB'; $fabricS = C '#EFF6FF'
$titleBg = C '#1E293B'

$W = 1180; $H = 760
$fT = New-Object System.Drawing.Font("Microsoft YaHei UI", 9.5, [System.Drawing.FontStyle]::Bold)
$fBody = New-Object System.Drawing.Font("Microsoft YaHei UI", 8.5)
$fSm = New-Object System.Drawing.Font("Microsoft YaHei UI", 7.5)
$fXs = New-Object System.Drawing.Font("Microsoft YaHei UI", 6.8)
$fH1 = New-Object System.Drawing.Font("Microsoft YaHei UI", 15, [System.Drawing.FontStyle]::Bold)
$fVer = New-Object System.Drawing.Font("Microsoft YaHei UI", 17, [System.Drawing.FontStyle]::Bold)
$fBtn = New-Object System.Drawing.Font("Microsoft YaHei UI", 10.5, [System.Drawing.FontStyle]::Bold)
$fMono = New-Object System.Drawing.Font("Consolas", 7.2)

function RR($g,$b,$p,$x,$y,$w,$h,$r){
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r*2
    $path.AddArc($x,$y,$d,$d,180,90); $path.AddArc($x+$w-$d,$y,$d,$d,270,90)
    $path.AddArc($x+$w-$d,$y+$h-$d,$d,$d,0,90); $path.AddArc($x,$y+$h-$d,$d,$d,90,90)
    $path.CloseFigure()
    if($b){$g.FillPath($b,$path)}; if($p){$g.DrawPath($p,$path)}
    $path.Dispose()
}
function T($g,$txt,$font,$col,$x,$y){
    $b = New-Object System.Drawing.SolidBrush($col)
    $g.DrawString($txt,$font,$b,[float]$x,[float]$y); $b.Dispose()
}
function Card($g,$x,$y,$w,$h){
    RR $g (New-Object System.Drawing.SolidBrush($card)) (New-Object System.Drawing.Pen($line,1)) $x $y $w $h 10
}
function Tag($g,$txt,$bgs,$fgs,$x,$y){
    $w = 8 + ($txt.Length * 6)
    RR $g (New-Object System.Drawing.SolidBrush($bgs)) $null $x $y $w 16 4
    T $g $txt $fXs $fgs ($x+5) ($y+2)
}
function New-Canvas {
    $bmp = New-Object System.Drawing.Bitmap($W,$H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $g.Clear($bg)
    @($bmp,$g)
}
function Chrome($g,$active){
    # dark title bar with traffic dots
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($titleBg)),0,0,$W,40)
    $dotColors = @((C '#EF4444'),(C '#F59E0B'),(C '#22C55E'))
    for($i=0;$i -lt 3;$i++){
        $g.FillEllipse((New-Object System.Drawing.SolidBrush($dotColors[$i])), 14+($i*16), 15, 10, 10)
    }
    T $g "LODESTONE" $fT (C '#FFFFFF') 74 13
    T $g ([char]0x2500) $fSm (C '#94A3B8') ($W-130) 12
    T $g ([char]0x25A2) $fSm (C '#94A3B8') ($W-88) 12
    T $g ([char]0x2715) $fSm (C '#94A3B8') ($W-46) 12

    # top nav
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,40,$W,48)
    $g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,87,$W,87)
    $x = 26
    foreach($n in @("启动","下载","更多","设置")){
        $on = ($n -eq $active)
        $col = $ink2
        if ($on) { $col = $teal }
        T $g $n $fBody $col $x 56
        if($on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),$x,84,26,2) }
        $x += 62
    }
    # status pill + cmd hint
    $pillW = 250
    RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) $null ($W-$pillW-120) 52 $pillW 24 12
    $g.FillEllipse((New-Object System.Drawing.SolidBrush($ink3)), ($W-$pillW-108), 62, 7, 7)
    T $g "1.20.1-forge · 空闲" $fXs $ink2 ($W-$pillW-96) 58
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) ($W-110) 54 92 20 5
    T $g "Ctrl+K" $fXs $ink2 ($W-96) 57
}

# ============ 1. LAUNCH ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g "启动"
$top = 104
T $g "首页 / 启动" $fXs $ink3 24 ($top-8)
T $g "启动游戏" $fH1 $ink 24 ($top+8)
T $g "选已安装版本 → 启动，运行状态实时可见" $fSm $ink2 24 ($top+36)

$colY = $top + 62
# left column 220
Card $g 24 $colY 220 320
T $g "已安装版本" $fSm $ink2 38 ($colY+12)
T $g "3 个" $fSm $ink2 196 ($colY+12)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),24,($colY+34),244,($colY+34))
$inst = @(@{n="1.20.1-forge";s="Forge 49.2.13 · 4096 MB";t="Forge";on=$true},
          @{n="1.21.1-fabric";s="Fabric 0.16.10 · 6144 MB";t="Fabric";on=$false},
          @{n="1.12.2-原版";s="原版 · 2048 MB";t="原版";on=$false})
$iy = $colY + 46
foreach($it in $inst){
    $pen = New-Object System.Drawing.Pen($line,1)
    $brush = New-Object System.Drawing.SolidBrush($white)
    if($it.on){ $pen = New-Object System.Drawing.Pen($teal,1); $brush = New-Object System.Drawing.SolidBrush($tealS) }
    RR $g $brush $pen 36 $iy 196 48 8
    T $g $it.n $fBody $ink 46 ($iy+7)
    T $g $it.s $fXs $ink2 46 ($iy+27)
    if($it.on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),36,$iy+6,3,36) }
    $iy += 56
}
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 36 ($colY+222) 196 28 8
$g.DrawPath((New-Object System.Drawing.Pen($line,1)),(New-Object System.Drawing.Drawing2D.GraphicsPath))
T $g "+ 新建实例" $fXs $ink2 92 ($colY+230)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 36 ($colY+258) 94 26 6
T $g "重命名" $fXs $ink3 58 ($colY+264)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 138 ($colY+258) 94 26 6
T $g "删除" $fXs $ink3 176 ($colY+264)

# centre column
$cx = 258; $cw = 660
Card $g $cx $colY $cw 320
T $g "当前版本" $fSm $ink2 ($cx+18) ($colY+14)
T $g "1.20.1-forge" $fVer $ink ($cx+18) ($colY+30)
Tag $g "Forge" $forgeS $forge ($cx+210) ($colY+36)
T $g "版本 1.20.1 · Forge 49.2.13 · 4096 MB" $fXs $ink2 ($cx+18) ($colY+62)
RR $g (New-Object System.Drawing.SolidBrush($teal)) $null ($cx+18) ($colY+84) ($cw-36) 44 8
T $g ([char]0x25B6) $fSm $white ($cx+280) ($colY+100)
T $g "启动游戏" $fBtn $white ($cx+296) ($colY+94)

# resource panel
RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) (New-Object System.Drawing.Pen($line,1)) ($cx+18) ($colY+142) ($cw-36) 96 9
T $g "内存占用" $fXs $ink2 ($cx+32) ($colY+154)
T $g "0.4 / 4.0 GB" $fXs $ink ($cx+540) ($colY+154)
$g.FillRectangle((New-Object System.Drawing.SolidBrush((C '#E7F5F3'))),($cx+32),($colY+174),($cw-64),34)
$pts = @()
for($i=0;$i -le 20;$i++){ $pts += (New-Object System.Drawing.Point(($cx+32+$i*(($cw-64)/20)), ($colY+174+28-[Math]::Abs([Math]::Sin($i)*14))))}
$g.DrawLines((New-Object System.Drawing.Pen($teal,2)), $pts)
T $g "帧率" $fXs $ink2 ($cx+32) ($colY+216)
T $g "— FPS" $fXs $ink ($cx+560) ($colY+216)

# setrows
$srY = $colY + 250
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),$cx,($srY-6),($cx+$cw),($srY-6))
T $g ([char]0x2699) $fSm $ink2 ($cx+18) $srY
T $g "内存 / 窗口 / 加载器设置" $fSm $ink2 ($cx+38) $srY
T $g ([char]0x203A) $fSm $ink3 ($cx+$cw-24) $srY
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),$cx,($srY+28),($cx+$cw),($srY+28))
T $g "@" $fSm $ink2 ($cx+18) ($srY+34)
T $g "账号管理" $fSm $ink2 ($cx+38) ($srY+34)
T $g "未登录" $fXs $ink3 ($cx+$cw-90) ($srY+36)
T $g ([char]0x203A) $fSm $ink3 ($cx+$cw-24) ($srY+34)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),$cx,($srY+58),($cx+$cw),($srY+58))
T $g "自动选择 Java" $fXs $ink2 ($cx+18) ($srY+64)
T $g "Java 21" $fXs $ink ($cx+96) ($srY+64)

# right column 200
$rx = 932
Card $g $rx $colY 200 200
T $g "快捷入口" $fSm $ink2 ($rx+12) ($colY+12)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),$rx,($colY+34),($rx+200),($colY+34))
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) ($rx+12) ($colY+46) 176 30 7
T $g "[]" $fSm $ink2 ($rx+24) ($colY+53)
T $g "打开目录" $fXs $ink2 ($rx+44) ($colY+54)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) ($rx+12) ($colY+82) 176 30 7
T $g "刷新实例" $fXs $ink2 ($rx+24) ($colY+90)
T $g "快捷键：" $fXs $ink3 ($rx+12) ($colY+124)
T $g "Ctrl+K 命令面板" $fXs $ink3 ($rx+12) ($colY+140)
T $g "Esc 关闭浮层" $fXs $ink3 ($rx+12) ($colY+156)

# log expander
$lgY = $colY + 336
T $g ([char]0x25B8) $fXs $ink2 24 $lgY
T $g "运行日志" $fXs $ink2 40 $lgY

$p1 = Join-Path $OutDir "14-launch-prototype.png"
$bmp.Save($p1,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

# ============ 2. DOWNLOAD / LOADER ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g "下载"
# subnav
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,88,$W,44)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,131,$W,131)
$x = 26
foreach($n in @("加载器","原版","模组","整合包")){
    $on = ($n -eq "加载器")
    $navCol = $ink2
    if ($on) { $navCol = $teal }
    T $g $n $fSm $navCol $x 104
    if($on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),$x,128,36,2) }
    $x += 70
}
$top = 148
T $g "下载 / 加载器" $fXs $ink3 24 $top
T $g "安装加载器" $fH1 $ink 24 ($top+16)
T $g "加载器建立在已安装的原版之上" $fSm $ink2 24 ($top+44)
T $g "Minecraft" $fSm $ink2 940 ($top+20)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 1010 ($top+12) 120 30 6
T $g "1.20.1" $fBody $ink 1022 ($top+19)

$loaders = @(@{n="Forge";ic="F";st="已安装 49.2.13";sig="ok";on=$true},
            @{n="Fabric";ic="Fa";st="可以安装";sig="off";on=$false},
            @{n="NeoForge";ic="N";st="获取中…";sig="info";on=$false},
            @{n="OptiFine";ic="O";st="没有可用版本";sig="err";on=$false},
            @{n="Quilt";ic="Q";st="可以安装";sig="off";on=$false},
            @{n="LiteLoader";ic="L";st="可以安装";sig="off";on=$false})
$ly = $top + 72
foreach($l in $loaders){
    $pen = New-Object System.Drawing.Pen($line,1); $brush = New-Object System.Drawing.SolidBrush($white)
    if($l.on){ $pen = New-Object System.Drawing.Pen($teal,1); $brush = New-Object System.Drawing.SolidBrush($tealS) }
    RR $g $brush $pen 24 $ly 1068 52 9
    RR $g (New-Object System.Drawing.SolidBrush((C '#F1F5F9'))) $null 38 ($ly+9) 34 34 8
        $iconX = 44
    if ($l.ic.Length -le 1) { $iconX = 52 }
    T $g $l.ic $fXs $ink2 $iconX ($ly+19)
    T $g $l.n $fBody $ink 86 ($ly+10)
    $stCol = $ink2
    if ($l.sig -eq "ok") { $stCol = $ok }
    if ($l.sig -eq "err") { $stCol = $err }
    T $g $l.st $fXs $stCol 86 ($ly+30)
    $bx = 950
    $hs = @(5,8,11)
    $barCol = $ink3
    $barLit = 0
    $sigTxt = "可添加"
    if ($l.sig -eq "ok") { $barCol = $ok; $barLit = 3; $sigTxt = "就绪" }
    if ($l.sig -eq "info") { $barCol = $info; $barLit = 2; $sigTxt = "获取中" }
    if ($l.sig -eq "err") { $barCol = $err; $barLit = 1; $sigTxt = "失败" }
    for ($bi = 0; $bi -lt 3; $bi++) {
        $bh = $hs[$bi]
        $fill = $ink3
        if ($bi -lt $barLit) { $fill = $barCol }
        $g.FillRectangle((New-Object System.Drawing.SolidBrush($fill)), $bx + $bi * 6, ($ly + 26 - $bh), 4, $bh)
    }
    T $g $sigTxt $fXs $barCol ($bx + 22) ($ly + 18)
    T $g ([char]0x203A) $fSm $ink3 1040 ($ly+18)
    $ly += 60
}
# cfg panel
RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) (New-Object System.Drawing.Pen($line,1)) 24 ($ly+4) 1068 84 9
T $g "Forge 版本 · 12 个可用" $fXs $ink ($ly+16)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 38 ($ly+36) 180 30 6
T $g "49.2.13" $fBody $ink 50 ($ly+43)
RR $g (New-Object System.Drawing.SolidBrush($teal)) $null 228 ($ly+36) 96 30 6
T $g "使用此版本" $fXs $white 240 ($ly+45)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 332 ($ly+36) 88 30 6
T $g "清除选择" $fXs $ink2 346 ($ly+45)

# sticky bar
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,($H-64),$W,64)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,($H-64),$W,($H-64))
T $g "当前选择：Forge 49.2.13" $fSm $ink2 24 ($H-44)
RR $g (New-Object System.Drawing.SolidBrush($teal)) $null ($W-150) ($H-50) 126 38 8
T $g "开始下载" $fBtn $white ($W-124) ($H-40)

$p2 = Join-Path $OutDir "15-download-loader-prototype.png"
$bmp.Save($p2,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

# ============ 3. DOWNLOAD / VANILLA (year groups) ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g "下载"
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,88,$W,44)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,131,$W,131)
$x = 26
foreach($n in @("加载器","原版","模组","整合包")){
    $on = ($n -eq "原版")
    $navCol = $ink2
    if ($on) { $navCol = $teal }
    T $g $n $fSm $navCol $x 104
    if($on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),$x,128,28,2) }
    $x += 70
}
$top = 148
T $g "下载 / 原版" $fXs $ink3 24 $top
T $g "原版" $fH1 $ink 24 ($top+16)
T $g "共 563 个版本" $fSm $ink2 80 ($top+34)
T $g "按年份折叠，搜索快速定位" $fSm $ink2 24 ($top+44)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 880 ($top+12) 130 30 6
T $g "搜索版本号…" $fXs $ink3 892 ($top+20)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 1020 ($top+12) 72 30 6
T $g "最新优先" $fXs $ink2 1028 ($top+20)

$yy = $top + 72
$years = @(@{y="2024";n=4;open=$true},@{y="2023";n=3;open=$false},@{y="2022";n=2;open=$false})
foreach($yr in $years){
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 24 $yy 1068 34 8
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($cardAlt)),24,$yy,1068,33)
    T $g ($yr.y + " 年 · " + $yr.n + " 个版本") $fXs $ink 38 ($yy+10)
    T $g $chevCol $fSm $ink3 1066 ($yy+9)
    $yy += 40
    if($yr.open){
        $vers = @(@{v="1.21.1";d="2024-08-08";done=$true},@{v="1.21";d="2024-06-13";done=$false},
                  @{v="1.20.6";d="2024-04-23";done=$false},@{v="1.20.4";d="2024-01-09";done=$true})
        $vx = 32
        foreach($v in $vers){
            RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) $vx $yy 190 82 7
            if($v.done){ Tag $g "已安装" $okS $ok ($vx+140) ($yy+8) }
            T $g $v.v $fBody $ink ($vx+10) ($yy+8)
            Tag $g "release" (C '#F1F5F9') $ink2 ($vx+10) ($yy+30)
            T $g $v.d $fXs $ink3 ($vx+10) ($yy+50)
            if($v.done){
                RR $g (New-Object System.Drawing.SolidBrush($okS)) $null ($vx+10) ($yy+62) 52 18 4
                T $g "已安装" $fXs $ok ($vx+18) ($yy+65)
            } else {
                RR $g (New-Object System.Drawing.SolidBrush($teal)) $null ($vx+10) ($yy+62) 44 18 4
                T $g "安装" $fXs $white ($vx+20) ($yy+65)
            }
            $vx += 200
        }
        $yy += 92
    }
}
$p3 = Join-Path $OutDir "16-download-vanilla-prototype.png"
$bmp.Save($p3,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

# ============ 4. SETTINGS ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g "设置"
$top = 108
T $g "首页 / 设置" $fXs $ink3 24 ($top-8)
T $g "设置" $fH1 $ink 24 ($top+8)
T $g "分组管理，错误就地提示，不打断整页" $fSm $ink2 24 ($top+36)

function SetGroup($g,$y,$title,$h){
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 24 $y 1068 $h 9
    RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) (New-Object System.Drawing.Pen($line,1)) 24 $y 1068 34 9
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($cardAlt)),24,($y+20),1068,14)
    T $g $title $fXs $ink 38 ($y+10)
    return $y+34
}
$gy = $top + 60
$b = SetGroup $g $gy "基本 · 游戏目录" 168
T $g "游戏目录" $fXs $ink2 38 ($b+14)
RR $g (New-Object System.Drawing.SolidBrush((C '#FEF2F2'))) (New-Object System.Drawing.Pen($err,1)) 38 ($b+32) 520 30 6
T $g "C:\Users\18236\AppData\Roaming\.lodestone" $fBody $ink 50 ($b+39)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 566 ($b+32) 76 30 6
T $g "浏览…" $fXs $ink2 584 ($b+39)
T $g "无法使用此目录（拒绝访问）：路径不可写或位于 OneDrive 同步目录。" $fXs $err 38 ($b+70)
RR $g (New-Object System.Drawing.SolidBrush($infoS)) (New-Object System.Drawing.Pen((C '#BFDBFE'),1)) 38 ($b+88) 604 44 6
T $g "怎么办：① 点「浏览…」选一个有写权限的目录；② 或直接点下方「用推荐目录」，改成 D:\Minecraft。" $fXs $info 48 ($b+96)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 38 ($b+140) 90 26 6
T $g "用推荐目录" $fXs $ink2 48 ($b+146)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 136 ($b+140) 90 26 6
T $g "打开此目录" $fXs $ink2 146 ($b+146)

$gy = $b + 176
$b = SetGroup $g $gy "启动 · Java 与内存" 120
T $g "最大内存 (MB)" $fXs $ink2 38 ($b+14)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 38 ($b+32) 130 28 6
T $g "4096" $fBody $ink 50 ($b+38)
RR $g (New-Object System.Drawing.SolidBrush($teal)) $null 38 ($b+70) 16 16 4
T $g "✓" $fXs $white 42 ($b+70)
T $g "缺少 Java 时自动下载（推荐）" $fXs $ink2 60 ($b+70)
RR $g (New-Object System.Drawing.SolidBrush($tealS)) $null 38 ($b+94) 16 16 4
T $g "✓" $fXs $teal 42 ($b+94)
T $g "默认语言设为简体中文" $fXs $ink2 60 ($b+94)

$gy = $b + 128
$b = SetGroup $g $gy "外观 · 主题" 92
T $g "外观主题" $fXs $ink2 38 ($b+14)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 38 ($b+32) 180 30 6
T $g "浅色" $fBody $ink 50 ($b+39)
T $g ([char]0x25BC) $fXs $ink3 198 ($b+41)

$p4 = Join-Path $OutDir "17-settings-prototype.png"
$bmp.Save($p4,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

# ============ 5. MORE ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g "更多"
$top = 108
T $g "首页 / 更多" $fXs $ink3 24 ($top-8)
T $g "更多工具" $fH1 $ink 24 ($top+8)
T $g "常用入口与诊断信息" $fSm $ink2 24 ($top+36)
$fy = $top + 60
$feat = @(@{i="v";n="整合包导入";s="mrpack / CurseForge / MultiMC"},
          @{i="[]";n="整合包导出";s="导出当前实例为 mrpack"},
          @{i="Q";n="Mod 搜索";s="Modrinth 模组搜索与安装"},
          @{i="^";n="崩溃日志分析";s="分析 latest.log 并归因"},
          @{i="i";n="关于";s="版本与配置文件位置"})
$fx = 24
foreach($f in $feat){
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) $fx $fy 204 86 9
    T $g $f.i (New-Object System.Drawing.Font("Microsoft YaHei UI",11)) $teal ($fx+14) ($fy+12)
    T $g $f.n $fBody $ink ($fx+14) ($fy+38)
    T $g $f.s $fXs $ink2 ($fx+14) ($fy+58)
    $fx += 212
}
# segmented
RR $g (New-Object System.Drawing.SolidBrush((C '#F1F5F9'))) $null 24 ($fy+104) 150 32 8
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 27 ($fy+107) 72 26 6
T $g "日志" $fXs $ink 48 ($fy+114)
T $g "账户" $fXs $ink2 112 ($fy+114)

# log tools + dark console
T $g "复制" $fXs $ink2 24 ($fy+148)
T $g "清空" $fXs $ink2 76 ($fy+148)
$logY = $fy + 168
RR $g (New-Object System.Drawing.SolidBrush((C '#0F172A'))) $null 24 $logY 1068 300 9
$logs = @(@("12:04:01","[扫描] 找到 3 个实例"),@("12:04:02","[检测] runtime jdk-21.0.8"),
          @("12:04:05","[启动] 构建命令 1.20.1-forge"),@("12:04:06","[启动] 最大内存 4096 MB · 窗口 1280x720"),
          @("12:04:07","[游戏] 进程已启动 pid=4820"),@("12:04:09","[游戏] 正在写入 options.txt（简体中文）"),
          @("12:04:11","[游戏] OpenGL 4.6 · 已进入主菜单"),@("12:04:12","[游戏] 运行中"))
$lly = $logY + 14
foreach($l in $logs){
    T $g ("[" + $l[0] + "]") $fMono (C '#64748B') 38 $lly
    T $g $l[1] $fMono (C '#4ADE80') 118 $lly
    $lly += 22
}
$p5 = Join-Path $OutDir "18-more-prototype.png"
$bmp.Save($p5,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

"SAVED:"
foreach($p in @($p1,$p2,$p3,$p4,$p5)){ "  " + (Split-Path $p -Leaf) + "  " + (Get-Item $p).Length + " B" }
