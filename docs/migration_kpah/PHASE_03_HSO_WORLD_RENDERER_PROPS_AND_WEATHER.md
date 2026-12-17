# PHASE 03 — HSO World Renderer (Tilesets, Nước Động, Thác Nước), Props Y-Sort & Thời Tiết HSO

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #3 (mới sạch)** sau khi Phase 02 đã PASS.

---

## Prompt Gửi Cho Agent (Session #3)

Bạn là kỹ sư đồ họa Godot 4 C# thực hiện **Phase 03/10**: thay thế renderer địa hình/cây cỏ cũ trong `RustedWarfareClone` bằng **HSO Mega-World Renderer chuẩn 1:1** (hỗ trợ đa tileset HSO trong cùng đại lục, chunk streaming `64x64` LRU `0-alloc`, nước động chu kỳ `14` tick, thác nước `2` frame, props `table_item.json` vẽ `MultiMeshInstance2D` Y-Sort `BottomY`, và hệ thống thời tiết + ambient effects của HSO).

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\01_BOOT_LOOP_RENDER_AND_PERF.md` và `02_MAP_PATHING_FOG_AND_TRIGGERS.md`.
3. Đọc nguồn HSO (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\World\HsoMapLoader.cs` (`GetGroundTileDrawOp`, `WaterAnimationCycleTicks = 14`, `WaterAnimationHalfCycle = 7`, `CollectWaterfallSpawns`)
   - `Core\World\YSortPipeline.cs`
   - `Godot\HsoWorldRenderer2D.cs`
   - `Godot\HsoWeatherOverlay2D.cs`
   - `assets\hso_world\ambient\weather_presets.json` và `ambient.json`
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\Rendering\RwMapRenderer.cs`, `RwMapRenderer.Chunks.cs`, `RwMapRenderer.Procedural.cs`, `RwMapRenderer.Props.cs`, `RwMapRenderer.Fog.cs`
   - `shaders\rw_terrain_water_lava.gdshader`, `shaders\rw_prop_instanced.gdshader`
   - `src\Rendering\Kpah\KpahSpriteAtlas.cs` (từ Phase 01)
   - `src\Map\HsoMegaWorldGenerator*.cs` (từ Phase 02)

### 2. Nhiệm vụ chi tiết (100% HSO Visual Parity + 60–144 FPS RTS Performance)

#### A. Ground Chunk Streaming Đa-Tileset HSO (`RwMapRenderer.HsoMegaWorld.cs`)
Thay thế nhánh vẽ procedural swatch cũ khi `map.IsHsoMegaWorld == true`:
1. **CPU Blit Tileset HSO vào Chunk `64x64` (`1536x1536 px` @ `TileSize=24`)**:
   - Nạp bộ đệm RGBA8 thô của 17 tileset tĩnh `tile0..16.png` 1 lần lúc khởi tạo (tổng rất nhẹ ~10–15MB RAM) để blit cực nhanh vào pool `_chunkPixelPool` (`0-alloc` khi stream chunk).
   - Mỗi ô `(tx, ty)` trong chunk đọc `tsId = map.HsoTilesetIdGrid[idx]` và `tileVal = map.HsoGroundTileGrid[idx]`:
     - Nếu `tileVal > 0`: blit ô `(0, (tileVal - 1) * 24, 24, 24)` từ `tile{tsId}.png` vào buffer chunk.
   - Giữ nguyên cơ chế **LRU tối đa `48` chunks**, stream tối đa `2` chunk/frame quanh camera, `Dispose()` `ImageTexture` khi evict, và tạo `ContinentalOverview` (`512x512` hoặc `1024x1024` trung bình màu từng vùng HSO) hiển thị khi `Zoom < 0.28f` và cấp cho Minimap!
   - Đảm bảo **TextureFilter = Nearest** trên toàn bộ chunk để pixel art HSO sắc nét tuyệt đối, không mờ nhòe.
   - Áp shader ánh sáng Ngày/Đêm (`WorldClock`) + ánh trăng/mùa nhẹ nhàng lên chunk nhưng **không làm sai màu/bết tối pixel art HSO**.

#### B. Lớp Nước Động 14-Tick & Thác Nước 2-Frame HSO (`HsoWaterAndWaterfallRenderer.cs`)
Thay cho mặt nước procedural cũ, tái tạo chính xác hiệu ứng nước & thác HSO bằng `MultiMeshInstance2D` (0-alloc):
1. **Nước Động (`tilewater*.png`)**:
   - Quét các ô đang nằm trong camera view rect (đọc từ danh sách nước đã index theo Sector `64x64`, không quét toàn map):
   - Dùng đúng công thức HSO `HsoMapLoader.GetGroundTileDrawOp`:
     - `phase = animTick % 14` (ở tốc độ `15 FPS` giống `HsoWorldRenderer2D.AnimationFps = 15f`).
     - `showWaterFrame = (phase < 7 && (tx & 1) == 0) || (phase > 7 && (tx & 1) != 0)`.
     - Khi `showWaterFrame`: vẽ sub-rect `((waterIdx / 10) * 24, (waterIdx % 10) * 24, 24, 24)` từ `tilewater{tsId}.png` (đã pack vào `KpahSpriteAtlas` hoặc sheet nước) bằng 1 `MultiMeshInstance2D` (`ZIndex` nằm ngay trên mặt đất tĩnh, dưới Props/Units).
2. **Thác Nước (`WaterfallSpawn`)**:
   - Đọc `map.HsoWaterfalls` đã index theo Sector `64x64`, vẽ `frame = animTick % 2`, mỗi frame lấy nửa trên/dưới (`frameH = texH * 0.5f`) bằng `MultiMeshInstance2D`, 0-alloc.

#### C. Hệ Thống HSO Props (`363` mẫu `table_item.json`) + Map Ambient Effects (`HsoPropAndEffectBatcher.cs`)
1. **Dữ liệu Prop sẵn sàng cho Unified Y-Sort**:
   - Không vẽ `living_resources_atlas.png` cũ nữa. Thay bằng **HSO Props thật từ `table_item.json`** đã pack trong `KpahSpriteAtlas`!
   - Xây dựng `HsoPropSectorIndex` (CSR theo Sector `64x64`, 0-alloc) gom cả:
     - Props tĩnh (`HsoPlacedProp` từ Mega-Map: nhà HSO, cổng, tượng, cầu, đèn, hàng rào, cây cổ thụ...).
     - Props tài nguyên sống (`BuildingAndPropStore`: cây/mỏ HSO có trạng thái `Full / Half / Depleted / Regrowing` — khi `Half` scale nhẹ/tối màu nhẹ, khi `Depleted` ẩn tán giữ gốc hoặc vẽ gốc cây, hồi phục tự động).
   - Cung cấp hàm `CollectVisiblePropsForYSort(Rect2 viewRect, ...)` với **0 heap allocation** đẩy trực tiếp `(DrawX, DrawY, Width, Height, SortY = (TileY + 1) * 24, AtlasPage, U0, V0, Du, Dv)` vào **Unified Y-Sort Pipeline** (tạm thời hiển thị ngay trong Phase 03 qua `HsoPropBatchRenderer`, và Phase 06 sẽ gộp chung 1 lượt sắp xếp `BottomY` với Nhân vật KPAH, Thú cưỡi, Pet, Quái & NPC!).
2. **Map Ambient Effects (`map.HsoEffects`, `eff_inmap0.png`, `eff_50..58.json`, `msg_eff_*.json`)**:
   - Vẽ các hiệu ứng điểm trên map (lửa trại làng, vòng sáng portal, đom đóm, bụi ma thuật...) đúng `layer` (`0` = dưới nhân vật, `1` = trên nhân vật) qua `MultiMeshInstance2D`.

#### D. Hệ Thống Thời Tiết HSO (`src/Rendering/Kpah/HsoWeatherRenderer.cs`)
Port 1:1 `HsoWeatherOverlay2D.cs` lên `MultiMeshInstance2D` (`0-alloc`, phủ theo camera viewport, không vẽ từng `DrawTextureRectRegion` rời):
- Hỗ trợ đủ 5 preset từ `ambient/weather_presets.json` (`leaf` `efleaf.png`, `snow` `efsnow.png`, `flower` `efhoa.png`, `rain`, `storm`).
- Tự động đổi thời tiết mượt theo **Zone HSO hiện tại dưới tâm camera** kết hợp `SeasonDirectorState` (Mùa Đông ưu tiên `snow`, Rừng ưu tiên `leaf`, Làng Xuân ưu tiên `flower`, Bão ưu tiên `rain`/`storm`), đồng thời cho phép người chơi/Sandbox override thủ công.

#### E. Tích Hợp `GameBootstrap.cs` & Shader `hso_sprite_instanced.gdshader`
- Tạo `shaders/hso_sprite_instanced.gdshader`: đọc `Texture2DArray` của `KpahSpriteAtlas`, hỗ trợ `FlipX`, `HitFlash` (cho Phase 06/08), `Alpha`, `DayNightTint`, `Nearest` sampling, clamp UV chống bleed.
- Nối `HsoWeatherRenderer` và nhánh `HsoMegaWorld` vào `GameBootstrap.cs`.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/PhaseKpah03WorldRenderTests.cs`:
   - Kiểm tra công thức nước động 14-tick (`GetGroundTileDrawOp`) khớp 100% `HsoMapLoader.cs` của KPAH-on-HSO (cả `tilesetId < 9` và `tilesetId >= 9`).
   - Kiểm tra `HsoPropSectorIndex` truy vấn `viewRect` trả đủ props, sắp xếp `SortY` tăng dần ổn định và **0 bytes heap allocation** trong vòng lặp 300 frame giả lập (`GC.GetAllocatedBytesForCurrentThread()`).
   - Kiểm tra mapping 5 preset thời tiết từ `weather_presets.json`.
2. Chạy compile & test + smoke-test Godot headless (nếu Godot executable có mặt):
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/02_MAP_PATHING_FOG_AND_TRIGGERS.md` & `01_BOOT_LOOP_RENDER_AND_PERF.md`.

### 4. Báo cáo bàn giao cuối Session #3
Báo cáo: số chunk pool/VRAM, số draw call đất/nước/thác/props/thời tiết, kết quả 0-alloc test, và kết quả `ALL TESTS PASSED`.
