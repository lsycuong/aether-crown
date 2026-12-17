# 02 — Procedural Open-World, Biomes, HPA* Pathing, Sparse Fog & Living Resources

> **Trạng thái**: `[Đã cập nhật theo Phase 04B — Continent World Renderer 1:1 (Chunk 64x64 LRU 48 @ 1536x1536px Nearest, Nước động 14-tick & Thác 2-frame MultiMesh CSR, 363 Props table_item.json Y-Sort 0-alloc + Map Ambient Effects, 5 Thời tiết + ContinentalOverview Minimap)]`

## Phạm vi file trên đĩa thuộc tài liệu này
- **Continent World & Biomes (`src/Map/`, `src/RealmData/Catalogs/`)**:
  - `ContinentTypes.cs` (`WorldPropFlags`, `WorldPlacedProp`, `WorldWaterfallPlacement`, `WorldAmbientEffect`, `WorldZoneMetadata`, `WorldPropSectorIndex` CSR `64x64`)
  - `src/RealmData/Catalogs/WorldPropClassifier.cs` (phân loại tất định O(1) toàn bộ `363` props `table_item.json` thành `Tree / Rock / ResourceDeposit / VillageBuilding / StaticDecor`)
  - `MapTemplateLibrary.cs` & `MapTemplateStamper.cs` (nạp toàn bộ `121` file `map_*.json` qua VFS, thống kê palette 14 tileset, đóng dấu ground/prop/effect + exact `template.Blocks` collision)
  - `ContinentWorldGenerator.cs`, `ContinentWorldGenerator.Zones.cs`, `ContinentWorldGenerator.Props.cs` (sinh đại lục Continent `Standard = 2048x2048` / `Showcase = 1024x1024` / `Grand = 4096x4096` @ `TilePx = 24`, 24 Zones qua 4 Lv rings, MST roads + bridges, exact tile collision semantics, `TileInfo.Waterfalls` & ambient `WorldEffects`)
  - `OpenWorldGenerator.cs` (delegate `Generate(...)` sang `ContinentWorldGenerator.Generate(...)`, giữ `ComputePassabilityMask` & legacy fallback), `OpenWorldGenerator.Features.cs`, `BiomeTypes.cs` (`BiomeId` 0..7 + `WorldTemplateId`/`DrawX`/`DrawY`/`SortY`/`IsHarvestable` metadata trên `ProceduralPropSpawn`)
  - `RwTmxMap.cs` (mang dữ liệu Continent World: `IsContinentWorld`, `ZoneTilesetIdGrid`, `WorldGroundTileGrid`, `WorldProps`, `StaticDecorProps`, `StaticDecorPropIndex`, `WorldWaterfalls`, `WorldEffects`, `WorldZones`, cùng toàn bộ lưới RTS cũ), `RwTileBlitter.cs`, `RwTypes.cs`
  - Legacy `.tmx/.tsx` loader (`RwTileset.cs`, `RwTmxLoader.cs`, `RwTmxLoader.Baking.cs`) chỉ giữ cho test parity/CLI `--map=` — **đã loại khỏi luồng chơi chính (`Title`, `New Conquest`, `Sandbox`, `SmokeTest`, `PerfQA`)**
- **Living Resources & WorldClock (`src/SimCore/`)**:
  - `BuildingAndPropStore.cs` & `BuildingAndPropStore.SaveAndObstacles.cs` (SoA `131,072` slots tách khỏi `UnitStore`, bổ sung `ushort[] WorldTemplateId`, `int[] DrawX/DrawY/SortY`, `byte[] IsHarvestable`, CSR `64x64`, 3 trạng thái `Full / Half / Depleted` + `Regrowing` 2 Hz)
  - `WorldClock.cs` (chu kỳ Ngày/Đêm `720s` tất định: `Dawn / Day / Dusk / Night`, `SightRangeMultiplier`, `TintR/G/B`, `NightFactor`)
  - `FogOfWarSystem.cs`, `FogOfWarSystem.Sparse.cs`, `FogOfWarSystem.SaveLoad.cs` (Flat <= `1024x1024` & Sparse Sector `64x64` = `4 KB`/sector cho Open-World, `FillWindowR8` 0-alloc)
- **Pathing & HPA* (`src/Pathing/`)**:
  - `HpaSectorGraph.cs`, `HpaPathfinder.cs` (đồ thị portal `64x64` sector, dirty queue `<= 2` sectors/tick, 0-alloc A*)
  - `PathLayerGrid.cs`, `PathLayerGrid.Regions.cs`, `PathingWorld.cs`, `FlowField.cs`, `FlowFieldCache.cs`, `FlowFieldCache.Solver.cs`, `LocalAStar.cs`
- **Map Renderer, World Renderers, Living Props & Shaders (`src/Rendering/`, `src/Rendering/Realm2D/`, `shaders/`)**:
  - `RwMapRenderer.cs`, `RwMapRenderer.Chunks.cs` (`ChunkTiles = 64`, `MaxLoadedChunks = 48` LRU + pool buffer `0-alloc`)
  - `RwMapRenderer.Continent.cs`, `RwMapRenderer.Continent.Streaming.cs` (cache RGBA8 của `tile0..15.png`, CPU blit `64x64` tiles = `1536x1536px` @ `TilePx=24`, `Nearest` filtering, `ContinentalOverview` 512x512 cấp trực tiếp cho Minimap khi `IsContinentWorld`)
  - `src/Rendering/Realm2D/WorldRenderLogic.cs` (`WorldWaterAnimation.GetGroundTileDrawOp`, `WorldWaterSectorIndex` / `WorldWaterfallSectorIndex` / `WorldAmbientEffectSectorIndex` CSR `64x64`)
  - `src/Rendering/Realm2D/WorldWaterRenderer.cs` (1 `MultiMeshInstance2D` nước động 14-tick `15 FPS` + 1 `MultiMeshInstance2D` thác 2-frame `tilethac*.png`, 0-alloc)
  - `src/Rendering/Realm2D/WorldPropAndEffectBatcher.cs` & `WorldPropBatchRenderer.cs` (`CollectVisiblePropsForYSort` 0-alloc cho `363` props `table_item.json` — gom cả `StaticDecorProps` và `BuildingAndPropStore` `Full/Half/Depleted/Regrowing` — cùng Map Ambient Effects `eff_inmap0.png`, `eff_50..58.json`, `msg_eff_*.json` tách layer `0`/`1`)
  - `src/Rendering/Realm2D/WorldWeatherSimulator.cs` & `WorldWeatherRenderer.cs` (5 preset `leaf/snow/flower/rain/storm` từ `weather_presets.json`, 1 `MultiMeshInstance2D` theo tâm camera + `SeasonDirectorState` + manual override)
  - `RwMapRenderer.Procedural.cs`, `RwMapRenderer.Procedural.Streaming.cs` (legacy fallback khi `!IsContinentWorld`), `RwMapRenderer.Props.cs`, `RwMapRenderer.Fog.cs`
  - `shaders/continent_ground_chunk.gdshader`, `shaders/realm_sprite_instanced.gdshader`, `shaders/rw_terrain_water_lava.gdshader`, `shaders/rw_prop_instanced.gdshader`, `shaders/rw_fog_of_war.gdshader`, `shaders/rw_tile_anim.gdshader`
