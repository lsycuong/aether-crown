# 16 · Mobile Titan Citadels, Crystal Rune-Rails, Naval Warfare, Sky-Routes & Corsairs

> **Scope**: Session #11 (`PHASE_13`, `PHASE_15`, `CATALOG_TITAN_MODULES`, `CATALOG_NAVAL_SKY_AND_CORSAIRS`, `SYS_10 §3`) — deterministic 30Hz `0-alloc` `SimCore/Titans` & `SimCore/Naval`, `Multi-Modal Convoy`, `Right-of-Way = 255`, `60 FPS` `ProceduralBoneRig` extensions, `AcSaveGame v8`, Lockstep `ReplayCommandKind 77..81`, AI Naval Doctrine & HUD integration.

---

## 1. Architecture & File Ownership

| Subsystem | Files | Notes |
|---|---|---|
| Titans & Rune-Rail Sim | `src/SimCore/Titans/TitanEnumsAndStructs.cs`, `TitanCatalogs.cs`, `TitanAndRailSystem.cs`, `TitanAndRailSystem.ModulesAndSalvage.cs`, `TitanAndRailSystem.Salvage.cs` | `TitanStore[8]` `< 4 KB`, 24 modules, Base32 Share Code |
| Naval, Tides, Jetstreams & Corsairs | `src/SimCore/Naval/NavalEnumsAndStructs.cs`, `NavalAndCorsairSystem.cs`, `NavalAndCorsairSystem.Environment.cs`, `NavalAndCorsairSystem.Corsairs.cs` | `JetstreamBand[6]`, `CorsairHavenState[8]`, `SeaMineSlot[128]` |
| Multi-Modal Supply Routes | `src/SimCore/Colony/ColonyEnumsAndStructs.cs`, `ColonySimulationSystem.cs`, `ColonySimulationSystem.Convoys.cs` | `Road <-> NavalPort <-> CargoBarge <-> Rail/SkySkiff` |
| Right-of-Way & Crushable Props | `src/SimCore/UnitStore.cs`, `src/SimCore/World/SimWorld.Physics.cs`, `SimWorld.Movement.cs` | `RightOfWayPriority = 255`, `Jetstream` air boost |
| 60 FPS Modular Rigs & Overlays | `src/Rendering/Rig/ProceduralBoneRigEvaluator.TitansAndNaval.cs`, `RwMegaAtlas.ModularRig.cs`, `RwUnitBatchRenderer.TitansNavalOverlay.cs` | `titan_parts_atlas.png`, `naval_sky_parts_atlas.png` |
| AI Naval & Counter Doctrine | `src/AI/WWMapBridge.cs`, `src/AI/Tactics/WWTactics.Transports.cs`, `src/AI/WWDoctrine.Selection.cs` | Lowest-AA `BeachRamp`, `1:3` `nav_sonar_cutter`, `TitanCap` |
| Unit `.ini` Definitions | `game_data/assets/aether_crown/units/titans/*`, `units/naval_sky/*` | `3` Titans + `12` Naval/Sky/Corsair units (`TitansAndNavalCount = 15`) |
| HUD, Lockstep & SaveGame | `AetherInGameHud.SelectionBar.cs`, `EmpireDrawers.cs`, `DiplomacyDrawer.cs`, `DispatchCatalog.cs`, `AcReplay*.cs`, `AcSaveGame.cs` | `[D]` Deploy/Dive, `DSP_19..25`, `AcSaveGame v8`, `Cmd 77..81` |

---

## 2. Mobile Titan Citadels & Crystal Rune-Rails (`PHASE_13`)

1. **Three Titan Archetypes (`TitanCap = 1..2` per team, `0` Pop, `0` Tax — `Watchlist #5`)**:
   - `titan_strider` (`Strider Golem-Ark`, `OverCliff`, 6 articulated mechanical legs, `16,500 HP + 2,500 Aegis`, `9` deck slots, front armor `-25%`, rear `+20%`, `10s/12s` Deploy/Pack).
   - `titan_rail` (`Crystal Leviathan Train`, `4` articulated rail cars via `RailHistory[32]` ring buffer, `6.80 t/s`, `12` deck slots, `8s` Deploy/Pack, broadsides `-15%`).
   - `titan_sky` (`Aether Sky-Citadel`, `Air`, `7` deck slots, `12s` Deploy/Pack, `+35%` `Jetstream` speed, takes `1.55x SkyPiercer` & `Low-Altitude Stall (4s, ICD 18s)` at `< 60% HP` after `2` hits — `Watchlist #13`).
