# PHASE 02 — Bản Đồ Thế Giới Mở Siêu Rộng & Siêu Chi Tiết Theo Cấu Trúc Map HSO

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #2 (mới sạch)** sau khi Phase 01 đã PASS.

---

## Prompt Gửi Cho Agent (Session #2)

Bạn là kỹ sư kiến trúc map/pathing Godot 4 C# thực hiện **Phase 02/10**: thay thế hoàn toàn hệ thống sinh map cũ bằng **1 bản đồ thế giới mở mới siêu rộng, siêu chi tiết**, xây dựng **100% dựa trên cấu trúc map, 17 tileset, 363 props (`table_item.json`), thác nước, hiệu ứng bản đồ và mẫu bố cục từ 121 map của HSO**.

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\02_MAP_PATHING_FOG_AND_TRIGGERS.md`.
3. Đọc nguồn HSO (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\World\HsoMapLoader.cs`
   - `Core\World\CollisionGrid.cs`
   - `Core\World\WorldSchemas.cs`
   - `assets\hso_world\maps\tiles\tilesets.json`
   - `assets\hso_world\maps\maps_index.json`
   - Đọc mẫu 4–6 file `assets\hso_world\maps\map_*.json` đại diện các tileset chính (VD: `map_0.json` Ngôi Làng Nhỏ, `map_1.json` Làng Sói Trắng, `map_2.json` Khu Mỏ, `map_3.json` Bìa Rừng, `map_4.json` Hang Lửa, `map_7.json` và vài map băng/sa mạc/đầm lầy/thành cổ từ `maps_index.json`) để nắm rõ cách HSO phối `groundTiles` (đất, đường mòn, bờ cỏ, bờ nước, vách núi, cầu), `props` (`templateId`), `effects`, `portals`, `signs`, `spawns`.
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\Map\OpenWorldGenerator.cs`, `OpenWorldGenerator.Features.cs`, `BiomeTypes.cs`, `RwTmxMap.cs`
   - `src\SimCore\BuildingAndPropStore.cs`
   - `src\Pathing\PathingWorld.cs`, `HpaSectorGraph.cs`, `PathLayerGrid.cs`
   - `src\SimCore\FogOfWarSystem.cs`, `FogOfWarSystem.Sparse.cs`
   - `src\KpahHso\Catalogs\KpahHsoMasterCatalog*.cs` (từ Phase 01)

### 2. Kiến trúc Bản Đồ Siêu Rộng Mới (`HsoMegaWorldGenerator`)

Thay thế hoàn toàn lõi sinh map cũ để mặc định sinh **Đại Lục HSO Siêu Rộng** (`Standard = 2048x2048` tiles = `49,152 x 49,152 px`, hỗ trợ `1024x1024` cho Menu Showcase/Quick Test và `3072x3072` / `4096x4096` cho Grand Map; **`TileSize = 24 px`** khớp chuẩn 1:1 HSO):

#### A. Cấu trúc Dữ liệu HSO Mở Rộng trên `RwTmxMap` (0-alloc runtime, compact RAM)
Mở rộng `RwTmxMap` (giữ tương thích mọi field cũ cho tests/AI/pathing):
- `bool IsHsoMegaWorld`
- `int TileWidth = 24, TileHeight = 24`
- `byte[] HsoTilesetIdGrid` (`width * height`, mỗi ô ghi `tilesetId` `0..16` theo vùng/biome — cho phép kết hợp nhiều vùng sinh thái HSO trên cùng 1 đại lục liền mạch!).
- `ushort[] HsoGroundTileGrid` (`width * height`, lưu chính xác giá trị `groundTiles` `1-based` của HSO theo `tilesetId` tương ứng!).
- `List<HsoPlacedProp>`: đặt các prop thật từ `table_item.json` (`TemplateId`, `TileX`, `TileY`, `WorldX`, `WorldY`, `DrawX`, `DrawY`, `SortY = (TileY + 1) * 24`, `Flags` phân biệt prop tĩnh/cây thu hoạch được/mỏ đá/nhà làng HSO).
- `List<HsoWaterfallPlacement>`: sinh tự động bằng đúng quy tắc `TileInfo.Waterfalls` từ `HsoMapLoader.CollectWaterfallSpawns`.
- `List<HsoMapEffectPlacement>`: hiệu ứng môi trường HSO (lửa trại, cổng ánh sáng, sương, bụi ma thuật... đặt tại làng, cổng, bãi boss).
- `List<HsoZoneMetadata>`: mô tả từng Khu Vực / Vùng Đất (`ZoneId`, `Name`, `CenterTileX/Y`, `RadiusTiles`, `TilesetId`, `RecommendedLevelMin..Max`, `WeatherTypeId`, `IsVillageSafeZone`, `SourceTemplateMapId`, `SuggestedMonsterIds[]`, `SuggestedBossId`, `SuggestedNpcIds[]`).

#### B. Thiết kế Đại Lục Siêu Rộng & Siêu Chi Tiết (Kết Hợp 2 Tầng: Macro Continent + Micro HSO Map Stamping)
Không sinh nhiễu FBM phẳng nhạt nhẽo! Kết hợp **cấu trúc thật của 121 map HSO** để bản đồ vừa rộng mênh mông chuẩn RTS, vừa chi tiết từng góc làng/bờ sông/cầu/rừng/hang động như HSO thật:
1. **Phân vùng Đại Lục (16–24 Khu Vực Liên Kết Liền Mạch theo 4 Vành Cấp Độ `Lv 1 -> Lv 100+`)**:
   - **Vành 1 — Trung Tâm & Khởi Đầu (`Lv 1–15`, Tileset `0` Đồng Cỏ / Làng Mạc)**:
     - Cụm làng khởi đầu của Player & các vương quốc trung tâm (mẫu kiến trúc `map_0` Ngôi Làng Nhỏ, `map_1` Làng Sói Trắng, `map_3` Bìa Rừng): quảng trường lát đá, hàng rào gỗ, nhà dân HSO, cây cổ thụ, hồ nước động (`tilewater0`), bụi hoa, bãi quái `Lv 1–10` ngay ngoài cổng làng để dân mới sinh (`Lv 1`) ra farm được ngay.
   - **Vành 2 — Vùng Trung Nguyên & Rừng Mỏ (`Lv 15–40`)**:
     - Rừng Ảo Giác / Rừng Sâu (Tileset `0`/`1`/`3`), Khu Mỏ & Hẻm Đá (Tileset `2`/`4`), Đầm Lầy & Sông Lớn có **Cầu gỗ/đá + Thác nước** (`Waterfalls`).
   - **Vành 3 — Biên Ải Nguyên Tố (`Lv 40–75`)**:
     - Hang Lửa / Vùng Nham Thạch (Tileset núi lửa/hang động), Băng Nguyên Tuyết Phủ (Tileset tuyết + thời tiết `snow`), Sa Mạc / Hoang Mạc, Quần Đảo & Cảng Biển.
   - **Vành 4 — Cấm Địa & Điện Boss (`Lv 75–100+`)**:
     - Cổ Thành / Hầm Ngục / Đấu Trường World Boss nằm ở 4 góc & rìa đại lục, có đền đài, cổng dịch chuyển (`MapPortal` / Waygate), và bãi 36 Boss HSO.
2. **Kỹ thuật Stamp Kiến Trúc Từ 121 Map HSO Thật (`HsoMapTemplateStamper.cs`)**:
   - Đọc trực tiếp các file `assets/hso_world/maps/map_*.json` qua `RwAssetVfs` lúc generate:
     - Trích xuất **cụm địa hình + cụm props + cụm effects** thực sự từ các map HSO tiêu biểu (làng mạc, ngã tư, cụm nhà, bãi mỏ, đền thờ, hồ nước, cổng thành, cầu) rồi đóng dấu (stamp) vào tâm các Zone tương ứng của Mega-Map theo đúng `TilesetId` của map mẫu!
     - Phân tích thống kê tự động `groundTiles` hợp lệ cho từng `TilesetId` từ chính bộ 121 map (tile cỏ/đất đi được `< walkableMaxExclusive`, tile đường đi, tile bờ chuyển tiếp, tile nước `waterMinInclusive..walkableMaxExclusive`, tile vách núi/chặn `>= walkableMaxExclusive`) để lấp đầy vùng chuyển tiếp giữa các stamp bằng **auto-tiling chuẩn HSO** (đường lát nối giữa tất cả các làng/zone, sông suối có bờ hoàn chỉnh, thác nước ở vách cao, cụm cây/đá/nhà `table_item.json` phân bố tự nhiên theo đúng `TilesetId` mà chúng xuất hiện trong 121 map HSO!).
   - Bảo đảm **100% thông suốt liên lục địa**: chạy MST + mạng đường cái rộng `4–6` tile nối toàn bộ `Zone` & `SpawnAnchors` của 20 phe, tự đặt cầu vượt qua sông/nước, dọn sạch props chặn ngang đường cái và bán kính `18` tile quanh tâm làng spawn.
   - Bảo đảm **tất định 100% theo `matchSeed`**: cùng `(width, height, matchSeed)` luôn sinh ra y hệt từng tile, từng prop, từng zone.

#### C. Đồng Bộ Collision, `BuildingAndPropStore`, `PathingWorld (HPA*)` & `FogOfWar`
1. **Quy tắc va chạm chuẩn 1:1 `CollisionGrid.cs` HSO**:
   - Tile ground `< tileInfo.WalkableMaxExclusive` -> `Walkable` (nếu `tilesetId < 9 && tileVal >= tileInfo.WaterMinInclusive` -> `Water`, gán `TileTerrainFlags.Water` trừ khi là cầu `WaterBridge`).
   - Tile ground `== 0 || >= WalkableMaxExclusive` -> `Blocked` (`Cliff | BlockBuildings`).
   - Mọi prop đặt trên map: duyệt `template.Blocks` (`TileOffset(dx, dy)`) từ `table_item.json` và đánh dấu chặn chính xác ô `(prop.TileX + dx, prop.TileY + dy)` lên `PassabilityGrid` + `PathLayerGrid`!
   - Các prop thuộc nhóm cây/đá/mỏ tài nguyên HSO (phân loại rõ qua catalog helper `HsoPropClassifier`) được nạp vào `SimWorld.Props` (`BuildingAndPropStore` mở rộng thêm `ushort HsoTemplateId`, `int DrawX`, `int DrawY`, `int SortY`, `byte IsHarvestable`) để vừa giữ được cơ chế khai thác/mọc lại của RTS vừa giữ 100% hình ảnh HSO.
   - Tăng capacity `BuildingAndPropStore` nếu cần (hoặc tách `StaticDecorProps` theo sector CSR 0-alloc để map `2048x2048` chứa thoải mái `80,000+` prop HSO chi tiết mà vẫn `O(visible sectors)`).
2. **Đồng bộ `TileSize = 24`**:
   - Rà soát mọi chỗ hardcode `TilePx = 20` trong `OpenWorldGenerator.cs`, `RwTmxMap.cs`, `PathingWorld.cs`, `BuildingAndPropStore.cs`, `SettlementStore.cs`, `GameBootstrap.Match.cs`, `RwCamera.cs` để dùng `map.TileWidth` (`24`) thống nhất, không lệch tọa độ pixel <-> tile!
3. **Thay mặc định trong `OpenWorldGenerator.Generate(...)`**:
   - Chuyển `OpenWorldGenerator.Generate(w, h, seed, vfs)` sang gọi `HsoMegaWorldGenerator.Generate(...)` (có overload truyền `KpahHsoMasterCatalog` & `RwAssetVfs`) để mọi chế độ (`Title Showcase`, `New Conquest`, `Sandbox`, `SmokeTest`, `PerfQA`) đều chạy trên Đại Lục HSO mới.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/PhaseKpah02MegaMapTests.cs`:
   - Test sinh Mega-Map `1024x1024` và `2048x2048` bằng `HsoMegaWorldGenerator`: đo thời gian sinh (mục tiêu `< 3s` với `Parallel.For`), xác nhận `TileWidth == 24`, có `>= 12` Zone, sử dụng nhiều `TilesetId` HSO khác nhau, có hàng nghìn HSO props hợp lệ từ `table_item.json`, có nước động & thác nước.
   - Test **Determinism**: sinh 2 lần cùng `seed` -> byte-for-byte giống hệt `HsoGroundTileGrid`, `HsoTilesetIdGrid`, `PassabilityGrid`, danh sách `Props` & `Zones`.
   - Test **HPA* Connectivity**: tất cả `SpawnAnchors` của các phe và tâm các `Zone` đều thông nhau được trên `PathingWorld` (`CanReach == true`), không spawn dính ô `Blocked`.
   - Test **Prop Block Collision**: các ô trong `template.Blocks` của prop HSO thực sự bị chặn trên `PassabilityGrid`.
2. Chạy build & toàn bộ test suite:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/02_MAP_PATHING_FOG_AND_TRIGGERS.md` và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #2
Báo cáo: danh sách zone/tileset đã tích hợp trên Mega-Map, tổng số prop/waterfall/effect mẫu trên `2048x2048`, thời gian sinh map, kết quả HPA* connectivity & `ALL TESTS PASSED`.
