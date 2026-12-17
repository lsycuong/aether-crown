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

$PartStyle = "clean flat-shaded 16-bit 2D pixel art modular sprite parts, 3/4 top-down RTS view, 24-32 color palette, bold readable silhouette, 1px dark ink outline (#18141A), clean flat pixel clusters without noisy micro-textures, wide empty transparent margins separating every item, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"

# 1. Titan Citadels & Rune-Rail Modular Parts (4x4 grid)
Invoke-GenAsset "raw_s11_titan_parts" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art modular fantasy-magitech RTS mobile fortress, armored train and sky-citadel parts, wide empty transparent margins around every single item. " +
    "Row 1 (Walker Titan): Col 1 Massive brass-and-stone octagonal Golem-Ark citadel body with armored prow and cyan rune trim, Col 2 Heavy brass mechanical articulated upper leg segment, Col 3 Heavy iron hydraulic claw foot lower leg segment, Col 4 Long cyan-gold Crystal Lance siege cannon turret barrel. " +
    "Row 2 (Crystal Rail Titan): Col 1 Armored brass-iron steam-crystal locomotive engine front car with cowcatcher, Col 2 Armored flatbed war-train carriage car with rune plates, Col 3 Heavy spoked iron train wheel with brass gear hub, Col 4 Wide bronze Siege Mortar cannon turret. " +
    "Row 3 (Sky Citadel Titan): Col 1 Floating marble-gold arcane Sky-Citadel airship hull with cyan crystal keel, Col 2 Four-blade brass airship rotor propeller, Col 3 Faceted cyan crystalline Aegis shield dome ring, Col 4 Twin-barrel Sky-Spear anti-air flak turret. " +
    "Row 4 (Deploy & Rail Track): Col 1 Heavy hydraulic iron stabilizer anchor clamp foot, Col 2 Scorched broken brass-stone titan wreckage hull, Col 3 Glowing crimson-violet arcane singularity core turret, Col 4 Top-down iron-and-cyan-rune railway track segment. " +
    $PartStyle
)

# 2. Naval Fleets, Airships, Corsairs & Sea Infrastructure (4x4 grid)
Invoke-GenAsset "raw_s11_naval_sky_parts" (
    "A clean 4 rows by 4 columns grid of 16 isolated 16-bit 2D pixel art fantasy-steampunk RTS ships, submarines, airships and pirate corsair vessels facing right, wide empty transparent margins around every single item. " +
    "Row 1 (Support & Sub): Col 1 Iron-ramp armored amphibious landing barge ship, Col 2 Sleek twin-hull fast sonar cutter warship with radar dish, Col 3 Agile wooden-iron mine-laying skiff boat, Col 4 Brass-iron mechanical Nautilus submarine with glass dome. " +
    "Row 2 (Sky & Hover): Col 1 Striped parchment-brass observation hot-air balloon gondola, Col 2 Solarian flying war-galleon airship with cream sails and brass hull, Col 3 Orc spiked war-balloon airship with fire barrels and tusks, Col 4 Sleek Sylvan silver-wood hover wind-frigate with crescent crystal sail. " +
    "Row 3 (Capstones & Corsairs): Col 1 Heavy ironclad Aether Dread-Monitor battleship with dual turrets, Col 2 Massive Zephyr Sky-Carrier Ark flying fortress with flight deck, Col 3 Dark violet-silver Moonveil Ghost-Brig pirate galleon with tattered sails, Col 4 Dark stealth Cloud-Veil pirate airship skiff with bat-wing sails. " +
    "Row 4 (Convoy & Sea Gear): Col 1 Wide wooden merchant Cargo Barge stacked with crates, Col 2 Nimble brass-canvas Aether Sky-Skiff cargo airship, Col 3 Timber-stone coastal Naval Port dock pier with crane, Col 4 Spiked iron Rune Sea-Mine sphere with glowing cyan runes. " +
    $PartStyle
)

Write-Host "ALL SESSION 11 RAW ASSETS GENERATED."
