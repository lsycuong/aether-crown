# 13 — Modular 2D Skeletal Rig (`120+ FPS`, `DragonBones` Curves, `Skeleton2D` & `AetherMasterPalette`)

> **Trạng thái**: `[Đã nâng cấp hoàn toàn sang KPAH-on-HSO Multi-Layer Actor Painter (GPU MultiMesh 0-Alloc + Unified Y-Sort); đã xóa toàn bộ logic/asset nhân vật Chibi/Skeleton2D cũ]`
> **Mục tiêu**: Toàn bộ **Dân (`VisualCitizenSlot`), Quân 5 phái Ngũ Hành (`UnitStore` có `ActorProfileData.Enabled != 0`), Sĩ Quan, Tướng, Thú cưỡi (Bộ/Bay/Rồng/Thần Thú), và 42 Pet/Linh Thú** được vẽ qua **Multi-Layer Actor Painter Renderer (`RealmActorPainter*` + `UnifiedYSortRenderer`)** sử dụng GPU `MultiMeshInstance2D` + `RealmSpriteAtlas` (`Texture2DArray`, `0-alloc`, `60–144+ FPS`) khớp từng pixel 1:1 theo `ORDER_PAINT`, kết hợp cùng `WorldProp` trong **1 tầng Unified Y-Sort (`BottomY`)** duy nhất. Hệ Modular Rig (`ProceduralBoneRigEvaluator` + `DragonBonesCurveBank`) chỉ còn phục vụ Công trình/Convoy/Khí tài/Thú/Boss/Titan không thuộc Actor Profile.

---

## 0. Multi-Layer Actor Painter & Unified Y-Sort GPU (Phase 06)

| File | Vai trò |
|---|---|
| `src/Rendering/Realm2D/RealmActorAtlasCache.cs` | Pre-resolve toàn bộ `int TexHandle` cho parts (`leg/body/head/hat`), skins/phi phong, weapons + `enhance_light`, `wpsplash`, mounts/rồng/thần thú/giày cưỡi `ch0/ch1`, 42 pets, `eff_34/eff_36/eff_21`, `die/eye/shadow` (O(1), 0-alloc). |
| `src/Rendering/Realm2D/RealmActorPainter.cs` + `.ActorEmitter.cs` + `.MountEmitter.cs` + `.PetEmitter.cs` | Pure-C# `0-alloc` emitter ghi vào `Span<RealmQuadEmit>`: khớp 1:1 `ORDER_PAINT` (`Normal` vs `Raised`), mirror `Direction.Right` (`dx = -off.Dx - sw`), 3 nhánh geometry áo choàng (`PartMeta`, `607x45` cánh, strip dọc `w<=40 && h>=200`), thú cưỡi thường (`DrawBodyBeforeMount`, `FlyBob`, `upFlyShift=-5`, giày `ch0/ch1`), Rồng (`BodySegmentCount` đốt + `HeadOctants`/`RearOctants` + `AltitudeOffsetY`), Thần Thú (`BottomParts -> Body -> TopParts`), `EnhanceLevel >= 9/10` Aura & Weapon Light (`+9` harmonic `weapon_light_hi`), `Attack` `wpsplash` 5 phái, `Dead` (`DieFile`+`EyeFile`), `JumpZ` tách bóng đổ mặt đất, và Pet thường + `EffectData` multi-part. |
| `src/Rendering/Realm2D/UnifiedYSortRenderer.cs` + `.Overlay.cs` | GPU `MultiMeshInstance2D` hợp nhất 1 bảng Y-Sort (`PackYSortKey`: `WorldProp < CitizenActor < UnitActor < CompanionPet`, sẵn khe `WorldMonster`/`WorldNpc` Phase 08) với `_shadowMesh`, `_teamRingMesh` (vòng chân phân biệt phe RTS không làm bết pixel art), `_mainMesh` (`realm_sprite_instanced.gdshader`), nội suy `PrevPos -> Pos` theo `renderAlpha`, Fog-of-War, HitFlash và nhãn `[Lv.X]` thưa 0-alloc. |
| `tests/AetherCrown.Tests/RealmPhase06ActorPainterTests.cs` | Kiểm chứng 1:1 `ORDER_PAINT` 4 hướng × Normal/Raised, mirror Right, 3 nhánh Skin, Ngựa/Phượng Hoàng/Rồng/Thần Thú, `JumpZ`, Aura `+10` + `EnhanceLight` + `wpsplash` + `Dead`, Pet thường & `EffectData`, Unified Y-Sort, và **0 bytes** heap alloc cho `2,000` nhân vật × `100` frame. |

---

## 1. Phạm vi File trên Đĩa

