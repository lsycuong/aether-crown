param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

function Invoke-GenAsset([string]$Name, [string]$Prompt, [string]$Background = "transparent", [string]$Model = "gpt-image-2") {
    $OutFile = Join-Path $RawDir "$Name.png"
    if (-not $Force -and (Test-Path $OutFile) -and (Get-Item $OutFile).Length -gt 2048) {
        Write-Host "[SKIP] $Name.png already exists"
        return
    }
    Write-Host "[GEN] Requesting $Name ($Model, bg=$Background)..."
    $Body = @{
        model = $Model
        prompt = $Prompt
        size = "1024x1024"
        background = $Background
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

$SpriteStyle = "clean flat-shaded 16-bit 2D pixel art modular sprite parts, 3/4 top-down RTS view, 24-32 color palette, bold readable silhouette, 1px dark ink outline (#18141A), clean flat pixel clusters without noisy micro-textures, wide empty transparent margins separating every item, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. 10 War-Forge Chassis + 4 Core Armor Overlays + 2 War-Forge VFX (4x4 grid)
Invoke-GenAsset "raw_s14_wf_chassis" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy magitech RTS modular vehicle and golem chassis bodies WITHOUT top weapons, wide empty transparent margins around every single item, vivid green trim (#34A846) for team color mask. " +
    "Row 1: Col 1 Human Solarian brass-steel Steam-Carriage armored wagon chassis, Col 2 Human Aether-Clipper skyhull wooden-gold airship gondola, Col 3 Sylvan Elf Rootwalker ancient living treant chassis with green moss, Col 4 Sylvan Elf Prism-Glide sleek crystal hover skimmer. " +
    "Row 2: Col 1 Iron Dwarf Runic Juggernaut bronze-brass heavy golem torso with glowing cyan runes, Col 2 Iron Dwarf Ironclad Bore-Crawler armored front-drill tank hull, Col 3 Orc Behemoth armored war-beast howdah platform chassis, Col 4 Orc Scrap-Boiler spiked iron ramwagon chassis. " +
    "Row 3: Col 1 Universal Arachnid Crag-Walker mechanical 4-leg spider hub chassis, Col 2 Universal Nautilus brass-riveted steam submarine hull, Col 3 Heavy reactive mithril armor plating overlay trim, Col 4 Translucent cyan Aegis crystal ward dome ring overlay. " +
    "Row 4: Col 1 Shadow mirage stealth cloak shroud overlay, Col 2 Blazing magma Ignis boss core ring overlay, Col 3 Bright orange-gold anvil forging spark burst VFX, Col 4 Expanding cyan-blue reverse-engineering scanner pulse ring VFX. " +
    $SpriteStyle
)

# 2. 16 War-Forge Weapons & Turrets (4x4 grid)
Invoke-GenAsset "raw_s14_wf_weapons" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy magitech RTS modular weapon turrets and cannons for mounting on vehicles and golems, wide empty transparent margins around every single item. " +
    "Row 1: Col 1 Rapid brass steam-repeater twin-crossbow turret, Col 2 Quad-barrel flak anti-air shredder turret, Col 3 Copper tar-flame oil projector nozzle, Col 4 Heavy pneumatic spinning siege-drill ram. " +
    "Row 2: Col 1 Cyan crystal frost-shard cannon, Col 2 Heavy tungsten armor-piercing bolt-thrower ballista, Col 3 Brass lightning arc-disruptor tesla coil turret, Col 4 Twin steam torpedo launch tubes. " +
    "Row 3: Col 1 Double-tier brass steam cannon turret, Col 2 Golden-cyan mending prism repair emitter dish, Col 3 Glowing scrying searchlight spyglass turret, Col 4 Massive bronze crown siege mortar cannon. " +
    "Row 4: Col 1 Long cyan crystal rail-lance sniper barrel, Col 2 Focused astral prism laser emitter turret, Col 3 Multi-tube dragon-bane volley rocket rack, Col 4 Iron drop-pod automaton launcher bay. " +
    $SpriteStyle
)

# 3. 16 Nemesis Scars & Warlord Decals (4x4 grid)
Invoke-GenAsset "raw_s14_merc_scars" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art chibi warlord battle scar decals and trophy emblems, wide empty transparent margins around every single item. " +
    "Row 1: Col 1 Burned leather eye-patch scar emblem, Col 2 Riveted iron chest plate patch, Col 3 Broken dragon feather warhelm plume, Col 4 Silver silk eye-band scar. " +
    "Row 2: Col 1 Scorched silver cloak trim badge, Col 2 Glowing emerald crystal ear-ring talisman, Col 3 Mechanical brass gauntlet claw, Col 4 Cracked dwarf anvil helmet crest. " +
    "Row 3: Col 1 Brass quad-lens skyhunter monocle, Col 2 Diagonal nose slash crimson scar badge, Col 3 Copper lightning-rod crown, Col 4 Iron hook hand and broken anchor badge. " +
    "Row 4: Col 1 Torn obsidian dragon wing emblem, Col 2 Glowing molten magma heart rune, Col 3 Cracked purple crystal dragon horn, Col 4 Hooded dark skull revenant veil. " +
    $SpriteStyle
)

# 4. Trade Commodities, Guild Crests, Rank Badges & Map Pins (4x4 grid)
Invoke-GenAsset "raw_s14_trade_guild_icons" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS trade goods, guild crests, mercenary rank seals and map pins, wide empty transparent margins around every single item. " +
    "Row 1 (4 Commodities): Col 1 Golden wheat grain sack and bread loaf, Col 2 Green healing herbs bundle and iron ore ingot, Col 3 Glowing cyan Aether crystal shard cluster, Col 4 Ornate crimson velvet exotic spice chest. " +
    "Row 2 (3 Trade Guilds + Smuggler): Col 1 Runeforge Syndicate hammer-and-anvil brass seal, Col 2 Golden Granary wheat-sheaf and apothecary chalice seal, Col 3 Velvet Ledger dark purple dagger-and-coin seal, Col 4 Hooded smuggler cargo skiff pin. " +
    "Row 3 (Mercenary Ranks & Pins): Col 1 Bronze Rank E-D shield badge, Col 2 Silver Rank C-B winged sword badge, Col 3 Gold-Aether Rank A-S royal crown-sword badge, Col 4 Armored trade caravan wagon map pin. " +
    "Row 4 (Market & Nemesis FX): Col 1 Bright green market price UP arrow icon, Col 2 Bright crimson market price DOWN arrow icon, Col 3 Red glowing Nemesis skull-and-crossed-swords vendetta mark, Col 4 Purple-gold glowing emergency recall teleport scroll burst. " +
    $SpriteStyle
)

Write-Host "ALL SESSION 14 RAW ASSETS GENERATED."
