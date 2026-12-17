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
$TileStyle = "painterly 16-bit 2D pixel art top-down RTS dungeon tileset swatches, muted warm-dark stone and organic clusters, top-left lighting, no harsh black crack outlines, no noisy sparkles, no text, no numbers, no grid lines"

# 1. 4 Dungeon Tilesets (4x4 grid, 1 row per dungeon archetype)
Invoke-GenAsset "raw_s12_vault_tiles" (
    "A clean 4 rows by 4 columns grid of 16 square top-down 16-bit 2D pixel art dungeon floor and wall tiles with slight spacing. " +
    "Row 1 (Ancient Rune Vault): Col 1 carved slate stone floor, Col 2 heavy stone masonry wall block, Col 3 stone floor with subtle cyan rune seam, Col 4 carved stone doorway threshold. " +
    "Row 2 (Dragonbone Sanctum): Col 1 dark volcanic basalt floor, Col 2 obsidian and dragon-rib wall block, Col 3 warm ember crack stone floor, Col 4 charred stone dais floor. " +
    "Row 3 (Abyssal Warren): Col 1 damp moss and chitin floor, Col 2 dark fungal-stone cavern wall, Col 3 pale green spore-vein floor, Col 4 organic bone threshold. " +
    "Row 4 (Sunken Arcane Spire): Col 1 polished indigo arcane marble floor, Col 2 dark crystal pillar wall block, Col 3 violet mana-conduit floor, Col 4 astral mosaic floor. " +
    $TileStyle
) "opaque"

# 2. 12 Dungeon Traps & Props + Entrance/Codex/Sanctum/Chest (4x4 grid)
Invoke-GenAsset "raw_s12_traps_props" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS dungeon traps, rune pillars and props, wide empty transparent margins around every single item. " +
    "Row 1: Col 1 Cyan Ward Pylon obelisk emitting barrier ring, Col 2 Bronze Soul Bell alarm pedestal, Col 3 Square glowing amber rune spike-fire floor plate, Col 4 Copper Miasma Gas Valve tank with green nozzle. " +
    "Row 2: Col 1 Heavy Crystal Bulkhead armored door gate, Col 2 Dormant brass-stone arcane turret cannon, Col 3 Pulsing purple Abyssal Spawning Sac egg pod, Col 4 Twin Arcane Laser Beam Gate pylons. " +
    "Row 3: Col 1 Hidden iron floor spike snare trap plate, Col 2 Violet Static EMP Disruptor Pylon, Col 3 Glowing golden Vault Supply Brazier altar with flame, Col 4 Cyan-gold circular Recall Extraction teleport pad. " +
    "Row 4: Col 1 Ancient carved stone Dungeon Vault Entrance portal arch, Col 2 Glowing rune-carved Codex Lore Monolith stone tablet, Col 3 Sealed Sanctum rune door shrine, Col 4 Ornate gold-iron Dungeon Treasure Chest. " +
    $SpriteStyle
)

# 3. 4 Vault Final Bosses & Vault Warden Modular Parts (4x4 grid)
Invoke-GenAsset "raw_s12_vault_bosses" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS dungeon boss modular parts, wide empty transparent margins around every single item. " +
    "Row 1 (Aegis-Prime Golem Boss): Col 1 Massive bronze-slate armored golem torso core, Col 2 Horned brass automaton helmet head, Col 3 Huge octagonal tower shield arm, Col 4 Heavy runic battle-hammer arm. " +
    "Row 2 (Pyro/Cryo-Varn Vault Dragon): Col 1 Scaled crimson-gold dragon torso body, Col 2 Horned dragon head with glowing maw, Col 3 Sweeping bat-like dragon wing, Col 4 Spiked segmented dragon tail. " +
    "Row 3 (Brood-Matriarch & Archon Malakor): Col 1 Bulbous violet chitin brood-queen abdomen torso, Col 2 Chitin crowned insectoid queen head, Col 3 Dark indigo robes torso of Archon Malakor, Col 4 Floating void-crystal crown head and staff of Malakor. " +
    "Row 4 (Vault Warden & Accessories): Col 1 Hulking obsidian-gold Vault Warden golem torso, Col 2 Glowing crimson visor warden head, Col 3 Heavy warden halberd axe blade, Col 4 Floating crystal ward orb satellite. " +
    $SpriteStyle
)