2. **24 Deck Modules & Deploy Cycle (`8–12s`)**:
   - Transit runs deck factories at `50%` and locks heavy `NeedsDeploy` weapons (`TM_C01`, `TM_C02`, `TM_C05`); `Deployed` unlocks `100%` production, `TM_B01 Aegis Ward Dome` (`r=12t`, `-25%` direct projectile dmg), `TM_A03 Field Kitchen` (`r=22t` Supplied + `+2% HP/s`), `TM_A06 Repair Mule` (`35 HP/s`), and `TM_B02 Scrying` (`34` sight).
   - Hard cap **`1` Group E Boss Core** (`TM_E01..E04`) per Titan (`Watchlist #9`). `FuelStarved` blocks `titan_sky` Deploy and applies `-40%` flight speed.
   - `TitanDrydock` in `WarForge` (`F8` sub-tab 2) supports `3` 1-Click Presets and `26`-char Base32 Share Code export/import.
3. **Crystal Rune-Rail, Right-of-Way & Titan Salvage**:
   - `PlaceRuneRailSpline` writes `HasRail` into `Map.TerrainDynamicGrid`, lays `Rail Bridge` across water, and auto-registers `Rail Switch` at 3-way junctions.
   - `DamageRuneRailAt` (`>= 150` Siege dmg) triggers `1.5s` Emergency Brake (`12%` HP shock at `> 5 t/s`) + `DSP_20`; onboard engineers auto-repair `1` tile/`6s` using `StoredAlloy`.
   - `RightOfWayPriority = 255` clears friendly small units aside in `ComputeUnitSeparation`, and `StepCrushableProps` crushes trees/crushable props cleanly.
   - On `0 HP`: **Escape Recall Pod** wounds aboard Commander (`60s`), preserves `LastBlueprints`, and spawns `TitanWreckState` (`420s` total, `300s` salvage race via `DSP_19`, `+40%` enemy Reverse-Engineering if stolen).

---

## 3. Naval Fleets, Multi-Modal Convoys, Jetstreams & Corsairs (`PHASE_15`)

1. **TopologyValidator, Jetstreams & Tidal Shoals (`Watchlist #3`, `#6`)**:
   - `RunTopologyValidator` verifies `>= 70%` connected water, coastal `PortSlot` & `BeachRamp` anchors, `Offshore Aether Spires`, and `3..5` closed `JetstreamBand[6]` loops (`+45%` Air speed / `+35%` `titan_sky`, `-30%` fuel, `-20%` headwind).
   - `TidalShoals` flip on `360s` cycles (`DSP_24` warning `60s` prior): `HighTide` swaps `Land -> Water` on marked coastal sectors (`<= 2` dirty sectors/tick into HPA*) and inflicts `-3% HP/s` + `Chill` on `Land` units while `Hover` stays immune.
2. **Submarines, Sea-Mines & Sonar (`0-alloc`)**:
   - `dwf_nautilus` dives to `Height = -6.0` (`UnitFlags.Submerged`) with `DiveStamina = 3,600` ticks (`120s`, `750`-tick surface recharge). Revealed by `nav_sonar_cutter` or `Sonar Ward Buoy` (`r = 20t`).
   - `Rune Sea-Mines` (`36`/team cap) detonate (`260` Siege+Pierce) on enemy `Water`/`Submerged` hulls (`r = 3.5t`) while strictly ignoring allies (`IFF`) and `Hover` (`elf_wind_frigate`).
3. **Multi-Modal Convoy & Freebooter Corsairs (`Watchlist #1`, `#6`, `#8`)**:
   - `SupplyRouteMode.MultiModalSea` chains `Road -> PortA (4.0s) -> Cargo Barge (600 cap) -> PortB (4.0s) -> Dest` (drops `50%` cargo as `SalvageCrate` if sunk). `SkySkiff` (`320 cap`, `4.4 t/s`) resupplies besieged cities or `titan_sky` directly.
   - `CorsairHavenState[8]` (`T1..T4`) caps `PlunderPool`, enforces `Anti-Self-Plunder` on `Letters of Marque (I..III)`, accepts `20%` `Tribute` (`600s` immunity), defects `40%` of fallen Nemesis commanders (`Watchlist #8`), and unlocks `cor_moon_brig` / `cor_cloud_phantom` on `T3–T4` first clear.

---

## 4. Verification Gates

- Unit & Integration Tests: `dotnet run -c Release --project tests\AetherCrown.Tests\AetherCrown.Tests.csproj -- --phase27` and full suite (`ALL TESTS PASSED`).
- Live Desktop QA: `--qa-phase1=<dir> --qa-tag=session11` captures Strider/Rail/Sky-Citadel Deploy siege, Titan Drydock drawer, Naval/Submarine/Sea-Mine battle, and Corsairs/Marque drawer (`s11_01..04.png`).
