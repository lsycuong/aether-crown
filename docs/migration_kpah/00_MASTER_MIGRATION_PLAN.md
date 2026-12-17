# Realm Conversion -> AetherCrown RTS: Bộ Prompt Chuyển Đổi Toàn Diện (10 Phases)

> **Mục tiêu**: Sao chép & thay thế **100%** tài nguyên (`2,281` PNG + `831` JSON), hệ thống nhân vật 5 phái Ngũ Hành (giới tính Nam/Nữ ngẫu nhiên khi sinh, trang phục/skin khóa giới tính, vũ khí + cường hóa, thú cưỡi bộ/bay/rồng/thần thú, 42 pet/linh thú, cấp độ `Lv 1 -> Lv 100+` tự động tăng cấp & tự động cộng/mở skill), toàn bộ logic di chuyển/chạy/nhảy-hất tung/chiến đấu/farm/animation, hệ thống `220` quái + `36` boss + `86` NPC, và xây dựng **1 bản đồ thế giới mở mới siêu rộng & siêu chi tiết** dựa trên cấu trúc map mẫu (`17` tileset, nước động, thác nước, `363` props `table_item.json`, mẫu kiến trúc từ `121` map, `5` thời tiết) từ **`E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`** sang **`E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`**.

---

## 1. Cách Sử Dụng (Chống Loãng Ngữ Cảnh 100%)

Mở **10 session chat riêng biệt** (mỗi phase = 1 session mới sạch). Ở mỗi session, gửi trực tiếp toàn bộ nội dung file `PHASE_XX_*.md` (hoặc nhắc agent đọc đúng file đó + `00_MASTER_MIGRATION_PLAN.md` + đúng 1–2 file `docs/handbook/` được chỉ định trong phase).

- **Chạy tuần tự**: `Phase 01 -> Phase 02 -> ... -> Phase 10`. Không nhảy cóc phase vì các phase sau dùng trực tiếp struct/catalog/atlas do phase trước tạo ra.
- **Cổng kiểm định bắt buộc cuối mỗi phase**:
  1. `dotnet build .\AetherCrown.csproj -c Release` phải **0 errors**.
  2. `dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release` phải **ALL TESTS PASSED**.
  3. Cập nhật Living Doc tương ứng trong `docs/handbook/` theo đúng `00_INDEX_AND_INVARIANTS.md`.
  4. Không được để placeholder, stub, TODO hoặc bỏ sót tài nguyên/class/skill/quái.

---

## 2. Quy Tắc Đặt Tên Sạch (Cleanroom Naming — Bắt Buộc Từ Phase 05 Trở Đi)

**CẤM TUYỆT ĐỐI** đặt tên thư mục, tên file `.cs`/`.gdshader`, `namespace`, `class`, `struct`, `enum`, `interface`, biến, hàm hay đường dẫn asset mới trong `src/`, `tests/`, `shaders/`, `game_data/assets/` có chứa từ khóa game cũ (`kpah`, `hso`, `Kpah`, `Hso`, `KPAH`, `HSO`, `KpahHso`). Dùng hoàn toàn **tên miền bình thường, dễ nhận diện** (`RealmData`, `ContinentWorld`, `Realm2D`, `Actors`, `WorldMonster`, `WorldNpc`, `SkillCombat`, `realm_pack`...).

