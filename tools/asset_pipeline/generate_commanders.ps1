param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenCmd([string]$Name, [string]$Prompt) {
    $OutFile = Join-Path $RawDir "$Name.png"
    if (-not $Force -and (Test-Path $OutFile) -and (Get-Item $OutFile).Length -gt 2048) {
        Write-Host "[SKIP] $Name.png already exists"
        return
    }
    Write-Host "[GEN] Requesting $Name (gpt-image-2, transparent)..."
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

    $Resp = Invoke-RestMethod -Uri $Endpoint -Method Post -Headers $Headers -Body ([System.Text.Encoding]::UTF8.GetBytes($Body)) -TimeoutSec 240
    $B64 = $Resp.data[0].b64_json
    if ([string]::IsNullOrWhiteSpace($B64)) {
        throw "Empty b64_json for $Name"
    }
    [System.IO.File]::WriteAllBytes($OutFile, [Convert]::FromBase64String($B64))
    Write-Host "[OK] Saved $OutFile ($((Get-Item $OutFile).Length) bytes)"
}

$HeroStyle = "hand-crafted 16-bit 2D pixel art chibi commander hero sprite sheet, 3/4 top-down RTS view, clear readable silhouette, vibrant focal cloak and armor colors, 1px dark ink outline, soft compact shadow under feet, clean pixel clusters, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. Vaelen (Human Steam-Knight Paladin)
Invoke-GenCmd "raw_commander_vaelen" (
    "A clean 5 rows by 4 columns spritesheet grid of the SAME heroic male chibi Paladin Steam-Knight commander Vaelen with wide empty transparent margins separating every single sprite. " +
    "Columns: col 1 Idle poised with kite shield and runic broadsword, col 2 Walk stride left, col 3 Walk stride right, col 4 Skill cast raising glowing gold-blue runic shield and sword. " +
    "Rows (facing direction): Row 1 facing North (back view), Row 2 facing North-East (3/4 back-right), Row 3 facing East (side right), Row 4 facing South-East (3/4 front-right), Row 5 facing South (front view). " +
    "Appearance: gleaming silver-gold plate armor, vibrant royal crimson-red flowing cape, ornate crested helm with golden visor trim. " +
    $HeroStyle
)

# 2. Lyra (Sylvan Elf Archmage)
Invoke-GenCmd "raw_commander_lyra" (
    "A clean 5 rows by 4 columns spritesheet grid of the SAME heroic female Sylvan Elf chibi Archmage commander Lyra with wide empty transparent margins separating every single sprite. " +
    "Columns: col 1 Idle poised holding crystal-tipped astral staff, col 2 Walk glide left, col 3 Walk glide right, col 4 Skill cast raising staff channeling cyan-emerald astral starlight. " +
    "Rows (facing direction): Row 1 facing North (back view), Row 2 facing North-East (3/4 back-right), Row 3 facing East (side right), Row 4 facing South-East (3/4 front-right), Row 5 facing South (front view). " +
    "Appearance: pointed elf ears, long silver-blonde hair, vibrant emerald-teal hooded cloak with gold trim, glowing cyan Aether crystal staff. " +
    $HeroStyle
)

# 3. Mira (Iron Dwarf Siege Engineer)
Invoke-GenCmd "raw_commander_mira" (
    "A clean 5 rows by 4 columns spritesheet grid of the SAME heroic female Iron Dwarf chibi Siege Engineer commander Mira with wide empty transparent margins separating every single sprite. " +
    "Columns: col 1 Idle poised holding brass-iron runic warhammer, col 2 Walk stride left, col 3 Walk stride right, col 4 Skill cast slamming runic warhammer with steam-amber spark. " +
    "Rows (facing direction): Row 1 facing North (back view), Row 2 facing North-East (3/4 back-right), Row 3 facing East (side right), Row 4 facing South-East (3/4 front-right), Row 5 facing South (front view). " +
    "Appearance: braided copper-red hair, brass engineer goggles on brow, compact steam-boiler backpack, vibrant cobalt-blue and bronze plated brigandine armor. " +
    $HeroStyle
)

Write-Host "ALL COMMANDER RAW ASSETS GENERATED."
