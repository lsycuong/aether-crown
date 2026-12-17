$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$MonDir = Join-Path $ProjectRoot "game_data\assets\monuments"
$UiDir = Join-Path $ProjectRoot "game_data\assets\ui\aether_crown"
New-Item -ItemType Directory -Force -Path $MonDir, $UiDir | Out-Null

. (Join-Path $PSScriptRoot "quantize_helper.ps1")

function Get-CleanCellBitmap([System.Drawing.Bitmap]$src, [int]$x0, [int]$y0, [int]$w, [int]$h) {
    $xEnd = [Math]::Min($src.Width, $x0 + $w)
    $yEnd = [Math]::Min($src.Height, $y0 + $h)
    $cw = $xEnd - $x0
    $ch = $yEnd - $y0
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

            $touchesLeftOrRight = ($minX -le 1 -and $maxX -lt ($cw * 0.22)) -or ($maxX -ge ($cw - 2) -and $minX -gt ($cw * 0.78))
            $touchesTopOrBottom = ($minY -le 1 -and $maxY -lt ($ch * 0.22)) -or ($maxY -ge ($ch - 2) -and $minY -gt ($ch * 0.78))
            if ($tail -ge 20 -and -not $touchesLeftOrRight -and -not $touchesTopOrBottom) {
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
    $cellW = [int]($src.Width / 4)
    $cellH = [int]($src.Height / 4)
    for ($r = 0; $r -lt 4; $r++) {
        for ($c = 0; $c -lt 4; $c++) {
            $res = Get-CleanCellBitmap $src ($c * $cellW) ($r * $cellH) $cellW $cellH
            $cleanBmp = $res[0]
            $bounds = $res[1]
            $cell = Resize-NearestCentered $cleanBmp $bounds $CellSize $Pad
            $g.DrawImageUnscaled($cell, ($c * $CellSize), ($r * $CellSize))
            $cell.Dispose()
            $cleanBmp.Dispose()
        }
    }
    $src.Dispose()
    $g.Dispose()
    $atlas.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $atlas.Dispose()
    Write-Host "[SLICE] Saved $OutPath ($(4 * $CellSize)x$(4 * $CellSize))"
}

function Extract-CellPng([System.Drawing.Bitmap]$src, [int]$col, [int]$row, [string]$OutPath, [int]$CellSize, [int]$Pad = 0) {
    $cellW = [int]($src.Width / 4)
    $cellH = [int]($src.Height / 4)
    $res = Get-CleanCellBitmap $src ($col * $cellW) ($row * $cellH) $cellW $cellH
    $cell = Resize-NearestCentered $res[0] $res[1] $CellSize $Pad
    $cell.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $cell.Dispose()
    $res[0].Dispose()
}

# 1. Monuments + Academy + VFX Atlas (256x256, 4x4 of 64x64)
$MonAtlas = Join-Path $MonDir "monuments_atlas.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s15_monuments_academy.png") $MonAtlas 64 2

# 2. Officer Portrait 4-Layer Atlas (256x256, 4x4 of 64x64)
$PortraitAtlas = Join-Path $UiDir "ui_officer_portrait_parts.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s15_officer_portraits.png") $PortraitAtlas 64 2

# 3. 32 Mutator Icons Atlas (256x128, 8x4 of 32x32) from raw_s15_mutators_ab + raw_s15_mutators_cd
$MutAbTmp = Join-Path $RawDir "_tmp_mut_ab.png"
$MutCdTmp = Join-Path $RawDir "_tmp_mut_cd.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s15_mutators_ab.png") $MutAbTmp 32 1
Slice-Grid4x4 (Join-Path $RawDir "raw_s15_mutators_cd.png") $MutCdTmp 32 1
$MutAtlas = Join-Path $UiDir "gauntlet_mutator_icons_atlas.png"
$mutBmp = New-Object System.Drawing.Bitmap(256, 128, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$mg = [System.Drawing.Graphics]::FromImage($mutBmp)
$mg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$mg.Clear([System.Drawing.Color]::Transparent)
$ab = [System.Drawing.Bitmap]::new($MutAbTmp)
$cd = [System.Drawing.Bitmap]::new($MutCdTmp)
$mg.DrawImageUnscaled($ab, 0, 0)
$mg.DrawImageUnscaled($cd, 128, 0)
$ab.Dispose(); $cd.Dispose(); $mg.Dispose()
$mutBmp.Save($MutAtlas, [System.Drawing.Imaging.ImageFormat]::Png)
$mutBmp.Dispose()
Remove-Item $MutAbTmp, $MutCdTmp -Force -ErrorAction SilentlyContinue
Write-Host "[SLICE] Saved $MutAtlas (256x128)"

# 4. UI 9-Slice Frames & Session 15 Icons
$UiFramesRaw = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_s15_ui_frames.png"))
$Academy9s = Join-Path $UiDir "ui_academy_ledger_9s.png"
$Chronicle9s = Join-Path $UiDir "ui_chronicle_book_9s.png"
$Dynasty9s = Join-Path $UiDir "ui_dynasty_node_9s.png"
Extract-CellPng $UiFramesRaw 0 0 $Academy9s 64 0
Extract-CellPng $UiFramesRaw 1 0 $Chronicle9s 64 0
Extract-CellPng $UiFramesRaw 2 0 $Dynasty9s 64 0
$UiFramesRaw.Dispose()

$S15UiIcons = Join-Path $UiDir "session15_ui_icons_atlas.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s15_ui_frames.png") $S15UiIcons 32 1

Invoke-AetherPaletteQuantize -Mode "sprite" -Paths @($MonAtlas, $PortraitAtlas, $MutAtlas, $S15UiIcons)
Invoke-AetherPaletteQuantize -Mode "ui" -Paths @($Academy9s, $Chronicle9s, $Dynasty9s)

Write-Host "ALL SESSION 15 ASSETS SLICED & PALETTE-QUANTIZED."
