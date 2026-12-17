$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$RigOutDir = Join-Path $ProjectRoot "game_data\assets\rig_parts"
$SettleOutDir = Join-Path $ProjectRoot "game_data\assets\settlements"
New-Item -ItemType Directory -Force -Path $RigOutDir | Out-Null
New-Item -ItemType Directory -Force -Path $SettleOutDir | Out-Null

function Find-Bands1D([System.Drawing.Bitmap]$bmp, [bool]$vertical, [int]$expectedCount, [int]$minSpan = 20) {
    $len = if ($vertical) { $bmp.Height } else { $bmp.Width }
    $cross = if ($vertical) { $bmp.Width } else { $bmp.Height }
    $hasInk = New-Object bool[] $len
    for ($i = 0; $i -lt $len; $i++) {
        for ($j = 0; $j -lt $cross; $j += 2) {
            $a = if ($vertical) { $bmp.GetPixel($j, $i).A } else { $bmp.GetPixel($i, $j).A }
            if ($a -gt 24) { $hasInk[$i] = $true; break }
        }
    }
    $bands = @()
    $inB = $false
    $s = 0
    for ($i = 0; $i -lt $len; $i++) {
        if ($hasInk[$i] -and -not $inB) { $inB = $true; $s = $i }
        elseif (-not $hasInk[$i] -and $inB) {
            if (($i - $s) -ge $minSpan) { $bands += ,@($s, ($i - 1)) }
            $inB = $false
        }
    }
    if ($inB -and ($len - $s) -ge $minSpan) { $bands += ,@($s, ($len - 1)) }
    if ($bands.Count -eq $expectedCount) { return $bands }

    $fallback = @()
    $step = [int]($len / $expectedCount)
    for ($k = 0; $k -lt $expectedCount; $k++) {
        $a0 = $k * $step
        $a1 = [Math]::Min($len - 1, ($k + 1) * $step - 1)
        $fallback += ,@($a0, $a1)
    }
    return $fallback
}

function Get-AlphaBounds([System.Drawing.Bitmap]$bmp, [int]$x0, [int]$y0, [int]$w, [int]$h) {
    $minX = $x0 + $w; $minY = $y0 + $h; $maxX = $x0 - 1; $maxY = $y0 - 1
    $xEnd = [Math]::Min($bmp.Width, $x0 + $w)
    $yEnd = [Math]::Min($bmp.Height, $y0 + $h)
    for ($y = $y0; $y -lt $yEnd; $y++) {
        for ($x = $x0; $x -lt $xEnd; $x++) {
            if ($bmp.GetPixel($x, $y).A -gt 22) {
                if ($x -lt $minX) { $minX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt $minX -or $maxY -lt $minY) {
        return New-Object System.Drawing.Rectangle($x0, $y0, [Math]::Max(1, $w), [Math]::Max(1, $h))
    }
    return New-Object System.Drawing.Rectangle($minX, $minY, ($maxX - $minX + 1), ($maxY - $minY + 1))
}

function Resize-NearestCentered([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstSize, [int]$pad = 2) {
    $dst = New-Object System.Drawing.Bitmap($dstSize, $dstSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    $avail = $dstSize - $pad * 2
    $scale = [Math]::Min($avail / [double]$srcRect.Width, $avail / [double]$srcRect.Height)
    $drawW = [Math]::Max(2, [int][Math]::Round($srcRect.Width * $scale))
    $drawH = [Math]::Max(2, [int][Math]::Round($srcRect.Height * $scale))
    $dx = [int](($dstSize - $drawW) / 2)
    $dy = [int](($dstSize - $drawH) / 2)
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

function Slice-Grid4x4([string]$RawPath, [string]$OutPath, [int]$CellSize, [int]$Pad = 2) {
    $atlas = New-Object System.Drawing.Bitmap((4 * $CellSize), (4 * $CellSize), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($atlas)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    $src = [System.Drawing.Bitmap]::new($RawPath)
    $rows = Find-Bands1D $src $true 4 24
    $cols = Find-Bands1D $src $false 4 24
    for ($r = 0; $r -lt 4; $r++) {
        for ($c = 0; $c -lt 4; $c++) {
            $ry0 = $rows[$r][0]; $rh = $rows[$r][1] - $ry0 + 1
            $cx0 = $cols[$c][0]; $cw = $cols[$c][1] - $cx0 + 1
            $bounds = Get-AlphaBounds $src $cx0 $ry0 $cw $rh
            $cell = Resize-NearestCentered $src $bounds $CellSize $Pad
            $g.DrawImageUnscaled($cell, ($c * $CellSize), ($r * $CellSize))
            $cell.Dispose()
        }
    }
    $src.Dispose()
    $g.Dispose()
    $atlas.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $atlas.Dispose()
    Write-Host "[SLICED] $OutPath ($(4 * $CellSize)x$(4 * $CellSize))"
}

Slice-Grid4x4 (Join-Path $RawDir "raw_s9_race_forge_parts.png") (Join-Path $RigOutDir "race_forge_parts_atlas.png") 32 1
Slice-Grid4x4 (Join-Path $RawDir "raw_s9_beasts_dragons_eggs.png") (Join-Path $RigOutDir "beast_dragon_parts_atlas.png") 48 2
Slice-Grid4x4 (Join-Path $RawDir "raw_s9_empire_buildings.png") (Join-Path $SettleOutDir "empire_buildings_atlas.png") 96 3

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
Invoke-AetherPaletteQuantize -Paths @(
    (Join-Path $RigOutDir "race_forge_parts_atlas.png"),
    (Join-Path $RigOutDir "beast_dragon_parts_atlas.png"),
    (Join-Path $SettleOutDir "empire_buildings_atlas.png")
) -Mode "sprite" -AlphaThresh 128
Write-Host "[SESSION9_ATLASES_OK]"
