$ErrorActionPreference = "Stop"
$BaseDir = "$PSScriptRoot\..\..\game_data\assets\aether_crown\abyssal"

function Write-MobileUnitIni($id, $disp, $tier, $hp, $sh, $armor, $dmgType, $dps, $range, $speed, $moveType, $fly, $stealth, $radius, $scale, $supply) {
    $dir = Join-Path $BaseDir $id
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $isMelee = if ($range -le 56) { "true" } else { "false" }
    $projImg = if ($isMelee -eq "true") { "" } else { "image: assets/vfx/proj_arcane.png`ninvisible: false" }
    $projInv = if ($isMelee -eq "true") { "invisible: true`ninstant: true" } else { "image: assets/vfx/proj_arcane.png`ninvisible: false" }
    $canAir = if ($fly -or $range -ge 140) { "true" } else { "false" }
    $airTag = if ($fly) { "isFlying: true" } else { "isFlying: false" }
    $stealthTag = if ($stealth) { "isStealth: true" } else { "isStealth: false" }
    $ini = @"
[core]
name: $id
displayText: $disp
displayDescription: Abyssal Wyrmbrood creature.
eraTier: $tier
faction: abyssal
price: $($tier * 140)
supplyCost: $supply
maxHp: $hp
maxShield: $sh
armorClass: $armor
damageType: $dmgType
mass: $(if ($armor -eq 'heavy' -or $armor -eq 'fortified') { 1800 } else { 420 })
techLevel: $tier
buildSpeed: 6.0s
radius: $radius
$airTag
$stealthTag
fogOfWarSightRange: 18

[graphics]
image: $id.png
image_wreak: NONE
image_turret: NONE
image_shadow: NONE
total_frames: 1
teamColoringMode: none
imageScale: $scale

[attack]
canAttack: true
canAttackFlyingUnits: $canAir
canAttackLandUnits: true
canAttackUnderwaterUnits: false
maxAttackRange: $range
shootDelay: 1.0s
isMelee: $isMelee
turretTurnSpeed: 10.0

[turret_main]
x: 0
y: 0
invisible: true
canShoot: true
projectile: mainStrike

[projectile_mainStrike]
directDamage: $dps
speed: 14.0
life: 1.6s
damageType: $dmgType
$projInv

[movement]
movementType: $moveType
moveSpeed: $speed
moveAccelerationSpeed: 0.12
moveDecelerationSpeed: 0.18
maxTurnSpeed: 6.5
turnAcceleration: 0.5
"@
    Set-Content -Path (Join-Path $dir "$id.ini") -Value $ini -Encoding UTF8
}

function Write-BuildingIni($id, $disp, $tier, $hp, $sh, $armor, $radius, $scale, $canAtk) {
    $dir = Join-Path $BaseDir $id
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    $atkBlock = if ($canAtk) {
@"
[attack]
canAttack: true
canAttackFlyingUnits: true
canAttackLandUnits: true
canAttackUnderwaterUnits: false
maxAttackRange: 210
shootDelay: 1.5s
turretTurnSpeed: 10.0

[turret_main]
x: 0
y: 0
invisible: true
canShoot: true
projectile: spireBolt

[projectile_spireBolt]
directDamage: 28
speed: 11.0
life: 1.5s
damageType: arcane
image: assets/vfx/proj_arcane.png
"@
    } else {
@"
[attack]
canAttack: false
"@
    }
    $ini = @"
[core]
name: $id
displayText: $disp
displayDescription: Abyssal Wyrmbrood structure.
eraTier: $tier
faction: abyssal
price: $($tier * 250)
supplyCost: 0
maxHp: $hp
maxShield: $sh
armorClass: $armor
damageType: arcane
mass: 8000
techLevel: $tier
buildSpeed: 10.0s
radius: $radius
displayRadius: $($radius + 4)
isBuilding: true
footprint: 0,0,0,0
constructionFootprint: 0,0,0,0
fogOfWarSightRange: 16

[graphics]
image: $id.png
image_wreak: NONE
image_turret: NONE
image_shadow: NONE
total_frames: 1
teamColoringMode: none
imageScale: $scale

$atkBlock

[movement]
movementType: BUILDING
moveSpeed: 0
"@
    Set-Content -Path (Join-Path $dir "$id.ini") -Value $ini -Encoding UTF8
}

