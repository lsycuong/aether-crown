$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$UnitsRoot = Join-Path $ProjectRoot "game_data\assets\aether_crown\units"
$VfxDir = Join-Path $ProjectRoot "game_data\assets\vfx"
New-Item -ItemType Directory -Force -Path $UnitsRoot, $VfxDir | Out-Null

function Find-Bands1D([System.Drawing.Bitmap]$bmp, [bool]$vertical, [int]$expectedCount, [int]$minSpan = 24) {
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
    if ($expectedCount -eq 5 -and $bands.Count -eq 6) {
        return @($bands[0], $bands[1], $bands[2], $bands[4], $bands[5])
    }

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

function Resize-NearestCentered([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstSize, [int]$pad = 2) {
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
    $dy = [int](($dstSize - $drawH) / 2)
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

function Resize-NearestBottomCenterUniform([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstSize, [double]$refScale, [int]$pad = 2) {
    $dst = New-Object System.Drawing.Bitmap($dstSize, $dstSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    $avail = $dstSize - $pad * 2
    $fitScale = [Math]::Min($avail / [double]$srcRect.Width, $avail / [double]$srcRect.Height)
    $scale = [Math]::Min($refScale, $fitScale)
    $drawW = [Math]::Max(4, [int][Math]::Round($srcRect.Width * $scale))
    $drawH = [Math]::Max(4, [int][Math]::Round($srcRect.Height * $scale))
    $dx = [int](($dstSize - $drawW) / 2)
    $dy = $dstSize - $pad - $drawH
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

function Slice-5DirUnit([string]$RawName, [string]$RelOutDir, [string]$UnitId, [int]$CellPx) {
    $srcPath = Join-Path $RawDir "$RawName.png"
    if (-not (Test-Path $srcPath)) { throw "Missing $srcPath" }
    $outDir = Join-Path $UnitsRoot $RelOutDir
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null

    $bmp = [System.Drawing.Bitmap]::new($srcPath)
    $rowBands = Find-Bands1D $bmp $true 5 32
    $colBands = Find-Bands1D $bmp $false 4 32

    $strip = New-Object System.Drawing.Bitmap(($CellPx * 20), $CellPx, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $sg = [System.Drawing.Graphics]::FromImage($strip)
    $sg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $sg.Clear([System.Drawing.Color]::Transparent)

    $avail = $CellPx - 4
    $frameIdx = 0
    for ($r = 0; $r -lt 5; $r++) {
        $ry0 = $rowBands[$r][0]
        $rh = $rowBands[$r][1] - $ry0 + 1
        # Lock uniform row scale to col 0 (Idle) height so extended attack weapons never shrink body
        $idleCx0 = $colBands[0][0]
        $idleCw = $colBands[0][1] - $idleCx0 + 1
        $idleBounds = Get-AlphaBounds $bmp $idleCx0 $ry0 $idleCw $rh
        $refScale = $avail / [double][Math]::Max(1, $idleBounds.Height)
        for ($c = 0; $c -lt 4; $c++) {
            $cx0 = $colBands[$c][0]
            $cw = $colBands[$c][1] - $cx0 + 1
            $bounds = Get-AlphaBounds $bmp $cx0 $ry0 $cw $rh
            $cell = Resize-NearestBottomCenterUniform $bmp $bounds $CellPx $refScale 2
            $sg.DrawImageUnscaled($cell, ($frameIdx * $CellPx), 0)
            $cell.Dispose()
            $frameIdx++
        }
    }
    $sg.Dispose()
    $bmp.Dispose()

    $outPath = Join-Path $outDir "${UnitId}_sheet.png"
    $strip.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $strip.Dispose()
    Write-Host "[UNIT_5DIR] $UnitId -> $outPath (${CellPx}x${CellPx} x20)"
}

# 1. Era I Primal Core (6 units)
Slice-5DirUnit "raw_unit_t1_gatherer" "primal_t1\t1_gatherer" "t1_gatherer" 48
Slice-5DirUnit "raw_unit_t1_spear"    "primal_t1\t1_spear"    "t1_spear"    48
Slice-5DirUnit "raw_unit_t1_slinger"  "primal_t1\t1_slinger"  "t1_slinger"  48
Slice-5DirUnit "raw_unit_t1_scout"    "primal_t1\t1_scout"    "t1_scout"    64
Slice-5DirUnit "raw_unit_t1_shaman"   "primal_t1\t1_shaman"   "t1_shaman"   48
Slice-5DirUnit "raw_unit_t1_raft"     "primal_t1\t1_raft"     "t1_raft"     64

# 2. Solarian Freeholds T2-T4 (11 units)
Slice-5DirUnit "raw_unit_hum_knight"       "solarian\t2\hum_knight"       "hum_knight"       48
Slice-5DirUnit "raw_unit_hum_arbalest"     "solarian\t2\hum_arbalest"     "hum_arbalest"     48
Slice-5DirUnit "raw_unit_hum_lancer"       "solarian\t2\hum_lancer"       "hum_lancer"       64
Slice-5DirUnit "raw_unit_hum_catapult"     "solarian\t2\hum_catapult"     "hum_catapult"     64
Slice-5DirUnit "raw_unit_hum_frigate"      "solarian\t2\hum_frigate"      "hum_frigate"      64
Slice-5DirUnit "raw_unit_hum_cleric"       "solarian\t3\hum_cleric"       "hum_cleric"       48
Slice-5DirUnit "raw_unit_hum_steamwagon"   "solarian\t3\hum_steamwagon"   "hum_steamwagon"   64
Slice-5DirUnit "raw_unit_hum_mortar"       "solarian\t3\hum_mortar"       "hum_mortar"       64
Slice-5DirUnit "raw_unit_hum_skyclipper"   "solarian\t3\hum_skyclipper"   "hum_skyclipper"   64
Slice-5DirUnit "raw_unit_hum_paladin_mech" "solarian\t4\hum_paladin_mech" "hum_paladin_mech" 64
Slice-5DirUnit "raw_unit_hum_solaris"      "solarian\t4\hum_solaris"      "hum_solaris"      96

# 3. Siege Fortifications (2x4)
$fortBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_siege_fortifications.png"))
$fRows = Find-Bands1D $fortBmp $true 2 40
$fCols = Find-Bands1D $fortBmp $false 4 40
$fortSpecs = @(
    @{ R=0; C=0; Id="bld_palisade";     Sz=48 },
    @{ R=0; C=1; Id="bld_bastion_wall"; Sz=48 },
    @{ R=0; C=2; Id="bld_aegis_wall";   Sz=48 },
    @{ R=0; C=3; Id="bld_smart_gate";   Sz=64 },
    @{ R=1; C=0; Id="bld_watchtower";   Sz=64 },
    @{ R=1; C=1; Id="bld_sky_spear";    Sz=64 },
    @{ R=1; C=2; Id="bld_inferno_tower";Sz=64 },
    @{ R=1; C=3; Id="bld_oil_trench";   Sz=48 }
)
function Get-CleanCellBitmap([System.Drawing.Bitmap]$src, [int]$x0, [int]$y0, [int]$w, [int]$h) {
    $xEnd = [Math]::Min($src.Width, $x0 + $w)
    $yEnd = [Math]::Min($src.Height, $y0 + $h)
    $cw = [Math]::Max(1, $xEnd - $x0)
    $ch = [Math]::Max(1, $yEnd - $y0)
    $vis = New-Object bool[] ($cw * $ch)
    $keep = New-Object bool[] ($cw * $ch)
    $qx = New-Object int[] ($cw * $ch)
    $qy = New-Object int[] ($cw * $ch)

    for ($sy = 0; $sy -lt $ch; $sy++) {
        for ($sx = 0; $sx -lt $cw; $sx++) {
            $idx = $sy * $cw + $sx
            if ($vis[$idx]) { continue }
            if ($src.GetPixel($x0 + $sx, $y0 + $sy).A -le 22) { continue }

            $head = 0; $tail = 0
            $qx[$tail] = $sx; $qy[$tail] = $sy; $tail++
            $vis[$idx] = $true
            $minX = $sx; $maxX = $sx; $minY = $sy; $maxY = $sy

            while ($head -lt $tail) {
                $cx = $qx[$head]; $cy = $qy[$head]; $head++
                if ($cx -lt $minX) { $minX = $cx }
                if ($cx -gt $maxX) { $maxX = $cx }
                if ($cy -lt $minY) { $minY = $cy }
                if ($cy -gt $maxY) { $maxY = $cy }

                for ($dy = -1; $dy -le 1; $dy++) {
                    for ($dx = -1; $dx -le 1; $dx++) {
                        if ($dx -eq 0 -and $dy -eq 0) { continue }
                        $nx = $cx + $dx; $ny = $cy + $dy
                        if ($nx -lt 0 -or $nx -ge $cw -or $ny -lt 0 -or $ny -ge $ch) { continue }
                        $nIdx = $ny * $cw + $nx
                        if ($vis[$nIdx]) { continue }
                        if ($src.GetPixel($x0 + $nx, $y0 + $ny).A -gt 22) {
                            $vis[$nIdx] = $true
                            $qx[$tail] = $nx; $qy[$tail] = $ny; $tail++
                        }
                    }
                }
            }

            $touchesLR = ($minX -le 2 -and $maxX -lt ($cw * 0.25)) -or ($maxX -ge ($cw - 3) -and $minX -gt ($cw * 0.75))
            $touchesTB = ($minY -le 2 -and $maxY -lt ($ch * 0.25)) -or ($maxY -ge ($ch - 3) -and $minY -gt ($ch * 0.75))
            if ($tail -ge 28 -and -not $touchesLR -and -not $touchesTB) {
                for ($k = 0; $k -lt $tail; $k++) {
                    $keep[$qy[$k] * $cw + $qx[$k]] = $true
                }
            }
        }
    }

    $minKx = $cw; $minKy = $ch; $maxKx = -1; $maxKy = -1
    $clean = New-Object System.Drawing.Bitmap($cw, $ch, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    for ($sy = 0; $sy -lt $ch; $sy++) {
        for ($sx = 0; $sx -lt $cw; $sx++) {
            if ($keep[$sy * $cw + $sx]) {
                $clean.SetPixel($sx, $sy, $src.GetPixel($x0 + $sx, $y0 + $sy))
                if ($sx -lt $minKx) { $minKx = $sx }
                if ($sy -lt $minKy) { $minKy = $sy }
                if ($sx -gt $maxKx) { $maxKx = $sx }
                if ($sy -gt $maxKy) { $maxKy = $sy }
            }
        }
    }
    if ($maxKx -lt $minKx) {
        return ,@($clean, (New-Object System.Drawing.Rectangle(0, 0, $cw, $ch)))
    }
    return ,@($clean, (New-Object System.Drawing.Rectangle($minKx, $minKy, ($maxKx - $minKx + 1), ($maxKy - $minKy + 1))))
}

foreach ($fs in $fortSpecs) {
    $ry0 = $fRows[$fs.R][0]; $rh = $fRows[$fs.R][1] - $ry0 + 1
    $cx0 = $fCols[$fs.C][0]; $cw = $fCols[$fs.C][1] - $cx0 + 1
    $res = Get-CleanCellBitmap $fortBmp $cx0 $ry0 $cw $rh
    $cleanBmp = $res[0]
    $bounds = $res[1]
    $cell = Resize-NearestBottomCenter $cleanBmp $bounds $fs.Sz 2
    $cleanBmp.Dispose()
    $dir = Join-Path $UnitsRoot "fortifications\$($fs.Id)"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $cell.Save((Join-Path $dir "$($fs.Id).png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $cell.Dispose()
    Write-Host "[FORT] $($fs.Id) (${($fs.Sz)}px)"
}
$fortBmp.Dispose()

# 4. Solarian Production Buildings (2x3)
$bldBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_solarian_buildings.png"))
$bRows = Find-Bands1D $bldBmp $true 2 40
$bCols = Find-Bands1D $bldBmp $false 3 40
$bldSpecs = @(
    @{ R=0; C=0; Id="bld_command_citadel"; Sz=112 },
    @{ R=0; C=1; Id="bld_barracks";        Sz=88  },
    @{ R=0; C=2; Id="bld_foundry";         Sz=96  },
    @{ R=1; C=0; Id="bld_aether_sanctum";  Sz=96  },
    @{ R=1; C=1; Id="bld_shipyard";        Sz=96  },
    @{ R=1; C=2; Id="bld_extractor";       Sz=64  }
)
foreach ($bs in $bldSpecs) {
    $ry0 = $bRows[$bs.R][0]; $rh = $bRows[$bs.R][1] - $ry0 + 1
    $cx0 = $bCols[$bs.C][0]; $cw = $bCols[$bs.C][1] - $cx0 + 1
    $res = Get-CleanCellBitmap $bldBmp $cx0 $ry0 $cw $rh
    $cleanBmp = $res[0]
    $bounds = $res[1]
    $cell = Resize-NearestBottomCenter $cleanBmp $bounds $bs.Sz 2
    $cleanBmp.Dispose()
    $dir = Join-Path $UnitsRoot "solarian\buildings\$($bs.Id)"
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $cell.Save((Join-Path $dir "$($bs.Id).png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $cell.Dispose()
    Write-Host "[BLD] $($bs.Id) ($($bs.Sz)px)"
}
$bldBmp.Dispose()

# 5. Fantasy VFX & Terrain Scars (4x4)
$vfxBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_fantasy_vfx.png"))
$vRows = Find-Bands1D $vfxBmp $true 4 32
$vCols = Find-Bands1D $vfxBmp $false 4 32
$vfxSpecs = @(
    @{ R=0; C=0; Name="proj_arrow.png";         Sz=32 },
    @{ R=0; C=1; Name="proj_arcane.png";        Sz=32 },
    @{ R=0; C=2; Name="proj_boulder.png";       Sz=32 },
    @{ R=0; C=3; Name="proj_skyspear.png";      Sz=32 },
    @{ R=1; C=0; Name="beam1.png";              Sz=48 },
    @{ R=1; C=1; Name="lightning_arc.png";      Sz=48 },
    @{ R=1; C=2; Name="melee_slash.png";        Sz=48 },
    @{ R=1; C=3; Name="ripple.png";             Sz=48 },
    @{ R=2; C=0; Name="fx_fire_burst.png";      Sz=64 },
    @{ R=2; C=1; Name="fx_frost_shatter.png";   Sz=64 },
    @{ R=2; C=2; Name="fx_aether_overload.png"; Sz=64 },
    @{ R=2; C=3; Name="fx_acid_splash.png";     Sz=64 },
    @{ R=3; C=0; Name="scar_crater.png";        Sz=64 },
    @{ R=3; C=1; Name="scar_scorched.png";      Sz=64 },
    @{ R=3; C=2; Name="scar_broken_ice.png";    Sz=64 },
    @{ R=3; C=3; Name="fx_telegraph_ring.png";  Sz=64 }
)
foreach ($vs in $vfxSpecs) {
    $ry0 = $vRows[$vs.R][0]; $rh = $vRows[$vs.R][1] - $ry0 + 1
    $cx0 = $vCols[$vs.C][0]; $cw = $vCols[$vs.C][1] - $cx0 + 1
    $bounds = Get-AlphaBounds $vfxBmp $cx0 $ry0 $cw $rh
    $cell = Resize-NearestCentered $vfxBmp $bounds $vs.Sz 2
    $cell.Save((Join-Path $VfxDir $vs.Name), [System.Drawing.Imaging.ImageFormat]::Png)
    $cell.Dispose()
}
$vfxBmp.Dispose()

# Generate clean 4-cell procedural scorch_atlas fallback & normal-map shockwave helper in VfxDir
$normalSizes = @(64, 128, 256)
foreach ($nsz in $normalSizes) {
    $nbmp = New-Object System.Drawing.Bitmap($nsz, $nsz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $half = $nsz * 0.5
    for ($y = 0; $y -lt $nsz; $y++) {
        for ($x = 0; $x -lt $nsz; $x++) {
            $dx = ($x - $half) / $half
            $dy = ($y - $half) / $half
            $dist = [Math]::Sqrt($dx * $dx + $dy * $dy)
            if ($dist -ge 0.55 -and $dist -le 0.98) {
                $ring = [Math]::Sin((($dist - 0.55) / 0.43) * [Math]::PI)
                $nx = if ($dist -gt 0.001) { $dx / $dist } else { 0.0 }
                $ny = if ($dist -gt 0.001) { $dy / $dist } else { 0.0 }
                $cr = [int][Math]::Max(0, [Math]::Min(255, 128 + $nx * 100 * $ring))
                $cg = [int][Math]::Max(0, [Math]::Min(255, 128 + $ny * 100 * $ring))
                $ca = [int][Math]::Max(0, [Math]::Min(255, 220 * $ring))
                $nbmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($ca, $cr, $cg, 255))
            } else {
                $nbmp.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(0, 128, 128, 255))
            }
        }
    }
    $nbmp.Save((Join-Path $VfxDir "shockwave_normal_${nsz}.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $nbmp.Dispose()
}

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
$vfxColorPaths = Get-ChildItem -Path $VfxDir -Filter *.png | Where-Object { $_.Name -notlike "shockwave_normal_*" } | ForEach-Object { $_.FullName }
Invoke-AetherPaletteQuantize -Paths (@($UnitsRoot) + $vfxColorPaths) -Mode "sprite" -AlphaThresh 128

Write-Host "ALL SOLARIAN UNITS, SIEGE BUILDINGS & VFX SLICED & QUANTIZED SUCCESSFULLY."