### Bảng Dọn Tên Từ Phase 01–04 (Thực Hiện Ở Session Riêng: `PHASE_04B_CLEANUP_RENAME_PHASE1_TO_4.md`)
| Tên cũ (Phase 01–04) | Tên sạch mới (Clean Name) |
|---|---|
| `game_data/assets/kpah_hso/` (`hso_world/`, `kpah_character/`) | `game_data/assets/realm_pack/` (`world/`, `characters/`) |
| `src/KpahHso/` (`namespace AetherCrown.KpahHso`) | `src/RealmData/` (`namespace AetherCrown.RealmData`) |
| `KpahCharacterSchemas.cs`, `KpahCombatSchemas.cs`, `KpahCompanionSchemas.cs`, `HsoWorldSchemas.cs` | `ActorSchemas.cs`, `SkillCombatSchemas.cs`, `CompanionSchemas.cs`, `WorldDataSchemas.cs` |
| `KpahVfsAssetBridge.cs`, `KpahHsoMasterCatalog*.cs`, `HsoPropClassifier.cs` | `RealmVfsBridge.cs`, `RealmMasterCatalog*.cs`, `WorldPropClassifier.cs` |
| `src/Map/HsoMapTypes.cs`, `HsoMapTemplateLibrary.cs`, `HsoMapTemplateStamper.cs`, `HsoMegaWorldGenerator*.cs` | `src/Map/ContinentTypes.cs`, `MapTemplateLibrary.cs`, `MapTemplateStamper.cs`, `ContinentWorldGenerator*.cs` |
| `src/Rendering/Kpah/` (`KpahSpriteAtlas*`, `HsoProp*`, `HsoWater*`, `HsoWeather*`, `HsoWorldRenderLogic`) | `src/Rendering/Realm2D/` (`RealmSpriteAtlas*`, `WorldPropAndEffectBatcher`, `WorldPropBatchRenderer`, `WorldWaterRenderer`, `WorldWeatherRenderer`, `WorldWeatherSimulator`, `WorldRenderLogic`) |
| `src/Rendering/RwMapRenderer.HsoMegaWorld*.cs` | `src/Rendering/RwMapRenderer.Continent*.cs` |
| `shaders/hso_ground_chunk.gdshader`, `shaders/hso_sprite_instanced.gdshader` | `shaders/continent_ground_chunk.gdshader`, `shaders/realm_sprite_instanced.gdshader` |
| `src/SimCore/Kpah/` (`namespace AetherCrown.SimCore.Kpah`, `KpahCharacterStore`, `KpahActorData`, `KpahMountKind`, `KpahActorFlags`, `KpahGenderAndGearResolver`, `KpahProgressionSystem*`) | `src/SimCore/Actors/` (`namespace AetherCrown.SimCore.Actors`, `ActorProfileStore`, `ActorProfileData`, `MountCategory`, `ActorProfileFlags`, `GenderGearResolver`, `ActorProgressionSystem*`) |
| `tests/AetherCrown.Tests/PhaseKpah01..04*.cs` | `tests/AetherCrown.Tests/RealmPhase01..04*.cs` |

*(Các field trên `RwTmxMap` như `IsHsoMegaWorld`, `HsoTilesetIdGrid`, `HsoGroundTileGrid`, `HsoPlacedProp`, `HsoWaterfallPlacement`, `HsoMapEffectPlacement`, `HsoZoneMetadata` cũng đổi tương ứng thành `IsContinentWorld`, `ZoneTilesetIdGrid`, `WorldGroundTileGrid`, `WorldPlacedProp`, `WorldWaterfallPlacement`, `WorldAmbientEffect`, `WorldZoneMetadata`.)*

---

## 3. Bản Đồ 10 Phase & Phạm Vi Độc Lập

