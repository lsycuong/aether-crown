# Aether Crown — System Architecture

## 1. Runtime Boundaries

`AetherCrown.csproj` targets `net8.0` on `Godot.NET.Sdk/4.7.2` with `AllowUnsafeBlocks`, `Nullable`, and `ImplicitUsings` enabled. Development tooling and static assets (`tools/`, `tests/`, `docs/`, `game_data/`) are excluded from the runtime C# compilation unit via `DefaultItemExcludes`. `AetherCrown.sln` pairs `AetherCrown.csproj` with `tests/AetherCrown.Tests/AetherCrown.Tests.csproj`, which compiles pure-C# modules directly for Godot-free deterministic testing.

The entry scene `scenes/Main.tscn` instantiates `GameBootstrap` (`src/GameBootstrap.cs`), which steps simulation at a fixed `30 Hz` (`FixedStepDt = 1f / 30f`) while rendering interpolated frames (`PrevPos -> Pos`) at display refresh rate. Read-only assets load through `RwAssetVfs` (`src/IO/RwAssetVfs.cs`) from either loose `game_data/` or an encrypted `.acpack` archive (`--pack-path`), while saves, replays, settings, and logs write to `AcUserPaths`.

```mermaid
flowchart LR
  Boot["scenes/Main.tscn (GameBootstrap 30 Hz)"] --> Sim["SimWorld + AetherKingdomBrain"]
  Net["AcLockstepNet (UDP 5123) + Input"] --> Sim
  VFS["RwAssetVfs (game_data or .acpack)"] --> Catalogs["RealmMasterCatalog + RwUnitRegistry"]
  Catalogs --> Sim
  Sim --> Render["MultiMesh Renderers + Shaders"]
  Sim --> HudAudio["AetherInGameHud + RwAudioManager"]
```

## 2. Subsystem Overview

- **Simulation (`src/SimCore`, `src/Game`, `src/RealmData`)**: Separates deterministic Struct-of-Arrays (SoA) game state progression (`UnitStore`, `ProjectileStore`, `SimWorld`, colony life, combat, command, governance, ecology, dungeons, titans, triggers) from Godot scene-tree nodes, allowing reproducible verification and serialization (`src/IO`, `src/Net`).
- **Units & AI (`src/Units`, `src/AI`)**: `.ini` unit catalog parser/registry (`RwUnitRegistry`, `LogicBoolean` evaluator) paired with the 20-faction `AetherKingdomBrain` (3-tier LOD, macro expansion, tactical squads, diplomacy, and espionage).
- **Spatial & Navigation (`src/Map`, `src/Pathing`)**: Procedural continent/open-world generators and TMX loaders paired with 8-layer `PathLayerGrid`, `HpaPathfinder`, `FlowFieldCache`, and `LocalAStar`.
- **Rendering & Shaders (`src/Rendering`, `shaders/`)**: Uses nearest-neighbor texture filtering (`default_texture_filter=0` in `project.godot`), `MultiMeshInstance2D` batching (`RwUnitBatchRenderer`, `UnifiedYSortRenderer`, `ColonyAndCitizenRenderer`), and custom `.gdshader` files (`rw_unit_instanced`, `realm_sprite_instanced`, `ac_colony_instanced`, `rw_overlay_instanced`, `rw_fog_of_war`, `rw_telegraph_decal`, `rw_post_displacement`, `continent_ground_chunk`, `rw_prop_instanced`, `rw_terrain_water_lava`, `rw_tile_anim`).
- **Networking & Serialization (`src/Net`, `src/IO`)**: Deterministic lockstep multiplayer and LAN server discovery (`AcLockstepNet`, protocol `AC-1.0` on UDP port `5123`), `.acsave` savegames, `.acreplay` recordings, and `.acpack` VFS packaging.
- **Audio & UI (`src/Audio`, `src/UI`)**: Normalized 44.1 kHz Ogg Vorbis SFX (`-14 LUFS`, 78 files) and dynamic music tracks (`-16 LUFS`, 11 files) via `RwAudioManager` / `RwMusicStateMachine`, plus 9-slice HUD/menus (`AetherInGameHud`, `AetherMenuScreens`), `StringsLoader`, and `KeyBindingCatalog`.
- **Asset & Build Pipeline (`tools/`)**:
  - `AcAudioGen`: Procedural CC0 audio synthesizer (`ffmpeg` loudnorm).
  - `AcPackTool`: `.acpack` archive packer and verifier.
  - `asset_pipeline`: Atlas slicing, 32-color palette quantization (`palette_quantizer.py`), main-hall packing (`pack_main_halls_atlas.py`), and asset generation scripts.
  - `build_exe.ps1`: Dev and Steam Release export pipeline targeting `export_presets.cfg`.

