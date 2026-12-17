param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenWorldImage([string]$Name, [string]$Model, [string]$Prompt, [string]$Bg = "opaque") {
    $OutFile = Join-Path $RawDir "$Name.png"
    if (-not $Force -and (Test-Path $OutFile) -and (Get-Item $OutFile).Length -gt 1024) {
        Write-Host "[SKIP] $Name.png already exists"
        return
    }
    Write-Host "[GEN] Requesting $Name ($Model, bg=$Bg)..."
    $BodyObj = @{
        model = $Model
        prompt = $Prompt
        size = "1024x1024"
        n = 1
    }
    if ($Bg -eq "transparent") {
        $BodyObj["background"] = "transparent"
    }
    $Body = $BodyObj | ConvertTo-Json -Depth 4

    $Headers = @{
        "Authorization" = "Bearer $ApiKey"
        "Content-Type"  = "application/json"
    }

    $Resp = Invoke-RestMethod -Uri $Endpoint -Method Post -Headers $Headers -Body ([System.Text.Encoding]::UTF8.GetBytes($Body)) -TimeoutSec 240
    $B64 = $Resp.data[0].b64_json
    if ([string]::IsNullOrWhiteSpace($B64)) {
        throw "Empty b64_json for $Name"
    }
    [System.IO.File]::WriteAllBytes($OutFile, [Convert]::FromBase64String($B64))
    Write-Host "[OK] Saved $OutFile ($((Get-Item $OutFile).Length) bytes)"
}

$TileStyle = "painterly 16-bit 2D pixel art seamless RTS ground swatch, warm natural meadow grass and gentle stonework brushwork, rich balanced color clusters, clean soft mortar without harsh black crack outlines, zero high-frequency pixel noise, zero speckles, zero text, zero numbers, zero grid borders, edge-to-edge fill inside each cell"

Invoke-GenWorldImage "raw_biomes_1_4" "gpt-image-2" (
    "A strict 4 rows by 4 columns grid of 16 square top-down 2D pixel art RTS terrain swatches filling every 256x256 cell completely without gaps or borders. Warm painterly classic 2D RTS look (balanced saturation and clear readable grass/stone textures without harsh black cracks so chibi buildings and characters stand out cleanly). " +
    "Row 1 (Meadow Heartlands): col 1 warm lush green meadow grass with soft brushwork and tiny clover patches, col 2 warm golden-olive meadow grass with gentle wheat tufts, col 3 warm weathered imperial cobblestone plaza with soft taupe mortar (no harsh black lines), col 4 clear deep blue river water with gentle sunlit ripples. " +
    "Row 2 (Ironspine Canyon): col 1 warm dusty terracotta-grey highland earth, col 2 weathered slate mineral stone floor, col 3 warm ochre sandstone canyon cliff face, col 4 weathered imperial slate stone bridge deck. " +
    "Row 3 (Brimstone Marsh): col 1 natural olive-moss marsh turf, col 2 sage-ochre swamp turf, col 3 rich emerald-teal bog water, col 4 dark olive mossy marsh bank. " +
    "Row 4 (Tempest Archipelago): col 1 warm golden-cream coastal sand, col 2 fresh coastal sage grass, col 3 rich navy-teal ocean water, col 4 weathered grey-tan coastal cliff rock. " +
    $TileStyle
) "opaque"

Invoke-GenWorldImage "raw_biomes_5_8" "gpt-image-2" (
    "A strict 4 rows by 4 columns grid of 16 square top-down 2D pixel art RTS terrain swatches filling every 256x256 cell completely without gaps or borders. Warm painterly classic 2D RTS look without harsh black crack outlines. " +
    "Row 1 (Prismfrost Tundra): col 1 crisp pale ice-blue snowfield with gentle wind drifts, col 2 slate-blue permafrost earth, col 3 clear pale-cyan glacial ice water, col 4 glacial ice cliff face. " +
    "Row 2 (Cinderforge Wastes): col 1 warm charcoal-ash ground, col 2 warm terracotta desert earth (soft cracks), col 3 dusty ember canyon bed, col 4 dark basalt rock cliff. " +
    "Row 3 (Mycelial Canopy): col 1 deep twilight indigo forest moss floor, col 2 rich teal-jade bioluminescent spore turf, col 3 glowing violet-teal spore water, col 4 deep bark-moss cliff bank. " +
    "Row 4 (Abyssal Scar): col 1 dark slate-indigo basalt floor, col 2 ash-violet volcanic stone floor, col 3 glowing amber-orange magma flow, col 4 dark obsidian cliff. " +
    $TileStyle
) "opaque"

Invoke-GenWorldImage "raw_living_resources" "gpt-image-2" (
    "A clean 4 rows by 4 columns grid of 16 isolated 3/4 top-down 2D pixel art fantasy RTS map resource props with wide empty transparent margins separating every single sprite, no grid lines, no text, 1px dark ink outline, top-left lighting, subtle compact shadow underneath. " +
    "Row 1 (Fantasy Oak Tree): col 1 Full lush green leafy oak tree, col 2 Half-chopped oak tree missing half its branches, col 3 Depleted low wooden tree stump, col 4 Regrowing tiny young green tree sapling. " +
    "Row 2 (Mycelial Giant Mushroom): col 1 Full giant bioluminescent purple-teal mushroom cluster, col 2 Half-harvested mushroom with smaller cap, col 3 Depleted flat mushroom root base, col 4 Regrowing tiny glowing mushroom sprout. " +
    "Row 3 (Iron Ore Rock Boulder): col 1 Full large jagged grey-rust iron ore boulder, col 2 Half-mined cracked smaller ore rock, col 3 Depleted flat crushed stone rubble pile, col 4 Regrowing small mineral stone outcrop. " +
    "Row 4 (Aether Crystal Mine): col 1 Full radiant faceted cyan-blue aether crystal cluster in stone base, col 2 Half-depleted smaller chipped crystal cluster, col 3 Depleted empty cracked stone socket crater, col 4 Regrowing tiny sparkling cyan crystal shard. " +
    "crisp 16-bit 2D pixel art, muted earthy colors with selective cyan/teal accent, clean pixel clusters, no neon bloom, transparent background"
) "transparent"

Write-Host "ALL WORLD RAW ASSETS GENERATED."
