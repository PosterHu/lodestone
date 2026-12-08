Add-Type -AssemblyName System.Drawing

# Round-4 mockup: the merged vanilla + loader page, matching
# _handoff/refs/pcl2-loader-in-vanilla.png. GDI+ because this host's WPF
# pipeline renders to a transparent bitmap (verified by pixel sampling).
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
$line = C '#E5EAF0'; $teal = C '#17978F'; $tealS = C '#E7F5F3'; $white = C '#FFFFFF'
$ok = C '#16A34A'; $info = C '#2563EB'; $err = C '#DC2626'; $warn = C '#F59E0B'
$titleBg = C '#1E293B'

$W = 1180; $H = 760
$fT = New-Object System.Drawing.Font("Microsoft YaHei UI", 9.5, [System.Drawing.FontStyle]::Bold)
$fBody = New-Object System.Drawing.Font("Microsoft YaHei UI", 8.5)
$fSm = New-Object System.Drawing.Font("Microsoft YaHei UI", 7.5)
$fXs = New-Object System.Drawing.Font("Microsoft YaHei UI", 6.8)
$fH1 = New-Object System.Drawing.Font("Microsoft YaHei UI", 15, [System.Drawing.FontStyle]::Bold)
$fBtn = New-Object System.Drawing.Font("Microsoft YaHei UI", 10.5, [System.Drawing.FontStyle]::Bold)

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
function New-Canvas {
    $bmp = New-Object System.Drawing.Bitmap($W,$H)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::ClearTypeGridFit
    $g.Clear($bg)
    @($bmp,$g)
}
function Chrome($g){
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($titleBg)),0,0,$W,40)
    $dots = @((C '#EF4444'),(C '#F59E0B'),(C '#22C55E'))
    for($i=0;$i -lt 3;$i++){ $g.FillEllipse((New-Object System.Drawing.SolidBrush($dots[$i])), 14+($i*16), 15, 10, 10) }
    T $g "LODESTONE" $fT $white 74 13
    T $g ([char]0x2500) $fSm $ink3 ($W-130) 12
    T $g ([char]0x25A2) $fSm $ink3 ($W-88) 12
    T $g ([char]0x2715) $fSm $ink3 ($W-46) 12

    $g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,40,$W,48)
    $g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,87,$W,87)
    $x = 26
    foreach($n in @("启动","下载","更多","设置")){
        $on = ($n -eq "下载")
        $col = $ink2
        if($on){ $col = $teal }
        T $g $n $fBody $col $x 56
        if($on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),$x,84,26,2) }
        $x += 62
    }
    RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) $null ($W-370) 52 250 24 12
    $g.FillEllipse((New-Object System.Drawing.SolidBrush($ink3)), ($W-358), 62, 7, 7)
    T $g "1.20.1-forge · 空闲" $fXs $ink2 ($W-346) 58
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) ($W-110) 54 92 20 5
    T $g "Ctrl+K" $fXs $ink2 ($W-96) 57
}

# ============ merged page, a version chosen ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g
# subnav
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,88,$W,44)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,131,$W,131)
$x = 26
foreach($n in @("加载器","原版","模组","整合包")){
    $on = ($n -eq "原版")
    $col = $ink2
    if($on){ $col = $teal }
    T $g $n $fSm $col $x 104
    if($on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),$x,128,28,2) }
    $x += 70
}
$top = 148
T $g "下载 / 原版游戏" $fXs $ink3 24 $top
T $g "原版游戏" $fH1 $ink 24 ($top+16)
T $g "选一个版本，再按需勾选加载器，一次装完" $fSm $ink2 24 ($top+40)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 880 ($top+12) 130 30 6
T $g "搜索版本号…" $fXs $ink3 892 ($top+20)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 1020 ($top+12) 72 30 6
T $g "最新优先" $fXs $ink2 1028 ($top+20)

# picked version row
$py = $top + 66
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 24 $py 1068 56 10
RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) $null 38 ($py+11) 34 34 6
T $g "M" $fXs $ink2 50 ($py+23)
T $g "已选版本" $fXs $ink3 86 ($py+12)
T $g "1.20.1" $fBody $ink 86 ($py+26)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 1020 ($py+16) 60 24 6
T $g "清除" $fXs $ink2 1036 ($py+21)

