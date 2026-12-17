# PHASE 06 — Multi-Layer Actor Painter Renderer (ORDER_PAINT, Thú Cưỡi, Rồng, Thần Thú, Pet) & Unified Y-Sort GPU

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #6 (mới sạch)** sau khi Phase 05 đã PASS.

---

## Prompt Gửi Cho Agent (Session #6)

Bạn là kỹ sư đồ họa GPU MultiMesh thực hiện **Phase 06/10**: thay thế hoàn toàn hệ thống vẽ Modular Rig cũ (`ProceduralBoneRigEvaluator`, `HeroicSkeleton2DRenderer`, `ColonyAndCitizenRenderer.Rig`, `RwUnitBatchRenderer.ModularRig`) bằng **Multi-Layer Actor Painter Renderer** sử dụng GPU `MultiMeshInstance2D` + `RealmSpriteAtlas` (`Texture2DArray`, `0-alloc`, `60–144+ FPS`) với **độ chính xác từng pixel 1:1** theo `CharacterRig.cs`, `MountSystem.cs`, và `PetFollower.cs`, gộp chung trong **1 tầng Unified Y-Sort (`BottomY`)** cùng World Props (và sẵn khe cho Monsters/NPCs ở Phase 08).

> **Quy tắc đặt tên sạch**: Không dùng từ `kpah` hay `hso` trong bất kỳ file, folder, namespace, class, struct, hàm, hay shader mới nào (`src/Rendering/Realm2D/`, `UnifiedYSortRenderer*`, `RealmPhase06ActorPainterTests.cs`).

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\01_BOOT_LOOP_RENDER_AND_PERF.md` và `13_MODULAR_RIG_ANIMATION.md`.
3. Đọc nguồn tham chiếu (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\Character\CharacterRig.cs` (đọc ĐỦ 514 dòng — từng pixel offset, `ORDER_PAINT` Normal vs Raised, quy tắc `Coat` không defer sau `Mount`, `Direction.Right` mirror `CharPartInfo.paint`, `Weapon` + `EnhanceLight` + `wpsplash`, `EnhanceLevel >= 9` Foot Aura, `Dead` + `Eye`)
   - `Core\Companion\MountSystem.cs` (đoạn `ComputeRiderOffsets`, `DrawBodyBeforeMount`, `ch0`/`ch1` riding boots, `Dragon` multi-segment + octants, `ThanThu` bottomParts/topParts)
   - `Core\Companion\PetFollower.cs` (phần render `BuildRenderCommand` cho cả pet thường lẫn `EffectData` multi-part)
   - `Godot\KpahCharacterNode2D.cs` & `Godot\KpahPetNode2D.cs`
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\Rendering\Realm2D\RealmSpriteAtlas.cs`
   - `src\Rendering\Realm2D\WorldPropAndEffectBatcher.cs` & `shaders\realm_sprite_instanced.gdshader`
   - `src\Rendering\ColonyAndCitizenRenderer.cs` & `src\Rendering\Batch\RwUnitBatchRenderer*.cs`
   - `src\SimCore\Actors\ActorProfileStore.cs` & `ActorMotionStore.cs`
   - `src\GameBootstrap.cs`

### 2. Nhiệm vụ chi tiết (1:1 Painter Order + 0-Alloc GPU Batching)

#### A. Unified Y-Sort GPU Pipeline (`src/Rendering/Realm2D/UnifiedYSortRenderer.cs`)
Thay vì vẽ riêng lẻ `WorldPropBatchRenderer`, `ColonyAndCitizenRenderer`, `RwUnitBatchRenderer` (khiến nhân vật vẽ đè lên mái nhà hoặc cây che sai thứ tự!), xây dựng **1 Unified Y-Sort MultiMesh Renderer (`UnifiedYSortRenderer`)**:
1. **Cấu trúc Sort Key `0-alloc`**:
   - Mỗi thực thể nhìn thấy trong camera viewport (`viewRect.Grow(160f)`) đăng ký vào mảng phẳng `_sortKeys[MaxEntities]` (chứa `float SortY` + `int EntityRef` gồm `(Kind, SlotIndex)` — chỉ sort **1 lần cho mỗi thực thể**, KHÔNG sort từng mảnh quần áo!).
   - Các nhóm tham gia cùng 1 bảng Y-Sort:
     - `WorldProp` (`SortY = (tileY + 1) * 24`)
     - `ColonyBuilding` (`SortY = bottomY`)
     - `CitizenActor` (`SortY = interpY`)
     - `UnitActor` (`SortY = interpY`, gồm cả Tướng & Sĩ Quan)
     - `CompanionPet` (`SortY = interpPetY`)
     - *(Phase 08 sẽ cắm `WorldMonster` & `WorldNpc` vào đúng mảng này!)*
   - Sort bằng `Array.Sort(_sortYBuf, _sortRefBuf, 0, count)` (**0-alloc**).
   - Sau khi có thứ tự `SortY` tăng dần, duyệt 1 lượt xuất toàn bộ quad sprite theo đúng **layer order nội bộ** của từng thực thể vào 1 `MultiMeshInstance2D` chính (`_mainLayerMesh`, `Stride = 16`, dùng `shaders/realm_sprite_instanced.gdshader` đọc `RealmSpriteAtlas` `Texture2DArray`) + 1 `MultiMeshInstance2D` riêng cho **Bóng đổ (`_shadowMesh`, ZIndex nằm dưới `_mainLayerMesh`)**!
   - Bảo đảm **nội suy `PrevPos -> Pos` theo `renderAlpha`** cho toàn bộ nhân vật, thú cưỡi, pet (mượt `60–144+ FPS` trên SimCore `30Hz`), và cộng dịch trục đứng **`+ motion.JumpZ`** cho thân/mũ/vũ khí/thú cưỡi trong khi bóng đổ giữ nguyên tại `(interpX, interpY - 1)`.

#### B. Emitter Chính Xác 1:1 `CharacterRig` (`UnifiedYSortRenderer.ActorEmitter.cs`)
Port **100% không lược bỏ bất kỳ công thức pixel nào** từ `CharacterRig.cs` sang phương thức `EmitActor(ref ActorProfileData actor, ref ActorMotionState motion, float x, float y)` (`0-alloc`, ghi thẳng vào buffer MultiMesh):
1. **Trạng thái `Dead`**:
   - Vẽ bóng đổ `(x, y - 1, 8, 4)` + sprite `cfg.DieFile` (`0,0,15,25` tại `x - 10, y - 27`) + `cfg.EyeFile` (`0,0,7,6` tại `x - 4, y - 19`).
2. **Foot Enhance Aura (`actor.EnhanceLevel >= 9`, `CharacterRig.cs:470-506`)**:
   - `yOff = isMounted ? -3f : 0f`.
   - Khi `EnhanceLevel >= 10`: vẽ vòng phép `skills/effects/eff_34.png` (`24x15`, 2 frame `ringFrame = (AuraFrameIndex / 2) % 2`, tại `x - 12, y - 7 + yOff`).
   - Khi `EnhanceLevel >= 9`: vẽ `effPhap` — `PhapSu` dùng `skills/effects/eff_36.png` (`25x16`, 5 frame `AuraFrameIndex % 5`), các phái vật lý dùng `skills/effects/eff_21.png` (`25x15`, 5 frame `AuraFrameIndex % 5`), căn giữa `(x - w/2, y - h/2 + yOff)`.
3. **Thứ tự `ORDER_PAINT` Chính Xác**:
   - `bool useNormalOrder = dir != Up && charFrame < 4;`
   - `int[] order = useNormalOrder ? cfg.OrderPaint.Normal[dir] : cfg.OrderPaint.Raised[dir];`
   - Duyệt từng `slotId` trong `order`:
     - **`Leg`**: bỏ qua khi đang cưỡi thú (`isMounted`).
     - **`Coat` (Skin/Áo choàng — `CharacterRig.cs:266-340`)**: giữ đủ **cả 3 nhánh hình học** của `AppendSkinCommands`: (1) `CharPartData` qua `PartMetaFile`, (2) **sheet cánh/phi phong `607x45`** (`dir 0->(180,30)`, `1->(303,30)`, `2->(0,60)`, `3->(427,60)` tại `y - 40`), (3) **strip dọc `w <= 40 && h >= 200`** (8 frame, VD `ph_bo_xuong` `33x288`), và fallback `<= 45x45`. Tôn trọng đúng vị trí của `Coat` trong `ORDER_PAINT` (hướng `Down/Left/Right` nằm sau thân & sau cánh Phượng Hoàng; hướng `Up` trùm qua lưng người cưỡi!).
     - **`Body` + `Mount` (Thú cưỡi thường / Rồng / Thần Thú — `MountSystem.cs:133-336`)**:
       - Khi cưỡi thú thường (`MountKind == 1`): tính đúng `MountRiderOffsets` (`dxh/dyh/dyb/dxs`, `frameX/frameW`, `dxr/dyr`, `FlyBobBody`, `FlyBobWeapon`, `upFlyShift = -5` khi hướng `Up` & `IsFlying`), `drawBodyBeforeMount = dir < 2 && !IsFlying`, `shadowY = y - (IsFlying ? -6f : 3f)`, vẽ bóng thú + sprite thú (HCENTER|BOTTOM tại `x + dxh, y + dyh`) + giày cưỡi `ch0`/`ch1` khi `dir > 1 && !IsFlying` (`bootAnchorAdjustX = Left ? 2f : -1f`, `y - 10f + dyr - 4f`).
       - Khi cưỡi **Rồng (`MountKind == 2`, `DragonDef`)**: vẽ đủ chuỗi `BodySegmentCount` đốt thân uốn lượn + đầu/đuôi theo `HeadOctants`/`RearOctants` + `AltitudeOffsetY` + `ShadowFile`.
       - Khi cưỡi **Thần Thú (`MountKind == 3`, `ThanThuDef`)**: vẽ đúng `BottomParts` -> Rider Body -> `TopParts` theo `IndexAction[facingUp?1:0][action]`, mirror chính xác `dx = facingRight ? -pf.Dx - sw : pf.Dx`, `flipX = pf.Flip == 1 ? !facingRight : facingRight`!
     - **`Head` & `Hat`**: vẽ theo đúng quy tắc mirror `Direction.Right` (`flipX = dir > 2`, `dIdx = flipX ? Left : dir`, `dx = flipX ? -off.Dx - sw : off.Dx`, `dy = off.Dy`).
     - **`Weapon` + Enhance Glow + `wpsplash` (`CharacterRig.cs:342-468`)**:
       - Ngoài trạng thái `Attack`: `wf = WeaponFrame == 1 ? 1 : 0`, `fixY = (dir == Left && wf == 1) ? m.FixY : 0`, vẽ vũ khí tại `(X + m.Dx + grip.Dx + mx, Y + m.Dy + grip.Dy + fixY + my)`.
       - **Enhance Glow khi `EnhanceLevel > 1`**: cắt từ `enhance_light.png` (`7x112`, 4 tier × 4 frame × 7px: `+2..+4 -> 0`, `+5..+7 -> 1`, `+8..+10 -> 2`, `+11..+15 -> 3`), `onFootY = isMounted ? 0f : 9f`, `ly = 5f + Y + onFootY + grip.Dy + anchor.Dy + my`; và khi `EnhanceLevel >= 9` vẽ thêm `weapon_light_hi` tại `(lx + 3, ly - 4)` lệch pha `(LightFrameIndex + 2) % len`!
       - Trong trạng thái `Attack`: ánh xạ biến thể splash 1:1 (`DauSi/CungThu -> 0`; `PhapSu -> req==2 ? 2 : 0`; `KiemKhach/ChienBinh -> req==2 ? 1 : req`) và vẽ frame `WeaponFrame` tại `(X + sf.Dx + mx, Y + sf.Dy + my)`!
4. **Dấu hiệu Phe RTS (Team Indicator) Không Phá Pixel Art**:
   - Không nhuộm xanh/đỏ bết cả người nhân vật! Giữ nguyên 100% màu sắc gốc sắc nét của trang phục/thú cưỡi, và phân biệt phe RTS bằng vòng chân mảnh / huy hiệu nhỏ dưới chân (vẽ trong `_overlayBarMeshNode`) + màu viền thanh HP / nhãn tên + cấp độ (`[Lv.24]`).

#### C. Emitter 42 Pet / Linh Thú (`UnifiedYSortRenderer.PetEmitter.cs`)
Port 100% `PetFollower` rendering:
- Vẽ bóng pet (`PetsConfig.ShadowFile`) trên mặt đất.
- Hỗ trợ cả pet spritesheet thường (`FrameWidth x FrameHeight`, `FlipOnLeft`) lẫn pet có `EffectData` (`SmallImages` + `Frames` multi-part), cộng `BaseOffsetY + PetBobOffsetY`!

#### D. Thay Thế / Chuyển Hướng Renderer Cũ Trong `GameBootstrap.cs`
- Cắm `UnifiedYSortRenderer` vào `GameBootstrap._Ready()` và `_Process()` thay cho luồng vẽ Rig cũ của `ColonyAndCitizenRenderer.Rig` & `RwUnitBatchRenderer.ModularRig` (tắt `HeroicSkeleton2DRenderer` cho nhân vật/dân/lính/tướng, giữ `_overlayBarMeshNode` & `SelectionOverlayNode` cho hộp chọn chuột, thanh HP, vòng chọn, waypoint, ghost đặt nhà).
- Giữ cơ chế `FilterByFog` (ẩn nhân vật địch ở vùng chưa `StateVisible`), `HitFlash` (chớp trắng khi trúng đòn), và tự co giãn dung lượng `MultiMesh` động.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/RealmPhase06ActorPainterTests.cs`:
   - Tách pure-C# emitter logic (ghi vào `Span<RealmQuadEmit>`) để unit-test trực tiếp không cần GPU:
     - Kiểm tra `ORDER_PAINT` cho cả 4 hướng (`Down/Up/Left/Right`) × `charFrame = 0` (`Normal`) vs `charFrame = 4` (`Raised`): xác minh thứ tự layer `Coat`/`Body`/`Mount`/`Head`/`Hat`/`Weapon` khớp **100% với `CharacterRig.cs` gốc**.
     - Kiểm tra trường hợp cưỡi Ngựa, cưỡi Phượng Hoàng (`IsFlying`), cưỡi Rồng (`DragonDef`), cưỡi Thần Thú (`ThanThuDef`), `EnhanceLevel = 10` (Aura + EnhanceLight), `AnimState = Attack` (splash), `AnimState = Dead` (`DieFile` + `EyeFile`), và Pet thường + Pet `EffectData`.
     - Kiểm tra **0-alloc**: emit 2,000 nhân vật đầy đủ đồ + thú cưỡi + pet trong 100 frame liên tiếp tiêu tốn **0 bytes** heap allocation.
2. Chạy build & test:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/13_MODULAR_RIG_ANIMATION.md`, `01_BOOT_LOOP_RENDER_AND_PERF.md`, và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #6
Báo cáo: số quad/nhân vật trung bình (đi bộ vs cưỡi thú + aura + pet), xác nhận khớp 100% `ORDER_PAINT` & mirror Right, kết quả 0-alloc & `ALL TESTS PASSED`.
