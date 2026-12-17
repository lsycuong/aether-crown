$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
$OutDir = "$PSScriptRoot\..\..\game_data\assets\tilesets\aether_world"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

function Get-AlphaBounds([System.Drawing.Bitmap]$bmp, [int]$x0, [int]$y0, [int]$w, [int]$h) {
    $minX = $x0 + $w
    $minY = $y0 + $h
    $maxX = $x0 - 1
    $maxY = $y0 - 1
    $xEnd = [Math]::Min($bmp.Width, $x0 + $w)
    $yEnd = [Math]::Min($bmp.Height, $y0 + $h)
    for ($y = $y0; $y -lt $yEnd; $y++) {
        for ($x = $x0; $x -lt $xEnd; $x++) {
            $c = $bmp.GetPixel($x, $y)
            if ($c.A -gt 20) {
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

function Downscale-TerrainCell([System.Drawing.Bitmap]$src, [int]$cx, [int]$cy, [int]$cellW, [int]$cellH, [int]$dstSize, [int]$row, [int]$col) {
    # Crop inner 88% of cell to eliminate any edge bleed between AI grid cells, then area-average downscale to dstSize x dstSize (eliminates speckle aliasing)
    $marginX = [int]($cellW * 0.06)
    $marginY = [int]($cellH * 0.06)
    $srcRect = New-Object System.Drawing.Rectangle(($cx + $marginX), ($cy + $marginY), ($cellW - 2 * $marginX), ($cellH - 2 * $marginY))

    $dst = New-Object System.Drawing.Bitmap($dstSize, $dstSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle(0, 0, $dstSize, $dstSize)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()

    # Painterly 2D RTS Ground Post-Processing (rich natural color, soft anti-speckle, 0px black crack outlines, seamless 80x80 swatch):
    $isWalkableGround = ($col -eq 0 -or $col -eq 1 -or ($row -eq 0 -and $col -eq 2) -or ($row -eq 1 -and $col -eq 3))
    $desatKeep = if ($isWalkableGround) { 0.90 } else { 0.94 }       # preserve vibrant meadow green, warm stone, rich water
    $contrastScale = if ($isWalkableGround) { 0.85 } else { 0.90 }   # preserve multi-shade pixel clusters across 32-color quantization
    $smoothAlpha = if ($isWalkableGround) { 0.14 } else { 0.08 }     # gentle anti-aliasing only

    $w = $dstSize
    $h = $dstSize
    $bufR = New-Object double[] ($w * $h)
    $bufG = New-Object double[] ($w * $h)
    $bufB = New-Object double[] ($w * $h)

    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            $p = $dst.GetPixel($x, $y)
            $idx = $y * $w + $x
            $bufR[$idx] = [double]$p.R
            $bufG[$idx] = [double]$p.G
            $bufB[$idx] = [double]$p.B
        }
    }

    # Pass 0: Make 80x80 cell seamlessly tileable across X and Y (cross-fade outer 6px strip with opposite edge)
    $seamW = 6
    $tileR = [double[]]$bufR.Clone()
    $tileG = [double[]]$bufG.Clone()
    $tileB = [double[]]$bufB.Clone()
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $seamW; $x++) {
            $t = ($seamW - $x) / ([double]$seamW * 2.0)
            $iL = $y * $w + $x
            $iR = $y * $w + ($w - 1 - $x)
            $rL = $bufR[$iL] * (1.0 - $t) + $bufR[$iR] * $t
            $gL = $bufG[$iL] * (1.0 - $t) + $bufG[$iR] * $t
            $bL = $bufB[$iL] * (1.0 - $t) + $bufB[$iR] * $t
            $rR = $bufR[$iR] * (1.0 - $t) + $bufR[$iL] * $t
            $gR = $bufG[$iR] * (1.0 - $t) + $bufG[$iL] * $t
            $bR = $bufB[$iR] * (1.0 - $t) + $bufB[$iL] * $t
            $tileR[$iL] = $rL; $tileG[$iL] = $gL; $tileB[$iL] = $bL
            $tileR[$iR] = $rR; $tileG[$iR] = $gR; $tileB[$iR] = $bR
        }
    }
    $bufR = [double[]]$tileR.Clone(); $bufG = [double[]]$tileG.Clone(); $bufB = [double[]]$tileB.Clone()
    for ($x = 0; $x -lt $w; $x++) {
        for ($y = 0; $y -lt $seamW; $y++) {
            $t = ($seamW - $y) / ([double]$seamW * 2.0)
            $iT = $y * $w + $x
            $iB = ($h - 1 - $y) * $w + $x
            $rT = $bufR[$iT] * (1.0 - $t) + $bufR[$iB] * $t
            $gT = $bufG[$iT] * (1.0 - $t) + $bufG[$iB] * $t
            $bT = $bufB[$iT] * (1.0 - $t) + $bufB[$iB] * $t
            $rB = $bufR[$iB] * (1.0 - $t) + $bufR[$iT] * $t
            $gB = $bufG[$iB] * (1.0 - $t) + $bufG[$iT] * $t
            $bB = $bufB[$iB] * (1.0 - $t) + $bufB[$iT] * $t
            $tileR[$iT] = $rT; $tileG[$iT] = $gT; $tileB[$iT] = $bT
            $tileR[$iB] = $rB; $tileG[$iB] = $gB; $tileB[$iB] = $bB
        }
    }
    $bufR = $tileR; $bufG = $tileG; $bufB = $tileB

    # Pass 1: Gentle 3x3 anti-speckle pass (toroidal wrap)
    $smR = New-Object double[] ($w * $h)
    $smG = New-Object double[] ($w * $h)
    $smB = New-Object double[] ($w * $h)
    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            $sumR = 0.0; $sumG = 0.0; $sumB = 0.0
            for ($oy = -1; $oy -le 1; $oy++) {
                $ny = ($y + $oy + $h) % $h
                for ($ox = -1; $ox -le 1; $ox++) {
                    $nx = ($x + $ox + $w) % $w
                    $nIdx = $ny * $w + $nx
                    $sumR += $bufR[$nIdx]; $sumG += $bufG[$nIdx]; $sumB += $bufB[$nIdx]
                }
            }
            $idx = $y * $w + $x
            $avgR = $sumR / 9.0; $avgG = $sumG / 9.0; $avgB = $sumB / 9.0
            $smR[$idx] = $bufR[$idx] * (1.0 - $smoothAlpha) + $avgR * $smoothAlpha
            $smG[$idx] = $bufG[$idx] * (1.0 - $smoothAlpha) + $avgG * $smoothAlpha
            $smB[$idx] = $bufB[$idx] * (1.0 - $smoothAlpha) + $avgB * $smoothAlpha
        }
    }

    # Compute tile mean RGB & luminance
    $meanR = 0.0; $meanG = 0.0; $meanB = 0.0
    for ($i = 0; $i -lt ($w * $h); $i++) {
        $meanR += $smR[$i]; $meanG += $smG[$i]; $meanB += $smB[$i]
    }
    $count = [double]($w * $h)
    $meanR /= $count; $meanG /= $count; $meanB /= $count
    $meanL = 0.299 * $meanR + 0.587 * $meanG + 0.114 * $meanB

    # Slight warmth/freshness boost on WindmillHeartlands meadow grass (row 0, col 0) and stone plaza (row 0, col 2)
    if ($row -eq 0 -and $col -eq 0) {
        $meanG = [Math]::Min(210.0, $meanG * 1.07)
        $meanL = 0.299 * $meanR + 0.587 * $meanG + 0.114 * $meanB
    } elseif ($row -eq 0 -and $col -eq 2) {
        $meanR = [Math]::Min(215.0, $meanR * 1.06)
        $meanG = [Math]::Min(210.0, $meanG * 1.04)
        $meanL = 0.299 * $meanR + 0.587 * $meanG + 0.114 * $meanB
    }

    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            $idx = $y * $w + $x
            # 1) Balanced contrast toward tile mean
            $r = $meanR + ($smR[$idx] - $meanR) * $contrastScale
            $gVal = $meanG + ($smG[$idx] - $meanG) * $contrastScale
            $b = $meanB + ($smB[$idx] - $meanB) * $contrastScale

            # 2) Subtle desaturation (10%) so buildings & Chibi stay focal while ground stays rich
            $l = 0.299 * $r + 0.587 * $gVal + 0.114 * $b
            $r = $l + ($r - $l) * $desatKeep
            $gVal = $l + ($gVal - $l) * $desatKeep
            $b = $l + ($b - $l) * $desatKeep

            # 3) Lift harsh black cracks/outlines cleanly while preserving visible painterly texture
            if ($isWalkableGround -and $meanL -gt 1.0) {
                $curL = [Math]::Max(1.0, 0.299 * $r + 0.587 * $gVal + 0.114 * $b)
                $minBand = $meanL * 0.68
                $maxBand = $meanL * 1.30
                if ($curL -lt $minBand) {
                    $sc = $minBand / $curL
                    $r *= $sc; $gVal *= $sc; $b *= $sc
                } elseif ($curL -gt $maxBand) {
                    $sc = $maxBand / $curL
                    $r *= $sc; $gVal *= $sc; $b *= $sc
                }
            }

            $ri = [Math]::Max(0, [Math]::Min(255, [int][Math]::Round($r)))
            $gi = [Math]::Max(0, [Math]::Min(255, [int][Math]::Round($gVal)))
            $bi = [Math]::Max(0, [Math]::Min(255, [int][Math]::Round($b)))
            $dst.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(255, $ri, $gi, $bi))
        }
    }
    return $dst
}