- **Pixel Art World Assets (`SYS_10`)**:
  - `game_data/assets/tilesets/aether_world/biome_terrain_atlas.png` + `biome_terrain_manifest.json` (`320x640`, 8 Biomes x 4 roles @ `80x80` seamless swatches, lấy mẫu world-space + blend viền hữu cơ trong `RwMapRenderer.Procedural.cs`)
  - `game_data/assets/tilesets/aether_world/living_resources_atlas.png` + `living_resources_manifest.json` (`192x192`, Tree/MushroomTree/Rock/AetherDeposit x Full/Half/Depleted/Regrow @ `48x48`)
  - Pipeline scripts: `tools/asset_pipeline/generate_world_assets.ps1`, `slice_world_assets.ps1`
- **Triggers (`src/SimCore/Triggers/`)**: `TriggerModels.cs`, `TriggerEngine*.cs`

---

## 1. Tổng quan Luồng Continent World (RealmPhase 02) -> Pathing -> Render -> Fog

1. **Sinh Đại Lục Continent Tất Định (`ContinentWorldGenerator.Generate(w, h, matchSeed, vfs, catalog)` qua `OpenWorldGenerator.Generate`)**:
   - Mặc định **`Standard = 2048x2048`** tiles @ **`TileWidth = TileHeight = 24 px`** (`49,152 x 49,152 px`), hỗ trợ `1024x1024` Showcase và `3072x3072` / `4096x4096` Grand Map.
   - **Tầng 1 (Macro Voronoi Continent)**: `24` vùng chiến lược (`WorldZones`) trải khắp **4 Vành Cấp Độ (`Lv 1 -> Lv 100+`)**, dùng toàn bộ **`14` tileset hợp lệ** (`0..7, 9..14`, bỏ qua TS `16` không có PNG), bảo toàn đủ **8 `BiomeId` RTS** (`WindmillHeartlands`..`AbyssalScar`) để tương thích Ecology/Seasons/AI/Colony. Biển lớn phía Nam/Đông luôn dùng nước đại dương TS `0` bảo toàn tỷ lệ kết nối thủy chiến (`ConnectedWaterRatio >= 0.70`).
   - **Tầng 2 (Micro Template Stamping — `MapTemplateStamper`)**: `MapTemplateLibrary` nạp toàn bộ **`121` file `map_*.json`** qua VFS và trích palette thống kê mỗi tileset. Đóng dấu 2 pha (`StampGroundAt` -> `EnforceRoadsAndSpawnClearances` -> `StampPropsAndEffectsAt`) các làng cổ (`map_0` Làng Sói Trắng, `map_1`, `map_10` Ngã Tư Tử Thần, `map_11` Đầm Lầy, `map_50` Làng Băng, `map_79` Cổng Thiên Giới...), công trình/tường đá/cầu và hiệu ứng môi trường, giữ khoảng trống bán kính `18` tile quanh điểm spawn phe và nối toàn bộ 24 Zone bằng MST + cross-link roads có cầu (`WaterBridge`).
   - **Collision 1:1 (World tile blocking semantics)**: `ts < 9` (tile `>= WalkableMaxExclusive` hoặc `[WaterMinInclusive, WalkableMaxExclusive)`), `ts >= 9` (tile `>= WalkableMaxExclusive`, hoặc `[AnimWaterMinInclusive, AnimWaterMaxExclusive)`, hoặc thuộc `TileInfo.Waterfalls`), kết hợp exact `template.Blocks` của mọi prop có vật cản; ao hồ nội địa giữ cờ `Water` + chặn `Land/Building` nhưng không làm đứt liên thông biển lớn cho `Naval`.
   - **Waterfalls & Ambient Effects**: Tự động thu thập toàn bộ ô khớp `TileInfo.Waterfalls` (TS `9/10/11`) vào `RwTmxMap.WorldWaterfalls` và gom `map.Effects` + ambient zone vào `RwTmxMap.WorldEffects`.
2. **Tách `BuildingAndPropStore` (Harvestable) & `StaticDecorProps` (CSR `64x64`) khỏi `UnitStore`**:
   - `SimWorld.Initialize` nạp toàn bộ `ProceduralProps` (cây/đá/mỏ Aether có `WorldTemplateId`, `DrawX`, `DrawY`, `SortY`, `IsHarvestable`) vào `SimWorld.Props` (`BuildingAndPropStore` SoA `131,072` slots) và build CSR `64x64`. Các prop trang trí/kiến trúc không khai thác lưu riêng trong `RwTmxMap.StaticDecorProps` + `StaticDecorPropIndex` (0-alloc culling). `UnitStore` giữ `0` prop.
   - `EconomyAndBuildSystem.Reclaim` và `DamageTreesInRadius` khai thác trực tiếp từ `Props.TryHarvestSlot`: chuyển `Full -> Half -> Depleted` (mở passability), sau `RegrowDuration` (`45s/75s/90s`) chuyển `Depleted -> Regrowing -> Half -> Full` (`Props.Step` 2 Hz, kiểm `SpatialGrid` trống unit trước khi mọc lại vật cản).
   - **Save/Load Determinism (`AcSaveGame` v15)**: Lưu/nạp `DefaultWeatherTypeId`, `WorldZones[].WeatherTypeId`, RLE `ZoneTilesetIdGrid` + `WorldGroundTileGrid`/`TileVariantGrid` khi có edit; `TerrainDeltaMaskCodec.ReadAndApplyRleDelta` đồng bộ lại `PassabilityGrid` + `Pathing.RefreshTilePassabilityFromMask` cho mọi ô đổi terrain, `CombatSystem.SaveLoad` + `ActorSkillCombatSystem.SaveLoad` bảo toàn toàn bộ đạn/buff/hiệu ứng, và `FlowFieldCache` ép đồng bộ tức thời khi `DeterministicSync == true`.
