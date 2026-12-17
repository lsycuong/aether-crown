$ErrorActionPreference = "Stop"

$ProjectRoot = Resolve-Path (Join-Path $PSScriptRoot "..\..")
$OutDir = Join-Path $ProjectRoot "tools\asset_pipeline\generated_halls_v2"
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$ApiKey = $env:AI_API_KEY; if (-not $ApiKey) { throw "Set AI_API_KEY environment variable before running." }
$RefCottage = Join-Path $ProjectRoot "tools\asset_pipeline\style_ref\ref_cottage_lv1.png"
if (-not (Test-Path $RefCottage)) {
    throw "Missing style reference: $RefCottage"
}

# Exact Master Prompt from 21_PIXEL_ART_ASSET_GENERATION.md (Low-Res 16-bit SNES/GBA Retro RPG Style)
$MasterTail = "classic SNES and GBA game style, steep top-down 3/4 perspective, chunky visible square pixels, crisp 1-pixel dark black outlines, compact squat chibi proportions, simple limited vibrant color palette, clean pixel shading, no anti-aliasing, game asset, isolated on a solid white background. Match the exact chunky pixel size, cute squat house silhouette, and warm vibrant retro RPG aesthetic of the reference sprite. Strictly straight front-facing orthographic view (NOT isometric, NOT 45-degree angled), clean flat straight bottom base resting on ground with NO dark oval shadow puddle underneath, low detail density (NO tiny micro-bricks, NO crowded tiny windows, NO overly detailed miniature castle), no grass, no checkerboard, no text, no UI."

$Jobs = @(
    @{
        Name = "townhall_lv01"
        Desc = "a cozy Level 1 village thatched cottage town hall with fluffy golden-yellow straw roof, three small rounded roof bumps, simple grey stone chimney on top right, warm off-white plaster wall, cute arched wooden front door with grey stone doorstep and two small square windows, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv02"
        Desc = "a charming Level 2 village timber-and-plaster hall with warm orange-brown wooden shingle roof, chunky wooden beams, small simple wooden bell gable on top ridge, sturdy oak double front door with warm porch roof and two chunky windows, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv03"
        Desc = "a sturdy Level 3 medieval village guildhouse with bright warm terracotta-red tiled roof, chunky stone brick lower wall, timber upper gable, small chunky stone chimney, wide arched oak front door with stone steps and two glowing amber windows, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv04"
        Desc = "a vibrant Level 4 medieval town hall manor with bright cobalt-teal blue tiled roof, yellow-gold roof ridge trim, neat pale grey stone walls, small chunky central clock gable above the entrance, stout iron-bound wooden front gate and two cozy windows, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv05"
        Desc = "a chunky Level 5 fortified stone guild bastion hall with rich crimson-red tiled roof trimmed in gold, sturdy grey stone walls with two thick square stone corner pillars topped with small flame braziers, bold arched front oak gate with two small red flags, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv06"
        Desc = "a compact Level 6 medieval stone castle keep with two chunky stubby round flanking turrets with bright royal-blue conical roofs, sturdy grey stone crenellated front parapet, big bold arched timber-and-iron castle gate facing south and two glowing windows, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv07"
        Desc = "a chunky Level 7 emerald-and-stone fortress hall with bright royal-teal peaked central roof, sturdy light-grey stone battlement walls with two squat square corner watchtowers, crimson pennant flags, grand arched portcullis gate with stone steps and two warm torches, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv08"
        Desc = "a compact squat Level 8 royal white-stone castle hall with gleaming pale ivory brick walls, vibrant sapphire-blue and gold trimmed roofs, two chunky flanking conical spire towers, one central chunky keep tower holding a glowing sky-cyan crystal, bold gilded double gate facing south, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv09"
        Desc = "a chunky Level 9 grand imperial palace hall with clean bright ivory-white stone walls, vibrant royal-blue central domed roof ribbed in bright yellow-gold, two stout flanking golden-capped square towers, red carpet stone entry steps and bright golden double doors, short front wall, large dominant roof"
    },
    @{
        Name = "townhall_lv10"
        Desc = "a legendary squat chibi Level 10 mythic Aether Crown grand citadel palace with bright white-and-gold trimmed stone walls, vibrant royal-blue and burnished gold tiered roofs, chunky central golden crown spire holding a radiant sky-cyan crystal, four stout corner turrets with bright crimson flags and majestic golden arched gate, short front wall, large dominant roof"
    },
    @{
        Name = "ward_tower_t1"
        Desc = "a compact chunky medieval protective formation war-banner totem on a low square grey stone pedestal base (NO cottage, NO roof), sturdy dark brown oak pole hanging a bright glowing jade-green cloth talisman flag with simple gold rune symbol, two tiny lanterns at base, front-facing view"
    },
    @{
        Name = "ward_tower_t2"
        Desc = "a squat chunky medieval stone protective formation watch-pillar tower on a square stone base, stout grey stone pillar with glowing jade-cyan rune carvings, cute small royal-blue shingled pyramid cap roof over an open lantern top holding a glowing teal crystal, front-facing view"
    },
    @{
        Name = "ward_tower_t3"
        Desc = "a compact squat royal ivory-and-gold protective formation arcane spire tower on a sturdy square marble pedestal with small gold trim, bright glowing cyan rune stripes, radiant floating sky-cyan crystal inside a chunky golden crown ring at the top and two small crimson flags, front-facing view"
    }
)

