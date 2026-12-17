# Aether Crown — System Architecture

## 1. Runtime Boundaries

`AetherCrown.csproj` targets `net8.0` on `Godot.NET.Sdk/4.7.2` with `AllowUnsafeBlocks` and nullable reference types enabled. Development tooling (`tools/`, `tests/`, `docs/`, `game_data/`) is explicitly excluded from the runtime C# compilation unit via `DefaultItemExcludes`.

## 2. Subsystem Overview

- **Simulation (`src/SimCore`, `src/Game`, `src/RealmData`)**: Separates deterministic game state progression from Godot scene-tree nodes, allowing reproducible balance testing and clean state serialization (`src/IO`).
- **Spatial & Navigation (`src/Map`, `src/Pathing`)**: Tile and biome grid representations paired with unit steering and multi-unit pathfinding.
- **Rendering & Shaders (`src/Rendering`, `shaders/`)**: Uses nearest-neighbor texture filtering (`default_texture_filter=0` in `project.godot`) and palette lookup shaders (`FactionPaletteLUT`) over packed atlases to keep draw calls minimal.
- **Audio (`src/Audio`, `tools/AcAudioGen`)**: Normalized 44.1 kHz Ogg Vorbis SFX (-14 LUFS) and multi-bucket dynamic music tracks (-16 LUFS).
- **Asset & Build Pipeline (`tools/`)**:
  - `AcAudioGen`: Procedural audio synthesizer.
  - `AcPackTool`: Data and asset packing utilities.
  - `asset_pipeline`: Atlas slicing, 32-color palette quantization (`palette_quantizer.py`), and manifest generation.
  - `build_exe.ps1`: Reproducible export pipeline targeting `export_presets.cfg`.
