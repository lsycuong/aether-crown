# PHASE 04B — Chuẩn Hóa Tên Sạch Toàn Bộ Code, Shader, Test & Asset Của Phase 01–04 (Refactor Độc Lập)

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **1 Session Chat mới sạch** ngay sau Phase 04 (trước khi chạy Phase 05). Session này **CHỈ** làm nhiệm vụ đổi tên sạch (`kpah`/`hso` -> tên bình thường dễ nhận diện), **KHÔNG** thêm tính năng gameplay mới.

---

## Prompt Gửi Cho Agent (Session #4B — Rename & Cleanroom Refactor)

Bạn là kỹ sư refactor thực hiện **Phase 04B (Dọn Tên Sạch)**: loại bỏ 100% chữ `kpah`, `hso`, `Kpah`, `Hso`, `KpahHso` ra khỏi toàn bộ **tên thư mục, tên file, `namespace`, `class`, `struct`, `enum`, `field`, `property`, `method`, `shader`, `test` và thư mục `game_data/assets/`** đã tạo ở Phase 01–04 trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`.

### 1. Tài liệu & File cần đọc trước khi sửa
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md` (đặc biệt **§2 Bảng Ánh Xạ Tên Sạch**).
2. Chạy lệnh quét tất cả file chứa `kpah|hso` trong `src/`, `tests/`, `shaders/`, `docs/handbook/`:
   ```powershell
   Get-ChildItem -Path .\src,.\tests,.\shaders -Recurse -File -Exclude *.uid | Where-Object { $_.FullName -notmatch '\\bin\\|\\obj\\' } | Select-String -Pattern "kpah|hso" -List | Select-Object Path
   ```

### 2. Bảng Đổi Tên Bắt Buộc (Thực hiện 100%, giữ nguyên toàn bộ logic)

#### A. Thư mục Asset & Đường dẫn VFS
- Di chuyển `game_data/assets/kpah_hso/` -> `game_data/assets/realm_pack/`
  - `hso_world/` -> `world/`
  - `kpah_character/` -> `characters/`
- Cập nhật `RootPrefix = "assets/realm_pack"`, `CharacterPrefix = "assets/realm_pack/characters"`, `WorldPrefix = "assets/realm_pack/world"` và mọi string path liên quan trong `RealmVfsBridge`, `RealmMasterCatalog*`, `RealmSpriteAtlas`, `RwMapRenderer.Continent*`, `WorldProp*`, `WorldWater*`, `WorldWeather*`, `RealmPhase01..04*`.
- *(Kiểm tra các JSON inside `realm_pack/` nếu có đường dẫn nội bộ tương đối như `"skills/icons/..."`, `"char/..."` thì giữ nguyên vì `ResolveCharacterPath` / `ResolveWorldPath` tự nối prefix!)*

#### B. `src/KpahHso/` -> `src/RealmData/` (`namespace AetherCrown.RealmData`)
- `Schemas\KpahCharacterSchemas.cs` -> `Schemas\ActorSchemas.cs`
- `Schemas\KpahCombatSchemas.cs` -> `Schemas\SkillCombatSchemas.cs`
- `Schemas\KpahCompanionSchemas.cs` -> `Schemas\CompanionSchemas.cs`
- `Schemas\HsoWorldSchemas.cs` -> `Schemas\WorldDataSchemas.cs` (đổi `HsoMapData` -> `WorldMapData`, giữ nguyên `[JsonPropertyName]`!)
- `Catalogs\KpahVfsAssetBridge.cs` -> `Catalogs\RealmVfsBridge.cs` (`class RealmVfsBridge`)
- `Catalogs\KpahHsoMasterCatalog*.cs` -> `Catalogs\RealmMasterCatalog*.cs` (`class RealmMasterCatalog`)
- `Catalogs\HsoPropClassifier.cs` -> `Catalogs\WorldPropClassifier.cs` (`class WorldPropClassifier`)
- Cập nhật `tests\AetherCrown.Tests\AetherCrown.Tests.csproj` đổi `<Compile Include="..\..\src\KpahHso\**\*.cs" ... />` -> `..\..\src\RealmData\**\*.cs` và `..\..\src\SimCore\Actors\**\*.cs` (hoặc giữ `src\SimCore\**\*.cs` nếu đã bao gồm).

#### C. `src/Map/` & `RwTmxMap.cs` & `OpenWorldGenerator.cs`
- `HsoMapTypes.cs` -> `ContinentTypes.cs` (`WorldPlacedProp`, `WorldWaterfallPlacement`, `WorldAmbientEffect`, `WorldZoneMetadata`)
- `HsoMapTemplateLibrary.cs` -> `MapTemplateLibrary.cs` (`class MapTemplateLibrary`)
- `HsoMapTemplateStamper.cs` -> `MapTemplateStamper.cs` (`class MapTemplateStamper`)
- `HsoMegaWorldGenerator*.cs` -> `ContinentWorldGenerator*.cs` (`class ContinentWorldGenerator`)
- Trên `RwTmxMap.cs` & callers (`SimWorld*`, `GameBootstrap*`, `BuildingAndPropStore*`, `RwMapRenderer*`, `AetherInGameHud.Minimap.cs`):
  - `IsHsoMegaWorld` -> `IsContinentWorld`
  - `HsoTilesetIdGrid` -> `ZoneTilesetIdGrid`
  - `HsoGroundTileGrid` -> `WorldGroundTileGrid`
  - `HsoProps` / `HsoPlacedProp` -> `WorldProps` / `WorldPlacedProp`
  - `HsoWaterfalls` / `HsoWaterfallPlacement` -> `WorldWaterfalls` / `WorldWaterfallPlacement`
  - `HsoEffects` / `HsoMapEffectPlacement` -> `WorldEffects` / `WorldAmbientEffect`
  - `HsoZones` / `HsoZoneMetadata` -> `WorldZones` / `WorldZoneMetadata`

