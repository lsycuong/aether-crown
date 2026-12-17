# Aether Crown

A cleanroom 2D real-time strategy (RTS) engine and fantasy colony-warfare game built with **Godot 4.7.2 (.NET 8 / C#)**, custom GLSL shaders, deterministic simulation architecture, and procedural audio synthesis.

![Preview](docs/screenshots/preview.png)

## Highlights

- **Modular .NET 8 / C# Architecture (`src/`)**: Decoupled simulation core (`SimCore`), pathfinding (`Pathing`), AI commanders (`AI`), deterministic UDP lockstep networking (`Net`), GPU-friendly `MultiMeshInstance2D` rendering (`Rendering`), and custom `.gdshader` effects (`shaders/`).
- **Cleanroom IP & Asset Pipeline (`docs/ASSETS_CREDITS_AND_LICENSES.md`)**: Original pixel-art atlases, procedural CC0 audio (`tools/AcAudioGen` — 78 SFX and 11 music tracks), SIL OFL 1.1 typography (`Lora`, `Be Vietnam Pro`, `Silkscreen`), and reproducible slicing/quantization tooling (`tools/asset_pipeline`).
- **Automated Verification (`tests/`)**: Standalone console test suite (`tests/AetherCrown.Tests/AetherCrown.Tests.csproj`) isolated from the runtime assembly (`AetherCrown.csproj`).

## Repository Layout

| Path | Responsibility |
|---|---|
| `scenes/` & `src/Game/` | Godot entry scene (`scenes/Main.tscn`), `GameBootstrap` fixed-step coordinator (`30 Hz`), input/hotkeys, QA & stress harnesses |
| `src/SimCore/` | Deterministic SoA simulation (`UnitStore`, `ProjectileStore`, `SimWorld`), actors, colony life, combat, command, dungeons, ecology, economy, empire, governance, naval, progression, terraforming, titans, trade, triggers, and warforge |
| `src/Units/` & `src/AI/` | `.ini` unit parser/registry, `LogicBoolean` evaluator, 20-faction `AetherKingdomBrain`, macro/tactics, diplomacy, and espionage |
| `src/Map/` & `src/Pathing/` | Continent/open-world/TMX map generators & loaders, 8-layer `PathLayerGrid`, `HpaPathfinder`, `FlowFieldCache`, and `LocalAStar` |
| `src/RealmData/` | Pure-C# data schemas (`ActorSchemas`, `SkillCombatSchemas`, `CompanionSchemas`, `WorldDataSchemas`) and catalog loaders |
| `src/Rendering/` & `shaders/` | GPU `MultiMeshInstance2D` batching (`RwUnitBatchRenderer`, `UnifiedYSortRenderer`, `ColonyAndCitizenRenderer`), VFX, and custom `.gdshader` files |
| `src/Net/` & `src/IO/` | UDP lockstep & LAN discovery (`AcLockstepNet`, default UDP port `5123`), `.acsave`/`.acreplay`, `RwAssetVfs`, `.acpack` archive (`AcPackArchive`), and `AcUserPaths` |
| `src/Audio/` & `src/UI/` | Dynamic audio manager (`RwAudioManager`, `RwMusicStateMachine`), 9-slice HUD/menus, localization (`StringsLoader`), and `KeyBindingCatalog` |
| `game_data/` | Runtime atlases, `.ini` unit definitions, localization packs, SIL OFL fonts, and CC0 Ogg audio |
| `tools/` | `AcAudioGen`, `AcPackTool`, `asset_pipeline` (PowerShell/Python), and `build_exe.ps1` |
| `tests/` | Standalone verification suite (`tests/AetherCrown.Tests/AetherCrown.Tests.csproj`) |
| `docs/` | Architecture specification, asset/license ledger, screenshots, and subsystem handbooks |

## Prerequisites

- [Godot Engine 4.7.2 (.NET / C# edition)](https://godotengine.org/download)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Optional (for asset/audio regeneration under `tools/`): Python 3 (`numpy`, `pillow`) and `ffmpeg`

## Quick Start

```bash
# 1. Restore & build C# runtime assembly (matches .github/workflows/ci.yml)
dotnet build AetherCrown.csproj -c Release

# 2. Run the standalone verification suite (optional phase filter, e.g. --phase0, --realm10)
dotnet run --project tests/AetherCrown.Tests/AetherCrown.Tests.csproj -c Release

# 3. Open project.godot in Godot 4.7.2 .NET and press F5 (Main scene: res://scenes/Main.tscn)
#    Or run the headless smoke test (requires a Debug build first):
dotnet build AetherCrown.csproj -c Debug
godot --headless --path . -- --smoke-test
```

To pack `game_data/` into an `.acpack` archive or stage a Windows build via `tools/build_exe.ps1`:

```powershell
# Pack game_data into a standalone .acpack file
dotnet run --project .\tools\AcPackTool\AcPackTool.csproj -c Release -- .\game_data .\build\dist\game_data.acpack

# Stage Release artifacts (add Godot export templates to produce the final .exe)
powershell -ExecutionPolicy Bypass -File .\tools\build_exe.ps1 -Mode Release -SkipGodotExport
```

For asset generation scripts under `tools/asset_pipeline/`, provide your image API key via environment variable rather than inline config:

```powershell
$env:AI_API_KEY = "your-api-key"
.\tools\asset_pipeline\generate_colony_assets.ps1
```

## Documentation & Licensing

- [System Architecture](docs/ARCHITECTURE.md)
- [Assets, Fonts & Audio Ledger](docs/ASSETS_CREDITS_AND_LICENSES.md)
- [Third-Party Notices](THIRD_PARTY_NOTICES.txt)
- Source-available for viewing and evaluation only. Modification, redistribution, or commercial use requires prior written permission from [Le Sy Cuong](mailto:lesycuong0167@gmail.com) — see [LICENSE](LICENSE).
