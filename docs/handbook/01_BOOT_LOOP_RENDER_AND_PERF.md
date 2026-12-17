# 01 — Boot Loop, Render Pipeline, Mega-Atlas GPU & Frame-Time Optimization

> **Trạng thái**: `[Hoàn chỉnh — đã đối chiếu 1:1 với toàn bộ code thực tế trên đĩa]`
> **Mục tiêu cho người đọc sau**: Hiểu toàn bộ vòng đời khởi chạy (`_Ready -> _Process -> FixedStep -> Sync -> Draw`), VFS đọc `.ACPACK`/`game_data/`, camera, đóng gói multi-page `RwMegaAtlas`, batch `MultiMesh` (hulls/turrets/kinematics/overlay bars), bộ đo `RwFrameProfiler`, và hợp đồng 0-alloc giữ frame-time phẳng mượt ở quy mô 50,000 quân.

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/GameBootstrap.cs`, `src/Game/GameBootstrap.Frame.cs`, `src/Game/GameBootstrap.Match.cs`, `src/Game/RwFrameProfiler.cs`, `src/Game/GameBootstrap.PerfQa.cs`, `src/Game/GameBootstrap.Qa.cs`, `src/Game/GameBootstrap.QaPhase10.cs`, `src/Game/GameBootstrap.QaPhase14.cs`
- `src/IO/RwAssetVfs.cs`, `src/IO/AcPackArchive.cs`, `src/IO/RwGameLog.cs`
- `src/Rendering/RwCamera.cs`, `RwMegaAtlas.cs`, `RwMegaAtlasPacker.cs`, `RwMegaAtlas.Kinematics.cs`, `RwMegaAtlas.ModularRig.cs`, `src/Rendering/UnitVisualSpec.cs`, `src/Rendering/UnitKinematicsSpec.cs`
- `src/Rendering/Realm2D/*` (`RealmSpriteAtlas.cs`, `RealmSpriteAtlas.Packer.cs`, `RealmActorAtlasCache.cs`, `RealmActorPainter*.cs`, `UnifiedYSortRenderer*.cs`, `WorldRenderLogic.cs`, `WorldWaterRenderer.cs`, `WorldPropAndEffectBatcher.cs`, `WorldPropBatchRenderer.cs`, `WorldWeatherSimulator.cs`, `WorldWeatherRenderer.cs`)
- `shaders/continent_ground_chunk.gdshader`, `shaders/realm_sprite_instanced.gdshader`
- `src/Rendering/Rig/*` (`RigEnumsAndStructs.cs`, `ProceduralBoneRigEvaluator*.cs`, `RigRuntimeTracker.cs`)
- `src/Rendering/Batch/RwUnitBatchRenderer.cs`, `RwUnitBatchRenderer.Sync.cs`, `RwUnitBatchRenderer.ParallelSync.cs`, `RwUnitBatchRenderer.Stitch.cs`, `RwUnitBatchRenderer.Overlay.cs`, `RwUnitBatchRenderer.OverlayBars.cs`, `RwUnitBatchRenderer.Kinematics.cs`, `RwUnitBatchRenderer.ModularRig.cs`
- `shaders/rw_unit_instanced.gdshader`, `shaders/rw_overlay_instanced.gdshader`

## Điểm tham chiếu bản gốc (READ-ONLY)
- `game-lib.jar`: `com.AetherCrown.rts.gameFramework.l` (game loop & camera), `game.i` (cursor-anchored zoom `cV -> cX` quanh `da`/`db`), `gameFramework.f.g` (`ac.r`/`ac.s` +/- zoom), `gameFramework.d.b` (cloud shadow alpha `40/255`), `SettingsEngine` (`edgeScrollSpeed`, `scrollSpeed`), `assets/shaders/` (`pureGreenTeamColor.frag`, `hueShiftTeamColor.frag`, `hueAddTeamColor.frag`).

---

## 1. Tổng quan & Luồng chạy 1 Frame (`_Ready -> _Process -> FixedStep -> Sync`)

### A. Chuỗi Khởi Động (`GameBootstrap._Ready`, `GameBootstrap.cs:65-246`)
1. **User paths & Steam**: `AcUserPaths.Configure(OS.GetUserDataDir(), exeDir)` -> `AcUserPaths.EnsureDirectories()` -> `RwSteamPlatform.Instance.Initialize(exeDir)`.
2. **VFS & Config**: `ResolveVfs()` ưu tiên `--pack-path <file>`, kế tiếp `RwAssetVfs.AutoDetect(exeDir, AppContext.BaseDirectory, projRoot, CurrentDirectory)` (chọn `game_data.ACPACK` trước, fallback `game_data/`). Nạp `RwGameSettings.Load(_vfs)`, `StringsLoader.Load`, `WWConfig.LoadFromVfs`.
3. **Mods, Unit Registry & Mega-Atlas**: `_modManager.DiscoverAndSync(_settings)` -> `_unitRegistry.LoadAll(_modManager, includeVoidLeviathans: true, includeHardcodedVanilla: true)` -> `_aiBrain.Initialize` -> `_megaAtlas.BuildFromRegistry(_vfs, _unitRegistry)`. Khi có `assets/realm_pack/manifest.json`, nạp thêm `RealmMasterCatalog` + build `RealmSpriteAtlas` (`Texture2DArray` 2048x2048) và gắn vào `RwMapRenderer.BindRealmAssets` + `WorldWeatherRenderer.BindCatalogAndAtlas`.
4. **Cửa sổ & Node Scene**: Khi không `--smoke-test` / headless: `ConfigureDesktopWindow()` (tối đa `85% x 82%` usable rect, `WindowModeIndex`), `ApplyFrameRateSettings()` (`RenderVsync`, `Engine.MaxFps = _settings.FpsLimit`), `InitContextCursors()`. Tạo lần lượt các node con: `RwCamera` -> `RwMapRenderer` (kèm `WorldWaterRenderer`, `WorldPropBatchRenderer`) -> `WorldWeatherRenderer` (`CanvasLayer=12`) -> `ColonyAndCitizenRenderer` -> `UnifiedYSortRenderer` (khi `RealmSpriteAtlas.IsBuilt`: bật `WorldPropBatchRenderer.UnifiedCharacterPropYSortActive = true`, `ColonyAndCitizenRenderer.SkipRealmActors = true`, `RwUnitBatchRenderer.SkipRealmActors = true`, truyền `loadLegacyPropAtlas: false` và bỏ qua `HeroicSkeleton2DRenderer.LoadAssets`) -> `RwUnitBatchRenderer` (giữ buildings, wrecks, `_overlayBarMeshNode` & `SelectionOverlayNode`) -> `RwVfxRenderer` -> `RwAudioManager` -> `MenuLayer/MenuScreens` -> `InGameHud` (kèm `InitializeNetAndReplayHooks()`).
5. **Nhánh Chạy (Session #2 Procedural Open-World)**: `--smoke-test` sinh `OpenWorldGenerator.Generate(2560, 2560, 4242)`; `--perf-qa` / `--qa-world=<dir>` / `--qa-aether=<dir>` chạy benchmark/QA trên Open-World; `--map=<vfsPath>` chỉ dùng fallback khi test CLI `.tmx` cũ; mặc định gọi `StartMenuBackgroundBattle()` sinh thế giới `1024x1024` làm nền Title (`0` phụ thuộc `.tmx`).

### B. Vòng Lặp Mỗi Frame (`GameBootstrap._Process`, `GameBootstrap.cs:300-377`)
1. `_netSession?.PollIncoming()`, cộng bước QA nếu đang bật `_qaCaptureDir` hoặc `_perfQaDir`.
2. **Fixed-Step 30Hz (`FixedStepDt = 1f/30f`)**: `_simAccumulator = Min(_simAccumulator + delta * speed, FixedStepDt * 4.0)` chống spiral-of-death. Mỗi bước gọi `StepSimulationFixedTick(FixedStepDt)` (`GameBootstrap.NetAndReplay.cs:123-180`):
   - Replay mode: `ApplyTickCommands` -> `_simWorld.Step` (`Clock.Step`, `Pathing.StepDirtySectors(2)`, `Props.Step`, `PerfScope.Sim`) -> `_aiBrain.Tick` (`PerfScope.Ai`).
   - Multiplayer lockstep: `CanAdvanceTick` -> `SubmitLocalTurn` -> `DrainCommandsForTurn` -> `VerifyChecksum` mỗi 60 ticks.
3. **Đồng Bộ Ngoài Sim (`!_inMenuMode`)**:
   - Drain `ClearedTerrainTiles` vào `_clearedTileScratch` gọi `_mapRenderer.RefreshClearedTile`.
   - Cập nhật `FilterByFog` / `ViewerAlliance`; cập nhật ánh sáng Ngày/Đêm (`_mapRenderer.UpdateDayNightLighting(_simWorld.Clock)`, `_unitRenderer.Modulate`, `_vfxRenderer.Modulate`) và đồng bộ Props sống (`_mapRenderer.SyncProps` — với `IsContinentWorld` đẩy qua `WorldPropBatchRenderer`); mỗi `6` ticks gọi `_mapRenderer.UpdateFogOverlay`. Cập nhật thời tiết theo tâm camera + mùa qua `_weatherRenderer.UpdateWeather`.
   - Xử lý `ConsumeCameraPan()`, `RecentSounds` (`_audioManager.PlayWorldSfx` + `_camera.RecordAlert` cho âm nổ/cảnh báo).
4. **Render Nội Suy (`PrevPos -> Pos`)**: `renderAlpha = (!_inMenuMode && GameSpeed <= 0f) ? 1f : Clamp(_simAccumulator / FixedStepDt, 0f, 1f)` -> `_colonyRenderer.SyncFromSim(renderAlpha, delta)` -> `_unifiedYSortRenderer.SyncFromSim(renderAlpha)` (gộp `WorldProp + CitizenActor + UnitActor + CompanionPet` theo `BottomY` vào `_shadowMesh` + `_teamRingMesh` + `_mainMesh`) -> `_vfxRenderer.RenderAlpha = renderAlpha` -> `_unitRenderer.SyncFromSim(updateGpuBuffer: true, renderAlpha)` -> `_audioManager.StepDynamicMusic(...)` -> `RwFrameProfiler.MarkFrameEnd()`.

---

## 2. Bản đồ File -> Lớp / Hàm trọng tâm

| File | Symbol / Hàm chính | Vai trò thực tế trên đĩa |
|---|---|---|
| `GameBootstrap.cs` | `_Ready`, `_Process`, `ResolveVfs`, `ApplyFrameRateSettings` | Điều phối vòng đời app, VFS, fixed-step accumulator `30Hz`, nội suy `renderAlpha` |
| `GameBootstrap.Match.cs` | `StartMenuBackgroundBattle`, `LaunchConfiguredMatch`, `LaunchNextMission`, `ResolveNextMissionPath`, `RecordCampaignProgressOnOutcome`, `RunSmokeTest` | Nạp trận/replay/save với `matchSeed` đồng bộ AI + `FlowCache.DeterministicSync`, phân nhánh `isScenario` giữ `team_info`/`fog` cho Campaign/Challenge/Survival, ghi `RwCampaignProgress` & mở màn kế tiếp |
| `RwAssetVfs.cs` | `AutoDetect`, `MountExternalDirectory`, `MountZipArchive`, `ReadAllBytes`, `EnumerateFiles` | VFS hợp nhất 3 tầng: `_overlayEntries` (mod rời/`.zip`) -> `AcPackReader` (`.ACPACK`) -> `_looseRelativeIndex` (`game_data/`) |
| `AcPackArchive.cs` | `AcPackReader.Open`, `PackDirectory`, `ReadAllBytes`, `RandomAccessReadExact` | Archive `ACPK` v1, AES-256-GCM per-entry (nonce 12B, tag 16B) + Deflate, random-access thread-safe qua `SafeFileHandle` |
| `RwGameLog.cs` | `Info`, `Warn`, `Error`, `BuildFormattedLog`, `ExportToUserLog` | Ring buffer thread-safe `MaxEntries = 3000` cho `DebugGameLog`; xuất `game_log.txt` vào `AcUserPaths.RootDir` |
| `RwCamera.cs` | `StartMenuShowcase`, `StepZoom`, `_Process`, `_UnhandledInput`, `JumpToCommandCenter`, `JumpToLastAlert` | Camera RTS chuẩn `game.i`: smooth zoom bám con trỏ (`ZoomLerpSpeed=16`), `WASD`/Arrow/Numpad + kéo chuột giữa (`MMB`), `+/-`, `Home`/`Space` xoay vòng (đã bỏ edge-scroll ở mép màn hình) |
| `RwMegaAtlasPacker.cs` | `TryAllocateContiguous`, `TryPackSingleRgba`, `TryPackFramesRgba`, `EncodeSlot`, `EncodeShaderPageParam`, `ReleaseAllCpuPixels` | Packer pure-C# multi-page `4096x4096`: Standard `32x32` (`128px`, 1024 ô) + Hi-Res `16x16` (`256px`, 256 ô), tối đa `256` page |
| `RwMegaAtlas.cs` | `BuildFromRegistry`, `AppendUnit`, `UploadGpuTextures`, `GetVisualSpecRef`, `PackUnitInternal` | Nạp PNG từ VFS, đóng gói hull (tới 16 frame)/turrets/back/door/shield/wreak, tạo `Texture2DArray`, giải phóng `Image` & CPU RAM |
| `RwMegaAtlas.Kinematics.cs` | `PackStrategicAssets`, `BuildUnitKinematicsSpec`, `TryLoadKinCell`, `TryLoadDecalCell` | Pack 10 icon chiến thuật + `noise.png` (`CloudNoiseTexture`), `[leg_*]`, `[arm_*]`, `[decal_*]` phân bucket theo `DecalLayer` |
| `UnitVisualSpec.cs` / `UnitKinematicsSpec.cs` | `UnitVisualSpec`, `TurretVisualSpec`, `UnitKinematicsSpec`, `LegVisualSpec`, `ArmVisualSpec`, `DecalVisualSpec` | Struct/record đọc nhanh theo `RuntimeTypeId` qua `_fastSpecs[]` bằng `ref readonly` (0-copy) |
| `RwUnitBatchRenderer.cs` | `_Ready`, `EnsureMeshCapacity`, `FlushMeshBuffer`, `BindAtlas`, `BindWorld` | Tạo & quản lý toàn bộ lớp `MultiMeshInstance2D` (`ZIndex -3..11`), cấp phát tăng theo bậc/bucket 2048 và tự thu gọn sau 90 frame thấp tải |
| `RwUnitBatchRenderer.Sync.cs` | `SyncFromSim`, `SyncFromSimCore`, `WriteInstance`, `SyncWrecks` | Culling theo `SpatialHashGrid` (`useSpatialCull`), kiểm view-rect + Fog, điều phối worker song song, vẽ `ExploredBuildingSnapshot` & wrecks |
| `RwUnitBatchRenderer.ParallelSync.cs` / `.Stitch.cs` | `RunParallelSyncWorker`, `DispatchParallelSyncWorker`, `StitchParallelWorkers` | Chia slice cho `2..12` worker (`candCount > 384`), mỗi worker ghi buffer riêng rồi `Buffer.BlockCopy` ghép vào mảng GPU |
| `RwUnitBatchRenderer.OverlayBars.cs` | `InitializeOverlayBarsLayer`, `TryComputeBarFill`, `EmitWorkerOverlayBar`, `WriteRawOverlayInstance` | Batch tối đa `32,768` thanh HP / vệt mất máu (`HpDelta`) / Shield / BuildProgress / vòng chọn tròn qua `rw_overlay_instanced.gdshader` |
| `RwUnitBatchRenderer.Overlay.cs` | `SelectionOverlayNode._Draw` | Vẽ phần thưa trên Canvas (`PerfScope.Overlay`): hộp kéo chọn, ghost đặt nhà + footprint + mỏ, đường waypoint nét đứt, cargo pips & battlefield pings |
| `RwUnitBatchRenderer.Kinematics.cs` | `InitializeKinematicsLayers`, `WriteUnitKinematicsInstances`, `WriteDecals`, `CloudShadowNode` | Batch chân nhện (`Legs`), tay (`Arms`), decals 5 lớp, icon chiến thuật khi zoom `< 0.35f`, và bóng mây trôi (`CloudShadowNode`) |
| `RwFrameProfiler.cs` | `BeginScope`, `EndScope`, `MarkFrameEnd`, `CaptureSnapshot`, `BeginStageWindow` | Profiler 0-alloc ring buffer `300` frame (`P50/P95/P99/Avg/Max`), `9` `PerfScope`, đếm `GC.CollectionCount(0/1/2)` |
| `GameBootstrap.PerfQa.cs` | `TryInitPerfQa`, `SetupPerfQaArena`, `StepPerfQa` | Harness benchmark tự động các mốc `150 / 500 / 2000` (và `10000 / 20000` với `--perf-heavy`), xuất ảnh + `perf_qa.log` |

---

## 3. Cơ chế hoạt động chi tiết

### A. VFS & `.ACPACK` (`RwAssetVfs.cs` + `AcPackArchive.cs`)
- Thứ tự phân giải đường dẫn trong `RwAssetVfs` (`Exists`/`ReadAllBytes`/`ReadAllText`):
  1. `_packReader` (`game_data.ACPACK` — format `ACPK` v1: header 56 byte gồm magic `ACPK`, version `1`, salt 16B, tocNonce 12B, tocCipherLen 4B, tocTag 16B; key = `SHA256(masterSecret + salt)`; mỗi entry nén Deflate nếu nhỏ hơn bản gốc rồi mã hóa `AesGcm` với nonce 12B + tag 16B riêng; đọc bằng `RandomAccess.Read` trên `SafeFileHandle` không cần lock)
  2. `_looseRelativeIndex` (chỉ mục từ `game_data/` khi dev).

### B. Multi-Page `RwMegaAtlas` & Encoding Slot (`RwMegaAtlasPacker.cs` + `RwMegaAtlas.cs` + `rw_unit_instanced.gdshader`)
- **Phân tầng Page**: Mỗi page là ảnh `4096x4096` RGBA8 trong `Texture2DArray`:
  - **Standard page**: `32x32` ô `128x128` (`1,024` ô/page). Page 0 ô `0` luôn dành cho khối xanh fallback `24x24`.
  - **Hi-Res page**: Tự dùng khi `width > 128 || height > 128` (`16x16` ô `256x256` = `256` ô/page) giúp unit lớn/experimental/building giữ nguyên nét không bị downscale sớm.
  - **Mã hóa 1 `int` slot**: `bit 0..11` = `localCell` (`0xFFF`), `bit 12..19` = `pageIndex` (`0..255`), `bit 20` = `HiResBit`. Nhờ `TryAllocateContiguous` cấp phát chuỗi frame cùng page, biểu thức `hullCell + frameIdx` trong render luôn hợp lệ và không bao giờ cắt ngang ranh page (tối đa `16` frame/chuỗi, tối đa `256` page, cảnh báo từ page `16`).
- **Hợp đồng Shader `rw_unit_instanced.gdshader`**:
  - `QuadMesh(1,1)` có `UV.y = 0` ở đáy trong CanvasItem 2D -> shader lật `fixed_uv = vec2(UV.x, 1.0 - UV.y)`.
  - `INSTANCE_CUSTOM = vec4(mode, local_cell, page_flags, flash)`:
    - `page_flags = pageIndex + (isHiRes ? 1024.0 : 0.0)` -> `page = mod(v_page_flags, 1024.0)`, `grid = v_page_flags >= 1023.5 ? 16.0 : atlas_grid_cols`.
    - `inner_uv = clamp(fixed_uv, vec2(0.004), vec2(0.996))` tránh bleed texel lân cận; lấy mẫu `texture(mega_atlas_array, vec3(sample_uv, page))`.
    - **5 chế độ màu (`mode`)**: `0` = `pureGreenTeamColor`, `1` = `hueShiftTeamColor`, `2` = `hueAddTeamColor`, `3` = shadow silhouette đen (`alpha * v_team_color.a`), `4` = multiplicative tint (shield/strategic icon). `v_flash` pha trắng (`mix -> vec3(1.0)`) khi unit đang được chọn (`0.14f`) hoặc shield pulse.

### C. Kiến trúc Batching `MultiMeshInstance2D` & Song Song Hóa (`RwUnitBatchRenderer*.cs`)
- **Thứ tự lớp ZIndex** (dưới `RwUnitBatchRenderer.ZIndex = 4`):
  - `-3`: `_underMeshNode` (`ShadowDecals`, `BeforeBodyDecals`, chân `DrawUnderAllLegs`)
  - `-2`: `_wreckMeshNode` (tối đa `WreckCapacity = 256`, mờ dần từ tick 480..600)
  - `-1`: `_shadowMeshNode` (hull shadow + foot/arm shadow, `mode = 3`)
  - `0`: `_backMeshNode` (nền nhà máy) · `1`: `_producingMeshNode` (unit đang sản xuất trượt theo `DoorOpenProgress`) · `2`: `_doorMeshNode` + `_limbUnderMeshNode` · `3`: `_hullMeshNode` · `4`: `_turretMeshNode` · `5`: `_overMeshNode` · `6`: `_shieldMeshNode` · `7`: `_topDecalMeshNode` (`OnTop` + `BeforeUI` decals) · `9`: `_iconMeshNode` (`camZoom < 0.35f`) · `11`: `_overlayBarMeshNode` (`rw_overlay_instanced.gdshader`) + `CloudShadowNode` · `12`: `SelectionOverlayNode` (`_Draw`).
- **Luồng `SyncFromSimCore`**:
  1. **Dirty gate**: Nếu `simTick`, `FilterByFog`, `ViewerAlliance`, `camPos`, `camZoom` không đổi và `!_lastHadMovingUnit` -> bỏ qua rebuild toàn bộ buffer (chỉ redraw canvas nếu có box-select/ghost/ping).
  2. **Spatial Culling**: Khi `activeCount > 512` và số ô `SpatialHashGrid` nằm trong `viewRect` (`rawView.Grow(420f)`) `< 42%` tổng lưới -> copy trực tiếp slice `CellStartArray..SortedSlotsArray` qua `PlaneGround..PlaneAir` vào `_syncCandSlots`, cộng thêm `ActiveAttachedSlots`.
  3. **Parallel Sync (`candCount > 384`)**: `Parallel.For(0, workerCount)` với `2..12` worker chạy trên `SyncWorkerState` riêng (không tranh chấp bộ nhớ), nội suy vị trí `PrevPos -> Pos` theo `RenderAlpha`, tính animation frame qua `SpriteAnimationEval.Evaluate`, và đẩy bar/ring vào `w.Bar`. Luồng chính `StitchParallelWorkers` resize buffer 1 lần và `Buffer.BlockCopy` gộp lát; riêng unit có `Kinematics != null` được gom trong `w.KinSlots` để `WriteUnitKinematicsInstances` ghi tuần tự an toàn.
  4. **Overlay Instanced (`rw_overlay_instanced.gdshader`)**: Vẽ vòng chọn (`mode 2` anti-aliased `fwidth`), thanh HP + vệt `HpDelta` vàng (`mode 1` packed border `bx + by*256`), shield & build progress thay cho `CanvasItem.DrawRect/DrawArc`, giảm hàng nghìn draw call xuống 1 draw call.
  5. **Co giãn bộ nhớ động**: `EnsureMeshCapacity` tăng gấp đôi dưới `4096` hoặc theo bậc `2048` ở quy mô lớn; `FlushMeshBuffer` chỉ gọi `RenderingServer.MultimeshSetBuffer` khi `visibleCount > 0` và thu gọn buffer sau mỗi `90` frame (`_lowUsageFrames % 90 == 89`) nếu `visibleCount <= InstanceCount / 4`.

### D. Camera (`RwCamera.cs`) & Profiler (`RwFrameProfiler.cs`)
- **Camera**: `MenuShowcaseMode` ép `coverZoom = Max(vp / _worldSize)` và bay quỹ đạo `sin/cos` quanh `_showcaseCenter`. Trong trận: `StepZoom` nội suy mượt (`ZoomLerpSpeed = 16`) giữ nguyên điểm thế giới dưới `_zoomAnchorScreen` (`Position += beforeWorld - afterWorld`); `WASD`/Arrows/Numpad + kéo chuột giữa (`MMB`) (đã tắt edge-scroll ở mép màn hình); `Home`/`H` xoay vòng Command Center (`< 48px` nhảy kế tiếp); `Space` xoay vòng `MaxAlertHistory = 12` alert (`< 160px` gộp).
- **Profiler (`F3` toggle)**: Vòng đệm `300` frame tính `Fps`, `Avg/P50/P95/P99/MaxMs`, tách chi tiết `9` `PerfScope` (`Sim`, `Ai`, `MeshSync`, `Overlay`, `MapAnim`, `Fog`, `Minimap`, `Vfx`, `Hud`) và bộ đếm `GC Gen0/1/2` mà không cấp phát heap mỗi frame.

---

## 4. Hợp đồng Hiệu năng & Các Bẫy (`Gotchas`)

- **Giải phóng CPU pixels & `Godot.Image` sau upload GPU**: Trong `RwMegaAtlas.UploadGpuTextures` (`RwMegaAtlas.cs:116-126`), sau `Texture2DArray.CreateFromImages(pageImages)` bắt buộc phải `Dispose()` từng `Godot.Image` và gọi `_packer.ReleaseAllCpuPixels()` (mỗi page `4096x4096` nặng `64 MB`, giữ lại sẽ ngốn hàng trăm MB RAM + LOH). Ngoài ra trong `BuildFromRegistry`, phải `Dispose()` toàn bộ `_uiIcons` cũ trước khi tạo mới.
- **Buffer `MultiMesh` động (`CustomAabb` & `Stride`)**: Mọi `MultiMesh` phải giữ `CustomAabb = (-100000,-100000,-100, 200000,200000,200)` nếu không Godot sẽ frustum-cull biến mất toàn bộ quân khi camera rời gốc `(0,0)`. Đồng thời phải đọc `_strideFloats = _hullMesh.Buffer.Length / InitialBodyCapacity` (không hardcode `16` mù quáng) để tương thích thay đổi layout Godot.
- **Cấm `GodotObject` / `Collection` heap alloc trong `SyncFromSimCore` & Workers**: Không tạo `List`/`float[]` mới trong hot loop; dùng `_syncTeamAlliances/_syncTeamR/G/B`, `_syncCandSlots`, `_syncWorkers[i]`, và truy cập spec bằng `ref readonly UnitVisualSpec` (`GetVisualSpecRef`) để tránh copy struct lớn (`UnitVisualSpec` chứa nhiều field) 50,000 lần mỗi frame.
- **Gõ chat không trôi camera & không tranh chuột phải**: Kiểm `GuiGetFocusOwner() is not LineEdit and not TextEdit` trước `WASD`; giữ kéo camera ở `MouseButton.Middle` để chuột phải dành cho lệnh RTS (edge-scroll theo mép màn hình đã loại bỏ).

---

## 5. Công thức Sửa / Thêm Nhanh (`How-To Recipes`)

1. **Thêm lớp shader / mode màu mới cho Unit**:
   - Thêm nhánh `mode` trong `shaders/rw_unit_instanced.gdshader` (`fragment()`), nâng `hint_range` của `team_color_mode` nếu cần, và truyền giá trị `mode` qua tham số thứ 12 của `WriteInstance` / `WriteScaledInstance` trong `RwUnitBatchRenderer.*.cs`.
2. **Đóng gói thêm sprite mới từ `.ini` vào Mega-Atlas**:
   - Đọc qua `TryLoadCachedCell` (single sprite) hoặc `_packer.TryPackFramesRgba` (multi-frame) trong `RwMegaAtlas.cs` / `RwMegaAtlas.Kinematics.cs`; lưu `encodedSlot` (`int`) vào `UnitVisualSpec` / `UnitKinematicsSpec`. Không tự chia `% 32` ở C# — luôn truyền `encodedSlot` vào `WriteInstance` để tự giải mã `localCell` + `EncodeShaderPageParam` cho `INSTANCE_CUSTOM.y/z`.
3. **Thêm hạng mục đo vào `RwFrameProfiler`**:
   - Thêm enum trước `Count` trong `PerfScope` (`RwFrameProfiler.cs:6-18`), bổ sung field vào `PerfSnapshot`, bọc đoạn nóng bằng `long ts = RwFrameProfiler.BeginScope(); ... RwFrameProfiler.EndScope(PerfScope.YourScope, ts);`, và in tại `InGameHud.PerfOverlay.cs` + `GameBootstrap.PerfQa.cs`.
4. **Chạy benchmark PerfQA / PerfStress Desktop thật**:
   - Chạy `Godot_v4.7.2..._console.exe --path AetherCrown -- --perf-qa=<outDir> [--perf-heavy] [--perf-map=crossing]` hoặc `build\windows\AetherCrown.exe -- --perf-stress=<outDir>` (map `4096x4096`, 6 `CitadelT3`, 100 dân Chibi Rig, 1.6k–3.2k quân Rig đánh nhau, 2 World Boss `Skeleton2D`, 1 Titan Citadel, Mùa Đông + Cataclysm); đọc `<outDir>/perf_qa.log` / `perf_stress.log` để soi `P50/P95/P99`, `GC(stage)`, `VRAM/Heap` & `HullCap/ColCap`.
   - **Tối ưu Hot Path Session #18**:
     + `SpatialHashGrid.Build`: đổi sang dirty-cell stamp O(`activeCount`) (`_buildStamp` + `_dirtyCells`), hạ thời gian build lưới map `4096x4096` (`3.27M` cells) từ `9.34ms` xuống **`0.02–0.03ms`**.
     + `HpaSectorGraph.RebuildGlobalComponentsOnly`: tái sử dụng `_globalQueueScratch` (`0B/tick` thay `50,632 B/tick` trên map `4096x4096`).
     + `RwUnitBatchRenderer.ParallelSync.cs` + `ModularRig.cs`: đánh giá `ProceduralBoneRigEvaluator.Evaluate` song song qua `Parallel.For` cho toàn bộ lính Rig thường (chỉ giữ Heroic `Skeleton2D` trên main thread); fix `Sparse Fog` tránh cấp phát mảng `16.7 MB` trên map `4096x4096`; Y-sort unsafe 64-byte `HullStride16`; `ColonyAndCitizenRenderer` resize dynamic buffer (`InitialYSort=512`, `InitialBubble=64`) qua `GrowMeshBufferIfNeeded`.
   - **Benchmark đo thực tế (Intel Iris Xe Graphics, Release `AetherCrown.exe`, VSync=Off)**:
     + `--perf-qa --perf-heavy` (`2560x2560`): `@158 active` **415.5 FPS** (`avg=2.41ms p50=2.20ms p95=3.23ms Sim=0.04ms Sync=0.39ms`); `@271` **233.0 FPS** (`avg=4.29ms p50=4.08ms`); `@2003` **187.6 FPS** (`avg=5.33ms p50=4.71ms p95=9.07ms Sim=0.50ms Sync=2.04ms`); `@10003` **173.4 FPS** (`avg=5.77ms p50=4.47ms p95=12.31ms`); `@20002` **91.0 FPS** (`avg=10.99ms p50=6.95ms Sim=4.35ms Sync=3.67ms`).
     + `--perf-stress` (`4096x4096`, `GameBootstrap.PerfStress.cs`, `Win 361 ticks`, `HullCap=4096->4096`, `ColCap=1024->1024`): `@3229..3235` `56.9–64.1 FPS` (`p50=12.37–19.30ms`); `@1635..1640` giao tranh tập trung trong 1 khung hình **85.3–86.8 FPS avg / P50=8.61–8.72ms (~115–116 FPS)** (`p95=18.20–21.68ms`, `Sim=2.68–3.09ms`, `Sync=3.66–3.78ms`, `GC=(0,0,0)` W3, `heapDelta=+8.4MB`, `vramDelta=+73.1MB`, `VRAM=406.7MB`). Headless Release `--phase34` soak `3600` ticks trên `4096x4096`: `SimStep avg=3.81ms p50=4.33ms p95=7.23ms p99=8.41ms max=10.09ms`, `0B` alloc ở `Colony/Combat/Path/Dir/Ecol/Eco/Kin`, `GC=(5,1,0)`, `heapDelta=+7.20MB`.

---

## 6. Đối chiếu Game Gốc & Khác biệt Kiến trúc

| Thành phần Clone | Tham chiếu Gốc (`ReferenceArchive`) | Điểm giống & khác biệt kiến trúc |
|---|---|---|
| VFS & `.ACPACK` (`RwAssetVfs`, `AcPackReader`) | Đọc asset trực tiếp (`gameFramework.g`) | Clone tách rõ read-only `.ACPACK` AES-256-GCM với dữ liệu ghi được ở `AcUserPaths` (đã loại bỏ hệ thống mod) |
| Team Color Shaders (`rw_unit_instanced.gdshader`) | `assets/shaders/pureGreenTeamColor.frag`, `hueShiftTeamColor.frag`, `hueAddTeamColor.frag` | Giữ nguyên 1:1 công thức RGB/lightness/greenness/hueness (`threshold=0.04`, `15/256`); gộp vào 1 uber-shader + `Texture2DArray` multi-page (`32x32` @ `128px` & `16x16` @ `256px`) |
| Render Pipeline (`RwUnitBatchRenderer*`) | Vẽ 2D tuần tự qua Java `y` / `e` (`gameFramework.d`) | Clone chuyển sang GPU MultiMesh Instancing (`Parallel.For` + `SpatialHashGrid` cull + nội suy `PrevPos -> Pos` 60–144+ FPS ở 50,000 quân) + `rw_overlay_instanced.gdshader` cho HP/Selection |
| Camera (`RwCamera.cs`) | `gameFramework.l`, `game.i`, `gameFramework.f.g` | Khớp zoom bám con trỏ chuột, min-zoom theo kích thước map, `Home`/`Space`/`+/-`, `SettingsEngine` scroll speeds; thêm guard tọa độ chuột Windows & focus UI |