# 4. Waygates (WG_T1..T3, BEACON_T4, WG_SEAL), VFX & 8 Biome Dioramas (4x4 grid)
Invoke-GenAsset "raw_s12_waygates_dioramas" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS waygate portals and environmental diorama landmarks, wide empty transparent margins around every single item. " +
    "Row 1 (Waygates): Col 1 Rough moss-stone field Waygate arch T1 with dim cyan rune ring, Col 2 Ornate Solarian gold-marble Waygate Citadel arch T2 with bright portal, Col 3 Grand Astral Crystal Waygate arch T3 with floating pillars, Col 4 Portable brass-crystal Waygate Beacon T4 tripod pad. " +
    "Row 2 (Seal & Sanctum): Col 1 Heavy iron-obsidian Rune Seal Jammer Pillar with chains, Col 2 Splitting stone Sanctum seal burst with golden rune dust, Col 3 Diorama 1 broken petrified ancient windmill wheel in wheat, Col 4 Diorama 2 derailed crystal train car wedged in giant dragon ribs. " +
    "Row 3 (Dioramas 3-6): Col 1 Diorama 3 half-sunken airship hull with barrels in swamp mud, Col 2 Diorama 4 giant bronze anchor chained to sea god statue, Col 3 Diorama 5 frozen squad of knights and golem pointing spears, Col 4 Diorama 6 giant weathered iron titan anvil buried in desert sand. " +
    "Row 4 (Dioramas 7-8 & Lore): Col 1 Diorama 7 moss-covered sylvan stone harp around forest beast bones, Col 2 Diorama 8 floating shattered dragon throne over purple rift, Col 3 Ancient stone chronicle pedestal, Col 4 Small glowing sanctuary brazier. " +
    $SpriteStyle
)

# 5. Artifacts, Codex Badges & 9-Slice Frames (4x4 grid + 2 9-slice)
Invoke-GenAsset "raw_s12_codex_icons" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RPG item icons and codex emblems, wide empty transparent margins around every single item. " +
    "Row 1 (Artifacts 1-4): Col 1 Blue Tide Seal amulet, Col 2 Flaming Primordial Forge Hammer, Col 3 Emerald Swamp Filter alchemy flask, Col 4 Mirror-Crystal Ice Breastplate. " +
    "Row 2 (Artifacts 5-8): Col 1 Gold-Obsidian Eclipse Sundial Disc, Col 2 Sylvan Wooden Forest Flute, Col 3 Crimson Moon-Devourer Sigil Crest, Col 4 Golden Royal Heirloom Signet Ring. " +
    "Row 3 (Codex Badges 1-4): Col 1 Seed and Campfire stone emblem, Col 2 Anvil and Steam Gear emblem, Col 3 Glowing Mushroom and Vial emblem, Col 4 Compass and Storm Sail emblem. " +
    "Row 4 (Codex 5-6 & Keys): Col 1 Frozen Hourglass crystal emblem, Col 2 Golden Dragon Wing scroll emblem, Col 3 Ornate Vault Sigil-Key, Col 4 Leather Emergency Loot Pouch. " +
    $SpriteStyle
)

Invoke-GenAsset "raw_ui_codex_journal_9s" (
    "Single centered square 16-bit 2D pixel art medieval fantasy open parchment tome and wooden brass-riveted UI panel frame for 9-slice scaling, uniform dark oak border with brass corners and clean warm parchment center, crisp 1px dark ink outline, transparent outside border, no text, no icons inside center, flat top-down UI view."
)

Invoke-GenAsset "raw_ui_waygate_lens_9s" (
    "Single centered square 16-bit 2D pixel art arcane stone and cyan-rune UI panel frame for 9-slice scaling, slate stone border with glowing cyan corner runes and dark navy translucent-style flat center, crisp 1px dark ink outline, transparent outside border, no text, no icons inside center, flat UI view."
)

Write-Host "ALL SESSION 12 RAW ASSETS GENERATED."