3. **Bake Pathing & HPA\* (`PathingWorld.BakeFromMap`)**:
   - Khi `Width * Height > 1024 * 1024` hoặc `IsProcedural`: bật `IsHpaMode = true`, bỏ `int[] RegionId` toàn map (tiết kiệm tới `384 MB`), dựng `HpaSectorGraph` (`64x64` tiles/sector) với `TileLocalComp` (`1 byte/tile`), border portals và `GlobalComponent`.
   - `FlowFieldCache` chuyển sang chế độ **Local Window `128x128` (`16 KB`/field)** quanh goal/subgoal. Khi unit hành quân xa `> 48` tiles, `SimWorld.Orders`/`Steering.Helpers` gọi `HpaPathfinder.TryFindNextSubgoal` (0-alloc `ThreadStatic` A*) để lấy exit portal tiếp theo.
   - Khi xây/phá nhà hoặc cây cạn/mọc lại, `Pathing.StepDirtySectors(2)` cập nhật tối đa `2` sector/tick trong `SimWorld.Step`.
4. **Continent World Chunk Streaming `64x64` LRU, Nước/Thác, Props Y-Sort & Thời Tiết (RealmPhase 03)**:
   - `ChunkTiles = 64` (`1536x1536` px/chunk @ `24px/tile`). `LoadContinentWorldMap` nạp cache RGBA8 thô của các tileset tĩnh `tile*.png`, dựng `ContinentalOverview` (`512x512` màu thực, `ZIndex = -1`, dùng chung cho Minimap khi `IsContinentWorld`) và chỉ bake cụm `3x3` quanh camera.
   - `PumpContinentChunkStreaming` stream tối đa `2` chunk/frame từ `_chunkPixelPool` (`0-alloc`), `TextureFilter = Nearest`, giới hạn LRU tối đa **`48` chunks** (`Dispose()` `ImageTexture` khi evict), áp `continent_ground_chunk.gdshader` (Day/Night/Moonlight/Frost dịu, giữ nguyên sắc nét pixel art). Khi `Zoom < 0.28f`, ẩn hi-res chunks + nước động để `ContinentalOverview` chạy 1 draw call.
   - `WorldWaterRenderer`: ở `15 FPS`, dùng `WorldWaterSectorIndex` (`64x64` CSR) + công thức 14-tick `WorldWaterAnimation.GetGroundTileDrawOp` (`phase < 7` vẽ cột chẵn, `phase > 7` vẽ cột lẻ, `phase == 7` nghỉ) đẩy vào 1 `MultiMeshInstance2D`, và `WorldWaterfallSectorIndex` vẽ thác 2 frame (`frame = animTick & 1`) vào 1 `MultiMeshInstance2D`.
   - `WorldPropBatchRenderer` + `WorldPropAndEffectBatcher.CollectVisiblePropsForYSort`: thay thế hoàn toàn `living_resources_atlas.png` trên `IsContinentWorld` (cả `ColonyAndCitizenRenderer` lẫn `RwMapRenderer.Props`), xuất danh sách `(DrawX, DrawY, Width, Height, SortY, AtlasPage, U0, V0, Du, Dv)` 0-alloc sẵn sàng cho Unified Y-Sort Phase 06, hiển thị trạng thái `Full/Half/Depleted/Regrowing`, kèm Map Ambient Effects (`layer 0` & `layer >= 1`).
   - `WorldWeatherRenderer`: 1 `MultiMeshInstance2D` (`CanvasLayer=12`) chạy 5 preset `weather_presets.json`, tự đồng bộ Zone dưới tâm camera + `SeasonDirectorState`.
5. **Sparse Sector Fog (`FogOfWarSystem.Sparse.cs` + `RwMapRenderer.Fog.cs`)**:
   - Ở Open-World (`> 1024x1024`), chỉ cấp phát `byte[4096]` (`4 KB`) cho Sector có unit/đã khám phá; `DecayVisibleToExploredSimd` chỉ chạy trên `ActiveVisibleSectors`; `SightRange` nhân `WorldClock.SightRangeMultiplier` (`0.70x` ban đêm).
   - `RwMapRenderer.Fog.cs` dùng cửa sổ `<= 512x512` `R8` (`FillWindowR8`, `stepTiles` tự co giãn theo zoom) giữ upload GPU `< 0.05ms` ở mọi kích thước map.

---

## 2. Bản đồ File -> Lớp / Hàm trọng tâm (Tóm tắt)

