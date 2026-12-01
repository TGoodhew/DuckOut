<#
.SYNOPSIS
    Draws DuckOut's icons and writes them as multi-size .ico files (PNG entries) into src\DuckOut\Assets.
    duckout.ico         normal: a yellow duck head
    duckout-hidden.ico  while hidden: the duck greyed out with its eye shut and a red badge
    Re-run after changing the drawing; the .ico files are committed.
#>
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$assets = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\DuckOut\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null
$sizes = 16, 20, 24, 32, 40, 48, 64, 256

function New-DuckBitmap([int]$s, [bool]$hidden) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)

    $head = if ($hidden) { [System.Drawing.Color]::FromArgb(255, 150, 150, 160) } else { [System.Drawing.Color]::FromArgb(255, 255, 200, 61) }
    $beak = if ($hidden) { [System.Drawing.Color]::FromArgb(255, 110, 110, 120) } else { [System.Drawing.Color]::FromArgb(255, 255, 128, 0) }
    $ink = [System.Drawing.Color]::FromArgb(255, 34, 34, 34)

    # Beak first, so the head overlaps its root.
    $pts = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(0.55 * $s, 0.40 * $s),
        [System.Drawing.PointF]::new(0.99 * $s, 0.52 * $s),
        [System.Drawing.PointF]::new(0.55 * $s, 0.68 * $s))
    $g.FillPolygon([System.Drawing.SolidBrush]::new($beak), $pts)
    $g.FillEllipse([System.Drawing.SolidBrush]::new($head), [float](0.04 * $s), [float](0.10 * $s), [float](0.74 * $s), [float](0.74 * $s))

    $eye = [System.Drawing.RectangleF]::new(0.44 * $s, 0.28 * $s, 0.14 * $s, 0.14 * $s)
    if ($hidden) {
        $pen = [System.Drawing.Pen]::new($ink, [Math]::Max(1.2, 0.06 * $s))
        $g.DrawLine($pen, $eye.Left, $eye.Top + $eye.Height / 2, $eye.Right, $eye.Top + $eye.Height / 2)
        $badge = 0.46 * $s
        $g.FillEllipse([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 220, 40, 40)), [float]($s - $badge), [float]($s - $badge), [float]$badge, [float]$badge)
        $white = [System.Drawing.Pen]::new([System.Drawing.Color]::White, [Math]::Max(1.5, 0.08 * $s))
        $cy = $s - $badge / 2
        $g.DrawLine($white, [float]($s - $badge * 0.78), [float]$cy, [float]($s - $badge * 0.22), [float]$cy)
    }
    else {
        $g.FillEllipse([System.Drawing.SolidBrush]::new($ink), $eye)
    }
    $g.Dispose()
    return $bmp
}

function Write-Ico([string]$path, [bool]$hidden) {
    $pngs = foreach ($s in $sizes) {
        $bmp = New-DuckBitmap $s $hidden
        $ms = [System.IO.MemoryStream]::new()
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , $ms.ToArray()
    }
    $out = [System.IO.BinaryWriter]::new([System.IO.File]::Create($path))
    $out.Write([uint16]0); $out.Write([uint16]1); $out.Write([uint16]$sizes.Count)
    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $s = $sizes[$i]
        $dim = if ($s -ge 256) { 0 } else { $s }
        $out.Write([byte]$dim); $out.Write([byte]$dim); $out.Write([byte]0); $out.Write([byte]0)
        $out.Write([uint16]1); $out.Write([uint16]32)
        $out.Write([uint32]$pngs[$i].Length); $out.Write([uint32]$offset)
        $offset += $pngs[$i].Length
    }
    foreach ($p in $pngs) { $out.Write($p) }
    $out.Dispose()
    Write-Host "Wrote $path"
}

Write-Ico (Join-Path $assets 'duckout.ico') $false
Write-Ico (Join-Path $assets 'duckout-hidden.ico') $true
