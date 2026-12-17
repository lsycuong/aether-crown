param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenAsset([string]$Name, [string]$Prompt, [string]$Model = "gpt-image-2") {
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

    $TmpJson = Join-Path $RawDir "$Name.req.json"
    $TmpResp = Join-Path $RawDir "$Name.resp.json"
    [System.IO.File]::WriteAllText($TmpJson, $Body, (New-Object System.Text.UTF8Encoding($false)))

    for ($try = 1; $try -le 3; $try++) {
        curl.exe --http1.1 -sS --max-time 240 $Endpoint -H "Authorization: Bearer $ApiKey" -H "Content-Type: application/json" -d "@$TmpJson" -o $TmpResp
        if ($LASTEXITCODE -eq 0 -and (Test-Path $TmpResp) -and (Get-Item $TmpResp).Length -gt 1024) {
            $Resp = Get-Content $TmpResp -Raw | ConvertFrom-Json
            if ($Resp.data -and $Resp.data[0].b64_json) {
                [System.IO.File]::WriteAllBytes($OutFile, [Convert]::FromBase64String($Resp.data[0].b64_json))
                Remove-Item $TmpJson, $TmpResp -Force -ErrorAction SilentlyContinue
                Write-Host "[OK] Saved $OutFile ($((Get-Item $OutFile).Length) bytes)"
                return
            }
        }
        Write-Host "[RETRY $try] $Name failed, retrying..."
        Start-Sleep -Seconds 3
    }
    throw "Failed to generate $Name after 3 tries"
}

$PartStyle = "hand-crafted 16-bit 2D pixel art modular sprite parts, 3/4 top-down RTS view, 1px dark ink outline (#1C1518), clean sharp pixel clusters, wide empty transparent margins separating every item, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. Multiracial Heads (Elf, Dwarf, Orc) + Forgeable Commander Weapons/Shields/Armor (4x4 grid)
Invoke-GenAsset "raw_s9_race_forge_parts" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art modular fantasy RTS character heads, beards, weapons and armor parts, wide empty transparent margins around every single item. " +
    "Row 1 (Racial Heads alone): Col 1 Sylvan Elf head with long silver-blonde hair and tall pointed ears, Col 2 Iron Dwarf head with thick braided copper beard and brass helm, Col 3 Orc warrior head with olive-green skin and prominent white lower tusks, Col 4 Orc war-shaman feathered bone mask head. " +
    "Row 2 (Forged Mythic Weapons): Col 1 glowing cyan-gold Runic Greatsword, Col 2 Mithril-and-brass heavy Drill Warhammer, Col 3 ornate glowing Astral Prism Crystal Staff, Col 4 gilded Tempest Longbow. " +
    "Row 3 (Forge Armor & Shields): Col 1 crimson-gold Steam Pressure Blade, Col 2 ornate Ironbound dwarf steel-bronze tower shield, Col 3 glowing Magitech Aether chestplate torso armor alone, Col 4 Sylvan emerald leaf-cloak torso armor alone. " +
    "Row 4 (Era & Crown Accents): Col 1 Orc wolf-pelt spiked torso armor alone, Col 2 golden royal laurel-crown helm crest, Col 3 crystal Aether shoulder pauldrons, Col 4 radiant golden Sol-Halo wing crest. " +
    $PartStyle
)

# 2. Tamed Beasts, Dragons, Phoenix & Incubator Eggs (4x4 grid)
Invoke-GenAsset "raw_s9_beasts_dragons_eggs" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS modular beast/dragon parts and eggs, wide empty transparent margins around every single item. " +
    "Row 1 (Eggs & Regional Beasts): Col 1 speckled amber-cyan intact Dragon Egg, Col 2 wobbling glowing Dragon Egg with tiny energy sparks, Col 3 cracked hatching Dragon Egg shell, Col 4 fierce armoured plains War-Wolf quadruped body. " +
    "Row 2 (Regional Mounts): Col 1 heavy armoured Ox-Bull body with brass horns, Col 2 agile mountain Ibex ram with curved horns, Col 3 emerald-scaled river Gator beast, Col 4 tempest golden-blue Thunder-Hawk wings spread. " +
    "Row 3 (Beast/Dragon Modular Parts): Col 1 white Prismfrost Bear torso, Col 2 fiery Cinder Scorpion tail-stinger body, Col 3 Sylvan antlered Elder-Stag head and antlers, Col 4 Crimson-gold Dragon muscular body torso (no wings). " +
    "Row 4 (Dragon Wings & Mythic Parts): Col 1 spread membranous Elemental Dragon wing (left), Col 2 spread glowing Astral Phoenix fiery golden wing, Col 3 horned Elemental Dragon neck and snapping jaw head, Col 4 Void-purple spiked Dragon tail segment. " +
    $PartStyle
)

# 3. Hatchery, Breeding Pen, Grand Sanctum, Wayshrine & 4 Racial Enclaves (4x2 -> 4x4 grid, top 2 rows used)
Invoke-GenAsset "raw_s9_empire_buildings" (
    "A clean 4 rows by 4 columns grid of isolated 3/4 top-down 16-bit 2D pixel art fantasy RTS buildings with wide empty transparent margins separating every building, top-left lighting, compact ground shadow. " +
    "Row 1: Col 1 Dragon Hatchery stable with nest and egg, Col 2 Stone Breeding Sanctuary pen, Col 3 Marble Patron Deity Temple with cyan crystal dome, Col 4 Small stone Wayshrine lantern. " +
    "Row 2: Col 1 Human Trade Guildhouse red-gold awning, Col 2 Sylvan Elf Herbal Garden pavilion with flowers, Col 3 Iron Dwarf Mead Hall and Anvil forge, Col 4 Orc Meat-Roast Pit and Wolf Kennel palisade. " +
    "Row 3: Col 1 Magitech Brass Clocktower Spire, Col 2 Runic Arcane Workshop, Col 3 Astral Summoning Spire obelisk with star ring, Col 4 Grand Runic Forge anvil. " +
    "Row 4: Col 1 Golden Dragon Egg crest badge, Col 2 Glowing Astral Summon star burst, Col 3 4-race Unity Festival banner bunting, Col 4 Golden Miracle Halo ring. " +
    $PartStyle
) "gpt-image-2"

Write-Host "ALL SESSION 9 RAW ASSETS GENERATED."