# 8 Abyssal Wyrmbrood mobile units
Write-MobileUnitIni "aby_imp"       "Abyssal Imp"        1 280   0    "light"     "kinetic"    20  38  1.45 "LAND"            $false $false 10 0.70 1
Write-MobileUnitIni "aby_stalker"   "Umbral Stalker"     1 420   0    "light"     "pierce"     34  42  1.55 "LAND"            $false $true  11 0.78 2
Write-MobileUnitIni "aby_spitter"   "Blight Spitter"     2 680   0    "medium"    "arcane"     44  170 1.05 "LAND"            $false $false 13 0.85 2
Write-MobileUnitIni "aby_drake"     "Crimson Hatchling"  2 760   0    "medium"    "pierce"     52  145 1.50 "AIR"             $true  $false 14 0.90 2
Write-MobileUnitIni "aby_knight"    "Void Knight"        3 1450  650  "aegis"     "arcane"     78  50  1.15 "LAND"            $false $false 15 0.95 3
Write-MobileUnitIni "aby_crag"      "Obsidian Ravager"   3 2100  0    "heavy"     "siege"      95  48  0.90 "OVER_CLIFF"      $false $false 18 1.05 4
Write-MobileUnitIni "aby_wyrm"      "Blood Wyrm"         4 4400  1100 "heavy"     "arcane"     145 210 1.30 "AIR"             $true  $false 22 1.25 6

# 7 World Bosses (aby_sovereign = Vael-Nyx)
Write-MobileUnitIni "boss_ignis_vex"   "Ignis-Vex, Forge Tyrant"      4 26000 0    "heavy"     "siege"  185 240 1.05 "AIR"             $true  $false 32 1.65 12
Write-MobileUnitIni "boss_glacirath"   "Glacirath, Prismfrost Queen"  4 24000 6000 "aegis"     "arcane" 170 280 1.10 "AIR"             $true  $false 32 1.65 12
Write-MobileUnitIni "boss_mycelia_kor" "Mycelia-Kor, Spore Matriarch" 3 29000 0    "heavy"     "arcane" 155 220 0.80 "LAND"            $false $false 34 1.65 12
Write-MobileUnitIni "boss_thalassor"   "Thalassor, Tempest Wyrm"      4 25500 4500 "medium"    "pierce" 180 260 1.20 "AIR"             $true  $false 32 1.65 12
Write-MobileUnitIni "boss_krag_thul"   "Krag-Thul, Ironspine Heart"   3 34000 0    "fortified" "siege"  190 180 0.85 "OVER_CLIFF"      $false $false 36 1.75 12
Write-MobileUnitIni "aby_sovereign"    "Vael-Nyx, Abyssal Sovereign"  4 42000 8000 "aegis"     "arcane" 260 300 1.15 "AIR"             $true  $false 38 1.85 16
Write-MobileUnitIni "boss_sol_aurex"   "Sol-Aurex, Astral Phoenix"    4 30000 6000 "aegis"     "arcane" 210 260 1.25 "AIR"             $true  $false 32 1.65 12

# 5 Monster Hives
Write-BuildingIni "hive_pack"     "Scavenger Den"         1 1600  0    "fortified" 26 1.25 $false
Write-BuildingIni "hive_warren"   "Sub-Hive Warren"       1 2200  0    "fortified" 28 1.30 $false
Write-BuildingIni "hive_mycelium" "Spore Brood-Nest"      1 2000  0    "fortified" 30 1.35 $false
Write-BuildingIni "hive_lair"     "Elemental Dragon Lair" 2 5200  0    "fortified" 34 1.45 $true
Write-BuildingIni "hive_rift"     "Abyssal Tear Rift"     3 10500 3150 "aegis"     36 1.55 $true

# 7 Arena Objectives
Write-BuildingIni "obj_lava_chimney"  "Magma Vent Chimney"    3 2800 0    "fortified" 18 1.05 $true
Write-BuildingIni "obj_frost_prism"   "Glacial Mirror Prism"  3 2600 800  "aegis"     18 1.05 $true
Write-BuildingIni "obj_spore_cocoon"  "Resonant Spore Cocoon" 3 2400 0    "heavy"     18 1.05 $false
Write-BuildingIni "obj_storm_pylon"   "Coral Storm Pylon"     3 2800 600  "aegis"     18 1.05 $true
Write-BuildingIni "obj_stone_crystal" "Basalt Resonance Core" 3 3200 0    "fortified" 18 1.05 $false
Write-BuildingIni "obj_void_pylon"    "Void Seal Pillar"      4 3500 1000 "aegis"     20 1.15 $true
Write-BuildingIni "obj_phoenix_egg"   "Astral Rebirth Egg"    4 8000 0    "heavy"     22 1.20 $false

Write-Host "[INI_OK] Generated 26 Abyssal unit/boss/hive/objective INIs."
