$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$RigDir = Join-Path $ProjectRoot "game_data\assets\rig_parts"
$UnitsDir = Join-Path $ProjectRoot "game_data\assets\aether_crown\abyssal"
New-Item -ItemType Directory -Force -Path $RigDir | Out-Null
New-Item -ItemType Directory -Force -Path $UnitsDir | Out-Null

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
    $inB = $false; $s = 0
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
        $fallback += ,@($k * $step, [Math]::Min($len - 1, ($k + 1) * $step - 1))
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

function Slice-Atlas4x4([string]$RawPath, [string]$OutPath, [int]$CellSize) {
    $bmp = [System.Drawing.Bitmap]::new($RawPath)
    $rows = Find-Bands1D $bmp $true 4 24
    $cols = Find-Bands1D $bmp $false 4 24
    $atlas = New-Object System.Drawing.Bitmap((4 * $CellSize), (4 * $CellSize), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($atlas)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)
    for ($r = 0; $r -lt 4; $r++) {
        for ($c = 0; $c -lt 4; $c++) {
            $ry0 = $rows[$r][0]; $rh = $rows[$r][1] - $ry0 + 1
            $cx0 = $cols[$c][0]; $cw = $cols[$c][1] - $cx0 + 1
            $bounds = Get-AlphaBounds $bmp $cx0 $ry0 $cw $rh
            $cell = Resize-NearestCentered $bmp $bounds $CellSize 2
            $g.DrawImageUnscaled($cell, ($c * $CellSize), ($r * $CellSize))
            $cell.Dispose()
        }
    }
    $g.Dispose()
    $bmp.Dispose()
    $atlas.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $atlas.Dispose()
    Write-Host "[SLICED] $OutPath ($($CellSize*4)x$($CellSize*4))"
}

function Save-CellPng([string]$AtlasPath, [int]$CellSize, [int]$Col, [int]$Row, [string]$OutPng) {
    $atlas = [System.Drawing.Bitmap]::new($AtlasPath)
    $cell = New-Object System.Drawing.Bitmap($CellSize, $CellSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($cell)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.DrawImage($atlas, (New-Object System.Drawing.Rectangle(0, 0, $CellSize, $CellSize)),
        (New-Object System.Drawing.Rectangle(($Col * $CellSize), ($Row * $CellSize), $CellSize, $CellSize)),
        [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    $atlas.Dispose()
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutPng) | Out-Null
    $cell.Save($OutPng, [System.Drawing.Imaging.ImageFormat]::Png)
    $cell.Dispose()
}

$MonsterAtlas = Join-Path $RigDir "monster_parts_atlas.png"
$HiveAtlas = Join-Path $RigDir "hive_parts_atlas.png"

Slice-Atlas4x4 (Join-Path $RawDir "raw_rig_monster_parts.png") $MonsterAtlas 64
Slice-Atlas4x4 (Join-Path $RawDir "raw_rig_hive_parts.png") $HiveAtlas 64

# Export unit icon/base hull sprites for .ini definitions
$IconMap = @(
    @{ Id = "aby_imp";          Atlas = $MonsterAtlas; Col = 0; Row = 3 },
    @{ Id = "aby_stalker";      Atlas = $MonsterAtlas; Col = 0; Row = 3 },
    @{ Id = "aby_spitter";      Atlas = $MonsterAtlas; Col = 2; Row = 2 },
    @{ Id = "aby_drake";        Atlas = $MonsterAtlas; Col = 1; Row = 0 },
    @{ Id = "aby_knight";       Atlas = $MonsterAtlas; Col = 0; Row = 0 },
    @{ Id = "aby_crag";         Atlas = $MonsterAtlas; Col = 3; Row = 2 },
    @{ Id = "aby_wyrm";         Atlas = $MonsterAtlas; Col = 1; Row = 0 },
    @{ Id = "aby_sovereign";    Atlas = $MonsterAtlas; Col = 1; Row = 0 },
    @{ Id = "boss_ignis_vex";   Atlas = $MonsterAtlas; Col = 0; Row = 2 },
    @{ Id = "boss_glacirath";   Atlas = $MonsterAtlas; Col = 1; Row = 2 },
    @{ Id = "boss_mycelia_kor"; Atlas = $MonsterAtlas; Col = 2; Row = 2 },
    @{ Id = "boss_thalassor";   Atlas = $MonsterAtlas; Col = 1; Row = 0 },
    @{ Id = "boss_krag_thul";   Atlas = $MonsterAtlas; Col = 3; Row = 2 },
    @{ Id = "boss_sol_aurex";   Atlas = $MonsterAtlas; Col = 1; Row = 3 },
    @{ Id = "hive_pack";        Atlas = $HiveAtlas;    Col = 0; Row = 0 },
    @{ Id = "hive_warren";      Atlas = $HiveAtlas;    Col = 1; Row = 0 },
    @{ Id = "hive_mycelium";    Atlas = $HiveAtlas;    Col = 2; Row = 0 },
    @{ Id = "hive_lair";        Atlas = $HiveAtlas;    Col = 3; Row = 0 },
    @{ Id = "hive_rift";        Atlas = $HiveAtlas;    Col = 0; Row = 1 },
    @{ Id = "obj_lava_chimney"; Atlas = $MonsterAtlas; Col = 3; Row = 3 },
    @{ Id = "obj_frost_prism";  Atlas = $MonsterAtlas; Col = 3; Row = 3 },
    @{ Id = "obj_spore_cocoon"; Atlas = $HiveAtlas;    Col = 2; Row = 0 },
    @{ Id = "obj_storm_pylon";  Atlas = $MonsterAtlas; Col = 3; Row = 3 },
    @{ Id = "obj_stone_crystal";Atlas = $MonsterAtlas; Col = 3; Row = 3 },
    @{ Id = "obj_void_pylon";   Atlas = $MonsterAtlas; Col = 3; Row = 3 },
    @{ Id = "obj_phoenix_egg";  Atlas = $MonsterAtlas; Col = 2; Row = 3 }
)

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
Invoke-AetherPaletteQuantize -Paths @($MonsterAtlas, $HiveAtlas) -Mode "sprite" -AlphaThresh 128

foreach ($item in $IconMap) {
    $outPng = Join-Path $UnitsDir "$($item.Id)\$($item.Id).png"
    Save-CellPng $item.Atlas 64 $item.Col $item.Row $outPng
}
Write-Host "[ICONS] Exported $($IconMap.Count) Abyssal unit/hive/boss base PNGs. [QUANTIZED]"
