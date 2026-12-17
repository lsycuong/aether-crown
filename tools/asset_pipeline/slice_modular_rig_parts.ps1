$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$OutDir = Join-Path $ProjectRoot "game_data\assets\rig_parts"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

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

function Blit-GridCell([System.Drawing.Graphics]$g, [System.Drawing.Bitmap]$src, $rowBands, $colBands, [int]$sc, [int]$sr, [int]$dc, [int]$dr, [int]$dstSize, [int]$pad = 2, [bool]$cropTopHalfOnly = $false) {
    $ry0 = $rowBands[$sr][0]; $rh = $rowBands[$sr][1] - $ry0 + 1
    $cx0 = $colBands[$sc][0]; $cw = $colBands[$sc][1] - $cx0 + 1
    if ($cropTopHalfOnly) {
        $rh = [Math]::Max(16, [int]($rh * 0.42))
    }
    $bounds = Get-AlphaBounds $src $cx0 $ry0 $cw $rh
    $cell = Resize-NearestCentered $src $bounds $dstSize $pad
    $g.DrawImageUnscaled($cell, ($dc * $dstSize), ($dr * $dstSize))
    $cell.Dispose()
}

# 1. Character Parts Atlas (10 cols x 5 rows @ 32x32 = 320x160)
$cSz = 32
$charAtlas = New-Object System.Drawing.Bitmap((10 * $cSz), (5 * $cSz), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$cg = [System.Drawing.Graphics]::FromImage($charAtlas)
$cg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$cg.Clear([System.Drawing.Color]::Transparent)

$chibiBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_rig_chibi_parts_5dir.png"))
$cRows = Find-Bands1D $chibiBmp $true 5 24
$cCols = Find-Bands1D $chibiBmp $false 6 24
for ($r = 0; $r -lt 5; $r++) {
    for ($c = 0; $c -lt 6; $c++) {
        Blit-GridCell $cg $chibiBmp $cRows $cCols $c $r $c $r $cSz 2
    }
}
$chibiBmp.Dispose()

$heroBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_rig_hero_armor_5dir.png"))
$hRows = Find-Bands1D $heroBmp $true 5 24
$hCols = Find-Bands1D $heroBmp $false 4 24
for ($r = 0; $r -lt 5; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        Blit-GridCell $cg $heroBmp $hRows $hCols $c $r (6 + $c) $r $cSz 2
    }
}
$heroBmp.Dispose()
$cg.Dispose()

$charAtlasPath = Join-Path $OutDir "char_parts_atlas.png"
$charAtlas.Save($charAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$charAtlas.Dispose()
Write-Host "[PART_ATLAS] Saved $charAtlasPath (320x160)"

# 2. Weapons, Tools, Shields & Hats (4x4 @ 24x24 = 96x96)
$wSz = 24
$weapAtlas = New-Object System.Drawing.Bitmap((4 * $wSz), (4 * $wSz), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$wg = [System.Drawing.Graphics]::FromImage($weapAtlas)
$wg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$wg.Clear([System.Drawing.Color]::Transparent)

$gearBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_rig_gear_tools.png"))
$gRows = Find-Bands1D $gearBmp $true 4 24
$gCols = Find-Bands1D $gearBmp $false 4 24
for ($r = 0; $r -lt 4; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        Blit-GridCell $wg $gearBmp $gRows $gCols $c $r $c $r $wSz 1
    }
}
$gearBmp.Dispose()
$wg.Dispose()
$weapAtlasPath = Join-Path $OutDir "weapons_tools_atlas.png"
$weapAtlas.Save($weapAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$weapAtlas.Dispose()
Write-Host "[PART_ATLAS] Saved $weapAtlasPath (96x96)"

# 3. Vehicle Parts Atlas (4 cols x 5 rows @ 48x48 = 192x240)
$vSz = 48
$vehAtlas = New-Object System.Drawing.Bitmap((4 * $vSz), (5 * $vSz), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$vg = [System.Drawing.Graphics]::FromImage($vehAtlas)
$vg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$vg.Clear([System.Drawing.Color]::Transparent)

$vehBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_rig_vehicle_parts_5dir.png"))
$vRows = Find-Bands1D $vehBmp $true 5 24
$vCols = Find-Bands1D $vehBmp $false 4 24
for ($r = 0; $r -lt 5; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        Blit-GridCell $vg $vehBmp $vRows $vCols $c $r $c $r $vSz 2
    }
}
$vehBmp.Dispose()
$vg.Dispose()
$vehAtlasPath = Join-Path $OutDir "vehicle_parts_atlas.png"
$vehAtlas.Save($vehAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$vehAtlas.Dispose()
Write-Host "[PART_ATLAS] Saved $vehAtlasPath (192x240)"

# 4. Dynamic Vehicle & Building FX Atlas (4x4 @ 32x32 = 128x128)
$fSz = 32
$fxAtlas = New-Object System.Drawing.Bitmap((4 * $fSz), (4 * $fSz), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$fg = [System.Drawing.Graphics]::FromImage($fxAtlas)
$fg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$fg.Clear([System.Drawing.Color]::Transparent)

$fxBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_rig_dynamic_fx.png"))
$fRows = Find-Bands1D $fxBmp $true 4 24
$fCols = Find-Bands1D $fxBmp $false 4 24
for ($r = 0; $r -lt 4; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        $cropArm = ($r -eq 0 -and $c -eq 2)
        Blit-GridCell $fg $fxBmp $fRows $fCols $c $r $c $r $fSz 1 $cropArm
    }
}
$fxBmp.Dispose()
$fg.Dispose()
$fxAtlasPath = Join-Path $OutDir "dynamic_fx_atlas.png"
$fxAtlas.Save($fxAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$fxAtlas.Dispose()
Write-Host "[PART_ATLAS] Saved $fxAtlasPath (128x128)"

$manifest = [ordered]@{
    charParts = @{ file = "char_parts_atlas.png"; cellSize = $cSz; cols = 10; rows = 5; directions = @("N","NE","E","SE","S") }
    weaponsTools = @{ file = "weapons_tools_atlas.png"; cellSize = $wSz; cols = 4; rows = 4 }
    vehicleParts = @{ file = "vehicle_parts_atlas.png"; cellSize = $vSz; cols = 4; rows = 5; directions = @("N","NE","E","SE","S") }
    dynamicFx = @{ file = "dynamic_fx_atlas.png"; cellSize = $fSz; cols = 4; rows = 4 }
}
($manifest | ConvertTo-Json -Depth 4) | Set-Content -Path (Join-Path $OutDir "rig_parts_manifest.json") -Encoding UTF8

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
Invoke-AetherPaletteQuantize -Paths @($charAtlasPath, $weapAtlasPath, $vehAtlasPath, $fxAtlasPath) -Mode "sprite" -AlphaThresh 128
Write-Host "[RIG_MANIFEST_OK]"
