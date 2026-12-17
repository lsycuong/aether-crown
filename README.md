# Aether Crown

A cleanroom 2D real-time strategy (RTS) engine and fantasy colony-warfare game built with **Godot 4.7 (.NET / C# 8)**, custom GLSL shaders, deterministic simulation architecture, and procedural audio synthesis.

## Highlights

- **Modular C# 8 Architecture (`src/`)**: Decoupled simulation core (`SimCore`), pathfinding (`Pathing`), AI commanders (`AI`), deterministic networking (`Net`), GPU-friendly rendering (`Rendering`), and custom shader effects (`shaders/`).
- **Cleanroom IP & Asset Pipeline (`docs/ASSETS_CREDITS_AND_LICENSES.md`)**: Original pixel-art atlases, procedural CC0 audio (`tools/AcAudioGen`), SIL OFL 1.1 typography (`Lora`, `Be Vietnam Pro`, `Silkscreen`), and reproducible slicing/quantization tooling (`tools/asset_pipeline`).
- **Automated Verification (`tests/`)**: Dedicated test suite isolated from the runtime assembly (`AetherCrown.csproj`).

## Repository Layout

| Path | Responsibility |
|---|---|
| `src/SimCore` | Core deterministic tick loop, world state, and simulation invariants |
| `src/Units` & `src/AI` | Unit behaviors, squad commands, and tactical AI decision trees |
| `src/Pathing` | Grid/flow navigation and collision avoidance |
| `src/Rendering` & `shaders/` | Atlas batching, faction palette LUT shaders, and VFX rendering |
| `src/Net` & `src/IO` | State synchronization, serialization, and save/load pipelines |
| `src/Audio` & `src/UI` | Dynamic audio bus controller and 9-slice HUD/journal system |
| `game_data/` | Runtime atlases, fonts, localization packs, and CC0 Ogg audio |
| `tools/` | `AcAudioGen`, `AcPackTool`, `asset_pipeline`, and Windows export scripts |
| `tests/` | Unit and simulation verification suite |

## Prerequisites

- [Godot Engine 4.7 (.NET / C# edition)](https://godotengine.org/download)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

## Quick Start

```bash
# 1. Verify C# build
dotnet build AetherCrown.csproj

# 2. Open project.godot in Godot 4.7 .NET and press F5 (Main scene: res://scenes/Main.tscn)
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
- Source code is licensed under the [MIT License](LICENSE).
