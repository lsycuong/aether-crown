# PHASE 01 — Copy 100% Assets KPAH-on-HSO, VFS Catalogs & GPU Multi-Page Sprite Atlas

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #1 (mới sạch)**. Không cần đọc các hệ thống gameplay/AI/UI chưa liên quan.

---

## Prompt Gửi Cho Agent (Session #1)

Bạn là kỹ sư kiến trúc Godot 4 C# thực hiện **Phase 01/10** của kế hoạch chuyển đổi toàn diện KPAH-on-HSO sang AetherCrown RTS.

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\00_INDEX_AND_INVARIANTS.md` và `01_BOOT_LOOP_RENDER_AND_PERF.md`.
3. Đọc các file nguồn (CHỈ ĐỌC) trong `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `assets\manifest.json`
   - `Core\Character\CharacterSchemas.cs`
   - `Core\Character\EquipmentManager.cs`
   - `Core\World\WorldSchemas.cs`
   - `Core\World\HsoMapLoader.cs`
   - `Core\Combat\CombatSchemas.cs`
   - `Core\Combat\SkillCatalog.cs`
   - `Core\Companion\CompanionSchemas.cs`
4. Đọc các file đích hiện có trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\IO\RwAssetVfs.cs`
   - `src\Rendering\RwMegaAtlasPacker.cs`
   - `src\Rendering\RwMegaAtlas.cs`
   - `tests\AetherCrown.Tests\AetherCrown.Tests.csproj`

### 2. Nhiệm vụ chi tiết (Thực hiện 100%, không bỏ sót)

#### A. Copy 100% Asset pack sang `game_data/assets/kpah_hso/`
- Dùng PowerShell `robocopy` copy toàn bộ `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\assets\` sang `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\game_data\assets\kpah_hso\` (bỏ qua `*.import` và `*.uid` của project nguồn nếu có, giữ nguyên 100% cấu trúc `hso_world/`, `kpah_character/`, `manifest.json`).
- Kiểm tra đếm file thực tế trên đĩa sau copy khớp chính xác `manifest.json`:
  - `hso_world`: `751` PNG + `184` JSON (121 maps, 17 tilesets, 24 backgrounds, 363 props, 5 weather presets, 220 monsters, 36 bosses, 86 NPCs).
  - `kpah_character`: `1,530` PNG + `646` JSON (5 classes, 81 leg, 81 body, 84 head, 67 hat, 26 skins, 43 weapons, 5 splashes, 48 class skills, 8 clan skills, 29 buffs, 9 mounts, 1 dragon, 5 thần thú, 42 pets, 4 icon sheets).
  - Tổng cộng: **`2,281` PNG + `831` JSON**.

#### B. Dựng tầng Pure-C# Data Schemas & VFS Catalog Loader (`src/KpahHso/`)
Tạo thư mục `src/KpahHso/Schemas/` và `src/KpahHso/Catalogs/` (namespace `AetherCrown.KpahHso`, **không phụ thuộc Godot**, mỗi file `<= 500` dòng, tự động compile được trong cả `AetherCrown.csproj` và `tests/AetherCrown.Tests/AetherCrown.Tests.csproj` — cập nhật `<Compile Include="..\..\src\KpahHso\**\*.cs" ... />` vào `AetherCrown.Tests.csproj`):
1. Port 1:1 toàn bộ DTO/Enum từ KPAH-on-HSO (giữ nguyên tên field JSON `[JsonPropertyName]`):
   - `KpahCharacterSchemas.cs` (`ClassId`, `CharacterGender`, `CharacterDirection`, `CharacterAnimState`, `CharacterPartSlot`, `CharPartData`, `PartSlotIndexEntry`, `SkinDef`, `WeaponStyleDef`, `SplashAnimDef`, `CharacterClassDef`, `ClassesConfig`).
   - `KpahCombatSchemas.cs` (`SkillArchetype`, `BuffKind`, `CombatEffectLayer`, `DamagePopupKind`, `SkillDefinition`, `BuffDefinition`, `ArrowSpriteDef`, `VfxSpriteData`, `DEffectDescriptor`, `CombatantStats`, `SpriteTransform`).
   - `KpahCompanionSchemas.cs` (`PetMotionState`, `MountDef`, `DragonDef`, `ThanThuDef`, `MountsConfig`, `PetFollowBehavior`, `PetDef`, `PetsConfig`, `EquipmentIconsConfig`).
   - `HsoWorldSchemas.cs` (`TileCollisionKind`, `HsoMapData`, `MapIndexEntry`, `TileInfo`, `MapObjectProp`, `WeatherEffect`, `MonsterTemplate`, `NpcTemplate`, `PartSpriteFrameData`, `RenderableProp`, `WaterfallSpawn`).
2. Tạo `KpahVfsAssetBridge.cs`: đọc JSON/bytes đồng bộ & bất đồng bộ trực tiếp từ `RwAssetVfs` theo prefix `assets/kpah_hso/kpah_character/...` và `assets/kpah_hso/hso_world/...` (hoạt động cả khi chạy từ `game_data/` lẫn `game_data.acpack`).
3. Tạo `KpahHsoMasterCatalog.cs` (tách partial `.Character.cs`, `.Combat.cs`, `.Companion.cs`, `.World.cs` để mỗi file `<= 500` dòng):
   - Nạp 1 lần lúc boot (không đọc đĩa trong gameplay hot path):
     - Toàn bộ `classes.json`, `parts_index.json`, **tất cả** `char/{leg,body,head,hat}/*.json`, `skins.json` + toàn bộ `PartMetaFile` của skins, `weapons.json`, `splashes.json`.
     - Toàn bộ `skills.json`, `buffs.json`, `arrows.json`, `effects.json` + **toàn bộ** `d_effect/*.json` và `hieuung/*.json`.
     - Toàn bộ `mounts.json`, `pets.json`, `icons.json`.
     - Toàn bộ `maps_index.json`, `tilesets.json`, `table_item.json`, `weather_presets.json`, `ambient.json`, `monsters.json`, `monster_effects.json`, `npcs.json`.
   - Build sẵn **mảng phẳng O(1) tra cứu bằng `int` index** (`CharPartData?[]` theo `[slot][partId]`, `SkinDef[]`, `WeaponStyleDef?[,]` theo `[classId, styleId]`, `MonsterTemplate?[]`, `NpcTemplate?[]`, `MapObjectProp?[]`, `SkillDefinition?[,]` theo `[classId, skillId]`, `BuffDefinition?[]`, `MountDef[]`, `PetDef[]`, bảng lọc giới tính `MaleIds`/`FemaleIds`/`CounterpartId` dạng `int[]`) để hot path SimCore & Renderer chạy **0-alloc, không tra string Dictionary**.

#### C. Dựng GPU Multi-Page Rect Atlas (`src/Rendering/Kpah/KpahSpriteAtlas.cs` + `.Packer.cs`)
Do asset KPAH-on-HSO có `2,281` PNG kích thước đa dạng (nhân vật `16x24..64x64`, thú cưỡi/rồng/boss `64x64..256x256`, props HSO tới `~300x300`), thiết kế **GPU Shelf-Packed Multi-Page `Texture2DArray` (`2048x2048` hoặc `4096x4096`, `Nearest`, 1px extruded padding chống bleed)** cho phép vẽ toàn bộ nhân vật, thú cưỡi, pet, quái, NPC, props HSO, đạn và VFX chỉ bằng vài draw call `MultiMeshInstance2D`:
1. `KpahAtlasRect` (`readonly struct`, `ushort Page`, `ushort X`, `ushort Y`, `ushort W`, `ushort H`, `float U0`, `float V0`, `float Du`, `float Dv`) lưu trong mảng phẳng đánh chỉ mục bằng `int TextureHandle` (`0..N-1`).
2. `KpahSpriteAtlasPacker` (pure C# để test được trong `AetherCrown.Tests`): shelf/skyline bin-packer đa page `2048x2048` RGBA8, hỗ trợ thêm 1px border padding quanh mỗi sprite sheet để cắt sub-rect (`SrcX, SrcY, SrcW, SrcH`) trong shader không bao giờ dính viền sprite kế bên.
3. `KpahSpriteAtlas` (Godot):
   - Pack toàn bộ sprite PNG cần cho MultiMesh (`kpah_character` parts/skins/weapons/splashes/mounts/pets/skills/arrows/effects + `hso_world` objects/monsters/npcs/ambient) vào `Texture2DArray`, sau `CreateFromImages()` **bắt buộc `Dispose()` toàn bộ `Godot.Image` và giải phóng CPU byte[] RAM** (giống hợp đồng `RwMegaAtlas.cs`).
   - Giữ riêng cache `Texture2D` cho `17` tileset tĩnh (`tile0..16.png`), `tilewater*.png`, và waterfall textures (sẽ dùng ở Phase 02 & 03 cho chunked map renderer).
   - Cung cấp hàm nhanh `ResolveSubRegion(int texHandle, int srcX, int srcY, int srcW, int srcH, out float page, out float u0, out float v0, out float du, out float dv)` hoàn toàn **0-alloc** để Phase 03, 06, 07, 08 gọi thẳng khi điền `MultiMesh` buffer.
4. Gắn khởi tạo `KpahHsoMasterCatalog` vào `GameBootstrap._Ready()` (và truyền sang các renderer sau này) mà chưa phá vỡ vòng lặp hiện tại.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Thêm `tests/AetherCrown.Tests/PhaseKpah01AssetAtlasTests.cs` và đăng ký chạy trong `Program.cs` của `AetherCrown.Tests`:
   - Xác minh `RwAssetVfs` tìm thấy đủ `2,281` PNG & `831` JSON trong `game_data/assets/kpah_hso/`.
   - Xác minh `KpahHsoMasterCatalog.Load(vfs)` nạp sạch 0 lỗi: 5 classes, 81 leg / 81 body / 84 head / 67 hat, 26 skins, 43 weapons, 48 class skills + 8 clan skills, 29 buffs, 9 mounts + 1 dragon + 5 thần thú, 42 pets, 121 maps index, 17 tilesets, 363 props, 220 monsters (36 bosses), 86 NPCs.
   - Xác minh `KpahSpriteAtlasPacker` pack thành công toàn bộ kích thước ảnh thực tế, không trùng rect, mọi `TextureHandle` hợp lệ.
2. Chạy lệnh kiểm tra:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/00_INDEX_AND_INVARIANTS.md` (thêm entry cho `src/KpahHso/` và `KpahSpriteAtlas`).

### 4. Báo cáo bàn giao cuối Session #1
Chỉ kết thúc khi build 0 lỗi & toàn bộ tests PASS. Báo cáo ngắn gọn: số file PNG/JSON đã copy, số page `KpahSpriteAtlas` đã pack, RAM/VRAM ước tính, danh sách file đã tạo, và kết quả `ALL TESTS PASSED`.