| File | Symbol / Hàm chính | Vai trò |
|---|---|---|
| `RwTypes.cs` | `TileTerrainFlags`, `AnimatedTileInfo`, `RwMapLayer.IsVisualTerrainLayer` | Cờ địa hình 16-bit (`WaterBridge`, `SmallRock`, `LargeRock`, `BlockBuildings`, ...), frame animation, lọc layer vẽ |
| `RwTileset.cs` | `GetSourceRect`, `ResolveAnimatedLocalId`, `InferDefaultFlagsFromName` | Tính UV nguồn theo `Margin + col * (TileWidth + Spacing)`, giải frame `<animation>` theo `elapsedMs` |
| `RwTmxLoader.cs` | `Load`, `ParseTilesetElement`, `ParseTileAnimation`, `ParseLayerElement` | Đọc XML `.tmx/.tsx` qua `RwAssetVfs`, giải nén `base64` (`gzip`/`zlib`/raw), `csv` span 0-alloc, XML `<tile>` |
| `RwTmxLoader.Baking.cs` | `BakeSemanticsAndPassability`, `ResolveTsxPath`, `ResolveImagePath` | Quét layer (bỏ `set`/`set-disabled`), tách `Units` spawn, tổng hợp `TileTerrainFlags` -> mask 8 lớp `MovementType` |
| `RwTmxMap.cs` | `Flip*Flag`, `GidMask`, `IsPassable`, `ResolveGid` | Lưu map `TerrainGrid` & `PassabilityGrid` (~490 KB với 700x700), binary-search tileset theo `FirstGid` |
| `RwTileBlitter.cs` | `BlitTileRgba`, `ClearRect` | Blit tile RGBA thuần C# theo chuẩn ngược Tiled: `flipH/flipV` trong dst space trước khi hoàn tác `flipD` (hỗ trợ non-square) |
| `PathLayerGrid.cs` | `StaticCost`, `DynamicCost`, `Clearance`, `RegionId`, `SetBuildingRect`, `RebuildRegions` | Lưu cost `-1` (chặn)/`0` (thông), ref-count `DynamicCost` chống trùng footprint, `Clearance` bán kính 3 tile, luôn tăng `Version` khi đổi passability và chỉ đánh dấu `RegionsDirty` khi chạm vật cản |
| `PathingWorld.cs` | `BakeFromMap`, `CanReach`, `EnsureRegionsUpToDate`, `TryFindNearestPassableTileInRegion` | Quản lý 8 layer, tìm tile thông gần nhất cùng `RegionId` (vòng tròn + strided fallback chống kẹt 490K-tile) |
| `FlowField.cs` | `DirPacked`, `EncodeVector`, `TrySampleDirection`, `TrySampleLookaheadDirection`, `IsDirectRayClear` | Nén vector FlowField 1 `byte`/tile (`0`=none, `1..255`=LUT `Cos/Sin`), lookahead 1–3 ô với fast-path khi `Clearance >= 4` |
| `FlowFieldCache.cs` / `.Solver.cs` | `RequestOrGet`, `FlushPending`, `GetById`, `SolveField`, `HeapPush`, `EvictOldestLocked` | Cache LRU tối đa `1536` field, pool `512` `byte[]`, worker Dijkstra riêng (`_playerQueue` trước `_aiQueue`), `DeterministicSync` + `FlushPending()` |
| `LocalAStar.cs` | `TryFindNextWaypoint`, `TryFindDetourWaypoint` | A* cục bộ 0-alloc (`ThreadScratch`), hash `4096` slot, hỗ trợ chi phí `Clearance` + mật độ `SpatialHashGrid`, escape node khi kẹt cụm nhà/đông quân, và trích lookahead tối đa 6 ô |
| `RwMapRenderer.cs` | `_Process`, `RefreshClearedTile`, `RedrawTileCell`, `BuildPassabilityTexture`, `MarkersOverlayNode` | Cập nhật dirty GPU `AnimatedTilesetBatch` (`PerfScope.MapAnim`), vẽ lại 1 ô khi reclaim cây/đá, overlay passability (`Shift+F3`) & spawn (`F4`) |
| `RwMapRenderer.Chunks.cs` | `LoadMap`, `BuildAnimatedTileBatches`, `EnsureShadersAndFancyWater`, `GetOrLoadBitmap` | Dọn texture/batch cũ, cắt chunk `32x32` tile, skip `ShowFog|UnitSpawn`, ép `Ground` opacity `1.0`, gom tile động sang `MultiMeshInstance2D` |
| `RwMapRenderer.Fog.cs` | `InitializeFogLayer`, `ResetFogOverlay`, `UpdateFogOverlay` | Sprite `ZIndex=9` + shader `rw_fog_of_war.gdshader`; upload mảng `Format.R8` thô (hoặc RGBA8 fallback) khi `fog.Version`/`viewerAlliance` đổi, đo `PerfScope.Fog` |
| `FogOfWarSystem.cs` | `Step`, `DecayVisibleToExploredSimd`, `StampCircleFast`, `RefreshExploredBuildingMemory`, `RevealAllForAlliance`/`RevealAllActiveAlliances`, `ExportState`/`ImportState` | Fog 3 chế độ (`NoFog`/`BasicFog`/`LosFog`), SIMD `Vector<byte>`, bitpack `stampCycle`, LUT `s_circleHalfWidths[33]`, mở full map cho Sandbox/Trigger, nhớ công trình địch (`ExploredBuildingSnapshot`) |
| `TriggerModels.cs` | `WinConditionMode`, `TriggerKind`, `UnitDetectFilter`, `RuntimeTrigger`, `SurvivalWaveDefinition`, `Explored` UI events | Định nghĩa 7 chế độ thắng/thua, 13 loại trigger TMX, bộ lọc unit detect & hàng đợi banner/ping/pan/mapText |
| `TriggerEngine.cs` | `LocalPlayerTeamId`, `HasExplicitFogMode`, `HasTeamInfo`, `Step`, `StepTriggers`, `FireTrigger`, `ConsumeCameraPan` | Vòng lặp trigger `250ms` (+ nhịp đầu trận), truyền kích hoạt `activatedBy`/`alsoActivate`, giữ cờ `fog` & `team_info` trên map kịch bản, thực thi action & đếm lặp |
| `TriggerEngine.Parser.cs` | `Initialize`, `ParseMapObjects`, `BuildRuntimeTriggers`, `ParseTimeSeconds`, `ParseUnitFilter` | Parse nhóm `Triggers`/`Trigger` (`map_info`, `camera_start`, `point`/`attack_point`, `team_*`, `rotate`/`set_team`), quy đổi số trần -> mili-giây |
| `TriggerEngine.Conditions.cs` | `NotifyTeamDefeated`, `EvaluateUnitDetectCondition`, `CaptureNeutralUnitsNearPlayer`, `EvaluateWinLoseConditions`, `TeamSatisfiesCondition` | Đánh dấu team đầu hàng/thua, kiểm đếm unit theo vùng/tag/loại, chiếm neutral qua `SpatialHashGrid` (`220f`), kiểm thắng/thua `1000ms` + fast-path `O(20)` |
| `TriggerEngine.Survival.cs` | `InitializeSurvivalSchedule`, `StepSurvival`, `BuildDynamicWave`, `BuildClassicWave`, `ParseSurvivalScript` | 3 chế độ wave (`survivalWaves` script, `survivalWavesClassic`, Dynamic pool 13+2 boss), attack-move & ping `attack` |
| `TriggerEngine.SaveLoad.cs` | `ExportState`, `ImportState` | Lưu/khôi phục `Outcome`, `SuspendWinLose`, state từng trigger (`FiredSourceIds`, timer), objectives, log, `ActiveMapTexts` & bộ đếm survival |

---

## 3. Cơ chế chi tiết

