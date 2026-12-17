param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenRigPart([string]$Name, [string]$Prompt) {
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

# 1. Chibi Character Modular Body Parts (5 rows N, NE, E, SE, S x 6 cols)
Invoke-GenRigPart "raw_rig_chibi_parts_5dir" (
    "A clean 5 rows by 6 columns grid of SEPARATED chibi fantasy villager body parts for 2D skeletal animation, wide transparent margins between every single part. " +
    "Rows are facing directions: Row 1 North (back view), Row 2 North-East (3/4 back), Row 3 East (side profile), Row 4 South-East (3/4 front), Row 5 South (front view). " +
    "Columns are detached single parts: " +
    "Col 1 detached flowing crimson-tan cloth cloak cape alone; " +
    "Col 2 detached chibi torso linen tunic vest alone (neutral vivid green trim for team tint, no head, no arms, no legs); " +
    "Col 3 COMPLETE detached chibi head with short chestnut brown hair AND clear expressive pixel-art face (large crisp dark eyes with tiny white eye shine, eyebrows, small nose, warm cute mouth on Rows 2-5; Row 1 North shows back of hair only — NO blank mannequin skin, NO faceless head); " +
    "Col 4 detached pair of small leather boots and legs alone; " +
    "Col 5 detached chibi back arm sleeve and hand alone; " +
    "Col 6 detached chibi front arm sleeve and hand alone. " +
    $PartStyle
)

# 2. Hero/Soldier Armor & Hair/Helm Modular Parts (5 rows N, NE, E, SE, S x 4 cols)
Invoke-GenRigPart "raw_rig_hero_armor_5dir" (
    "A clean 5 rows by 4 columns grid of SEPARATED chibi hero and soldier armor parts for 2D skeletal animation, wide transparent margins between every part. " +
    "Rows are facing directions: Row 1 North (back view), Row 2 North-East (3/4 back), Row 3 East (side profile), Row 4 South-East (3/4 front), Row 5 South (front view). " +
    "Columns: " +
    "Col 1 detached Paladin silver-gold knight helmet head alone; " +
    "Col 2 detached Paladin silver-gold steel plate torso armor alone (no head/arms/legs); " +
    "Col 3 COMPLETE detached Elf Cleric/Archmage chibi head with long silver-blonde hair, pointed ears, AND clear expressive anime pixel-art face (bright emerald eyes with white highlights, eyebrows, small nose and gentle smile on Rows 2-5; Row 1 shows back hair only — NO hollow mask, NO blank face); " +
    "Col 4 COMPLETE detached female Dwarf Siege Engineer chibi head with braided copper-red hair, brass goggles resting on forehead ABOVE eyes, AND clear expressive pixel-art face (bright amber eyes with white highlights, eyebrows, cute nose and confident grin on Rows 2-5; Row 1 shows back braids only — NO blank face). " +
    $PartStyle
)

# 3. Weapons, Tools, Shields & Accessories (4x4 grid, 16 isolated items)
Invoke-GenRigPart "raw_rig_gear_tools" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art medieval fantasy weapons, tools, shields and props for chibi characters, wide empty transparent margins around every item. " +
    "Row 1: Col 1 wooden farming hoe-pickaxe tool, Col 2 blacksmith heavy iron forging hammer, Col 3 forester woodman iron axe, Col 4 healer green herb-crystal wooden staff. " +
    "Row 2: Col 1 merchant leather satchel pouch with gold coins, Col 2 steel-tipped soldier spear, Col 3 knight steel broadsword with gold hilt, Col 4 dwarf brass runic warhammer. " +
    "Row 3: Col 1 archmage glowing cyan astral crystal staff, Col 2 brass steam-assisted crossbow arbalest, Col 3 round wooden buckler shield, Col 4 ornate silver-gold kite shield. " +
    "Row 4: Col 1 bright red wildflower bouquet, Col 2 elder curved wooden walking cane, Col 3 crimson-gold plumed knight visor helmet, Col 4 peasant straw harvest sunhat. " +
    $PartStyle
)

# 4. Vehicle Chassis Parts (5 rows N, NE, E, SE, S x 4 cols)
Invoke-GenRigPart "raw_rig_vehicle_parts_5dir" (
    "A clean 5 rows by 4 columns grid of SEPARATED fantasy RTS vehicle chassis bodies WITHOUT wheels and WITHOUT turrets for 2D skeletal animation, wide transparent margins around every part. " +
    "Rows are facing directions: Row 1 North (back), Row 2 North-East, Row 3 East (right side), Row 4 South-East, Row 5 South (front). " +
    "Columns: " +
    "Col 1 wooden supply convoy wagon bed chassis alone (no wheels); " +
    "Col 2 dark oak-and-brass siege catapult frame chassis alone (no wheels, no throwing arm); " +
    "Col 3 ivory-steel armored steam-tank hull chassis alone (no wheels, no top turret); " +
    "Col 4 cream canvas covered wagon arched canopy alone. " +
    $PartStyle
)

# 5. Dynamic Vehicle & Building FX Parts (4x4 grid, 16 isolated parts)
Invoke-GenRigPart "raw_rig_dynamic_fx" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art RTS mechanical and building overlay parts, wide empty transparent margins around every item. " +
    "Row 1: Col 1 spoked wooden wagon wheel (side view), Col 2 heavy iron-rimmed siege wheel, Col 3 catapult timber throwing arm with sling cup, Col 4 brass armored steam-tank cannon turret top-down. " +
    "Row 2: Col 1 heavy brass siege mortar barrel, Col 2 twin-blade brass airship propeller, Col 3 soft white steam exhaust cloud puff, Col 4 wispy white chimney smoke puff. " +
    "Row 3: Col 1 fluttering crimson heraldic banner flag on short pole, Col 2 fluttering royal blue-gold banner flag on pole, Col 3 4-blade wooden windmill rotor sail, Col 4 glowing cyan faceted Aether crystal. " +
    "Row 4: Col 1 wooden construction scaffolding beams frame, Col 2 bright orange-yellow pixel fire flame cluster, Col 3 dark grey-charcoal building fire smoke plume, Col 4 broken stone and timber collapse rubble pile. " +
    $PartStyle
)

Write-Host "ALL MODULAR RIG RAW PARTS GENERATED."
