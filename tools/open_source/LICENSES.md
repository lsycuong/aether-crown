# Open-Source Tooling in `tools/open_source/`

- **Python `.venv` (`Pillow`, `numpy`)**: MIT-CMU / BSD-3-Clause — Build-time asset pipeline (`palette_quantizer.py`) for `AetherMasterPalette` 32-color quantization, hard alpha cut (`< 128 -> 0`), and orphan pixel removal. Not shipped in runtime `.exe`.
- **DragonBonesCSharp** (`https://github.com/DragonBones/DragonBonesCSharp`): MIT License — Reference for standard DragonBones JSON skeletal keyframe & cubic-bezier curve format (`*_ske.json`: `frameRate`, `armature`, `bone`, `animation`, `rotateFrame` / `translateFrame` / `scaleFrame` with `tweenEasing` & `curve`).
- **COA Tools** (`https://github.com/ndee85/coa_tools`): GPL-3.0 (Build-time Blender addon ONLY — strictly excluded from runtime C# / `.acpack` / `.exe`, used solely as optional offline authoring reference).