## 3. Core Endpoints / Commands / Controls

| Surface | Identifier / Invocation | Purpose (Verified in Code) | Source |
|---|---|---|---|
| **UDP Lockstep & LAN** | UDP Port `5123` (`1024..65535` configurable) | `AC-1.0` lockstep packets (`ACN2`) & LAN broadcast (`ACLNPING` / `ACLNINFO`) | `src/Net/AcLockstepNet.cs`, `src/UI/RwGameSettings.cs` |
| **Runtime CLI (Core)** | `--smoke-test` · `--pack-path <file>` · `--lang=<code>` | Headless 10K-unit smoke check; `.acpack` VFS override; startup locale override | `src/GameBootstrap.cs`, `src/Game/GameBootstrap.Frame.cs` |
| **Runtime CLI (Launch/QA)** | `--map=<vfs>` · `--nofog` · `--qa-sandbox` · `--mobile-preview` | Boot directly into a map, sandbox world, or mobile-adaptive HUD preview | `src/GameBootstrap.cs` |
| **Runtime CLI (Benchmarks)** | `--perf-qa[=<dir>]` · `--perf-heavy` · `--perf-save=<file>` · `--perf-stress=<dir>` | Automated frame/sim profiler benchmarks and screenshot capture | `src/Game/GameBootstrap.PerfQa.cs`, `src/Game/GameBootstrap.PerfStress.cs` |
| **Runtime CLI (Visual QA)** | `--qa-phase1=<dir>` · `--qa-tag=<tag>` · `--qa-phase3\|4\|10` · `--qa-aether=<dir>` · `--qa-session9..17=<dir>` | Automated multi-stage scene & HUD screenshot verification | `src/GameBootstrap.cs`, `src/Game/GameBootstrap.Qa*.cs` |
| **Build & Test CLI** | `dotnet build AetherCrown.csproj -c Release` | Build runtime Godot/.NET assembly (matches `.github/workflows/ci.yml`) | `AetherCrown.csproj`, `.github/workflows/ci.yml` |
| **Test Suite CLI** | `dotnet run --project tests/AetherCrown.Tests/AetherCrown.Tests.csproj -c Release [--phase0..--phase35 \| --realm01..--realm10]` | Run full deterministic verification suite or a single phase filter | `tests/AetherCrown.Tests/Program.cs` |
| **Tooling CLI** | `AcPackTool <srcDir> <outPack>` · `AcAudioGen [outRoot]` · `build_exe.ps1 -Mode Dev\|Release [-SkipGodotExport]` | Pack `game_data` into `.acpack`; synthesize CC0 audio; stage/export builds | `tools/AcPackTool/Program.cs`, `tools/AcAudioGen/Program.cs`, `tools/build_exe.ps1` |
| **Camera Controls** | `WASD` / Arrows / Numpad `8/4/2/6` · `MMB` drag · Wheel / `PageUp` / `PageDown` · `Home` · `Ctrl+Space` | Pan camera, zoom across 3 strategic tiers (`0.35x..2.20x`), focus Command Center, jump to alert | `src/UI/KeyBindingCatalog.cs`, `src/Rendering/RwCamera.cs` |
| **Selection & Orders** | `LMB` select/box · `RMB` context order · `A/S/G/P/R/H/U/D/J` · `Ctrl+1..0` / `1..0` · `Ctrl+A/C/B/E/F/L/K` · `Shift+G` · `Space` | Select units/citizens/buildings, issue orders, cast `Q/W/E/R`, manage control groups & manual lock | `src/Game/GameBootstrap.Hotkeys.cs`, `src/Game/GameBootstrap.Input.cs` |
| **HUD & Diagnostics** | `F1..F4` lenses · `F6..F9` drawers · `F11` sandbox · `F12` chronicle · `Tab` minimap · `Esc` pause · `Ctrl+F3` profiler · `Shift+F3` passability · `Ctrl+T` clock · `Ctrl+S` save | Toggle overlay lenses, empire drawers, sandbox/chronicle UI, profiler, and world clock | `src/Game/GameBootstrap.Hotkeys.cs`, `src/UI/KeyBindingCatalog.cs` |
