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

$SpriteStyle = "clean flat-shaded 16-bit 2D pixel art RTS game assets, 3/4 top-down view, 24-32 color palette, bold readable silhouette, 1px dark ink outline (#18141A), clean flat pixel clusters without noisy micro-textures, wide empty transparent margins separating every item, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. 6 Battlefield Monuments + Officer Academy + 3 VFX + 6 Gauntlet/Academy Pins (4x4 grid)
Invoke-GenAsset "raw_s15_monuments_academy" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS monuments, academy building, pixel VFX and map pins, wide empty transparent margins around every item. " +
    "Row 1 (Monuments 1-4): Col 1 Petrified ancient dragon skull fossil monument on mossy stone plinth (MON_01), Col 2 Shattered brass-crystal Titan core monument on pedestal (MON_02), Col 3 Carved granite war obelisk with crossed swords and banners (MON_03), Col 4 Gilded bronze imperial triumphal hero statue (MON_04). " +
    "Row 2 (Monuments 5-6 + Officer Academy): Col 1 Stone village warden shrine with lantern and shield (MON_05), Col 2 Cracked obsidian void rift ash pillar with sealed purple runes (MON_06), Col 3 Officer Academy building with blue-copper tiled roof, training courtyard and banner (bld_officer_academy idle), Col 4 Officer Academy building with golden glowing torch and fluttering flag (bld_officer_academy active). " +
    "Row 3 (3 VFX + Crest): Col 1 Golden vertical knight banner pillar light burst VFX (field commission), Col 2 Golden-amber heirloom torch flame transfer arc VFX (dynasty succession), Col 3 Rising rune dust and gold consecration ring VFX (monument erect), Col 4 Ornate crimson-gold heraldic shield crest emblem. " +
    "Row 4 (Gauntlet Node Pins): Col 1 Crossed swords battle node pin, Col 2 Covered supply wagon ambush pin, Col 3 Ancient vault archway key pin, Col 4 Warm glowing tavern mug and hearth inn pin. " +
    $SpriteStyle
)

# 2. Officer Portrait 4-Layer Modular Parts (4x4 grid)
Invoke-GenAsset "raw_s15_officer_portraits" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art chibi fantasy portrait modular layers facing front-3/4, wide empty transparent margins around every item. " +
    "Row 1 (4 Race Faces): Col 1 Chibi Human determined young face, Col 2 Chibi Sylvan Elf pointed-ear serene face, Col 3 Chibi Iron Dwarf stout braided face, Col 4 Chibi Ashfang Orc tusked fierce face. " +
    "Row 2 (6 Origin Hats/Helms part 1): Col 1 Steel infantry open bascinet helm, Col 2 Forest ranger feathered hood, Col 3 Winged brass outrider helm, Col 4 Bronze siege gunner goggles cap. " +
    "Row 3 (Origin Hats part 2 + Elder/Scars): Col 1 Arcane scholar hooded circlet, Col 2 Blacksmith leather apron-visor and hammer badge, Col 3 Wise silver-white long elder beard and eyebrows overlay, Col 4 Heroic diagonal facial scar and eyepatch overlay. " +
    "Row 4 (Scars/Beards + Backgrounds): Col 1 Golden laurel wreath crown overlay, Col 2 Battle-hardened iron jaw-guard collar overlay, Col 3 Royal blue-gold tapestry portrait frame backdrop, Col 4 Crimson-bronze war banner portrait frame backdrop. " +
    $SpriteStyle
)

# 3. 16 Mutator Icons Group A & B (RM_01..16) (4x4 grid)
Invoke-GenAsset "raw_s15_mutators_ab" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RPG skill and mutator spell icons inside clean square bevels, wide empty transparent margins around every item. " +
    "Row 1: Col 1 Double echoing golden rune bell, Col 2 Crimson blood orb filling energy flask, Col 3 Shattering cyan shield with lightning bolt, Col 4 Swirling storm of three golden skill runes. " +
    "Row 2: Col 1 Spectral blue ghost knight helm, Col 2 Golden radiant shield halo, Col 3 Winged marching war drum, Col 4 Piercing golden lance arrow. " +
    "Row 3: Col 1 Blazing fire elemental spirit bomb, Col 2 Granite stone armor chestplate, Col 3 Ricochet bouncing silver arrow, Col 4 Crimson vampire fangs and blood drop. " +
    "Row 4: Col 1 Red dragon head breathing flame cone, Col 2 Golden 5-star veteran medal, Col 3 Linked twin cyan crystal shields, Col 4 Arrow slicing dragon wing. " +
    $SpriteStyle
)

# 4. 16 Mutator Icons Group C & D (RM_17..32) (4x4 grid)
Invoke-GenAsset "raw_s15_mutators_cd" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RPG economy and elemental mutator icons inside clean square bevels, wide empty transparent margins around every item. " +
    "Row 1: Col 1 Steaming magical hearth cauldron pot, Col 2 Mechanical brass scrap magnet and coins, Col 3 Brass jet-engine gear thruster, Col 4 Overclocked golden anvil and ship deck. " +
    "Row 2: Col 1 Mini skyship launchpad deck, Col 2 Frothing wooden tavern ale mug, Col 3 Velvet purple merchant pouch with gold seal, Col 4 Glowing blue crystal ore vein surge. " +
    "Row 3: Col 1 Falling blazing meteor rock, Col 2 Green-gold healing firework burst, Col 3 Rain cloud with forked blue lightning, Col 4 Shattering ice crystal shard burst. " +
    "Row 4: Col 1 Swirling purple gravity black hole vortex, Col 2 Cracked EMP shockwave obelisk, Col 3 Pure purple arcane alchemy furnace, Col 4 Golden hourglass with compressed sand. " +
    $SpriteStyle
)

# 5. Session 15 UI 9-Slice Panels & Mobile Touch Icons (4x4 grid)
Invoke-GenAsset "raw_s15_ui_frames" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art UI 9-slice panels and tactical icons, wide empty transparent margins around every item. " +
    "Row 1: Col 1 Academy ledger parchment-wood 9-slice frame with brass rivets, Col 2 Open leather-bound chronicle book 9-slice frame, Col 3 Ornate golden dynasty family tree node 9-slice frame, Col 4 Mobile touch box-select glowing amber selection frame icon. " +
    "Row 2: Col 1 Brass expedition compass icon, Col 2 Red ambush signal flare icon, Col 3 Silver-topped elder walking cane icon, Col 4 Mentor wax-sealed scroll icon. " +
    "Row 3: Col 1 Promote golden sword medal icon, Col 2 Dynasty golden torch crown icon, Col 3 Mobile camera pan hand-drag icon, Col 4 Mobile box-select dashed square icon. " +
    "Row 4: Col 1 Co-op allied handshake crest icon, Col 2 Weekly leaderboard laurel trophy icon, Col 3 Export timelapse film-reel scroll icon, Col 4 Mercenary 128B wax-sealed contract icon. " +
    $SpriteStyle
)

Write-Host "ALL SESSION 15 RAW ASSETS GENERATED."