### A. Giải mã TMX & 8 Lớp Di chuyển (`RwTmxLoader*.cs` + `RwTileBlitter.cs` + `RwTypes.cs`)
- `GidMask = 0x1FFFFFFFu`, `FlipH = 0x80000000u`, `FlipV = 0x40000000u`, `FlipD = 0x20000000u`. Tiled áp tiến theo thứ tự `FlipD -> FlipH -> FlipV`; do đó ánh xạ nghịch trong cả `RwTileBlitter` lẫn `rw_tile_anim.gdshader` **bắt buộc đảo `FlipH -> FlipV` trong không gian đích trước khi transpose `FlipD`**, với kích thước đích `dstTileW = flipD ? tileH : tileW`, `dstTileH = flipD ? tileW : tileH`.
- Kiểm toán toàn bộ `134` map `.tmx` trong `game_data/assets/maps`: chỉ tồn tại 5 tên layer (`Ground`, `Items`, `Units`, `set`, `set-disabled`) và `0` `<imagelayer>`/`<group>`. `IsVisualTerrainLayer` chỉ vẽ `Ground`, `GroundDetails`, `GroundDetails2`, và layer chứa `"items"`; bỏ qua `set`, `set-disabled` (cả render lẫn `BakeSemanticsAndPassability`, khớp `game.b.b`), `Units`, `PathingOverride`.
- 8 bit `MovementType` (`0..7`): `None` & `Air` luôn thông; `Land` (đất khô hoặc `WaterBridge`, cấm vách/nước/lava/`LargeRock`); `Building` (`Land` + cấm `BlockBuildings`); `Water` (nước, cấm cầu/cạn/vách/lava); `Hover` (mọi ô trừ `Cliff`/`LargeCliff`/`LavaCliff`); `OverCliff` (cấm `Lava` & `DeepWater`); `OverCliffWater` (chỉ cấm `LavaCliff`).

### B. `FlowField`, `FlowFieldCache` & `LocalAStar`
- **Lưu trữ 1 byte/tile chuẩn Java `k.g.e[]`**: `FlowField.DirPacked` (`490 KB` trên map `700x700`) lưu trực tiếp mã parent-pointer 8 hướng `1..8` (`0` = đích/không tới được), khớp `k.f.a(byte, Point)` & `k.h.a(float, float)`. Cây parent-pointer đảm bảo đơn điệu giảm cost, không bao giờ lặp hoặc chỉ ngược vào vách.
- **Dijkstra chuẩn Java `k.o.g()` (`SolveField`)**: Chạy từ `goalIdx` ra toàn vùng với đúng trọng số Java: bước trực giao `10+1`, chéo `14+1` (cấm cắt góc khi 1 trong 2 ô trực giao chặn), phạt rẽ `TurnPenaltyJava` (`0/4/21/25`), phạt bám vách `(4 - clr) * 7`, và cắt nhánh hình quạt (`prevDir ± 1` khi `clr > 1`, `± 2` khi `clr <= 1`). Heap tự `Array.Resize` nếu tràn, và mỗi `4096` pops kiểm `_byId.ContainsKey(field.Id)` để hủy ngay field đã bị evict.
- **Lookahead 3 bước chuẩn `k.h.a(am)` (`TrySampleLookaheadDirection`)**: Lần tối đa 3 bước parent-pointer trên `DirPacked` (dừng sớm nếu gặp đích hoặc hộp `IsTileBoxPassable` chạm tường khi `Clearance < 4`) rồi trả vector hướng về tâm ô lookahead.
- **LRU & Version Refresh**: `GetById(fieldId)` giữ nguyên field đang `IsReady` và cập nhật `LastUsedTick` bằng `Volatile.Read/Write`; `ResolveGroundSteer` chỉ tái yêu cầu khi `ff.LayerVersion != layer.Version` kèm bước kế bị chặn (`!ffStepClear`) hoặc `stuck > 0.45f` (tránh 20 AI gây bão tái tính toàn map mỗi khi xây nhà) (`MaxCachedFields = 1536`, `MaxPooledBuffers = 512`).

### C. Render Map Chunked, Animated Tiles & Shader (`RwMapRenderer*` + `shaders/`)
- **Chunk `32x32` tile (`RwMapRenderer.Chunks.cs`)**: `LoadMap` chủ động `Dispose()` toàn bộ `BakedChunkRef.Texture` cũ, xóa `_animBatches`, `_chunksRoot`, `_animTilesRoot`, gọi `ResetFogOverlay()`. Khi blit: bỏ qua tile `ShowFog | UnitSpawn` (`game.b.g.a`), ép `Ground` `effectiveOpacity = 1.0f` (`game.b.e` — tránh map `Island Base` 0.56 bị mờ nền), cộng `layer.OffsetX/Y` và căn đáy `tileH - ts.TileHeight` cho tile cao (`Tree`/`LargeCliff`). Chunk rỗng hoàn toàn (`!chunkHasAnyPixel`) bị bỏ qua.
- **Nước & Dung nham (`rw_terrain_water_lava.gdshader`)**: `waterLavaMask` ghi `R=255` cho nước (loại trừ `WaterBridge` & vách đá) và `G=255` cho lava (loại trừ `WaterBridge`). Fragment shader kết hợp mask + lọc hue (`water_hue`, kiểm `rip_hue` khi dịch UV sóng để bờ cỏ không loang vào nước; `lava_hue` cho xung magma 2 tần số) và hỗ trợ `water_layer1.png`/`water_layer2.png` nếu không phải stub `1x1`.
- **Animated Tile GPU Batch (`BuildAnimatedTileBatches` + `rw_tile_anim.gdshader`)**: Tile có `<animation>` không blit vào chunk tĩnh mà gom theo `tsIdx` thành 1 `MultiMeshInstance2D` (`AnimTiles_{tsIdx}`, `Transform2D`, `UseColors=true`, `UseCustomData=true`, `Stride=16`: `0..7` Transform2D, `8..11` `COLOR = (flipH, flipV, flipD, opacity)`, `12..15` `INSTANCE_CUSTOM = (u0, v0, du, dv)`). `CustomAabb` đặt `(-100000,-100000,-100, 200000,200000,200)` tránh frustum culling cắt nhầm. Shader lật `1.0 - UV.y` cho `QuadMesh`, áp `flipH -> flipV -> flipD`, clamp `uv` vào `[0.004, 0.996]` chống bleed pixel viền. `_Process` đo `PerfScope.MapAnim` và chỉ gọi `RenderingServer.MultimeshSetBuffer` khi `LastFrameIds[i]` thực sự đổi.
- **Reclaim cây/đá (`RefreshClearedTile` -> `RedrawTileCell`)**: `_bakedChunks` không giữ mảng `byte[]` CPU lâu dài để tiết kiệm RAM, nên khi xóa 1 ô tĩnh `RefreshClearedTile` đọc `chunk.Texture.GetImage()`, chuyển `Rgba8`, gọi chung `RedrawTileCell`, rồi `chunk.Texture.Update(img)` (bọc `using`).

