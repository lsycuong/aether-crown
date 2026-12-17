param([switch]$Force)
$ErrorActionPreference = "Stop"
$RawDir = "$PSScriptRoot\..\..\tools\asset_pipeline\raw"
New-Item -ItemType Directory -Force -Path $RawDir | Out-Null

$Endpoint = "https://vietcod.com/v1/images/generations"
$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }

$L3Style = "hand-crafted 16-bit 2D pixel art chibi RTS unit sprite sheet, 3/4 top-down RTS view, Tier-3 high figure-ground contrast, 1px dark ink outline (#1C1518), compact drop shadow under feet, clean sharp pixel clusters, no text, no grid lines, no numbers, no blur, no neon glow, transparent background"
$FiveDirGrid = "A clean 5 rows by 4 columns spritesheet grid of the SAME unit with wide empty transparent margins separating every single sprite. Rows (facing direction): Row 1 facing North (back view), Row 2 facing North-East (3/4 back-right), Row 3 facing East (side right), Row 4 facing South-East (3/4 front-right), Row 5 facing South (front view). "

$Jobs = @(
    # --- ERA I: PRIMAL CORE (6 UNITS) ---
    @{
        Name = "raw_unit_t1_gatherer"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding wooden pickaxe & mallet, col 2 Walk stride left, col 3 Walk stride right, col 4 Swing hammer repairing/gathering. Appearance: Tribal Builder chibi engineer in tan leather vest, vivid green headband & scarf (team color), stone-tipped hammer. " + $L3Style
    },
    @{
        Name = "raw_unit_t1_spear"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding flint spear & round wooden buckler, col 2 Walk stride left, col 3 Walk stride right, col 4 Thrusting flint spear forward in melee attack. Appearance: Flint Spearman chibi soldier in light hide armor, vivid green tunic cape (team color), flint-tipped spear. " + $L3Style
    },
    @{
        Name = "raw_unit_t1_slinger"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding wooden hunting bow, col 2 Walk stride left, col 3 Walk stride right, col 4 Drawing bow aimed upward/forward shooting arrow. Appearance: Wildwood Hunter chibi archer in forest-tan hood, vivid green cloak & quiver trim (team color), short recurve bow. " + $L3Style
    },
    @{
        Name = "raw_unit_t1_scout"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle riding nimble armored wild hound beast, col 2 Gallop stride 1, col 3 Gallop stride 2, col 4 Lunge bite & spear jab melee attack. Appearance: Wild-Hound Rider chibi scout in leather saddle, vivid green saddlecloth & pennant (team color), grey-brown swift wolf-hound. " + $L3Style
    },
    @{
        Name = "raw_unit_t1_shaman"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding ember-orb wooden totem staff, col 2 Walk stride left, col 3 Walk stride right, col 4 Raising staff casting bright amber-cyan arcane fire spark. Appearance: Hearth Shaman chibi mage in feathered mantle, vivid green sash & robe trim (team color), glowing ember crystal staff. " + $L3Style
    },
    @{
        Name = "raw_unit_t1_raft"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle wooden river skiff boat with chibi rower & lookout, col 2 Rowing oar stroke 1, col 3 Rowing oar stroke 2, col 4 Lookout firing heavy crossbow bolt from bow. Appearance: River Skiff fantasy timber boat with vivid green sail/banner (team color) and brass lantern. " + $L3Style
    },

    # --- SOLARIAN FREEHOLDS T2-T4 (11 UNITS: 10 Catalog + hum_catapult) ---
    @{
        Name = "raw_unit_hum_knight"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding steel kite shield & broadsword, col 2 March stride left, col 3 March stride right, col 4 Heavy shield-bash & broadsword slash attack. Appearance: Solarian Vanguard Knight chibi in ivory-steel plate armor (#EAE6DF), warm gold trim (#D4A24C), vivid green plumed helm & surcoat cloak (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_arbalest"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding brass steam-assisted crossbow, col 2 March stride left, col 3 March stride right, col 4 Aiming & firing glowing steel bolt from steam arbalest. Appearance: Steam Arbalest chibi marksman in ivory-steel half-plate, brass pressure canister on back, vivid green beret plume & tabard (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_lancer"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle mounted on armored white warhorse with long sun-lance, col 2 Gallop stride 1, col 3 Gallop stride 2, col 4 Charging forward couched sun-lance thrust with sweeping cleave arc. Appearance: Sun-Lance Cavalry chibi knight in ivory-gold barding, vivid green caparison & lance pennant (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_catapult"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle wheeled oak-and-brass siege trebuchet-catapult with chibi crew, col 2 Rolling wheels forward frame 1, col 3 Rolling wheels forward frame 2, col 4 Throwing arm snapped upright launching stone boulder. Appearance: Solarian Siege Catapult in dark oak timber, brass gears, ivory shield plates, vivid green heraldic banner (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_frigate"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle ornate fantasy galleon warship with broadside brass cannons, col 2 Sailing wake frame 1, col 3 Sailing wake frame 2, col 4 Firing broadside cannon salvo flash. Appearance: Broadside Brig fantasy wooden-and-steel warship, ivory hull trim, vivid green main sail & flags (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_cleric"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle holding golden sun-aegis scepter, col 2 Walk stride left, col 3 Walk stride right, col 4 Raising scepter projecting golden-cyan holy barrier & heal pulse. Appearance: Sanctuary Magus chibi priest in ivory-gold vestments, vivid green stole & shoulder mantle (team color), radiant cyan halo crystal. " + $L3Style
    },
    @{
        Name = "raw_unit_hum_steamwagon"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle armored fantasy steam-boiler war-carriage with brass turret cannon & smokestack, col 2 Rolling armored wheels 1, col 3 Rolling armored wheels 2, col 4 Main brass cannon firing heavy siege shell. Appearance: Solarian Steam-Tank in ivory-steel riveted plates, gold trim, chimney steam puff, vivid green heraldic side shields (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_mortar"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle heavy wheeled brass steam-howitzer artillery carriage with chibi gunner, col 2 Rolling carriage frame 1, col 3 Rolling carriage frame 2, col 4 Anchored legs deployed firing upward arcing mortar shell. Appearance: Crown Howitzer heavy brass siege mortar, ivory-steel gun shield, vivid green bannerette (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_skyclipper"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle sleek fantasy flying sky-clipper airship with canvas wings & cyan Aether propellers, col 2 Gliding flight 1, col 3 Gliding flight 2, col 4 Firing bow sky-piercer harpoon cannons. Appearance: Aether Clipper ivory-wood skyhull, brass fittings, glowing cyan Aether thruster orb, vivid green twin sails (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_paladin_mech"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle towering bipedal ivory-gold Aegis Paladin steam-golem mech with energy tower shield & rune halberd, col 2 Heavy stride left, col 3 Heavy stride right, col 4 Sweeping arcane halberd strike & projecting cyan shield wave. Appearance: Aegis Strider giant knight construct, ivory-steel armor, brass boiler, vivid green shoulder pauldrons & cape (team color). " + $L3Style
    },
    @{
        Name = "raw_unit_hum_solaris"
        Model = "gpt-image-2"
        Prompt = $FiveDirGrid + "Columns: col 1 Idle majestic colossal flying Solaris Dreadnought sky-citadel galleon with multi-deck cannons & golden sun-prow, col 2 Hovering majestic flight 1, col 3 Hovering majestic flight 2, col 4 Broadside & bow solar beam cannon firing. Appearance: Solaris Dreadnought T4 flagship, ivory-gold hull, glowing cyan Aether core, vivid green grand sails & banners (team color). " + $L3Style
    },

    # --- SIEGE FORTIFICATIONS & PRODUCTION BUILDINGS (1-DIR GRIDS) ---
    @{
        Name = "raw_siege_fortifications"
        Model = "gpt-image-2"
        Prompt = "A clean 2 rows by 4 columns grid of 8 isolated 3/4 top-down 2D pixel art fantasy RTS fortification buildings with wide empty transparent margins separating every item, no grid lines, no text, 1px dark ink outline (#1C1518), top-left lighting, compact shadow. " +
                 "Row 1: col 1 Tier-1 sharpened wooden Palisade defensive wall segment, col 2 Tier-2 heavy stone Bastion Wall segment with battlements, col 3 Tier-3 crystal-reinforced Aegis Wall segment glowing cyan rune shield, col 4 fortified stone Smart Gatehouse archway with iron portcullis & vivid green banner (team color). " +
                 "Row 2: col 1 stone Watchtower Beacon with signal brazier & crossbow slit, col 2 tall bronze-and-crystal Sky-Spear Anti-Dragon Spire turret, col 3 dark iron Inferno Oil-Fire Tower with blazing cauldron top, col 4 ground Oil & Spike Trench trap hazard with wooden stakes and dark sheen oil pool. " +
                 "crisp 16-bit 2D pixel art, Tier-2 medium contrast clean pixel clusters, transparent background"
    },
    @{
        Name = "raw_solarian_buildings"
        Model = "gpt-image-2"
        Prompt = "A clean 2 rows by 3 columns grid of 6 isolated 3/4 top-down 2D pixel art fantasy RTS Solarian human kingdom buildings with wide empty transparent margins separating every item, no grid lines, no text, 1px dark ink outline (#1C1518), top-left lighting, compact shadow. " +
                 "Row 1: col 1 Grand Solarian Command Citadel keep with ivory stone towers & bare flagpole (NO baked flag), col 2 Solarian Infantry Barracks training hall with shields & spears racked outside, col 3 Steam Foundry & Siege Workshop with bare brass chimney (NO baked smoke plume), gears & anvil. " +
                 "Row 2: col 1 Aether Sanctum & Sky-Dock spire with stone pad (NO floating crystal), col 2 Harbor Shipyard timber drydock over water with crane, col 3 Aether-Alloy Mine Extractor derrick with brass drill & glowing crystal crate. " +
                 "clean flat-shaded 16-bit 2D pixel art, 24-32 color palette, ivory-stone and warm wood with vivid green team accents, NO baked smoke plumes, clean pixel clusters, transparent background"
    },

    # --- FANTASY PIXEL VFX & TERRAIN SCARS ---
    @{
        Name = "raw_fantasy_vfx"
        Model = "gpt-image-2"
        Prompt = "A clean 4 rows by 4 columns grid of 16 isolated crisp 16-bit 2D pixel art fantasy combat VFX sprites and terrain decals with wide empty transparent margins, no grid lines, no text, clean sharp pixel clusters, no smooth neon blur, transparent background. " +
                 "Row 1 (Projectiles): col 1 feathered steel arrow pointing up, col 2 glowing cyan arcane bolt pointing up, col 3 blazing fire-stone catapult boulder, col 4 sky-piercer golden-cyan javelin pointing up. " +
                 "Row 2 (Beams & Lightning): col 1 horizontal golden holy beam segment, col 2 horizontal jagged cyan lightning bolt arc, col 3 curved bright steel-white melee sword cleave slash arc, col 4 round cyan rune shield impact ripple. " +
                 "Row 3 (Elemental Explosions): col 1 crisp pixel fire burst explosion, col 2 light-blue ice crystal shatter explosion, col 3 purple-cyan arcane overload burst, col 4 green acid corrode splash cloud. " +
                 "Row 4 (Terrain Scars & Status): col 1 dark dug-in artillery Crater ground decal with rubble rim, col 2 charred blackened Scorched earth & ember ground decal, col 3 jagged cracked dark-blue Broken Ice water decal, col 4 dashed 1px terracotta-amber telegraph warning ring marker. " +
                 "crisp 16-bit 2D pixel art, transparent background"
    }
)

# Run in parallel batches of 5 using .NET HttpClient tasks so all ~20 images finish quickly
Add-Type -AssemblyName System.Net.Http
$Client = [System.Net.Http.HttpClient]::new()
$Client.Timeout = [TimeSpan]::FromSeconds(240)
$Client.DefaultRequestHeaders.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new("Bearer", $ApiKey)

$BatchSize = 5
for ($i = 0; $i -lt $Jobs.Count; $i += $BatchSize) {
    $Tasks = @()
    for ($j = $i; $j -lt [Math]::Min($i + $BatchSize, $Jobs.Count); $j++) {
        $job = $Jobs[$j]
        $outFile = Join-Path $RawDir "$($job.Name).png"
        if (-not $Force -and (Test-Path $outFile) -and (Get-Item $outFile).Length -gt 2048) {
            Write-Host "[SKIP] $($job.Name).png already exists"
            continue
        }
        Write-Host "[QUEUE] $($job.Name) ($($job.Model))..."
        $json = (@{
            model = $job.Model
            prompt = $job.Prompt
            size = "1024x1024"
            background = "transparent"
            n = 1
        } | ConvertTo-Json -Depth 4)
        $content = [System.Net.Http.StringContent]::new($json, [System.Text.Encoding]::UTF8, "application/json")
        $task = $Client.PostAsync($Endpoint, $content)
        $Tasks += [PSCustomObject]@{ Job = $job; OutFile = $outFile; Task = $task }
    }

    if ($Tasks.Count -gt 0) {
        [System.Threading.Tasks.Task]::WaitAll(($Tasks | ForEach-Object { $_.Task }))
        foreach ($entry in $Tasks) {
            $resp = $entry.Task.Result
            $bodyStr = $resp.Content.ReadAsStringAsync().Result
            if (-not $resp.IsSuccessStatusCode) {
                throw "API error for $($entry.Job.Name): $($resp.StatusCode) $bodyStr"
            }
            $parsed = $bodyStr | ConvertFrom-Json
            $b64 = $parsed.data[0].b64_json
            if ([string]::IsNullOrWhiteSpace($b64)) {
                throw "Empty b64_json for $($entry.Job.Name)"
            }
            [System.IO.File]::WriteAllBytes($entry.OutFile, [Convert]::FromBase64String($b64))
            Write-Host "[OK] Saved $($entry.Job.Name).png ($((Get-Item $entry.OutFile).Length) bytes)"
        }
    }
}

$Client.Dispose()
Write-Host "ALL SOLARIAN UNITS, SIEGE BUILDINGS & VFX RAW ASSETS GENERATED."
