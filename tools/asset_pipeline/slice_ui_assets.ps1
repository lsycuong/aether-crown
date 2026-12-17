$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing

$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
$OutDir = "$PSScriptRoot\..\..\game_data\assets\ui\aether_crown"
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
            if ($c.A -gt 18) {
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

function Resize-Nearest([System.Drawing.Bitmap]$src, [System.Drawing.Rectangle]$srcRect, [int]$dstW, [int]$dstH, [bool]$preserveAspect) {
    $dst = New-Object System.Drawing.Bitmap($dstW, $dstH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dst)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)

    if ($preserveAspect) {
        $scale = [Math]::Min($dstW / [double]$srcRect.Width, $dstH / [double]$srcRect.Height)
        $drawW = [Math]::Max(1, [int][Math]::Round($srcRect.Width * $scale))
        $drawH = [Math]::Max(1, [int][Math]::Round($srcRect.Height * $scale))
        $dx = [int](($dstW - $drawW) / 2)
        $dy = [int](($dstH - $drawH) / 2)
        $dstRect = New-Object System.Drawing.Rectangle($dx, $dy, $drawW, $drawH)
    } else {
        $dstRect = New-Object System.Drawing.Rectangle(0, 0, $dstW, $dstH)
    }

    $g.DrawImage($src, $dstRect, $srcRect, [System.Drawing.GraphicsUnit]::Pixel)
    $g.Dispose()
    return $dst
}

$manifest = [ordered]@{}
$packedItems = @()

function Add-Slice([string]$name, [System.Drawing.Bitmap]$bmp, [int]$mL, [int]$mT, [int]$mR, [int]$mB) {
    $path = Join-Path $OutDir "$name.png"
    $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png)
    $script:packedItems += [PSCustomObject]@{
        Name = $name
        Bmp  = $bmp
        W    = $bmp.Width
        H    = $bmp.Height
        ML   = $mL
        MT   = $mT
        MR   = $mR
        MB   = $mB
    }
    Write-Host "[SLICE] $name ($($bmp.Width)x$($bmp.Height))"
}

# 1. Panels (2x2)
$pBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_panels.png"))
$panelSpecs = @(
    @{ Name = "ui_panel_wood_stone_9s"; X = 0;   Y = 0;   W = 512; H = 512; DW = 64; DH = 64; M = 16 },
    @{ Name = "ui_panel_parchment_9s";  X = 512; Y = 0;   W = 512; H = 512; DW = 64; DH = 64; M = 16 },
    @{ Name = "ui_top_bar_9s";          X = 0;   Y = 512; W = 512; H = 512; DW = 96; DH = 40; M = 14 },
    @{ Name = "ui_tooltip_9s";          X = 512; Y = 512; W = 512; H = 512; DW = 64; DH = 64; M = 16 }
)
foreach ($s in $panelSpecs) {
    $r = Get-AlphaBounds $pBmp $s.X $s.Y $s.W $s.H
    $sub = Resize-Nearest $pBmp $r $s.DW $s.DH $false
    Add-Slice $s.Name $sub $s.M $s.M $s.M $s.M
}
$pBmp.Dispose()

# 2. Dispatch & Minimap frames (2x2)
$dBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_dispatch_frames.png"))
$dispSpecs = @(
    @{ Name = "ui_dispatch_green_9s";  X = 0;   Y = 0;   W = 512; H = 512; DW = 64; DH = 64; M = 16 },
    @{ Name = "ui_dispatch_yellow_9s"; X = 512; Y = 0;   W = 512; H = 512; DW = 64; DH = 64; M = 16 },
    @{ Name = "ui_dispatch_red_9s";    X = 0;   Y = 512; W = 512; H = 512; DW = 64; DH = 64; M = 16 },
    @{ Name = "ui_minimap_frame_9s";   X = 512; Y = 512; W = 512; H = 512; DW = 64; DH = 64; M = 18 }
)
foreach ($s in $dispSpecs) {
    $r = Get-AlphaBounds $dBmp $s.X $s.Y $s.W $s.H
    $sub = Resize-Nearest $dBmp $r $s.DW $s.DH $false
    Add-Slice $s.Name $sub $s.M $s.M $s.M $s.M
}
$dBmp.Dispose()