### D. `FogOfWarSystem`, Smooth Shader & Ẩn/Hiện Cross-Layer
- **3 chế độ `FogMode`**: `NoFog (0)` tắt hoàn toàn và điền `StateVisible (2)`; `BasicFog (1)` giữ vĩnh viễn ô đã mở (`Explored`/`Visible`); `LosFog (2)` (mặc định) làm tối lại ô rời tầm nhìn về `StateExplored (1)`. Property `fog` trong `map_info` (`none`/`basic`/`los|map`) có thể ghi đè chế độ trận. Trong Replay chế độ Observer (`_isReplayMode && ReplayVisionTeamId < 0` ở `GameBootstrap.cs`), `FilterByFog = false` và truyền `viewerAlly = -1`.
- **Chu kỳ `~5 Hz` & Pipeline 3 pha (`FogOfWarSystem.Step`)**: Chạy mỗi `6` ticks (`_tickCounter++ % 6 != 0`, hoặc `forceRefresh = true`):
  1. *Thu thập & Dedupe 0-alloc*: Duyệt `ActiveIndices` (bỏ qua `CarriedInTransport`), lưu tạm công trình còn sống vào `_buildingSlotsScratch`. Map `TeamId -> Alliance` qua `_teamAlliancesScratch` và cấp phát lười `_allianceGrids`/`_allianceSeen`/`_allianceStamps`. Bán kính tầm nhìn kẹp `r = Clamp(Ceil(SightRange), 2, 32)`. Dùng `_stampCycle` (`1..0x03FFFFFE`, chỉ `Array.Clear` khi wrap) + bitpack `(tileIdx << 6) | r` để chỉ push stamp khi ô đó chưa quét hoặc có bán kính lớn hơn.
  2. *SIMD Decay & Stamp*: Lọc vào `_gridWorkScratch` chỉ những alliance có stamp hoặc từng có ô visible (`_allianceNeedsDecay`). Khi `LosFog`, `DecayVisibleToExploredSimd` dùng `Vector<byte>` chuyển đồng loạt `StateVisible -> StateExplored` giữ nguyên `StateUnexplored`. Sau đó `StampCircleFast` quét từng dòng ngang qua LUT `s_circleHalfWidths[33]` (`Span.Fill`). Chạy tuần tự nếu `<= 2` alliance, `Parallel.For` nếu `>= 3`.
  3. *Ghost Building Memory (`RefreshExploredBuildingMemory`)*: Dùng `UnitKey = ((ulong)Gen << 32) | (uint)slot` kiểm `store.IsAlive`. Xóa snapshot nằm trên ô đã quay lại `StateVisible` nếu công trình đã bị phá/đổi thành đồng minh; cập nhật snapshot (`TypeId`, `TeamId`, `PosX/Y`, `ColorMode`, `UnderConstruction`, `BuildProgress`) cho công trình địch đang `StateVisible`. `ExportState`/`ImportState` hỗ trợ `unitKeyRemap` khi load save.
- **GPU Upload & Smooth Shader (`RwMapRenderer.Fog.cs` + `rw_fog_of_war.gdshader`)**: `_fogSprite` (`ZIndex=9`) chỉ upload lại khi `_lastUploadedFogVersion != fog.Version || _lastUploadedAlliance != viewerAlliance || _fogTexture == null` (đo `PerfScope.Fog`, đồng bộ nhịp `TickNumber % 6 == 0` ở `GameBootstrap.cs`). Với shader: upload thẳng `byte[] grid` dạng `Image.Format.R8` (`_fogTexture?.Dispose()` khi đổi map), shader dùng `texelFetch(fog_tex, c, 0).r * 255.0` quy đổi alpha (`>1.5 -> 0.0`, `>0.5 -> 0.4902`, else `0.9216`), nội suy 4 lân cận bằng Hermite `f*f*(3-2*f)` + `smoothstep(0.06, 0.94, w)`, kẹp `alpha <= 0.94`. Fallback khi thiếu shader sẽ convert sang `Rgba8` (`0/125/235`) + `TextureFilterEnum.Linear`.
- **Lọc Render theo Fog**:
  - `RwUnitBatchRenderer.ParallelSync.cs`: ẩn unit địch ngoài `StateVisible` (kèm kiểm tàu ngầm `Submerged` qua `CombatSystem.IsSubmergedVisibleToAlliance`).
  - `RwUnitBatchRenderer.Sync.cs`: vẽ `ExploredBuildingSnapshot` trên ô `StateExplored` với `alpha = (UnderConstruction ? 0.58f : 1.0f) * 0.55f`; `SyncWrecks` ẩn xác ở `StateUnexplored` và mờ `0.55f` ở `StateExplored`.
  - `RwVfxRenderer.cs` & `.Sprites.cs`: `IsFogTileVisible(wx, wy, allowExplored)` lọc đạn/beam/khói/nổ/scorch ở vùng chưa nhìn thấy.

