# 15 · Four Eras, Dragon Hatchery, Guardian Deities, Runic Forge, Astral Summoning & Multiracial Enclaves

> **Scope**: Session #9 (`PHASE_25`, `PHASE_07`, `PHASE_26`, `PHASE_24 §2.3`, `MASTER_CHARTER §4.7`) — deterministic 30Hz `SimCore/Empire`, AI integration, `AcSaveGame v5`, `ProceduralBoneRig` 60 FPS extension, Nearest-Neighbor pixel art atlases, and live HUD drawers (`TopBar`, `Drawer 0 Tab 1`, `Drawer 3`, `Drawer 4`, `Drawer 5`).

---

## 1. Architecture & Files

| Subsystem | Files | Line Cap Check |
|---|---|---|
| Empire Enums & Fixed Structs | `src/SimCore/Empire/EmpireEnumsAndStructs.cs` | `<= 410` lines (`0-alloc`) |
| Static Data Catalogs | `src/SimCore/Empire/EmpireCatalogs.cs` | `<= 200` lines |
| Coordinator & Binary Save (`v5`) | `src/SimCore/Empire/EmpireProgressionSystem.cs` | `<= 420` lines |
| 4 Eras & 6 Guardian Deities | `src/SimCore/Empire/EmpireProgressionSystem.ErasAndFaith.cs` | `<= 410` lines |
| Hatchery, F1 & Rebirth Egg | `src/SimCore/Empire/EmpireProgressionSystem.Hatchery.cs` | `<= 495` lines |
| 5-Tier Loot, Forge & Soft-Caps | `src/SimCore/Empire/EmpireProgressionSystem.ForgeAndSummon.cs` | `<= 320` lines |
| 3 Banners & Dynasty Succession | `src/SimCore/Empire/EmpireProgressionSystem.SummonAndDynasty.cs` | `<= 255` lines |
| Multiracial Enclaves & Doctrines | `src/SimCore/Empire/EmpireProgressionSystem.Enclaves.cs` | `<= 385` lines |
| AI Era/Faith/Enclave Driver | `src/AI/WWBrain.EraFaithMultiracial.cs` | `<= 80` lines |
| 60 FPS Rig Extension & Atlases | `src/Rendering/Rig/ProceduralBoneRigEvaluator.BeastsAndEnclaves.cs` | `<= 200` lines |
| Live Drawers (`F8/F9/F10/Court`) | `AetherInGameHud.EmpireDrawers.cs`, `AetherInGameHud.SpireAndEnclaveDrawers.cs` | `<= 405` / `<= 280` lines |

---

## 2. Core Systems & Hard Invariants

1. **Four Eras (`Tribal -> Kingdom -> Runes -> Magitech`)**:
   - Advance at `2/3` dynamic milestones, or via **Peaceful Time-Fallback** after `25m / 65m / 130m` (`45000 / 117000 / 234000` ticks) paying a `+50%` Alloy/Crowns/Fuel fee.
   - `EraTier` shifts `ProceduralBoneRig` material tint, crown emblems, and enables Steam/Propeller motion on Era III–IV vehicles.
2. **Dragon/Beast Hatchery (`bld_hatchery`) & 6 Deities**:
   - `2..6` Egg Incubator nests (`BP06` Crystal Incubator adds `+2` slots); eggs visually wobble (`EggProgress01 >= 0.75`).
   - `Auto-Feed` nurtures Juveniles; `Bond >= 80` unlocks `BeastTraitId`.
   - **Hard F1 Crossbreeding Cap & Anti-Farm Guard**: Requires Era III+, `Bond >= 70`, same `TerrainGroup`, non-F1 parents (`TrySellOrSalvageBeast => false`, F2+ returns `-1`).
   - Three roles: Commander Mount Slot `[3]` (dismounts safely via `SnapCommanderNearestWalkable`), Convoy Pack Guard, Combat Squadron (`SkyPiercer` triggers `Wing-Break` Grounded pose with folded wings on rig). Protected beasts (`Bond >= 80`, F1, or `MYT_01/02`) drop a **Rebirth Egg** instead of dying permanently.
   - 6 Guardian Deities (`DEI_01..06`, `OuroborosZul` unlocked on T3+ hive/boss): Festivals generate `Faith (0..500)`; offensive Major Miracles emit a `1.5s` `TelegraphZone` and share a `240s` global Major Miracle cooldown; Sanctums breathe at `sin(time)`.
