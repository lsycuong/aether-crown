$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$DungeonDir = Join-Path $ProjectRoot "game_data\assets\dungeons"
$WaygateDir = Join-Path $ProjectRoot "game_data\assets\waygates"
$RigOutDir = Join-Path $ProjectRoot "game_data\assets\rig_parts"
$UiDir = Join-Path $ProjectRoot "game_data\assets\ui\aether_crown"
New-Item -ItemType Directory -Force -Path $DungeonDir, $WaygateDir, $RigOutDir, $UiDir | Out-Null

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
            if ($tail -ge 24 -and -not $touchesLeftOrRight -and -not $touchesTopOrBottom) {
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

function Slice-VaultTilesets([string]$RawPath) {
    $src = [System.Drawing.Bitmap]::new($RawPath)
    $cellW = [int]($src.Width / 4)
    $cellH = [int]($src.Height / 4)
    $names = @("tiles_vault_rune.png", "tiles_vault_dragon.png", "tiles_vault_warren.png", "tiles_vault_spire.png")

    for ($r = 0; $r -lt 4; $r++) {
        $outPath = Join-Path $DungeonDir $names[$r]
        $strip = New-Object System.Drawing.Bitmap(128, 32, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($strip)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        for ($c = 0; $c -lt 4; $c++) {
            $inset = 22
            $srcRect = New-Object System.Drawing.Rectangle(($c * $cellW + $inset), ($r * $cellH + $inset), ($cellW - $inset * 2), ($cellH - $inset * 2))
            $dstRect = New-Object System.Drawing.Rectangle(($c * 32), 0, 32, 32)
            $g.DrawImage($src, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
        }
        $g.Dispose()
        $strip.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $strip.Dispose()
        Write-Host "[SLICE] Saved $outPath (128x32)"
    }
    $src.Dispose()
}

function Slice-Single9Slice([string]$RawPath, [string]$OutPath, [int]$Size = 64) {
    $src = [System.Drawing.Bitmap]::new($RawPath)
    $res = Get-CleanCellBitmap $src 0 0 $src.Width $src.Height
    $cleanBmp = $res[0]
    $bounds = $res[1]
    $outBmp = Resize-NearestCentered $cleanBmp $bounds $Size 0
    $outBmp.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $outBmp.Dispose()
    $cleanBmp.Dispose()
    $src.Dispose()
    Write-Host "[SLICE] Saved $OutPath (${Size}x${Size})"
}

Slice-VaultTilesets (Join-Path $RawDir "raw_s12_vault_tiles.png")

$TrapsAtlas = Join-Path $DungeonDir "vault_traps_props_atlas.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s12_traps_props.png") $TrapsAtlas 48 2

$BossAtlas = Join-Path $RigOutDir "vault_bosses_parts_atlas.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s12_vault_bosses.png") $BossAtlas 96 4

$WaygateAtlas = Join-Path $WaygateDir "waygates_dioramas_atlas.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s12_waygates_dioramas.png") $WaygateAtlas 96 3

$CodexIconsAtlas = Join-Path $UiDir "codex_icons_atlas.png"
Slice-Grid4x4 (Join-Path $RawDir "raw_s12_codex_icons.png") $CodexIconsAtlas 32 2

$Journal9s = Join-Path $UiDir "ui_codex_journal_9s.png"
$Lens9s = Join-Path $UiDir "ui_waygate_lens_9s.png"
Slice-Single9Slice (Join-Path $RawDir "raw_ui_codex_journal_9s.png") $Journal9s 64
Slice-Single9Slice (Join-Path $RawDir "raw_ui_waygate_lens_9s.png") $Lens9s 64

# Apply AetherMasterPalette 32-color quantization (zero dither, hard alpha <128 -> 0, orphan cleanup)
Invoke-AetherPaletteQuantize -Mode "terrain" -Paths @(
    (Join-Path $DungeonDir "tiles_vault_rune.png"),
    (Join-Path $DungeonDir "tiles_vault_dragon.png"),
    (Join-Path $DungeonDir "tiles_vault_warren.png"),
    (Join-Path $DungeonDir "tiles_vault_spire.png")
)
Invoke-AetherPaletteQuantize -Mode "sprite" -Paths @($TrapsAtlas, $BossAtlas, $WaygateAtlas, $CodexIconsAtlas)
Invoke-AetherPaletteQuantize -Mode "ui" -Paths @($Journal9s, $Lens9s)

Write-Host "ALL SESSION 12 ASSETS SLICED & PALETTE-QUANTIZED."
