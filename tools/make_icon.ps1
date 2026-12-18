# AlpUDF ikon ureticisi: Assets\AlpUDF.ico (16-256, PNG kareler) + Assets\AlpUDF_256.png
param([string]$OutDir = (Join-Path $PSScriptRoot "..\Assets"))
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null

function New-RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

function Draw-Icon([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.TextRenderingHint = 'AntiAliasGridFit'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    # Zemin: yuvarlak kare, mavi degrade
    $bg = New-RoundRect 0 0 ($s - 1) ($s - 1) ($s * 0.22)
    $lg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF $s, $s), ([System.Drawing.Color]::FromArgb(59, 130, 246)), ([System.Drawing.Color]::FromArgb(30, 64, 175))
    $g.FillPath($lg, $bg)

    # Beyaz belge, sag ust kose katli
    $dx = $s * 0.24; $dy = $s * 0.14; $dw = $s * 0.52; $dh = $s * 0.72; $fold = $s * 0.16
    $doc = New-Object System.Drawing.Drawing2D.GraphicsPath
    $doc.AddLines([System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF $dx, $dy),
        (New-Object System.Drawing.PointF ($dx + $dw - $fold), $dy),
        (New-Object System.Drawing.PointF ($dx + $dw), ($dy + $fold)),
        (New-Object System.Drawing.PointF ($dx + $dw), ($dy + $dh)),
        (New-Object System.Drawing.PointF $dx, ($dy + $dh))))
    $doc.CloseFigure()
    if ($s -ge 32) {
        $sh = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(60, 0, 0, 40))
        $m = New-Object System.Drawing.Drawing2D.Matrix; $m.Translate($s * 0.02, $s * 0.025)
        $shp = $doc.Clone(); $shp.Transform($m); $g.FillPath($sh, $shp)
    }
    $g.FillPath([System.Drawing.Brushes]::White, $doc)
    $foldBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(191, 219, 254))
    $g.FillPolygon($foldBrush, [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF ($dx + $dw - $fold), $dy),
        (New-Object System.Drawing.PointF ($dx + $dw - $fold), ($dy + $fold)),
        (New-Object System.Drawing.PointF ($dx + $dw), ($dy + $fold))))

    # Metin satirlari
    $lineBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(147, 167, 199))
    $lh = [Math]::Max(1, $s * 0.035)
    $lines = if ($s -ge 32) { @(0.30, 0.38, 0.46) } else { @(0.32, 0.44, 0.56, 0.68) }
    foreach ($ly in $lines) {
        $w = if ($ly -eq $lines[-1]) { $dw * 0.45 } else { $dw * 0.68 }
        $g.FillRectangle($lineBrush, [float]($dx + $dw * 0.14), [float]($s * $ly), [float]$w, [float]$lh)
    }

    # "UDF" etiketi
    if ($s -ge 32) {
        $tagH = $s * 0.2; $tagY = $dy + $dh - $tagH - $s * 0.07
        $tag = New-RoundRect ($dx - $s * 0.06) $tagY ($dw + $s * 0.12) $tagH ($s * 0.04)
        $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(29, 78, 216))), $tag)
        $font = New-Object System.Drawing.Font "Segoe UI", ([float]($s * 0.145)), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        $sf = New-Object System.Drawing.StringFormat; $sf.Alignment = 'Center'; $sf.LineAlignment = 'Center'
        $g.DrawString("UDF", $font, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF ($dx - $s * 0.06), ($tagY + $s * 0.005), ($dw + $s * 0.12), $tagH), $sf)
    }
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$frames = @()
foreach ($sz in $sizes) {
    $b = Draw-Icon $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $frames += , @($sz, $ms.ToArray())
    if ($sz -eq 256) { $b.Save((Join-Path $OutDir "AlpUDF_256.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
}

# ICO dosyasi (PNG sikistirmali kareler)
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $sz = $f[0]; $data = $f[1]
    $wb = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$wb); $bw.Write([byte]$wb); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) { $bw.Write([byte[]]$f[1]) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir "AlpUDF.ico"), $out.ToArray())
Write-Host "ikon yazildi: $OutDir"