3. **5-Tier Loot, Runic Forge, Career `<= +30%` Cap & Astral Summoning**:
   - **Steam Framing (`§4.7`)**: UI strictly uses `Astral Summoning` / `Hall of Crowns` / `Arcane Reliquary` / `Guild Dispatch` — ZERO `"Gacha"` text in Steam-facing UI.
   - 3 gameplay-earned Banners: Hall of Crowns (`Pity 50/10`, Wishlist `50/50->100%`), Arcane Reliquary (`Pity 35/8`, No-Dupe Blueprints), Guild Dispatch (`Weekly Cap 15`, `Pity 15`).
   - `+0..+5` `100%` Tempering, `75%` Salvage refund, `HyperbolicSoftCap` (Weapon DPS `<= +22%`, Armor EHP `<= +25%`, DR `<= 60%`, Move Speed `<= +30%`).
   - **Forge Visual Rig Swap**: Equipping weapons/armor updates `CommanderSlot.WeaponVisualId` / `ArmorVisualId` directly on the rendered `Modular Rig`.
   - **Career Potential & JobRank (`PHASE_24 §2.3`)**: Both `GetSettlementHealerSpeedBonus` and `GetTeamBlacksmithEfficiencyBonus` strictly enforce a hard **`+30%` (`0.30f`)** cap.
   - **Dynasty Succession**: Preserves `100%` Stars/Lv/Q-W-E/6 Gear slots, stamps `ItemFlags.Heirloom` onto Epic+ gear, and adds `+1 ElderCounselor` (`+2%` each, max `+10%`).
4. **Multiracial Enclaves (`PHASE_26`)**:
   - `Human / Sylvan Elf / Iron Dwarf / Orc` with `4x4 Harmony` matrix, `LAW_18..20`, per-race policy overrides, `EcoHeat` Elf penalty (`>= 70`), `6` Auxiliary unit `.ini`s (`elf_longbow` `SkyPiercer`, `elf_druid`, `dwf_ironbreaker`, `dwf_runesmith`, `orc_wolfrider`, `orc_warshaman`) strictly capped at **`<= 20%` empire Supply**, `4` Hybrid Doctrines, and Grand Unity Festival (`2x Faith` + No-Dupe `CREL_01..06`).
   - Racial heads/ears/beards/tusks & dragon parts rendered via Nearest-Neighbor 16-bit atlases (`race_forge_parts_atlas.png`, `beast_dragon_parts_atlas.png`, `empire_buildings_atlas.png`).

---

## 3. Session #17 Rebalance & Polish

- **4-Era Progression Costs (`EmpireCatalogs.cs`)**:
  - Era II: `650 Alloy / 550 Crowns / 0 Fuel` (`PeacefulFallbackTicks = 45000`).
  - Era III: `1500 Alloy / 1150 Crowns / 320 Fuel` (`PeacefulFallbackTicks = 117000`).
  - Era IV: `3400 Alloy / 2700 Crowns / 850 Fuel` (`PeacefulFallbackTicks = 234000`).
- **Endgame Dragon Normalization (`game_data/units/solarian/drg_*.ini`, `myt_phoenix.ini`)**:
  - `drg_void`: `132` direct / `62` AoE, radius `68`, `shieldMult 1.4`, `bldMult 1.25` (combined-arms + `elf_longbow` `SkyPiercer` counter stops solo sweep).
  - `myt_phoenix`: `118` direct / `56` AoE, radius `68`, `heal 42`.
  - Elemental Dragons (`drg_fire`, `drg_frost`, `drg_storm`, `drg_verdant`): normalized to `76-86` direct / `36-46` AoE.
  - Combined with Forge `HyperbolicSoftCap` (`<= +22%` Weapon DPS / `<= +25%` Armor EHP) and `+30%` JobRank cap, no single Commander/Dragon clears late-game defenses solo.
- **Audio & VFX Sync**:
  - `EmpireProgressionSystem.Hatchery.cs`: emits `beast_egg_crack` on egg crack and `beast_dragon_roar` + `FireBurst`/`SanctifiedPulse` on hatch.
  - `EmpireProgressionSystem.ErasAndFaith.cs`: offensive Major Miracle emits `vfx_inferno_whoosh` (`AlwaysPlay: true`) synced to high-contrast dark-rim `Telegraph`.

---

## 4. Verification Gates

- Unit Tests: `tests/AetherCrown.Tests/Phase25Session9Tests.cs` (`--phase25`), `Phase33Session17Tests.cs` (`--phase33`), and full suite `dotnet run -c Release --project tests\AetherCrown.Tests\AetherCrown.Tests.csproj` (`ALL TESTS PASSED`).
- Live Desktop QA: `--qa-session9=<dir>` & `--qa-session17=<dir>` verify Era progression, flying dragons at 60+ FPS, Forged gear, bustling village, tactical combat telegraphs/bars, and Empire Atlas readability.
