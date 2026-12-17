# AETHER CROWN — Assets, Fonts, Audio & Third-Party Licenses

> **Cleanroom IP Ledger**: All visual assets, typography (`SIL OFL 1.1`), audio (`CC0 1.0`), localization packs (`ac_*.json`), and game data in **AETHER CROWN** are original creations or sourced under permissive commercial-compatible licenses (`SIL OFL 1.1` / `CC0 1.0` / `MIT`). Legacy scaffolding assets from early prototyping have been completely removed from the repository and distribution builds.

---

## 1. Typography / Fonts (`game_data/assets/fonts/aether_crown/`)

| File | Font Family | Role in Game | Vietnamese UTF-8 | License | Source |
|---|---|---|---|---|---|
| `Lora-Bold.ttf` | Lora (Variable Bold) | `TitleFont` (Titles, Headings, Lore Banners) | Full (`0` missing glyphs across 134 VN diacritics) | `SIL Open Font License 1.1` (`Lora-OFL.txt`) | Google Fonts (`github.com/google/fonts/tree/main/ofl/lora`) |
| `BeVietnamPro-Bold.ttf` | Be Vietnam Pro Bold | `BodyBoldFont` (Buttons, TopBar, Badges, Dispatch) | Full (`0` missing glyphs across 134 VN diacritics) | `SIL Open Font License 1.1` (`BeVietnamPro-OFL.txt`) | Google Fonts (`github.com/google/fonts/tree/main/ofl/bevietnampro`) |
| `BeVietnamPro-Regular.ttf` | Be Vietnam Pro Regular | `BodyFont` & Universal Fallback Font | Full (`0` missing glyphs across 134 VN diacritics) | `SIL Open Font License 1.1` (`BeVietnamPro-OFL.txt`) | Google Fonts (`github.com/google/fonts/tree/main/ofl/bevietnampro`) |
| `Silkscreen-Bold.ttf` | Silkscreen Bold | Crisp Pixel Numerals / Tags (with `BeVietnamPro` fallback) | ASCII + fallback | `SIL Open Font License 1.1` (`Silkscreen-OFL.txt`) | Google Fonts (`github.com/google/fonts/tree/main/ofl/silkscreen`) |

---

## 2. Original 2D Pixel Art & Rig Assets (`SYS_10` Pipeline — Proprietary to AETHER CROWN)