# 3. Buttons (3 rows x 4 cols)
$bBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_buttons.png"))
$btnFamilies = @("btn_primary", "btn_wood", "btn_danger")
$btnStates = @("normal", "hover", "pressed", "disabled")
$rowH = [int]($bBmp.Height / 3)
$colW = [int]($bBmp.Width / 4)
for ($row = 0; $row -lt 3; $row++) {
    for ($col = 0; $col -lt 4; $col++) {
        $r = Get-AlphaBounds $bBmp ($col * $colW) ($row * $rowH) $colW $rowH
        $sub = Resize-Nearest $bBmp $r 64 36 $false
        $name = "$($btnFamilies[$row])_$($btnStates[$col])"
        Add-Slice $name $sub 12 10 12 10
    }
}
$bBmp.Dispose()

# 4. Icons (4x4 -> 24x24)
$iBmp = [System.Drawing.Bitmap]::new((Join-Path $RawDir "raw_icons.png"))
$iconNames = @(
    "ico_crowns", "ico_relic_shards", "ico_rations", "ico_pop",
    "ico_happiness", "ico_era", "ico_corps", "ico_hatchery",
    "ico_forge", "ico_spire", "ico_court", "ico_society",
    "ico_atlas", "ico_settings", "ico_dispatch", "ico_lock"
)
$cellW = [int]($iBmp.Width / 4)
$cellH = [int]($iBmp.Height / 4)
for ($idx = 0; $idx -lt 16; $idx++) {
    $row = [int][Math]::Floor($idx / 4)
    $col = $idx % 4
    $r = Get-AlphaBounds $iBmp ($col * $cellW) ($row * $cellH) $cellW $cellH
    $sub = Resize-Nearest $iBmp $r 24 24 $true
    Add-Slice $iconNames[$idx] $sub 0 0 0 0
}
$iBmp.Dispose()

# 5. Crest (128x128)
$crestPath = Join-Path $RawDir "raw_crest.png"
if (Test-Path $crestPath) {
    $cBmp = [System.Drawing.Bitmap]::new($crestPath)
    $r = Get-AlphaBounds $cBmp 0 0 $cBmp.Width $cBmp.Height
    $sub = Resize-Nearest $cBmp $r 128 128 $true
    Add-Slice "aether_crown_crest" $sub 0 0 0 0
    $cBmp.Dispose()
}

# 6. Pack into ui_mega_atlas.png (512x512 crisp shelf-packed RGBA)
$atlasW = 512
$atlasH = 512
$atlas = New-Object System.Drawing.Bitmap($atlasW, $atlasH, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$ag = [System.Drawing.Graphics]::FromImage($atlas)
$ag.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
$ag.Clear([System.Drawing.Color]::Transparent)

$pad = 2
$curX = $pad
$curY = $pad
$shelfH = 0

foreach ($it in $packedItems) {
    if ($curX + $it.W + $pad -gt $atlasW) {
        $curX = $pad
        $curY += $shelfH + $pad
        $shelfH = 0
    }
    if ($curY + $it.H + $pad -gt $atlasH) {
        throw "Atlas overflow at $($it.Name)"
    }
    $ag.DrawImageUnscaled($it.Bmp, $curX, $curY)
    $manifest[$it.Name] = [ordered]@{
        x = $curX; y = $curY; w = $it.W; h = $it.H
        ml = $it.ML; mt = $it.MT; mr = $it.MR; mb = $it.MB
    }
    $curX += $it.W + $pad
    if ($it.H -gt $shelfH) { $shelfH = $it.H }
    $it.Bmp.Dispose()
}
$ag.Dispose()

$atlasPath = Join-Path $OutDir "ui_mega_atlas.png"
$atlas.Save($atlasPath, [System.Drawing.Imaging.ImageFormat]::Png)
$atlas.Dispose()

$manifestPath = Join-Path $OutDir "ui_atlas_manifest.json"
($manifest | ConvertTo-Json -Depth 4) | Set-Content -Path $manifestPath -Encoding UTF8

. (Join-Path $PSScriptRoot "quantize_helper.ps1")
Invoke-AetherPaletteQuantize -Paths @($OutDir) -Mode "ui" -AlphaThresh 128

Write-Host "[ATLAS_OK] Packed $($manifest.Count) regions into $atlasPath + $manifestPath [QUANTIZED]"
