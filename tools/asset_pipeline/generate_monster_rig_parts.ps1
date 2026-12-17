param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenMonsterPart([string]$Name, [string]$Prompt) {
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

$PartStyle = "hand-crafted 16-bit 2D pixel art modular sprite parts, 3/4 top-down RTS view, 1px dark ink outline (#1C1518), clean sharp pixel clusters, wide empty transparent margins separating every item, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. Monster & Dragon World Boss Modular Rig Parts (4x4 grid = 16 separated parts)
Invoke-GenMonsterPart "raw_rig_monster_parts" (
    "A clean 4 rows by 4 columns grid of 16 SEPARATED 16-bit 2D pixel art dark-cute fantasy dragon and monster body parts for 2D skeletal bone animation, wide transparent margins between every single part. " +
    "Row 1: " +
    "Col 1 detached obsidian-crimson dragon torso ribcage chest alone (facing south-east, no head, no wings, no legs, no tail); " +
    "Col 2 detached fierce chibi dragon neck and upper skull head with horns and glowing eyes alone (NO lower jaw); " +
    "Col 3 detached spiked dragon lower jawbone with fangs alone (for mouth opening animation); " +
    "Col 4 detached single curved dragon tail segment with dorsal spine spikes alone. " +
    "Row 2: " +
    "Col 1 detached left bat-like dragon wing membrane with bone claws alone (spread left); " +
    "Col 2 detached right bat-like dragon wing membrane with bone claws alone (spread right); " +
    "Col 3 detached muscular clawed monster hind leg alone; " +
    "Col 4 detached floating fractured obsidian-violet horned dragon crown halo alone. " +
    "Row 3: " +
    "Col 1 detached molten copper-lava fire drake chest torso alone; " +
    "Col 2 detached translucent cyan ice crystal dragon wing alone; " +
    "Col 3 detached glowing purple mushroom cap mantle for spore boss alone; " +
    "Col 4 detached basalt-and-gold stone golem dragon armored torso alone. " +
    "Row 4: " +
    "Col 1 detached shadow wolf imp hound body torso alone (no tail); " +
    "Col 2 detached radiant golden-flame star phoenix wing alone; " +
    "Col 3 detached glowing golden-amber phoenix fire egg alone; " +
    "Col 4 detached dark runic void seal obelisk crystal pillar alone. " +
    $PartStyle
)

# 2. Living Monster Hives, Dynamic Maw/Pulse Overlays & Dragon Eggs (4x4 grid = 16 separated parts)
Invoke-GenMonsterPart "raw_rig_hive_parts" (
    "A clean 4 rows by 4 columns grid of 16 SEPARATED 16-bit 2D pixel art fantasy RTS monster lairs, living hive parts and dragon eggs, wide transparent margins between every item. " +
    "Row 1 (Base Hive Architectures, 3/4 top-down RTS view): " +
    "Col 1 primitive wolf and goblin bone-timber den mound with dark entrance; " +
    "Col 2 muddy rocky insectoid burrow warren mound with chitin arches; " +
    "Col 3 giant bioluminescent purple mushroom spore brood-nest hive; " +
    "Col 4 jagged volcanic basalt dragon lair cavern with skull arch. " +
    "Row 2 (5th Hive + Living Animated Overlay Parts): " +
    "Col 1 jagged abyssal void crystal rift fissure on cracked dark stone; " +
    "Col 2 detached glowing crimson-purple pulsing monster cave mouth maw opening alone (for breathing animation); " +
    "Col 3 detached jagged obsidian evolution spire spikes crown alone; " +
    "Col 4 detached glowing violet abyssal energy spawn orb core alone. " +
    "Row 3 (Damage &FX): " +
    "Col 1 detached jagged glowing purple-orange crack fissure overlay alone; " +
    "Col 2 detached toxic green spore cloud puff alone; " +
    "Col 3 detached violet-crimson abyssal fire flame cluster alone; " +
    "Col 4 collapsed dark stone cavern rubble crater alone. " +
    "Row 4 (4 Dragon & Monster Eggs): " +
    "Col 1 scaled red-orange fire dragon egg; " +
    "Col 2 faceted cyan ice dragon egg; " +
    "Col 3 dark obsidian-violet void dragon egg; " +
    "Col 4 radiant gold-white star phoenix egg. " +
    $PartStyle
)

Write-Host "ALL MONSTER & HIVE RAW PARTS GENERATED."
