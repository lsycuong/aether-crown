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

# 1. 12 Terraforming Structures & Moving Parts (4x4 grid)
Invoke-GenAsset "raw_s13_ter_buildings" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy magitech RTS terraforming structures and modular parts, wide empty transparent margins around every single item. " +
    "Row 1: Col 1 Wooden and rope swamp Causeway Mat plank platform, Col 2 Iron-stone Thermal Coal Brazier glowing warm orange, Col 3 Timber and barrel Pontoon Bridge segment, Col 4 Reinforced stone and earth Flood Levee wall segment. " +
    "Row 2: Col 1 Heavy Stone Arch Bridge intact, Col 2 Collapsed ruined Stone Arch Bridge broken ends, Col 3 Copper-armored Stormbreak Shelter dome bunker, Col 4 Brass-crystal Icebreaker Heating Pylon spire. " +
    "Row 3: Col 1 Arched glass and iron Heated Agrarian Glasshouse dome, Col 2 Massive masonry Hydro-Aether River Dam wall, Col 3 Isolated rotating wooden-brass Dam Waterwheel and sluice gate module, Col 4 Dwarf stone mountain Tunnel Entrance arch portal. " +
    "Row 4: Col 1 Brass tactical Smokescreen Chimney Vent, Col 2 Tall Arcane Geo-Engine Weather Spire obelisk base, Col 3 Isolated floating cyan-gold concentric Geo-Spire rune ring module, Col 4 Rich glowing cyan-amber Tectonic Crystal Ore Vein cluster. " +
    $SpriteStyle
)

# 2. Cataclysm Overlays & VFX (4x4 grid)
Invoke-GenAsset "raw_s13_cataclysm_tiles_vfx" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy RTS weather overlays, ground hazards and disaster effects, wide empty transparent margins around every single item. " +
    "Row 1: Col 1 Crisp winter snowdrift edge patch, Col 2 Smooth pale cyan frozen river ice sheet, Col 3 Jagged dark-blue cracked brittle ice fracture lines, Col 4 Deep dark glowing magma tectonic earth fissure crack. " +
    "Row 2: Col 1 Animated swirling flood water ripple ring, Col 2 Muddy swirling flood foam crest wave, Col 3 Scorched round meteor impact crater pit, Col 4 Glowing volcanic ashfall ember cloud. " +
    "Row 3: Col 1 Shattering ice shards and water splash explosion, Col 2 Roaring mud-and-foam tsunami flood wavefront wall, Col 3 Erupting stone dust tectonic rift burst, Col 4 Crackling cyan-violet geomagnetic EMP storm arc. " +
    "Row 4: Col 1 Greenish-purple void acid rain splash burst, Col 2 Warm golden spring-sun rune aura ring, Col 3 Red-gold warning beacon pulse circle, Col 4 Dense grey-white tactical smokescreen puff cloud. " +
    $SpriteStyle
)

# 3. Imperial Law, Archetype Seals, Tribunal & Council Icons (4x4 grid)
Invoke-GenAsset "raw_s13_law_council_icons" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art medieval fantasy heraldic crests and UI icons, wide empty transparent margins around every single item. " +
    "Row 1 (4 Realm Seals): Col 1 Iron shield and crossed hammers Marshal crest, Col 2 Golden lantern and merchant scales Festive Guild crest, Col 3 Radiant sun and crystal Sanctum crest, Col 4 Crimson dragon and broken chain Rogue Sovereign crest. " +
    "Row 2 (4 Law Branches): Col 1 Steel sword and helmet Martial icon, Col 2 Golden wheat sheaf and coin Harvest icon, Col 3 Glowing purple crystal and temple Faith icon, Col 4 Brass justice scales and scroll Charter icon. " +
    "Row 3 (Tribunal & Council): Col 1 Wooden judge gavel on law book, Col 2 Crowned golden globe Council emblem, Col 3 Crimson royal wax seal stamp, Col 4 Broken iron shackle outlaw emblem. " +
    "Row 4 (Seasons & Cataclysm): Col 1 Cracked earth quake symbol, Col 2 Dragon flame meteor symbol, Col 3 Blue ocean flood wave symbol, Col 4 Weather compass and lightning spire symbol. " +
    $SpriteStyle
)

Write-Host "ALL SESSION 13 RAW ASSETS GENERATED."