### E. `TriggerEngine` & Survival Waves (`src/SimCore/Triggers/*.cs`)
- **Parser TMX (`TriggerEngine.Parser.cs`)**: Đọc object group `Triggers`/`Trigger`:
  - `map_info`: `type` (`skirmish`/`survival`...), `fog`, `shareFogWithAllies`, `introText` (`\n`, push sang `MessageLog` + `GlobalBanners`), `winCondition`/`loseCondition` (7 `WinConditionMode`: `None`, `AllUnitsAndBuildings`, `AllBuildings`, `MainBuildings`, `CommandCenter`, `NoConstructionOrTech`, `RequiredObjectives`; map `skirmish` không ghi `loseCondition` mặc định lấy theo `WinCondition`), `survivalWaves`, `survivalWavesClassic`.
  - Điểm & team: `camera_start` (`zoomTo`), `point`/`attack_point` (`_survivalAttackPoints`), `team_*`/`team_info` (`credits`, `allyGroup`, `disabledAI`, `ai=survival`), object chỉnh unit sau spawn (`rotate`, `set_team`, plus các type đang xếp hàng chờ xử lý `fall`/`disable_unit_ai`/`ai_allow_full_use`).
  - 13 `TriggerKind`: `Objective`, `EventMove` (`move`/`attackmove`), `EventChangeCredits`, `EventTeamTags`, `EventUnitAdd`, `EventUnitRemove`, `MapText`, `MoveCamera` (`camera_pan`), `TriggerUnitDetect`, `TriggerTeamTagDetect`, `TriggerBasic`, `WinAlias`, `LoseAlias`. `ParseTimeSeconds` coi số không hậu tố là **mili-giây** (khớp Java `n.a`), hậu tố `s` là giây.
- **Điều kiện & Thực thi (`TriggerEngine.cs` & `.Conditions.cs`)**:
  - *Sau spawn đầu tiên*: khi `Store.ActiveCount > 0`, `_postSpawnApplied` áp một lần các object `rotate` / `set_team`.
  - *Vòng `250ms` (`StepTriggers` + `_firstTickPending`)*: kiểm `DeactivatedByIds` (nếu bị tắt thì `HideMapText`), kiểm `ActivatedByIds` (`allToActivate` AND vs OR), kiểm `UnitDetectFilter` (`minUnits`/`maxUnits`/`onlyTeam`/`unitType`/`onlyBuildings`/`onlyMainBuildings`/`onlyOnResourcePool`/`onlyIdle`/`onlyTechLevel`/`onlyBuilders`/`onlyEmptyQueue`/`onlyAttack`/`onlyAttackAir`/`onlyIfEmpty`/`includeIncomplete`/`onlyWithTag`) hoặc `RequiredTeamTags`. Quản lý đủ `WarmupSec`, `DelaySec`, `RepeatDelaySec`/`RemainingRepeats`, `ResetActivationAfterSec`.
  - *`FireTrigger`*: bắn `GlobalBanners` (`_textColor`/`slow`), `RecentPings` (`showOnMap`), nối chuỗi sang `AlsoActivateIds` & `ActivatedByIds` (`FiredSourceIds`), và chạy action: đánh dấu `Objective.Completed`, `ExecuteMoveTrigger` (kèm `unload` transport), `ExecuteChangeCreditsTrigger` (`set`/`add`), `ExecuteTeamTagsTrigger`, `ExecuteUnitAddTrigger` (`flare` phát ping + `Fog.RevealCircle(..., r=6)`, `unit*N(dir=deg)` kẹp `1..50`), `ExecuteUnitRemoveTrigger` (`onlyIfEmpty`), bật `ActiveMapTexts[i].Visible`, đặt `PendingCameraPan`, hoặc gán `Outcome`.
  - *Vòng `1000ms`*: `CaptureNeutralUnitsNearPlayer` (bỏ qua nếu `skirmish` hoặc `ActiveCount > 4000`, dùng `SpatialHashGrid.QueryRadius(..., 220f, PlaneGround)` với `stackalloc int[16]` chuyển unit `TeamId == -1` sang team vừa chạm); `EvaluateWinLoseConditions` bỏ qua khi `SuspendWinLose` (`Sandbox`) hoặc đã kết thúc, sau `TickNumber > 30` đánh dấu `Defeated`/`IsSpectator` cho từng team từng có hoạt động (`hadActivity`) khi hết điều kiện sống, đối chiếu `LocalPlayerTeamId` + liên minh còn lại để đặt `Victory`/`Defeat`, kèm **fast-path `O(20 teams)`** khi `skirmish && _triggers.Count == 0 && ActiveCount > 2000 && WinCondition == AllUnitsAndBuildings`. Ngoài ra `NotifyTeamDefeated(world, teamId)` (gọi từ `SimWorld.SurrenderTeam`) ép `Defeated = IsSpectator = true` và set `Outcome = Defeat` ngay nếu `teamId == LocalPlayerTeamId`.
- **Survival (`TriggerEngine.Survival.cs`)**: Hỗ trợ 3 chế độ wave: (1) script `survivalWaves` (`!notimer`, `!paused`, dòng `+M:SS Name [win|noTimer|lockSpawn|unlockSpawn] - N unit`), (2) `survivalWavesClassic` (`_classicIndex`/`_classicCount`/`_classicTier` xoay vòng `tank -> hoverTank -> heavyTank -> gunShip -> mammothTank/amphibiousJet -> experimentalTank`), (3) Dynamic (`DynamicPoolRegular` 13 loại + `DynamicPoolBoss` mỗi wave bội `100` sau wave `50`, thêm sub-wave sau wave `15`). Spawn đều tại `_survivalAttackPoints`, ra lệnh `IssueAttackMoveOrder` về công trình team 0 (hoặc tâm map), phát ping `"attack"` và cập nhật `NextWaveName`/`NextWaveSummary`.
- **Save/Load (`TriggerEngine.SaveLoad.cs`)**: `ExportState`/`ImportState` lưu/khôi phục trọn bộ `Outcome`, `SuspendWinLose`, toàn bộ counter/timer survival (`_classic*`, `_dynamicWaveIndex`, `_spawnLocked`), `Objectives[].Completed`, `MessageLog`, `ActiveMapTexts` (`Visible`, `Text`), và state/timer/`FiredSourceIds` của từng `RuntimeTrigger`.

---

## 4. Hợp đồng Hiệu năng & Các Bẫy (`Gotchas`)

