param([switch]$LegacySheets)
$ErrorActionPreference = "Stop"
if (-not $LegacySheets) {
    Write-Host "[COMMANDERS] Skipped deprecated game_data/assets/commanders (heroic commanders use modular char_parts_atlas + HeroicSkeleton2DRenderer)."
    exit 0
}
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$CmdDir = Join-Path $ProjectRoot "game_data\assets\commanders"
New-Item -ItemType Directory -Force -Path $CmdDir | Out-Null

function Find-RowBands([System.Drawing.Bitmap]$bmp, [int]$expectedRows = 5) {
    $rowHasInk = New-Object bool[] $bmp.Height
    for ($y = 0; $y -lt $bmp.Height; $y++) {
        for ($x = 0; $x -lt $bmp.Width; $x += 2) {
            if ($bmp.GetPixel($x, $y).A -gt 28) {
                $rowHasInk[$y] = $true
                break
            }
        }
    }

    $bands = @()
    $inBand = $false
    $start = 0
    for ($y = 0; $y -lt $bmp.Height; $y++) {
        if ($rowHasInk[$y] -and -not $inBand) {
            $inBand = $true
            $start = $y
        } elseif (-not $rowHasInk[$y] -and $inBand) {
            if (($y - $start) -ge 40) {
                $bands += ,@($start, ($y - 1))
            }
            $inBand = $false
        }
    }
    if ($inBand -and ($bmp.Height - $start) -ge 40) {
        $bands += ,@($start, ($bmp.Height - 1))
    }

    if ($bands.Count -eq $expectedRows) {
        return $bands
    }

    # Fallback: divide evenly if rows touch slightly
    $fallback = @()
    $rh = [int]($bmp.Height / $expectedRows)
    for ($r = 0; $r -lt $expectedRows; $r++) {
        $yA = $r * $rh
        $yB = [Math]::Min($bmp.Height - 1, ($r + 1) * $rh - 1)
        $fallback += ,@($yA, $yB)
    }
    return $fallback
}

function Get-AlphaBounds([System.Drawing.Bitmap]$bmp, [int]$x0, [int]$y0, [int]$w, [int]$h) {
    $minX = $x0 + $w; $minY = $y0 + $h; $maxX = $x0 - 1; $maxY = $y0 - 1
    $xEnd = [Math]::Min($bmp.Width, $x0 + $w)
    $yEnd = [Math]::Min($bmp.Height, $y0 + $h)
    for ($y = $y0; $y -lt $yEnd; $y++) {
        for ($x = $x0; $x -lt $xEnd; $x++) {
            if ($bmp.GetPixel($x, $y).A -gt 28) {
                if ($x -lt $minX) { $minX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt $minX -or $maxY -lt $minY) {
        return New-Object System.Drawing.Rectangle($x0, $y0, $w, $h)
    }
    return New-Object System.Drawing.Rectangle($minX, $minY, ($maxX - $minX + 1), ($maxY - $minY + 1))
}

function Resize-NearestBottomCenter([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstSize, [int]$pad = 2) {
    $dst = New-Object System.Drawing.Bitmap($dstSize, $dstSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    $avail = $dstSize - $pad * 2
    $scale = [Math]::Min($avail / [double]$srcRect.Width, $avail / [double]$srcRect.Height)
    $drawW = [Math]::Max(4, [int][Math]::Round($srcRect.Width * $scale))
    $drawH = [Math]::Max(4, [int][Math]::Round($srcRect.Height * $scale))
    $dx = [int](($dstSize - $drawW) / 2)
    $dy = $dstSize - $pad - $drawH
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

$cellPx = 64
$cols = 12
$rows = 5
$atlas = New-Object System.Drawing.Bitmap(($cols * $cellPx), ($rows * $cellPx), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$ag = [System.Drawing.Graphics]::FromImage($atlas)
$ag.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$ag.Clear([System.Drawing.Color]::Transparent)

$defs = @(
    @{ Name = "Vaelen"; File = "raw_commander_vaelen.png"; ColOffset = 0 },
    @{ Name = "Lyra";   File = "raw_commander_lyra.png";   ColOffset = 4 },
    @{ Name = "Mira";   File = "raw_commander_mira.png";   ColOffset = 8 }
)

foreach ($d in $defs) {
    $srcPath = Join-Path $RawDir $d.File
    $bmp = [System.Drawing.Bitmap]::new($srcPath)
    $bands = Find-RowBands $bmp 5
    Write-Host "[SLICE] $($d.Name): detected $($bands.Count) row bands"
    $cw = [int]($bmp.Width / 4)
    for ($r = 0; $r -lt 5; $r++) {
        $ry0 = $bands[$r][0]
        $ry1 = $bands[$r][1]
        $rh = $ry1 - $ry0 + 1
        for ($c = 0; $c -lt 4; $c++) {
            $bounds = Get-AlphaBounds $bmp ($c * $cw + 4) $ry0 ($cw - 8) $rh
            $cell = Resize-NearestBottomCenter $bmp $bounds $cellPx 2
            $ag.DrawImageUnscaled($cell, (($d.ColOffset + $c) * $cellPx), ($r * $cellPx))
            $cell.Dispose()
        }
    }
    $bmp.Dispose()
}
$ag.Dispose()

$atlasPath = Join-Path $CmdDir "commander_chibi_atlas.png"
$atlas.Save($atlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$atlas.Dispose()

$manifest = [ordered]@{
    cellSize = $cellPx; cols = $cols; rows = $rows
    directions = @("N", "NE", "E", "SE", "S")
    commanders = [ordered]@{
        Vaelen = @{ colStart = 0; actions = @("Idle", "Walk1", "Walk2", "Skill") }
        Lyra   = @{ colStart = 4; actions = @("Idle", "Walk1", "Walk2", "Skill") }
        Mira   = @{ colStart = 8; actions = @("Idle", "Walk1", "Walk2", "Skill") }
    }
}
($manifest | ConvertTo-Json -Depth 4) | Set-Content -Path (Join-Path $CmdDir "commander_chibi_manifest.json") -Encoding UTF8

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
Invoke-AetherPaletteQuantize -Paths @($atlasPath) -Mode "sprite" -AlphaThresh 128
Write-Host "[CMD_ATLAS] Saved $atlasPath (${cols}x${rows} @ ${cellPx}px) [QUANTIZED]"