| Phase | File Prompt | Mục tiêu chính | Nguồn Tham Chiếu (READ-ONLY) | Đích AetherCrown RTS |
|---|---|---|---|---|
| **01–04** | *(Đã hoàn tất trên đĩa)* | Copy assets, dựng Master Catalog, ContinentWorldGenerator, World/Water/Weather Renderer, ActorProfileStore (giới tính ngẫu nhiên, Lv1->100+, auto-skill, gear/mount/pet) | `godot_desktop_build/` | Chờ Phase 04B chuẩn hóa tên |
| **04B** | [PHASE_04B_CLEANUP_RENAME_PHASE1_TO_4.md](PHASE_04B_CLEANUP_RENAME_PHASE1_TO_4.md) | **Dọn tên sạch 100%** toàn bộ file/folder/namespace/class/shader/test/asset của Phase 01–04 (`kpah`/`hso` -> `RealmData`/`Actors`/`Realm2D`/`Continent*`/`realm_pack`) | Code Phase 01–04 hiện tại | `src/RealmData/`, `src/SimCore/Actors/`, `src/Rendering/Realm2D/`, `src/Map/`, `shaders/`, `tests/`, `game_data/assets/realm_pack/` |
| **05** | [PHASE_05_KPAH_MOVEMENT_ANIMATION_JUMP_AND_FARM_AI.md](PHASE_05_KPAH_MOVEMENT_ANIMATION_JUMP_AND_FARM_AI.md) | Thay toàn bộ logic di chuyển, chạy, nhảy/hất tung (`JumpZ`), cưỡi thú, pet, animation 20Hz (`Idle/Walk/Ride/Attack/Dead`) & AI dân tự farm/săn quái lên cấp | `CharacterAnimator.cs`, `MountSystem.cs`, `PetFollower.cs`, `CollisionGrid.cs` | `src/SimCore/Actors/`, `SimWorld.Movement.cs`, `ColonySimulationSystem.FarmHuntAi.cs` |
| **06** | [PHASE_06_KPAH_MULTI_LAYER_CHARACTER_MOUNT_PET_RENDERER.md](PHASE_06_KPAH_MULTI_LAYER_CHARACTER_MOUNT_PET_RENDERER.md) | Thay Rig cũ bằng **Multi-Layer Actor Painter Renderer** GPU MultiMesh `0-alloc`: đúng `ORDER_PAINT`, Aura `+9`, Coat, Leg, Mount/Dragon/SpiritBeast + giày cưỡi, Body, Head, Hat, Weapon + glow + slash, Pet 42 loài, Unified Y-Sort `BottomY` | `CharacterRig.cs`, `MountSystem.cs`, `PetFollower.cs`, `KpahCharacterNode2D.cs` | `src/Rendering/Realm2D/UnifiedYSortRenderer*.cs`, `ColonyAndCitizenRenderer.cs`, `RwUnitBatchRenderer.cs` |
| **07** | [PHASE_07_KPAH_COMBAT_SKILLS_PROJECTILES_BUFFS_AND_VFX.md](PHASE_07_KPAH_COMBAT_SKILLS_PROJECTILES_BUFFS_AND_VFX.md) | Thay hệ chiến đấu bằng **Skill Combat System** (`48` skill phái + `8` skill bang, `8` `SkillArchetype`, `29` Buff/Debuff, đòn hất tung không trung, `MagicLogic` projectiles, song long, mưa băng, thiên thạch, tia sét, Low/High VFX, Floating Damage) | `SkillCatalog.cs`, `SkillExecutor.cs`, `BuffSystem.cs`, `ProjectileSystem.cs`, `VfxSystem.cs` | `src/SimCore/Combat/ActorBuffCooldownStore.cs`, `ActorSkillCombatSystem*.cs`, `RealmProjectilePool.cs`, `src/Rendering/Vfx/` |
| **08** | [PHASE_08_HSO_MONSTERS_BOSSES_AND_NPCS_ECOLOGY.md](PHASE_08_HSO_MONSTERS_BOSSES_AND_NPCS_ECOLOGY.md) | Thay `Abyssal Wyrmbrood` bằng **220 Quái + 36 World Boss + 86 NPC**: FSM `Idle/Roam/Chase/Attack/Dead`, `grid` + `parts` + `AttachedEffect`, hit-flash 20Hz, `KnockZ`, bãi farm phân cấp `Lv 1 -> Lv 100+`, thưởng XP/Vàng/Đồ | `MonsterController.cs`, `NpcController.cs`, `HsoWorldEntities2D.cs`, `monsters.json`, `npcs.json` | `src/SimCore/Ecology/WorldMonsterStore.cs`, `WorldNpcStore.cs`, `WorldEcologySystem*.cs`, `UnifiedYSortRenderer.MonstersNpcs.cs` |
| **09** | [PHASE_09_RTS_AI_FACTIONS_UI_HUD_AND_SANDBOX_INTEGRATION.md](PHASE_09_RTS_AI_FACTIONS_UI_HUD_AND_SANDBOX_INTEGRATION.md) | Đồng bộ 20 phe AI RTS (`AetherKingdomBrain`) dùng 5 phái + farm quái lên cấp; nâng HUD/SelectionBar/Drawers/Minimap/Sandbox `F11`/Localization `ac_vi.json` & `ac_en.json` | `HybridGameRoot2D.cs`, `HybridModPanel.cs`, `KpahUiSkin.cs` | `src/AI/*`, `src/UI/Hud/*`, `src/UI/Menus/*`, `game_data/assets/localization/ac_*.json`, `src/Game/GameBootstrap*.cs` |
| **10** | [PHASE_10_SAVELOAD_CLEANUP_PERF_TESTS_AND_RELEASE_BUILD.md](PHASE_10_SAVELOAD_CLEANUP_PERF_TESTS_AND_RELEASE_BUILD.md) | Save/Load `.acsave` + Replay `.acreplay` checksum; audit 0 tên `kpah`/`hso` còn sót; dọn asset cũ thừa; viết Test chốt (`0-alloc`, determinism, full parity); chạy PerfQA & build `.exe` Release; cập nhật trọn bộ `docs/handbook/` | `tools/build_exe.ps1`, `docs/handbook/00_INDEX_AND_INVARIANTS.md` | `src/Net/AcSaveGame*.cs`, `AcReplayLog.cs`, `tests/AetherCrown.Tests/*`, `docs/handbook/*`, `build/` |

---

## 4. Các Bất Biến Bắt Buộc Giữ Xuyên Suốt

