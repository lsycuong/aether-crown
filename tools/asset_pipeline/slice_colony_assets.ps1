param([switch]$LegacySheets)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$ProjectRoot = "$PSScriptRoot\..\.."
$RawDir = Join-Path $ProjectRoot "tools\asset_pipeline\raw"
$UiDir = Join-Path $ProjectRoot "game_data\assets\ui\aether_crown"
$CitDir = Join-Path $ProjectRoot "game_data\assets\citizens"
$SetDir = Join-Path $ProjectRoot "game_data\assets\settlements"

New-Item -ItemType Directory -Force -Path $UiDir, $CitDir, $SetDir | Out-Null

function Get-AlphaBounds([System.Drawing.Bitmap]$bmp, [int]$x0, [int]$y0, [int]$w, [int]$h) {
    $minX = $x0 + $w; $minY = $y0 + $h; $maxX = $x0 - 1; $maxY = $y0 - 1
    $xEnd = [Math]::Min($bmp.Width, $x0 + $w)
    $yEnd = [Math]::Min($bmp.Height, $y0 + $h)
    for ($y = $y0; $y -lt $yEnd; $y++) {
        for ($x = $x0; $x -lt $xEnd; $x++) {
            if ($bmp.GetPixel($x, $y).A -gt 18) {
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

function Resize-NearestBottomCenter([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstW, [int]$dstH, [int]$pad = 2) {
    $dst = New-Object System.Drawing.Bitmap($dstW, $dstH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    $availW = $dstW - $pad * 2
    $availH = $dstH - $pad * 2
    $scale = [Math]::Min($availW / [double]$srcRect.Width, $availH / [double]$srcRect.Height)
    $drawW = [Math]::Max(2, [int][Math]::Round($srcRect.Width * $scale))
    $drawH = [Math]::Max(2, [int][Math]::Round($srcRect.Height * $scale))
    $dx = [int](($dstW - $drawW) / 2)
    $dy = $dstH - $pad - $drawH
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
    $drawW = [Math]::Max(2, [int][Math]::Round($srcRect.Width * $scale))
    $drawH = [Math]::Max(2, [int][Math]::Round($srcRect.Height * $scale))
    $dx = [int](($dstSize - $drawW) / 2)
    $dy = [int](($dstSize - $drawH) / 2)
    $g.DrawImage($src, (New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)), $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

function Write-MultiSizeIco([System.Drawing.Bitmap]$srcBmp, [System.Drawing.Rectangle]$bounds, [string]$icoPath) {
    $sizes = @(256, 128, 64, 32, 16)
    $pngBlobs = @()
    foreach ($sz in $sizes) {
        $resized = Resize-NearestCentered $srcBmp $bounds $sz ([Math]::Max(1, [int]($sz / 32)))
        $ms = New-Object System.IO.MemoryStream
        $resized.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $pngBlobs += ,$ms.ToArray()
        $ms.Dispose()
        $resized.Dispose()
    }

    $fs = [System.IO.File]::Create($icoPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    $bw.Write([uint16]0) # Reserved
    $bw.Write([uint16]1) # Type = ICO
    $bw.Write([uint16]$sizes.Count)

    $offset = 6 + 16 * $sizes.Count
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $sz = $sizes[$i]
        $blob = $pngBlobs[$i]
        $dimByte = if ($sz -eq 256) { [byte]0 } else { [byte]$sz }
        $bw.Write($dimByte)
        $bw.Write($dimByte)
        $bw.Write([byte]0) # ColorCount
        $bw.Write([byte]0) # Reserved
        $bw.Write([uint16]1) # Planes
        $bw.Write([uint16]32) # BitCount
        $bw.Write([uint32]$blob.Length)
        $bw.Write([uint32]$offset)
        $offset += $blob.Length
    }
    foreach ($blob in $pngBlobs) {
        $bw.Write($blob)
    }
    $bw.Dispose()
    $fs.Dispose()
}

# 1. Official AETHER CROWN Icon (.png + multi-res .ico) & Title Crest
$iconBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_aether_crown_icon.png"))
$iconBounds = Get-AlphaBounds $iconBmp 0 0 $iconBmp.Width $iconBmp.Height

$appPng = Resize-NearestCentered $iconBmp $iconBounds 256 6
$appPng.Save((Join-Path $ProjectRoot "icon.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$appPng.Dispose()

$crestPng = Resize-NearestCentered $iconBmp $iconBounds 128 3
$crestPng.Save((Join-Path $UiDir "aether_crown_crest.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$crestPng.Dispose()

# Replace raw_crest.png with raw_aether_crown_icon.png so slice_ui_assets.ps1 packs the new crest into ui_mega_atlas.png
Copy-Item (Join-Path $RawDir "raw_aether_crown_icon.png") (Join-Path $RawDir "raw_crest.png") -Force

Write-MultiSizeIco $iconBmp $iconBounds (Join-Path $ProjectRoot "icon.ico")
$iconBmp.Dispose()
Write-Host "[ICON_OK] Built res://icon.png (256x256), res://icon.ico (5 sizes), and aether_crown_crest.png (128x128)"

# 2. Citizen Chibi 8-Dir Atlas (8 cols x 10 rows @ 48x48 = 384x480)
#    Rows 0..4 (N, NE, E, SE, S): Cols 0..3 = Male (Idle, Walk1, Walk2, CarryFlower) | Cols 4..7 = Female (Idle, Walk1, Walk2, Dance)
#    Rows 5..9 (N, NE, E, SE, S): Cols 0..3 = Child | Cols 4..7 = Elder
$cellPx = 48
$citAtlas = New-Object System.Drawing.Bitmap((8 * $cellPx), (10 * $cellPx), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$cg = [System.Drawing.Graphics]::FromImage($citAtlas)
$cg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$cg.Clear([System.Drawing.Color]::Transparent)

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
            if ($tail -ge 24 -and -not $touchesLR -and -not $touchesTB) {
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

function Blit-Cell([System.Drawing.Graphics]$g, [System.Drawing.Bitmap]$src, [int]$srcCols, [int]$srcRows, [int]$sc, [int]$sr, [int]$dc, [int]$dr, [int]$size, [int]$pad = 2) {
    $cw = [int]($src.Width / $srcCols)
    $ch = [int]($src.Height / $srcRows)
    $res = Get-CleanCellBitmap $src ($sc * $cw + 2) ($sr * $ch + 2) ($cw - 4) ($ch - 4)
    $cleanBmp = $res[0]
    $bounds = $res[1]
    $sub = Resize-NearestBottomCenter $cleanBmp $bounds $size $size $pad
    $g.DrawImageUnscaled($sub, ($dc * $size), ($dr * $size))
    $sub.Dispose()
    $cleanBmp.Dispose()
}

$mBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_citizen_male_5dir.png"))
for ($r = 0; $r -lt 5; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        Blit-Cell $cg $mBmp 4 5 $c $r $c $r $cellPx 2
    }
}
$mBmp.Dispose()

$fBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_citizen_female_5dir.png"))
for ($r = 0; $r -lt 5; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        Blit-Cell $cg $fBmp 4 5 $c $r (4 + $c) $r $cellPx 2
    }
}
$fBmp.Dispose()

# Child (rows 0..1 of raw_citizen_child_elder) & Elder (rows 2..3)
$ceBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_citizen_child_elder.png"))
# Child dir mapping to rows 5..9 (N, NE, E, SE, S):
# N=(2,1), NE=(1,1), E=(3,0), SE=(0,1), S=(0,0) ; anim cols: Idle, Walk(1,0), Play(2,0), Sit(3,1)
$childDirCells = @(
    @(@(2,1), @(2,1), @(2,0), @(3,1)), # N
    @(@(1,1), @(1,1), @(2,0), @(3,1)), # NE
    @(@(3,0), @(3,0), @(2,0), @(3,1)), # E
    @(@(0,1), @(0,1), @(2,0), @(3,1)), # SE
    @(@(0,0), @(1,0), @(2,0), @(3,1))  # S
)
for ($d = 0; $d -lt 5; $d++) {
    for ($c = 0; $c -lt 4; $c++) {
        $pair = $childDirCells[$d][$c]
        Blit-Cell $cg $ceBmp 4 4 $pair[0] $pair[1] $c (5 + $d) $cellPx 4
    }
}

# Elder dir mapping to rows 5..9 (N, NE, E, SE, S):
# N=(0,3), NE=(3,2), E=(2,2), SE=(1,2), S=(0,2) ; cols: Idle, Walk(1,3), Sick(2,3), Strike(3,3)
$elderDirCells = @(
    @(@(0,3), @(1,3), @(2,3), @(3,3)), # N
    @(@(3,2), @(1,3), @(2,3), @(3,3)), # NE
    @(@(2,2), @(1,3), @(2,3), @(3,3)), # E
    @(@(1,2), @(1,3), @(2,3), @(3,3)), # SE
    @(@(0,2), @(1,3), @(2,3), @(3,3))  # S
)
for ($d = 0; $d -lt 5; $d++) {
    for ($c = 0; $c -lt 4; $c++) {
        $pair = $elderDirCells[$d][$c]
        Blit-Cell $cg $ceBmp 4 4 $pair[0] $pair[1] (4 + $c) (5 + $d) $cellPx 2
    }
}
$ceBmp.Dispose()
$cg.Dispose()

$citAtlasPath = Join-Path $CitDir "citizen_chibi_atlas.png"
if ($LegacySheets) {
    $citAtlas.Save($citAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
    $citManifest = [ordered]@{
        cellSize = $cellPx; cols = 8; rows = 10
        directions = @("N", "NE", "E", "SE", "S")
        archetypes = [ordered]@{
            Male   = @{ colStart = 0; rowStart = 0; actions = @("Idle", "Walk1", "Walk2", "CarryFlower") }
            Female = @{ colStart = 4; rowStart = 0; actions = @("Idle", "Walk1", "Walk2", "Dance") }
            Child  = @{ colStart = 0; rowStart = 5; actions = @("Idle", "Walk", "Play", "Sit") }
            Elder  = @{ colStart = 4; rowStart = 5; actions = @("Idle", "Walk", "Sick", "Strike") }
        }
    }
    ($citManifest | ConvertTo-Json -Depth 4) | Set-Content -Path (Join-Path $CitDir "citizen_chibi_manifest.json") -Encoding UTF8
    Write-Host "[CITIZEN_ATLAS] Saved $citAtlasPath (384x480)"
} else {
    Write-Host "[CITIZEN_ATLAS] Skipped deprecated citizen_chibi_atlas.png (modular rig uses char_parts_atlas.png)"
}
$citAtlas.Dispose()

# 3. Settlement & Colony Buildings Atlas (4x4 @ 96x96 = 384x384)
$bCell = 96
$setAtlas = New-Object System.Drawing.Bitmap((4 * $bCell), (4 * $bCell), [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$sg = [System.Drawing.Graphics]::FromImage($setAtlas)
$sg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$sg.Clear([System.Drawing.Color]::Transparent)

$sbBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_settlement_buildings.png"))
for ($r = 0; $r -lt 4; $r++) {
    for ($c = 0; $c -lt 4; $c++) {
        Blit-Cell $sg $sbBmp 4 4 $c $r $c $r $bCell 3
    }
}
$sbBmp.Dispose()
$sg.Dispose()

$setAtlasPath = Join-Path $SetDir "settlement_atlas.png"
$setAtlas.Save($setAtlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$setAtlas.Dispose()

$setManifest = [ordered]@{
    cellSize = $bCell; cols = 4; rows = 4
    cells = [ordered]@{
        SettlementT1     = @{ col = 0; row = 0 }
        SettlementT2     = @{ col = 1; row = 0 }
        SettlementT3     = @{ col = 2; row = 0 }
        ConvoyCart       = @{ col = 3; row = 0 }
        FarmSpring       = @{ col = 0; row = 1 }
        FarmSummer       = @{ col = 1; row = 1 }
        FarmAutumn       = @{ col = 2; row = 1 }
        FarmWinter       = @{ col = 3; row = 1 }
        TentIdle         = @{ col = 0; row = 2 }
        TentHeart        = @{ col = 1; row = 2 }
        Kitchen          = @{ col = 2; row = 2 }
        DanceFloor       = @{ col = 3; row = 2 }
        HospitalSanctum  = @{ col = 0; row = 3 }
        Cemetery         = @{ col = 1; row = 3 }
        FlowerBushFull   = @{ col = 2; row = 3 }
        FlowerBushPicked = @{ col = 3; row = 3 }
    }
}
($setManifest | ConvertTo-Json -Depth 4) | Set-Content -Path (Join-Path $SetDir "settlement_manifest.json") -Encoding UTF8
Write-Host "[SETTLEMENT_ATLAS] Saved $setAtlasPath (384x384)"

# 4. Citizen Status Bubbles Atlas (6x1 @ 24x24 = 144x24) + Pixel Gauntlet Cursor (32x32)
$bubPx = 24
$bubAtlas = New-Object System.Drawing.Bitmap((6 * $bubPx), $bubPx, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$bg = [System.Drawing.Graphics]::FromImage($bubAtlas)
$bg.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$bg.Clear([System.Drawing.Color]::Transparent)

$bbBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_citizen_bubbles.png"))
$bubMap = @(
    @(0,0), @(1,0), @(2,0), @(3,0), @(0,1), @(1,1) # Hungry, Sad, Sick, Flower, Strike, HeartFx
)
$bwCell = [int]($bbBmp.Width / 4)
$bhCell = [int]($bbBmp.Height / 2)
for ($i = 0; $i -lt $bubMap.Count; $i++) {
    $sc = $bubMap[$i][0]; $sr = $bubMap[$i][1]
    $bounds = Get-AlphaBounds $bbBmp ($sc * $bwCell + 4) ($sr * $bhCell + 4) ($bwCell - 8) ($bhCell - 8)
    $sub = Resize-NearestCentered $bbBmp $bounds $bubPx 1
    $bg.DrawImageUnscaled($sub, ($i * $bubPx), 0)
    $sub.Dispose()
}
$bg.Dispose()
$bubAtlas.Save((Join-Path $CitDir "citizen_bubbles_atlas.png"), [System.Drawing.Imaging.ImageFormat]::Png)
$bubAtlas.Dispose()

# Pixel Gauntlet Cursor (col 2, row 1 -> 32x32)
$curBounds = Get-AlphaBounds $bbBmp (2 * $bwCell + 4) (1 * $bhCell + 4) ($bwCell - 8) ($bhCell - 8)
$curBmp = Resize-NearestCentered $bbBmp $curBounds 32 1
$curPath = Join-Path $UiDir "cursor_pointer.png"
$curBmp.Save($curPath, [System.Drawing.Imaging.ImageFormat]::Png)
$curBmp.Dispose()
$bbBmp.Dispose()

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
$quantList = @(
    (Join-Path $ProjectRoot "icon.png"),
    (Join-Path $UiDir "aether_crown_crest.png"),
    $setAtlasPath,
    (Join-Path $CitDir "citizen_bubbles_atlas.png"),
    $curPath
)
if ($LegacySheets) { $quantList += $citAtlasPath }
Invoke-AetherPaletteQuantize -Paths $quantList -Mode "sprite" -AlphaThresh 128

Write-Host "[BUBBLES_AND_CURSOR_OK]"