# loader rows
T $g "加载器（可不选，直接装原版）" $fXs $ink2 24 ($py+72)
$ly = $py + 92
$loaders = @(@{n="Forge";ic="F";st="可以添加";sig="off"},
            @{n="NeoForge";ic="N";st="获取中……";sig="info"},
            @{n="Fabric";ic="Fa";st="12 个版本可选";sig="ok"},
            @{n="Quilt";ic="Q";st="可以添加";sig="off"},
            @{n="OptiFine";ic="O";st="没有可用版本";sig="err"},
            @{n="LiteLoader";ic="L";st="可以添加";sig="off"})
foreach($l in $loaders){
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 24 $ly 1068 52 9
    RR $g (New-Object System.Drawing.SolidBrush((C '#F1F5F9'))) $null 38 ($ly+9) 34 34 8
    $ix = 44
    if($l.ic.Length -le 1){ $ix = 52 }
    T $g $l.ic $fXs $ink2 $ix ($ly+19)
    T $g $l.n $fBody $ink 86 ($ly+10)
    $stCol = $ink2
    if($l.sig -eq "ok"){ $stCol = $ok }
    if($l.sig -eq "err"){ $stCol = $err }
    if($l.sig -eq "info"){ $stCol = $info }
    T $g $l.st $fXs $stCol 86 ($ly+30)
    # signal bars
    $bx = 950
    $hs = @(5,8,11)
    $barCol = $ink3
    $barLit = 0
    $sigTxt = "可添加"
    if($l.sig -eq "ok"){ $barCol = $ok; $barLit = 3; $sigTxt = "就绪" }
    if($l.sig -eq "info"){ $barCol = $info; $barLit = 2; $sigTxt = "获取中" }
    if($l.sig -eq "err"){ $barCol = $err; $barLit = 1; $sigTxt = "失败" }
    for($bi=0;$bi -lt 3;$bi++){
        $bh = $hs[$bi]
        $fill = $ink3
        if($bi -lt $barLit){ $fill = $barCol }
        $g.FillRectangle((New-Object System.Drawing.SolidBrush($fill)), $bx + $bi*6, ($ly+26-$bh), 4, $bh)
    }
    T $g $sigTxt $fXs $barCol ($bx+22) ($ly+18)
    T $g ([char]0x203A) $fSm $ink3 1040 ($ly+18)
    $ly += 60
}

# expanded picker for Fabric (shows the "click a row" result)
RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) (New-Object System.Drawing.Pen($line,1)) 24 ($ly+2) 1068 62 9
T $g "Fabric 版本（12 个可用）" $fXs $ink ($ly+12)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 38 ($ly+30) 170 28 6
T $g "0.16.10" $fBody $ink 50 ($ly+36)
RR $g (New-Object System.Drawing.SolidBrush($teal)) $null 216 ($ly+30) 88 28 6
T $g "使用此版本" $fXs $white 228 ($ly+38)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 312 ($ly+30) 76 28 6
T $g "清除选择" $fXs $ink2 324 ($ly+38)

# sticky bar
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,($H-64),$W,64)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,($H-64),$W,($H-64))
T $g "当前选择：Minecraft 1.20.1 + Fabric 0.16.10" $fSm $ink2 24 ($H-44)
RR $g (New-Object System.Drawing.SolidBrush($teal)) $null ($W-150) ($H-50) 126 38 8
T $g "开始下载" $fBtn $white ($W-124) ($H-40)