$batchSize = 4
$allFailed = @()

for ($b = 0; $b -lt $Jobs.Count; $b += $batchSize) {
    $slice = $Jobs[$b..([Math]::Min($b + $batchSize - 1, $Jobs.Count - 1))]
    $psJobs = @()
    foreach ($item in $slice) {
        $name = $item.Name
        $outJpg = Join-Path $OutDir "$name.jpg"
        $outPng = Join-Path $OutDir "$name.png"
        if ((Test-Path $outJpg) -or (Test-Path $outPng)) {
            Write-Host "[SKIP] $name already exists"
            continue
        }
        $prompt = "Low-resolution 16-bit retro RPG pixel art sprite of $($item.Desc), $MasterTail"
        $psJobs += Start-Job -Name $name -ScriptBlock {
            param($ApiKey, $RefPath, $Prompt, $OutDir, $Name)
            $outJpg = Join-Path $OutDir "$Name.jpg"
            $outPng = Join-Path $OutDir "$Name.png"
            $respPath = Join-Path $OutDir "${Name}_resp.json"
            for ($try = 1; $try -le 3; $try++) {
                & curl.exe -sS --max-time 180 -X POST "https://vietcod.com/v1/images/edits" `
                    -H "Authorization: Bearer $ApiKey" `
                    -F "model=gemini-3-pro-image-preview" `
                    -F "image=@$RefPath" `
                    -F "prompt=$Prompt" `
                    -F "size=1024x1024" `
                    -F "n=1" `
                    -o $respPath
                if ($LASTEXITCODE -ne 0 -or -not (Test-Path $respPath)) {
                    Start-Sleep -Seconds 3
                    continue
                }
                try {
                    $raw = Get-Content $respPath -Raw
                    $json = $raw | ConvertFrom-Json
                    if ($json.data -and $json.data.Count -gt 0) {
                        $d = $json.data[0]
                        if ($d.b64_json) {
                            $bytes = [Convert]::FromBase64String($d.b64_json)
                            if ($bytes.Length -gt 4 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50) {
                                [IO.File]::WriteAllBytes($outPng, $bytes)
                                Remove-Item $respPath -Force -ErrorAction SilentlyContinue
                                return "OK:${Name}.png:$($bytes.Length)"
                            } else {
                                [IO.File]::WriteAllBytes($outJpg, $bytes)
                                Remove-Item $respPath -Force -ErrorAction SilentlyContinue
                                return "OK:${Name}.jpg:$($bytes.Length)"
                            }
                        } elseif ($d.url) {
                            & curl.exe -sS --max-time 120 -L $d.url -o $outJpg
                            if (Test-Path $outJpg -and (Get-Item $outJpg).Length -gt 1024) {
                                Remove-Item $respPath -Force -ErrorAction SilentlyContinue
                                return "OK:${Name}.jpg:url"
                            }
                        }
                    }
                    $snip = $raw.Substring(0, [Math]::Min(200, $raw.Length))
                    Write-Output "RETRY:${Name}:$snip"
                } catch {
                    Write-Output "ERR:${Name}:$_"
                }
                Start-Sleep -Seconds 3
            }
            return "FAIL:$Name"
        } -ArgumentList $ApiKey, $RefCottage, $prompt, $OutDir, $name
    }

    if ($psJobs.Count -gt 0) {
        Wait-Job -Job $psJobs | Out-Null
        foreach ($j in $psJobs) {
            $res = Receive-Job -Job $j
            Write-Host "[$($j.Name)] $($res -join ' | ')"
            if (-not ($res -match "^OK:")) {
                $allFailed += $j.Name
            }
            Remove-Job -Job $j -Force
        }
    }
}

if ($allFailed.Count -gt 0) {
    Write-Error "Failed to generate: $($allFailed -join ', ')"
    exit 1
}
Write-Host "[ALL_V2_GENERATED_OK] 10 Main Halls + 3 Ward Towers (SNES/GBA Style) ready in $OutDir"