| File / Asset | Vai trò |
|---|---|
| `tools/open_source/` (`DragonBonesCSharp` MIT, `coa_tools`, `.venv` Pillow+numpy) | Công cụ open-source build-time (tuyệt đối chỉ dùng thư viện MIT/Apache-2.0/Zlib cho runtime). |
| `tools/asset_pipeline/palette_quantizer.py` + `quantize_helper.ps1` | Bộ **Palette Quantizer (`AetherMasterPalette` 32 màu cố định, tắt dithering, cắt alpha cứng `< 128 -> 0`, xóa pixel mồ côi)** tích hợp vào tất cả `slice_*.ps1`. |
| `tools/asset_pipeline/generate_*.ps1` | Toàn bộ pipeline gọi API **`gpt-image-2`** (thay `2.6-flare` / `2.5-flare`), tách lớp tĩnh/động công trình (cấm khói/cờ tĩnh dính nóc). |
| `game_data/assets/rig_parts/rig_animations_db.json` | File Keyframe Curve chuẩn **`DragonBones 5.5`** (`frameRate: 60`, `translateFrame` / `rotateFrame` / `scaleFrame` với `curve: [cx1, cy1, cx2, cy2]`). |
| `src/Rendering/Rig/DragonBonesCurveBank.cs` | Parser & Evaluator `0-alloc` cho `rig_animations_db.json` (Newton-Raphson Cubic Bezier + `tweenEasing`, fallback compiled defaults cho headless test). |
| `src/Rendering/Rig/RigEnumsAndStructs.cs` + `ProceduralBoneRigEvaluator*.cs` | Đánh giá đường cong `DragonBones` + Cross-Fade `0.14s` + Secondary Motion (`SecondaryLagX/Y`) cho Công trình/Xe/Convoy/Boss/Hive/BeastDragon/Titan/Naval (đã xóa hoàn toàn `EvaluateCharacter`). |
| `src/Rendering/Rig/RigRuntimeTracker.cs` | Theo dõi `CrossFade01`, `WheelAngleRad`, quán tính `LagX/Y`, `HurtTimer`, `ActionTimer`, và hàng đợi `RigDeathGhostSlot[64]` phát `DeathCollapse`. |
| `src/Rendering/RwMegaAtlas.ModularRig.cs` + `RwUnitBatchRenderer.ModularRig.cs` + `ColonyAndCitizenRenderer.Rig.cs` | Nạp PartAtlas phi-nhân-vật (`vehicle_parts`, `dynamic_fx`, `beast_dragon`, `titan`, `naval_sky`, `warforge`) và batch bằng `0-alloc` GPU `MultiMeshInstance2D`. |
| `src/SimCore/Colony/ColonySimulationSystem.Careers.cs` | Hệ `Potential[6]`, chọn nghề tự động ở `Age = 12`, `JobManualLock`, `JobXp` (`0.8x..2.0x`), trần thưởng `+35%` tốc độ & `+20%` sản lượng. |

---

## 2. Kiến Trúc `DragonBones` Curves, `Skeleton2D` & `7+` Trạng Thái

### 2.1 Chuẩn Hình Ảnh `gpt-image-2` + `AetherMasterPalette` (32 Màu)
1. **Phân tầng rõ nét**:
   - `tilesets/aether_world/biome_terrain_atlas.png` (`320x640`, Macro Swatch `80x80` seamless) & `living_resources_atlas.png` (`Full/Half/Depleted/Regrow`).
   - `settlements/settlement_atlas.png` (`384x384`), `empire_buildings_atlas.png` (`384x384`), `aether_crown/units/fortifications/`: tách phần tĩnh khỏi phần động (`BannerFlag`, `WindmillOrCrystal`, `ChimneySmoke`, `Scaffolding`, `DamageFire/Smoke`, `CollapseDebris`).
   - `rig_parts/` (`vehicle_parts_atlas`, `monster_parts_atlas`, `hive_parts_atlas`, `beast_dragon_parts_atlas`, `titan_parts_atlas`, `naval_sky_parts_atlas`, `vault_bosses_parts_atlas`, `dynamic_fx_atlas`) + unit sheets (`primal_t1`, `solarian`) + Session #12 Vault/Waygate/Codex (`tiles_vault_*.png`, `vault_traps_props_atlas.png`, `waygates_dioramas_atlas.png`, `codex_icons_atlas.png`) và `realm_pack/characters/` (100% KPAH characters/mounts/pets/weapons/skins/UI).
   - `ui/aether_crown/ui_mega_atlas.png` (`512x512`): sạch nét `9-Slice` 32 màu.

### 2.2 Diễn Hoạt `120+ FPS` (`DragonBones` + `Godot Skeleton2D`)
- **MultiMesh số đông (`DragonBonesCurveBank` + `ProceduralBoneRigEvaluator`, `0-alloc`)**:
  - `IdleBreathe`, `Walk`, `Run`, `AttackWorkFire` (**Anticipation -> Strike + Squash/Stretch -> Follow-Through**), `Hurt`, `Wounded (<30% HP)`, `DeathCollapse` (ngã trọng lực + nảy + văng vũ khí), `Dance`, `CarryGift`, `UnderConstruction`, `SkillTelegraph`, `Staggered`, `PhaseTransition`.
  - Quán tính thứ cấp (`CloakHair`, `TailSeg0..2` trễ pha `0.14` chu kỳ, `BannerFlag`) + bánh xe quay theo vận tốc thật (`WheelAngleRad`).
- **Thực thể đặc biệt (`HeroicSkeleton2DRenderer`)**:
  - Dùng `Polygon2D` lưới chia `4x4` gắn trọng số nhiều `Bone2D` (`BindWeightsChainX` cho cánh rồng & đuôi, `BindWeightsChainY` cho áo choàng tướng) + `AnimationTree` (`AnimationNodeStateMachine`, `XfadeTime = 0.14s`).

---

## 3. Hệ Tiềm Năng (`Potential[6]`) & Chọn Nghề Cân Bằng (`PHASE_24 §2.3`)
- Giữ nguyên hợp đồng `0-alloc`: `Pot0..Pot5` (`1..5★`), tốt nghiệp `Age = 12` (`DSP_56`), khóa nghề `JobManualLock`, trần cứng **`+35%` tốc độ** & **`+20%` sản lượng**.