$p1 = Join-Path $OutDir "19-merged-vanilla-loader.png"
$bmp.Save($p1,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

# ============ merged page, nothing picked yet ============
$r = New-Canvas; $bmp=$r[0]; $g=$r[1]
Chrome $g
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,88,$W,44)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,131,$W,131)
$x = 26
foreach($n in @("加载器","原版","模组","整合包")){
    $on = ($n -eq "原版")
    $col = $ink2
    if($on){ $col = $teal }
    T $g $n $fSm $col $x 104
    if($on){ $g.FillRectangle((New-Object System.Drawing.SolidBrush($teal)),$x,128,28,2) }
    $x += 70
}
T $g "下载 / 原版游戏" $fXs $ink3 24 $top
T $g "原版游戏" $fH1 $ink 24 ($top+16)
T $g "选一个版本，再按需勾选加载器，一次装完" $fSm $ink2 24 ($top+40)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 880 ($top+12) 130 30 6
T $g "搜索版本号…" $fXs $ink3 892 ($top+20)
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 1020 ($top+12) 72 30 6
T $g "最新优先" $fXs $ink2 1028 ($top+20)

$py = $top + 66
RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 24 $py 1068 56 10
RR $g (New-Object System.Drawing.SolidBrush($cardAlt)) $null 38 ($py+11) 34 34 6
T $g "M" $fXs $ink3 50 ($py+23)
T $g "已选版本" $fXs $ink3 86 ($py+12)
T $g "尚未选择，先在下面点一个版本" $fXs $ink3 86 ($py+28)

# year groups (collapsed view)
T $g "共 563 个版本" $fXs $ink3 24 ($py+70)
$yy = $py + 88
foreach($yr in @(@{y="2024";n=4;open=$true},@{y="2023";n=3;open=$false},@{y="2022";n=2;open=$false})){
    RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) 24 $yy 1068 34 8
    $g.FillRectangle((New-Object System.Drawing.SolidBrush($cardAlt)),24,$yy,1068,33)
    T $g ($yr.y + " 年 · " + $yr.n + " 个版本") $fXs $ink 38 ($yy+10)
    $chev = [char]0x25B8
    if($yr.open){ $chev = [char]0x25BE }
    T $g $chev $fSm $ink3 1066 ($yy+9)
    $yy += 40
    if($yr.open){
        $vers = @(@{v="1.21.1";d="2024-08-08";done=$true},@{v="1.21";d="2024-06-13";done=$false},
                  @{v="1.20.6";d="2024-04-23";done=$false},@{v="1.20.4";d="2024-01-09";done=$true})
        $vx = 32
        foreach($v in $vers){
            RR $g (New-Object System.Drawing.SolidBrush($white)) (New-Object System.Drawing.Pen($line,1)) $vx $yy 190 76 7
            T $g $v.v $fBody $ink ($vx+10) ($yy+8)
            T $g "release" $fXs $ink2 ($vx+10) ($yy+28)
            T $g $v.d $fXs $ink3 ($vx+10) ($yy+46)
            if($v.done){
                RR $g (New-Object System.Drawing.SolidBrush((C '#E8F7EE'))) $null ($vx+10) ($yy+58) 54 16 4
                T $g "已安装" $fXs $ok ($vx+18) ($yy+60)
            } else {
                RR $g (New-Object System.Drawing.SolidBrush($teal)) $null ($vx+10) ($yy+58) 44 16 4
                T $g "选择" $fXs $white ($vx+20) ($yy+60)
            }
            $vx += 200
        }
        $yy += 86
    }
}

# sticky bar with the button disabled
$g.FillRectangle((New-Object System.Drawing.SolidBrush($white)),0,($H-64),$W,64)
$g.DrawLine((New-Object System.Drawing.Pen($line,1)),0,($H-64),$W,($H-64))
T $g "当前选择：未选择版本" $fSm $ink2 24 ($H-44)
RR $g (New-Object System.Drawing.SolidBrush((C '#B8D9D6'))) $null ($W-150) ($H-50) 126 38 8
T $g "开始下载" $fBtn $white ($W-124) ($H-40)

$p2 = Join-Path $OutDir "20-merged-vanilla-empty.png"
$bmp.Save($p2,[System.Drawing.Imaging.ImageFormat]::Png); $g.Dispose(); $bmp.Dispose()

"SAVED:"
"  19-merged-vanilla-loader.png  " + (Get-Item $p1).Length + " B"
"  20-merged-vanilla-empty.png   " + (Get-Item $p2).Length + " B"