1. **Đường dẫn cố định**:
   - Nguồn tham chiếu (CHỈ ĐỌC — tuyệt đối không sửa file trong đây): `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`
   - Đích (ghi code & asset vào đây): `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`
   - Godot Mono: `E:\Download\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe`
2. **Hợp đồng Hiệu năng RTS (`docs/handbook/00_INDEX_AND_INVARIANTS.md` §3)**:
   - **Data-Oriented SoA**: KHÔNG tạo Node Godot (`Node2D`/`Sprite2D`) riêng cho từng dân, lính, quái hay đạn. Toàn bộ vẽ qua GPU `MultiMeshInstance2D` + `Texture2DArray` hoặc chunk texture `64x64` LRU.
   - **Zero-Allocation trong Hot Path**: Trong `SimWorld.Step`, `SyncFromSim`, `_Process`, `_Draw`: CẤM LINQ, CẤM `new List`/`new Dictionary`/boxing/`string` concat mỗi frame, CẤM tạo `Godot.Image` mà không bọc `using`, CẤM đọc file đĩa trong vòng lặp tick.
   - **Fixed-Step `30Hz` + Nội suy Render `60–144+ FPS`**: SimCore chạy `dt = 1/30f`; cadence 20Hz (`0.05s`) tích lũy bằng `AnimStepAccum` thuần số thực (`float`) trên SoA; vị trí render nội suy `PrevPos -> Pos` theo `renderAlpha`.
   - **Tính Tất Định (`Determinism`)**: Mọi random (giới tính lúc sinh, chọn phái, chọn đồ, crit, dodge, AI quái roam, sinh map) bắt buộc đi qua PRNG có seed (`MatchSeed` / deterministic hash `(seed, slot, tick)`), tuyệt đối không dùng `Random.Shared` trong `SimCore`.
   - **Giới hạn kích thước file**: Mỗi file `.cs` giữ `<= 500` dòng (tách bằng `partial class`).
   - **VFS Dual-Mode**: Mọi đường dẫn asset đọc qua `RwAssetVfs` (`assets/realm_pack/...`) để chạy khớp 100% cả chế độ Dev (`game_data/`) lẫn Release (`game_data.acpack`).
   - **Pixel Art sắc nét**: Mọi texture pixel art dùng `TextureFilterEnum.Nearest` và clamp UV tránh bleed texel.
3. **Quy tắc "100% Clone 1:1 & Thay Thế — Cấm Tự Bịa Số"**:
   - **BẮT BUỘC giữ nguyên 1:1** mọi hằng số tốc độ, thời gian, bước nhảy, khung hình và công thức từ `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
     - Tốc độ đi bộ: `80f px/s` (`DefaultBaseWalkSpeedPxPerSec`, `4 px/tick @ 20Hz` chuẩn `char.js`, chuẩn hóa vector chéo không cộng dồn 2 trục, không sprint `+80` khi đi bộ).
     - Tốc độ cưỡi thú: `80f + MountDef.SpeedBonus * 20f px/s` (`120..180 px/s`, `SpeedBonusPxPerLevel = 20f`).
     - Vật lý nhảy/hất tung `KnockZ`: `tickFrac = dt / 0.05f; KnockZ += dz * tickFrac; dz += 2f * tickFrac` (`TriggerKnockUp(false): dz=-4, z=-3`; `doubleJump: dz=-6, z=-5`).
     - Cadence animation: Nhân vật & Skill `20 FPS (0.05s)`, Thú cưỡi `0.15s/frame`, Pet `12 FPS`, Quái `10 FPS`, Nước `15 FPS (14-tick cycle)`.
     - Hộp va chạm `CollisionGrid.TrySlideMove`: `HalfWidth = 8f, HalfHeight = 6f`, `TileSize = 24 px`.
     - Công thức sát thương, buff, `ORDER_PAINT`, `enhance_light`, `eff_34`/`eff_36`/`eff_21`, `wpsplash` variant mapping, và `CameraController.TriggerShake`: sao chép **nguyên văn 1:1** từ source C# nguồn.
   - Không giữ logic di chuyển/animation/combat/map/quái cũ chạy song song làm "fallback lười" cho gameplay chính. Hệ thống mới phải là hệ thống chính thức chạy mặc định ngay khi bấm chơi (`New Conquest`, `Sandbox`, `Menu Showcase`, `SmokeTest`, `PerfQA`).
   - Luôn giữ `tests/AetherCrown.Tests` xanh ở cuối mỗi phase.
