param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenImage([string]$Name, [string]$Prompt, [string]$Model = "gpt-image-2") {
    $OutFile = Join-Path $RawDir "$Name.png"
    if (-not $Force -and (Test-Path $OutFile) -and (Get-Item $OutFile).Length -gt 2048) {
        Write-Host "[SKIP] $Name.png already exists"
        return
    }
    Write-Host "[GEN] Requesting $Name ($Model)..."
    $Body = @{
        model = $Model
        prompt = $Prompt
        size = "1024x1024"
        background = "transparent"
        n = 1
    } | ConvertTo-Json -Depth 4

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

$ChibiStyle = "crisp 16-bit 2D pixel art chibi character sprite, 3/4 top-down RTS view, muted earthy colors, 1px dark ink outline, clean sharp pixel clusters, subtle tiny shadow beneath feet, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. Official AETHER CROWN App Icon & Title Emblem
Invoke-GenImage "raw_aether_crown_icon" (
    "Single centered iconic game app emblem for AETHER CROWN: an ornate antique gold and dark bronze medieval royal crown with a faceted cyan-blue Aether crystal mounted at its center, framed by a weathered dark slate-wood heraldic shield and subtle oak-leaf dragon wing filigree. " +
    "crisp 16-bit 2D pixel art, muted earthy palette with antique gold and cyan crystal accent, 1px dark ink outline, clean pixel clusters, centered on transparent background, no text, no letters, no blur, no neon bloom"
)

# 2. Male Chibi Citizen 5-Dir x 4 Actions (N, NE, E, SE, S)
Invoke-GenImage "raw_citizen_male_5dir" (
    "A clean 5 rows by 4 columns spritesheet grid of the SAME male chibi fantasy peasant villager with wide empty transparent margins separating every single sprite. " +
    "Columns: col 1 Idle standing, col 2 Walk stride left, col 3 Walk stride right, col 4 Carrying bright red wildflower bouquet in hands. " +
    "Rows (facing direction): Row 1 facing North (back view), Row 2 facing North-East (3/4 back-right), Row 3 facing East (side right), Row 4 facing South-East (3/4 front-right), Row 5 facing South (front view). " +
    "Appearance: brown hair, muted olive-tan linen tunic, leather belt and boots. " +
    $ChibiStyle
)

# 3. Female Chibi Citizen 5-Dir x 4 Actions (N, NE, E, SE, S)
Invoke-GenImage "raw_citizen_female_5dir" (
    "A clean 5 rows by 4 columns spritesheet grid of the SAME female chibi fantasy villager with wide empty transparent margins separating every single sprite. " +
    "Columns: col 1 Idle standing, col 2 Walk stride left, col 3 Walk stride right, col 4 Joyful dancing arms raised slightly. " +
    "Rows (facing direction): Row 1 facing North (back view), Row 2 facing North-East (3/4 back-right), Row 3 facing East (side right), Row 4 facing South-East (3/4 front-right), Row 5 facing South (front view). " +
    "Appearance: chestnut braided hair with scarf, muted burgundy-ochre skirt and cream apron. " +
    $ChibiStyle
)

# 4. Child & Elder Chibi 4x4 Grid (2 rows Child 4-col, 2 rows Elder 4-col: S, SE, E, N)
Invoke-GenImage "raw_citizen_child_elder" (
    "A clean 4 rows by 4 columns spritesheet grid of chibi villagers with wide empty transparent margins separating every single sprite. " +
    "Row 1 (tiny young chibi child in muted sky-blue tunic, facing South/front): col 1 Idle, col 2 Walk1, col 3 Play jump, col 4 Facing East side walk. " +
    "Row 2 (same tiny chibi child): col 1 Facing South-East, col 2 Facing North-East, col 3 Facing North back, col 4 Seated resting. " +
    "Row 3 (hunched silver-haired elder villager with wooden walking cane in muted grey-brown cloak): col 1 Facing Southfront, col 2 Facing South-East, col 3 Facing East side, col 4 Facing North-East. " +
    "Row 4 (same silver-haired elder with cane): col 1 Facing North back, col 2 Elder walk stride, col 3 Sick coughing slumped pose, col 4 Angry strike protest pose raising fist. " +
    $ChibiStyle
)

# 5. Settlement & Colony Buildings (4x4 grid)
Invoke-GenImage "raw_settlement_buildings" (
    "A clean 4 rows by 4 columns grid of 16 isolated 3/4 top-down 2D pixel art fantasy RTS village buildings and props with wide empty transparent margins separating every item, no grid lines, no text, 1px dark ink outline, top-left lighting, compact ground shadow. " +
    "Row 1 (Settlements & Convoy): col 1 Tier-1 Wooden Hamlet Hall with thatched roof and bare stone chimney (NO smoke plume), col 2 Tier-2 Stone-and-Timber Market Town Hall with clock tower, col 3 Tier-3 Fortified Stone Citadel Keep with cyan Aether spire crystal, col 4 Wooden Supply Convoy Covered Wagon with crates. " +
    "Row 2 (4-Season Farm Plots): col 1 Spring lush green sprouted crop field plot, col 2 Summer tall golden-green wheat field plot, col 3 Autumn ripe golden harvest wheat field plot, col 4 Winter snow-dusted dormant farm plot. " +
    "Row 3 (Civic Buildings): col 1 Cozy medieval timber-and-canvas family Tent, col 2 Same family Tent with warm glowing pink-gold heart crest above roof, col 3 Communal Kitchen cottage with bare stone chimney (NO baked smoke) and soup cauldron outside, col 4 Open-air Village Dance Floor Tavern platform with wooden stage and warm lanterns. " +
    "Row 4 (Sanctum, Cemetery & Flowers): col 1 Apothecary Healing Sanctum cottage with green herb cross and cyan rune lantern, col 2 Heritage Cemetery stone gate with mossy carved tombstone, col 3 Blooming wildflower bush with red and yellow blossoms (Full), col 4 Harvested leafy green flower bush without blossoms (Picked). " +
    "crisp flat-shaded 16-bit 2D pixel art, 24-32 color palette, clean pixel clusters, NO baked smoke plumes, no neon glow, transparent background"
)

# 6. Citizen Status Bubbles (1x5 strip) + Pixel Cursor
Invoke-GenImage "raw_citizen_bubbles" (
    "A clean 2 rows by 4 columns grid of tiny crisp 16-bit pixel art RTS status icons with wide empty transparent margins, no text, no letters, 1px dark ink outline. " +
    "Row 1: col 1 small speech bubble with meat/bread food icon (hungry), col 2 small speech bubble with blue tear/frown face (sad), col 3 small speech bubble with green poison skull drop (sick), col 4 small speech bubble with red flower heart (romance). " +
    "Row 2: col 1 small speech bubble with broken red hammer/fist (strike protest), col 2 glowing pink-gold pixel heart effect, col 3 fantasy antique bronze-and-steel gauntlet pointer mouse cursor angled top-left, col 4 small brass supply wagon wheel icon. " +
    "crisp 16-bit 2D pixel art, clean pixel clusters, transparent background"
)

Write-Host "ALL COLONY RAW ASSETS GENERATED."