| Asset Path | Description | Spec | Pipeline Script |
|---|---|---|---|
| `icon.png` / `icon.ico` | Official AETHER CROWN App Icon & Multi-Res Windows ICO | `256x256` PNG + `256/128/64/32/16` ICO | `tools/asset_pipeline/generate_colony_assets.ps1`, `slice_colony_assets.ps1` |
| `game_data/assets/ui/aether_crown/ui_mega_atlas.png` | 9-Slice Wood/Stone/Parchment UI Panels, Buttons, Icons & `aether_crown_crest` | `512x512` Nearest-Neighbor + `ui_atlas_manifest.json` | `tools/asset_pipeline/generate_raw_ui.ps1`, `slice_ui_assets.ps1` |
| `game_data/assets/ui/aether_crown/cursor_pointer.png` | Fantasy Gauntlet Pixel Cursor | `32x32` Nearest-Neighbor | `tools/asset_pipeline/slice_colony_assets.ps1` |
| `game_data/assets/tilesets/aether_world/biome_terrain_atlas.png` | 8 Biomes × 4 Terrain Layers (`20x20` per tile) | `80x160` Nearest-Neighbor + `biome_terrain_manifest.json` | `tools/asset_pipeline/generate_world_assets.ps1`, `slice_world_assets.ps1` |
| `game_data/assets/tilesets/aether_world/living_resources_atlas.png` | 4 Living Resources × 4 Stages (`Full/Half/Depleted/Regrow`) | `192x192` (`48x48` Bottom-Center) + `living_resources_manifest.json` | `tools/asset_pipeline/generate_world_assets.ps1`, `slice_world_assets.ps1` |
| `game_data/assets/settlements/settlement_atlas.png` | Settlements (`T1..T3`), 4-Season Farms, Tent, Kitchen, Dance Floor, Sanctum, Cemetery, Flower Bushes | `384x384` (`96x96` Bottom-Center) + `settlement_manifest.json` | `tools/asset_pipeline/generate_colony_assets.ps1`, `slice_colony_assets.ps1` |
| `game_data/assets/settlements/empire_buildings_atlas.png` | Hatchery, Grand Sanctum, Wayshrine & 4-Race Enclaves | `384x384` (`96x96`) | `tools/asset_pipeline/generate_session9_assets.ps1` |
| `game_data/assets/citizens/citizen_bubbles_atlas.png` | Chibi Status Bubbles (`Hungry`, `Sad`, `Sick`, `Flower`, `Strike`, `HeartFx`) | `144x24` (`24x24` cells) | `tools/asset_pipeline/slice_colony_assets.ps1` |
| `game_data/assets/aether_crown/units/**/*.png` | `31` Solarian Freeholds `T1–T4`, Era I Primal & Fortifications Unit Sheets (`5-Gen + FlipX`) | Nearest-Neighbor `FactionPaletteLUT` (`mode == 5`) | `tools/asset_pipeline/generate_solarian_units.ps1` |
| `game_data/assets/aether_crown/abyssal/**/*.png` | Abyssal Wyrmbrood Hives (`T1..T5`), 7 World Bosses & Arena Objectives | Nearest-Neighbor `FactionPaletteLUT` | `tools/asset_pipeline/generate_monster_rig_parts.ps1` |
| `game_data/assets/vfx/*.png` | Custom Fantasy Projectile, Status, Scar & Displacement Normal VFX | Packed into `RwVfxRenderer` `8x8` atlas | `tools/asset_pipeline/` |
| `game_data/assets/rig_parts/*.png` | Modular 2D Skeletal Rig `PartAtlas` (`char_parts`, `weapons_tools`, `vehicle_parts`, `dynamic_fx`, `monster_parts`, `hive_parts`, `race_forge_parts`, `beast_dragon_parts`, `titan_parts_atlas`, `naval_sky_parts_atlas`, `vault_bosses_parts_atlas`) | Nearest-Neighbor `5-Gen + FlipX` & `0-alloc` GPU MultiMesh (`AetherMasterPalette` 32 colors) | `tools/asset_pipeline/generate_modular_rig_parts.ps1`, `generate_session9_assets.ps1`, `generate_session11_assets.ps1`, `generate_session12_assets.ps1` |
| `game_data/assets/dungeons/*.png` | 4 Dungeon Archetype Tilesets (`tiles_vault_rune/dragon/warren/spire`) & `vault_traps_props_atlas.png` (`TR_01..12`) | `gpt-image-2` + Nearest-Neighbor + `AetherMasterPalette` 32 colors | `tools/asset_pipeline/generate_session12_assets.ps1`, `slice_session12_assets.ps1` |
| `game_data/assets/waygates/waygates_dioramas_atlas.png` | `WG_T1..T3`, `WG_BEACON_T4`, `WG_SEAL`, `VFX_SANCTUM_UNSEAL`, `DIO_01..08` | `gpt-image-2` + Nearest-Neighbor + `AetherMasterPalette` 32 colors | `tools/asset_pipeline/generate_session12_assets.ps1`, `slice_session12_assets.ps1` |
| `game_data/assets/ui/aether_crown/ui_*_9s.png`, `codex_icons_atlas.png` | `ui_codex_journal_9s.png`, `ui_waygate_lens_9s.png`, `ART_01..08`, `COD_01..06` | `gpt-image-2` + Nearest-Neighbor + `AetherMasterPalette` 32 colors | `tools/asset_pipeline/generate_session12_assets.ps1`, `slice_session12_assets.ps1` |

---

## 3. Cleanroom Audio Ledger (`CC0` — Normalized `44.1 kHz` Ogg Vorbis)

> All 78 SFX (`-14 LUFS`) and 11 Music Tracks across dynamic game-state buckets (`-16 LUFS`) are procedurally synthesized for **AETHER CROWN** via `tools/AcAudioGen` + `ffmpeg loudnorm` and dedicated under **CC0 1.0 Universal** (`In-Game Credits Required: No`).

