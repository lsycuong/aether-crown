param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenImage([string]$Name, [string]$Prompt) {
    $OutFile = Join-Path $RawDir "$Name.png"
    if (-not $Force -and (Test-Path $OutFile) -and (Get-Item $OutFile).Length -gt 2048) {
        Write-Host "[SKIP] $Name.png already exists"
        return
    }
    Write-Host "[GEN] Requesting $Name (gpt-image-2)..."
    $Body = @{
        model = "gpt-image-2"
        prompt = $Prompt
        size = "1024x1024"
        background = "transparent"
        n = 1
    } | ConvertTo-Json -Depth 4

    $Headers = @{
        "Authorization" = "Bearer $ApiKey"
        "Content-Type"  = "application/json"
    }

    $Resp = Invoke-RestMethod -Uri $Endpoint -Method Post -Headers $Headers -Body ([System.Text.Encoding]::UTF8.GetBytes($Body)) -TimeoutSec 180
    $B64 = $Resp.data[0].b64_json
    if ([string]::IsNullOrWhiteSpace($B64)) {
        throw "Empty b64_json for $Name"
    }
    [System.IO.File]::WriteAllBytes($OutFile, [Convert]::FromBase64String($B64))
    Write-Host "[OK] Saved $OutFile ($((Get-Item $OutFile).Length) bytes)"
}

$StyleBase = "crisp flat-shaded 16-bit 2D pixel art UI asset, fantasy medieval RTS aesthetic, 24-32 color palette, weathered dark oak wood and antique bronze rivets, 1px dark ink outline, clean sharp pixel clusters, solid flat inner fill, no text, no letters, no numbers, no blur, no neon glow, no drop shadow outside frame, transparent background"

Invoke-GenImage "raw_panels" (
    "A clean 2x2 grid of 4 square pixel art UI 9-slice panel frames with wide empty transparent margins separating each quadrant. " +
    "Top-left: dark weathered oak wood and ironstone frame with bronze corner rivets and dark slate center (#1a1d22). " +
    "Top-right: aged dark warm parchment and brass trim frame with muted charcoal-brown center (#231e19). " +
    "Bottom-left: slim antique bronze and dark ironwood resource bar frame with subtle corner clasps and deep obsidian center (#12151a). " +
    "Bottom-right: ornate dark slate tooltip frame with thin tarnished gold border and very dark inner fill. " +
    $StyleBase
)

Invoke-GenImage "raw_buttons" (
    "A clean 3 rows by 4 columns grid of pixel art UI rectangular 9-slice buttons with wide empty transparent spacing between every button. " +
    "Row 1 (antique burnished gold and bronze frame): col 1 Normal, col 2 Hover (brighter gold highlight), col 3 Pressed (darker sunken inside), col 4 Disabled (desaturated tarnished grey-bronze). " +
    "Row 2 (weathered dark oak wood and iron trim): col 1 Normal, col 2 Hover (warm rim highlight), col 3 Pressed (dark sunken), col 4 Disabled (faded grey wood). " +
    "Row 3 (crimson velvet and dark bronze trim): col 1 Normal, col 2 Hover (brighter ruby rim), col 3 Pressed (deep dark crimson), col 4 Disabled (muted grey-red). " +
    $StyleBase
)

Invoke-GenImage "raw_dispatch_frames" (
    "A clean 2x2 grid of 4 square pixel art UI frames with wide transparent spacing between each quadrant. " +
    "Top-left: dark slate card frame with muted emerald-green bronze border (info alert card). " +
    "Top-right: dark slate card frame with muted amber-ochre brass border (warning alert card). " +
    "Bottom-left: dark slate card frame with muted crimson-rust iron border (danger alert card). " +
    "Bottom-right: heavy carved stone and antique bronze square minimap frame with compass corner brackets and empty transparent center hole. " +
    $StyleBase
)

Invoke-GenImage "raw_icons" (
    "A clean 4x4 grid of 16 distinct 16-bit pixel art fantasy RTS UI icons, well-separated in 16 even grid cells on a transparent background, no grid lines, no text. " +
    "Row 1: 1-gold crown coin, 2-cyan relic crystal shard, 3-golden wheat sheaf ration, 4-friendly chibi villager portrait bust. " +
    "Row 2: 5-smiling warm sun-heart happiness emblem, 6-royal jeweled crown era icon, 7-crossed steel sword and heater shield, 8-spotted dragon egg in nest. " +
    "Row 3: 9-blacksmith anvil and hammer, 10-astral star crystal spire portal, 11-parchment royal scroll with wax seal, 12-cozy medieval cottage house. " +
    "Row 4: 13-antique brass map compass, 14-brass mechanical gear cog, 15-bronze alarm bell, 16-antique iron padlock. " +
    "crisp flat-shaded 16-bit 2D pixel art, 24-32 color palette, 1px dark outline, clean pixel clusters, no blur, no glow, no text"
)

Invoke-GenImage "raw_crest" (
    "A single centered heraldic royal emblem for a fantasy RTS game title: an ornate antique gold and dark bronze crown cradling a faceted cyan-blue aether crystal, flanked by small stylized dragon wings and oak leaves. " +
    "crisp flat-shaded 16-bit 2D pixel art, 24-32 color palette, 1px dark ink outline, clean sharp pixel clusters, transparent background, no text, no letters, no blur, no neon bloom"
)

Write-Host "ALL RAW ASSETS GENERATED."