#### D. `src/Rendering/Kpah/` -> `src/Rendering/Realm2D/` (`namespace AetherCrown.Rendering.Realm2D`) & Shaders
- `KpahSpriteAtlas.cs` & `.Packer.cs` -> `RealmSpriteAtlas.cs` & `.Packer.cs` (`class RealmSpriteAtlas`, `RealmSpriteAtlasPacker`, `RealmAtlasRect`)
- `HsoPropAndEffectBatcher.cs` -> `WorldPropAndEffectBatcher.cs`
- `HsoPropBatchRenderer.cs` -> `WorldPropBatchRenderer.cs`
- `HsoWaterAndWaterfallRenderer.cs` -> `WorldWaterRenderer.cs`
- `HsoWeatherRenderer.cs` & `HsoWeatherSimulator.cs` -> `WorldWeatherRenderer.cs` & `WorldWeatherSimulator.cs`
- `HsoWorldRenderLogic.cs` -> `WorldRenderLogic.cs`
- `src/Rendering/RwMapRenderer.HsoMegaWorld*.cs` -> `src/Rendering/RwMapRenderer.Continent*.cs`
- `shaders/hso_ground_chunk.gdshader` -> `shaders/continent_ground_chunk.gdshader`
- `shaders/hso_sprite_instanced.gdshader` -> `shaders/realm_sprite_instanced.gdshader`
- Cập nhật tất cả tham chiếu `res://shaders/...` trong C# (`WorldPropBatchRenderer`, `WorldWaterRenderer`, `WorldWeatherRenderer`, `RwMapRenderer.Continent*`).

#### E. `src/SimCore/Kpah/` -> `src/SimCore/Actors/` (`namespace AetherCrown.SimCore.Actors`)
- `KpahCharacterStore.cs` -> `ActorProfileStore.cs` (`class ActorProfileStore`, `struct ActorProfileData`, `enum MountCategory`, `enum ActorProfileFlags`)
- `KpahGenderAndGearResolver.cs` -> `GenderGearResolver.cs` (`class GenderGearResolver`)
- `KpahProgressionSystem*.cs` -> `ActorProgressionSystem*.cs` (`class ActorProgressionSystem`)
- Đổi tất cả field/method trong `SimWorld.cs`, `SimWorld.Spawning.cs`, `ColonyEnumsAndStructs.cs`, `ColonySimulationSystem*.cs`, `CommanderSimulationSystem*.cs`, `EconomyAndBuildSystem.cs`, `CombatSystem.Damage.cs`, `GameBootstrap*.cs` (VD `SimWorld.KpahChars` -> `SimWorld.Actors`, `VisualCitizenSlot.Kpah` -> `VisualCitizenSlot.Profile`).

#### F. `tests/AetherCrown.Tests/`
- `PhaseKpah01AssetAtlasTests.cs` -> `RealmPhase01AssetAtlasTests.cs`
- `PhaseKpah02MegaMapTests.cs` -> `RealmPhase02ContinentMapTests.cs`
- `PhaseKpah03WorldRenderTests.cs` -> `RealmPhase03WorldRenderTests.cs`
- `PhaseKpah04ProgressionTests.cs` -> `RealmPhase04ActorProgressionTests.cs`
- Cập nhật `Program.cs` trong `tests/AetherCrown.Tests/` (đổi class name & CLI flag nếu có, giữ tương thích `--phase*` cũ nếu cần).
- **Xóa sạch thư mục rỗng**: `src/KpahHso/`, `src/SimCore/Kpah/`, `src/Rendering/Kpah/`, `game_data/assets/kpah_hso/`, cùng các file `.uid` mồ côi của những file đã đổi tên.

### 3. Cổng Kiểm Chứng Bắt Buộc (Verification Gate)
1. Chạy grep kiểm tra **0 file/folder/class/namespace/shader nào còn chứa `kpah` hoặc `hso`** trong `src/`, `tests/`, `shaders/`, `game_data/assets/`:
   ```powershell
   Get-ChildItem -Path .\src,.\tests,.\shaders,.\game_data\assets -Recurse -Exclude *.uid | Where-Object { $_.FullName -notmatch '\\bin\\|\\obj\\' } | Where-Object { $_.Name -match 'kpah|hso' }
   Get-ChildItem -Path .\src,.\tests,.\shaders -Recurse -File -Exclude *.uid | Where-Object { $_.FullName -notmatch '\\bin\\|\\obj\\' } | Select-String -Pattern "kpah|hso"
   ```
   *(Phải trả về rỗng hoàn toàn hoặc 0 kết quả ở code/tên symbol!)*
2. Build & chạy toàn bộ test suite (không được mất bất kỳ test case nào của Phase 01–04):
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật đường dẫn/tên class mới vào `docs/handbook/00_INDEX_AND_INVARIANTS.md`, `01_BOOT_LOOP_RENDER_AND_PERF.md`, `02_MAP_PATHING_FOG_AND_TRIGGERS.md`, `10_CITIZEN_COLONY_LIFE.md`.

### 4. Báo cáo bàn giao cuối Session #4B
Báo cáo: danh sách thư mục/file đã đổi tên, kết quả grep `0 hits` cho `kpah|hso`, kết quả `dotnet build` (0 errors) & `ALL TESTS PASSED`.