- **Bẫy thrashing `FlowFieldCache` -> LOH GC & đứng FPS**: Tuyệt đối giữ LRU cập nhật ở `GetById`, kích thước mảng `1 byte/tile` (`byte[]`), pool tái sử dụng nhanh và `aborted` sớm trong `SolveField`. Khi số field > giới hạn hoặc pool nhỏ dưới tải 20 AI (`700x700`), việc cấp mới LOH hàng trăm MB/s sẽ làm Godot tụt về `1 FPS`.
- **Upload Fog & CPU `FogOfWarSystem`**: Không đổi `byte[] grid` sang `RGBA8` trên CPU khi `_fogShaderMat != null`; upload nguyên `Image.Format.R8` (đo `PerfScope.Fog`) và chỉ `Update` khi `fog.Version` hoặc `viewerAlliance` đổi. Phía SimCore giữ nhịp `6 ticks` (`~5 Hz`), `DecayVisibleToExploredSimd` + `_stampCycle` bitpack `(tileIdx << 6) | r` và ngưỡng `Parallel.For` khi `>= 3` alliance; cảnh báo nếu thêm team đồng minh ảo tạo quá nhiều lưới thừa (`_allianceGrids` cấp phát lười theo alliance thực sự có unit).
- **Bẫy hiệu năng `TriggerEngine`**:
  - `EvaluateWinLoseConditions` chạy mỗi `1000ms` và có fast-path `O(20 teams)` cho skirmish benchmark (`> 2000` unit, `_triggers.Count == 0`); nhánh đầy đủ đang cấp mới `new HashSet<int>()` mỗi `1s` nếu cần tối ưu 0-alloc triệt để thì đưa về scratch field.
  - `CaptureNeutralUnitsNearPlayer` dùng `SpatialHashGrid.QueryRadius` (`220f`, `stackalloc int[16]`) và tự ngắt khi `MapType == "skirmish"` hoặc `ActiveCount > 4000` để tránh chi phí O(N) khi map benchmark đông unit.
  - `ParseTimeSeconds`: số nguyên không ghi hậu tố `s` trong TMX được hiểu là **mili-giây** (`mult = 0.001`) khớp Java `n.a`, tránh nhầm `delay=5` thành 5 giây.
- **Bẫy GPU->CPU readback ở `RefreshClearedTile`**: `chunk.Texture.GetImage()` đồng bộ đọc ngược VRAM về RAM để tiết kiệm bộ nhớ tĩnh lúc idle; **tuyệt đối chỉ gọi khi reclaim từng ô đơn lẻ**, cấm gọi hàng loạt mỗi frame.
- **Bẫy `MultiMesh` `AnimatedTilesetBatch`**: Phải giữ `CustomAabb` đủ rộng bao toàn map, giữ `Stride == 16`, và giữ `clamp(uv, 0.004, 0.996)` trong `rw_tile_anim.gdshader` khi tileset có `Spacing == 0`.
- **Region Rebuild Lazy**: `SetBuildingRect` / `SetStaticTilePassable` chỉ rebuild `RegionId` ngay nếu ô vừa sửa chạm vào vật cản khác (`touchesObstacle`); còn lại đánh dấu `RegionsDirty = true` và `PathingWorld.EnsureRegionsUpToDate` lock per-layer khi có truy vấn `CanReach`.
- **Giải phóng `Godot.Image` & `ImageTexture`**: Mọi `Image.CreateFromData`, `GetImage()`, `LoadPngFromBuffer` trong `RwMapRenderer*.cs` đều phải bọc `using` / `try-finally Dispose()`, và `LoadMap` phải dispose `BakedChunkRef.Texture`.

---

## 5. Công thức Sửa / Thêm Nhanh (`How-To Recipes`)

### 1. Thêm thuộc tính tile mới hoặc hỗ trợ rule di chuyển mới
1. Thêm cờ vào `TileTerrainFlags` (`src/Map/RwTypes.cs`), parse property tương ứng trong `RwTileset.cs`, và ánh xạ vào 8 bit `MovementType` trong `BakeSemanticsAndPassability` (`src/Map/RwTmxLoader.Baking.cs`).
2. Nếu cần hiệu ứng shader terrain riêng (như nước/lava), ghi kênh trống của `waterLavaMask` (`B`/`A`) trong `RwMapRenderer.Chunks.cs` và đọc thêm tại `shaders/rw_terrain_water_lava.gdshader`.

### 2. Thêm Condition / Action mới cho Trigger TMX
1. Khai báo thuộc tính mới trên `RuntimeTrigger` trong `src/SimCore/Triggers/TriggerModels.cs`.
2. Parse key trong `TriggerEngine.Parser.cs`, đánh giá điều kiện trong `TriggerEngine.Conditions.cs`, và thực thi hiệu ứng trong `TriggerEngine.cs` (`FireTrigger`).
3. Đồng bộ `TriggerEngine.SaveLoad.cs` nếu trạng thái trigger cần lưu qua `.acsave`.

### 3. Đổi ngoại hình Fog hoặc hiệu ứng Animated Tile
- Sửa độ đục / đường cong biên `smoothstep` trực tiếp trong `shaders/rw_fog_of_war.gdshader` (`0.4902` Explored, `0.9216` Unexplored) mà không cần chạm C#.
- Đổi tốc độ/sóng nước/lava trực tiếp trong `shaders/rw_terrain_water_lava.gdshader`.

---

## 6. Đối chiếu Game Gốc

| Thành phần Clone | Tương ứng `game-lib.jar` | Ghi chú parity |
|---|---|---|
| `RwTmxLoader.Baking` & `RwTileBlitter` | `game.b.b` / `b.e` / `b.g` / `b.i` | Khớp thứ tự flip `H->V->D`, bỏ qua `set`/`set-disabled` và opacity giả trên `Ground`, mapping 8 lớp `ao` |
| `FlowField` 1-byte + `TrySampleLookaheadDirection` | `gameFramework.k.f` / `k.g` / `k.h.e()` / `k.o` | Dùng hướng nén 1 byte + nhìn trước 3 bước; mở rộng thêm `Clearance` penalty & anti-corner-cutting ở bước chuẩn hóa gradient |
| `FogOfWarSystem` + `ExploredBuildingSnapshot` | `game.b.j` + Fog smoothing | Bảo lưu công trình địch trên ô `Explored`, xóa khi quay lại `Visible` thấy đã phá; clone thêm SIMD `DecayVisibleToExploredSimd`, `s_circleHalfWidths` LUT và GPU smoothstep shader |
| `TriggerEngine` + Survival + Save/Load | `gameFramework.n.f` / `n.a` / `n.e` / `n.a.b` / `n.a.c` | Chu kỳ tick `250ms` trigger / `1000ms` win-lose, 3 chế độ survival wave (`survivalWaves`/`Classic`/Dynamic), `mapText` arrow, `teamTagDetect`/`unitDetect`, kèm `ExportState/ImportState` và fast-path `O(20)` |