| File Path | Original Name & Source | Author | License | In-Game Credits Required? |
|---|---|---|---|---|
| `game_data/assets/audio/sfx/ui_click_wood.ogg` .. `ui_dispatch_ping.ogg` (6 files) | AETHER CROWN Procedural UI & Command Pack (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/gacha_spin_crystal.ogg` .. `dynasty_succession_bell.ogg` (4 files) | AETHER CROWN Astral Spire & Dynasty Chimes (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/civ_hoe_dig.ogg` .. `civ_strike_grumble.ogg` (6 files) | AETHER CROWN Village Life & Ambience (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/wpn_sword_clash1.ogg` .. `wpn_lightning_crack.ogg` (8 files) | AETHER CROWN Melee, Bow, Steam & Arcane Weapons (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/siege_ram_gate.ogg` .. `vfx_explode_titan.ogg` (7 files) | AETHER CROWN Siege, Shield & Combo VFX (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/beast_dragon_roar.ogg` .. `alert_eclipse_gong.ogg` (5 files) | AETHER CROWN Dragon, Boss Telegraph & Eclipse Alerts (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/ship_cannon_boom.ogg` .. `titan_deploy_horn.ogg` (6 files) | AETHER CROWN Titans, Naval Cannon, Sonar, Mine & Corsair Horn (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/sfx_vault_gate_open.ogg` .. `sanctum_seal_open.ogg` (10 files) | AETHER CROWN Dungeons, Traps, Waygate Channel & Codex Chimes (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/sfx/forge_anvil_clang.ogg` .. `smuggle_crate_latch.ogg` (11 files) | AETHER CROWN War-Forge, Mercenary Contracts, Nemesis Duel & Trade Warfare (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/rig_parts/warforge_chassis_atlas.png` .. `warforge_weapons_atlas.png`, `merc_scars_atlas.png`, `trade_merc_icons_atlas.png` (4 atlases) | AETHER CROWN War-Forge Chassis/Weapons, Nemesis Scars & Trade Icons (`gpt-image-2` + Palette Quantizer 32c) | Project Original | `All Rights Reserved` (Project Original) | Yes |
| `game_data/assets/monuments/monuments_atlas.png`, `ui_officer_portrait_parts.png`, `gauntlet_mutator_icons_atlas.png`, `session15_ui_icons_atlas.png`, `ui_*_9s.png` | AETHER CROWN 6 Battlefield Monuments, Officer Academy, 4-Layer Portraits, 32 Gauntlet Mutators & Chronicle 9-Slice (`gpt-image-2` + Palette Quantizer 32c) | Project Original | `All Rights Reserved` (Project Original) | Yes |
| `game_data/assets/audio/sfx/officer_promote_fanfare.ogg` .. `chronicle_page_turn.ogg` (6 files) | AETHER CROWN Officer Academy, Expeditions, Gauntlet, Monuments & Chronicle (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/music/dungeon_delve/bgm_dungeon_tense.ogg` | `Dungeon Delve Tension` (`Phase 14`, `AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/music/tribal_peace/*.ogg` (2 tracks) | `Hearth of Windmills`, `Dawn Over Oak Tents` (`Era I`, `AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/music/kingdom_buildup/*.ogg` (3 tracks) | `Era II Guild Banners`, `Era III Runic Forges`, `Era IV Magitech Spires` (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/music/village_festival/lantern_square_waltz.ogg` | `Lantern Square Waltz` (`Village Festival`, `AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/music/battle_intensity/*.ogg` (2 tracks) | `Iron Vanguard Charge`, `Siege of Sundered Reach` (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |
| `game_data/assets/audio/music/eclipse_calamity/*.ogg` (2 tracks) | `Crimson Eclipse Omen`, `Vael-Nyx Awakening` (`AcAudioGen`) | AETHER CROWN Audio Synth | `CC0 1.0` | No |

---

## 4. Engine & Third-Party Software Notices

| Component | Purpose | License |
|---|---|---|
| Godot Engine 4.7.2 (.NET / Mono) | Cross-platform rendering & input shell | MIT License |
| .NET 8 Runtime | C# SimCore & AI execution | MIT License |