function Downscale-PropBottomCenter([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstSize) {
    $dst = New-Object System.Drawing.Bitmap($dstSize, $dstSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = 2
    $avail = $dstSize - $pad * 2
    $scale = [Math]::Min($avail / [double]$srcRect.Width, $avail / [double]$srcRect.Height)
    $drawW = [Math]::Max(4, [int][Math]::Round($srcRect.Width * $scale))
    $drawH = [Math]::Max(4, [int][Math]::Round($srcRect.Height * $scale))
    $dx = [int](($dstSize - $drawW) / 2)
    $dy = $dstSize - $pad - $drawH # Bottom-Center Pivot (SYS_10)
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

# 1. Build 8-Biome Terrain Atlas: 8 rows (biomes 0..7) x 4 cols (ground, detail, water/lava, cliff) @ 80x80 px (4x4 seamless world-tiled swatches)
$tilePx = 80
$terrainAtlasW = 4 * $tilePx
$terrainAtlasH = 8 * $tilePx
$terrainAtlas = New-Object System.Drawing.Bitmap($terrainAtlasW, $terrainAtlasH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$tg = [System.Drawing.Graphics]::FromImage($terrainAtlas)
$tg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy

$b1 = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_biomes_1_4.png"))
$b2 = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_biomes_5_8.png"))

$biomeNames = @(
    "WindmillHeartlands", "IronspineCanyons", "BrimstoneMarshes", "TempestArchipelago",
    "PrismfrostTundra", "CinderforgeWastes", "MycelialCanopy", "AbyssalScar"
)
$colRoles = @("ground", "detail", "liquid", "cliff")
$terrainManifest = [ordered]@{ tileSize = $tilePx; cols = 4; rows = 8; biomes = [ordered]@{} }

for ($row = 0; $row -lt 8; $row++) {
    $srcBmp = if ($row -lt 4) { $b1 } else { $b2 }
    $srcRow = $row % 4
    $cellW = [int]($srcBmp.Width / 4)
    $cellH = [int]($srcBmp.Height / 4)
    $bEntry = [ordered]@{}
    for ($col = 0; $col -lt 4; $col++) {
        $tile = Downscale-TerrainCell $srcBmp ($col * $cellW) ($srcRow * $cellH) $cellW $cellH $tilePx $row $col
        $dstX = $col * $tilePx
        $dstY = $row * $tilePx
        $tg.DrawImageUnscaled($tile, $dstX, $dstY)
        $tile.Dispose()
        $bEntry[$colRoles[$col]] = [ordered]@{ x = $dstX; y = $dstY; w = $tilePx; h = $tilePx }
    }
    $terrainManifest.biomes[$biomeNames[$row]] = $bEntry
}
$tg.Dispose()
$b1.Dispose()
$b2.Dispose()

$terrainAtlasPath = Join-Path $OutDir "biome_terrain_atlas.png"
$terrainAtlas.Save($terrainAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$terrainAtlas.Dispose()
($terrainManifest | ConvertTo-Json -Depth 5) | Set-Content -Path (Join-Path $OutDir "biome_terrain_manifest.json") -Encoding UTF8
Write-Host "[WORLD_ATLAS] Saved $terrainAtlasPath (${terrainAtlasW}x${terrainAtlasH})"

# 2. Build Living Resources Atlas: 4 rows (Tree, MushroomTree, Rock, AetherDeposit) x 4 cols (Full, Half, Depleted, Regrow) @ 48x48 px (Bottom-Center)
$propCellPx = 48
$propAtlasW = 4 * $propCellPx
$propAtlasH = 4 * $propCellPx
$propAtlas = New-Object System.Drawing.Bitmap($propAtlasW, $propAtlasH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$pg = [System.Drawing.Graphics]::FromImage($propAtlas)
$pg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$pg.Clear([System.Drawing.Color]::Transparent)

$pBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_living_resources.png"))
$pCellW = [int]($pBmp.Width / 4)
$pCellH = [int]($pBmp.Height / 4)
$propKinds = @("Tree", "MushroomTree", "Rock", "AetherDeposit")
$propStates = @("Full", "Half", "Depleted", "Regrow")
$propManifest = [ordered]@{ cellSize = $propCellPx; cols = 4; rows = 4; kinds = [ordered]@{} }

for ($r = 0; $r -lt 4; $r++) {
    $kEntry = [ordered]@{}
    for ($c = 0; $c -lt 4; $c++) {
        $padCell = 6
        $bounds = Get-AlphaBounds $pBmp ($c * $pCellW + $padCell) ($r * $pCellH + $padCell) ($pCellW - $padCell * 2) ($pCellH - $padCell * 2)
        $cell = Downscale-PropBottomCenter $pBmp $bounds $propCellPx
        $dstX = $c * $propCellPx
        $dstY = $r * $propCellPx
        $pg.DrawImageUnscaled($cell, $dstX, $dstY)
        $cell.Dispose()
        $kEntry[$propStates[$c]] = [ordered]@{ x = $dstX; y = $dstY; w = $propCellPx; h = $propCellPx }
    }
    $propManifest.kinds[$propKinds[$r]] = $kEntry
}
$pg.Dispose()
$pBmp.Dispose()

$propAtlasPath = Join-Path $OutDir "living_resources_atlas.png"
$propAtlas.Save($propAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$propAtlas.Dispose()
($propManifest | ConvertTo-Json -Depth 5) | Set-Content -Path (Join-Path $OutDir "living_resources_manifest.json") -Encoding UTF8

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
Invoke-AetherPaletteQuantize -Paths @($terrainAtlasPath) -Mode "terrain"
Invoke-AetherPaletteQuantize -Paths @($propAtlasPath) -Mode "sprite" -AlphaThresh 128
Write-Host "[PROP_ATLAS] Saved $propAtlasPath (${propAtlasW}x${propAtlasH}) [QUANTIZED]"
