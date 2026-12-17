# 04 — Unit Registry, `.ini` Engine, `LogicBoolean` & Kinematics

> **Trạng thái**: `[Hoàn chỉnh — đã đối chiếu 1:1 với code thực tế trên đĩa]`

## Phạm vi file trên đĩa thuộc tài liệu này
- **Solarian Cleanroom Roster (`31` `.ini`)**: `game_data/assets/aether_crown/units/primal_t1/*` (`6` unit Era I), `solarian/t2..t4/*` (`11` unit cơ động/công thành), `solarian/buildings/*` (`6` nhà), `fortifications/*` (`8` tường/cổng/tháp/hào dầu). Toàn bộ `VanillaUnitCatalog*.cs` & `game_data/assets/units/*` cũ đã bị xóa sạch khỏi luồng build chính.
- **Parser `.ini` & Macro**: `src/Units/RwIniDocument.cs`, `src/Units/RwIniDocument.Macros.cs`
- **Schema `RwUnitDef`**: `src/Units/RwUnitDef.cs`, `RwUnitDef.Aether.cs` (`ArmorClass`, `DamageType`, `TacticalTagMask`, `ComputeTacticalTags`, `BuildAetherCombatCaches`), `RwUnitDef.Actions.cs`, `RwUnitDef.Animations.cs`, `RwUnitDef.Combat.cs`, `RwUnitDef.Effects.cs`, `RwUnitDef.Extras.cs`, `RwUnitDef.Kinematics.cs`
- **Registry**: `src/Units/RwUnitRegistry.cs`, `RwUnitRegistry.Kinematics.cs`
- **Logic & Memory**: `src/Units/Logic/LogicBoolean.cs`, `LogicBoolean.LexerParser.cs`, `LogicBoolean.Builtins.cs`, `VariableScope.cs`
- **Kinematics Runtime**: `src/SimCore/Kinematics/UnitKinematicsState.cs`, `UnitKinematicsSolver.cs` (`<= 500` dòng, pre-bound delegate 0-alloc)
- **Tích hợp Runtime liên quan** (chi tiết xem [01](01_BOOT_LOOP_RENDER_AND_PERF.md), [05](05_ECONOMY_BUILDING_AND_TRANSPORTS.md)): `src/Rendering/RwMegaAtlas.Kinematics.cs`, `src/Rendering/Batch/RwUnitBatchRenderer.Kinematics.cs` & `ParallelSync.cs` (`5-Gen + FlipX` & `FactionPaletteLUT` + `Y-Sort`), `src/SimCore/Economy/EconomyAndBuildSystem.{Actions,ActionEffects,Eval,CustomRuntime,MemoryAndBuffs}.cs`

## Điểm tham chiếu
- `game_data/assets/aether_crown/units/**/*.ini`: 31 definition sạch IP cho Era I Primal + Solarian Freeholds `T2–T4` + Fortifications.
- `game_data/assets/void_leviathans/`, `game_data/assets/localization/ac_*.json`.

---

## 1. Tổng quan Luồng Load Unit

1. **Nạp ngôn ngữ & Roster Solarian Cleanroom (`RwUnitRegistry.LoadAll`)**: Gọi `Strings.Load(_vfs)` đọc `assets/localization/ac_*.json`. Mặc định `includeHardcodedVanilla: false`, bỏ qua hoàn toàn catalog xe tăng/máy bay cũ và nạp trực tiếp 31 `.ini` dưới `assets/aether_crown/units/**/*.ini` (cùng tùy chọn `includeVoidLeviathans` từ `assets/void_leviathans/**/*.ini`). Hệ thống mod rời cũ (`mods/`) đã bị loại bỏ.
2. **Nạp `.ini` (`TryRegisterUnit`)**:
   - Đọc `assets/aether_crown/units/**/*.ini` (và `assets/void_leviathans/**/*.ini` nếu bật `includeVoidLeviathans`).
   - Kiểm tra `IsOwnDontLoad(_vfs, vfsPath)` trước tiên (`dont_load: true` **không kế thừa** sang unit con dùng `copyFrom`).
   - Nạp cây `.ini` qua `RwIniDocument.Load` -> tạo `RwUnitDef.FromIniDocument` -> áp `ApplyLocalization` -> `BuildAetherCombatCaches` (`ComputeTacticalTags`, `ValueScore`).
   - `RegisterOrOverrideDef` hỗ trợ `overrideAndReplace`, kiểm `MissingImages` và `LegacyPurgedImages`, gọi `RwUnitDefCacheBuilder.BuildDerivedCombatCaches(def)`.
4. **Hậu xử lý & Liên kết (`MergeBuiltFromLinks`)**: Gom mọi `builtFrom_*_name` trên unit con, sort theo `builtFrom_*_pos` và chèn vào `CanBuildUnits` của factory/builder (`bld_command_citadel`, `bld_barracks`, `bld_foundry`, `bld_aether_sanctum`, `bld_shipyard`, `t1_gatherer`). Sau đó `RwMegaAtlas.BuildFromRegistry` pack sprite sheet `5-Gen + FlipX` (`20` frame = `5 hướng N/NE/E/SE/S × 4 cột`), body/turret, kinematics và strategic icon procedural (`12x12` / noise `64x64`).

---

## 2. Bản đồ File -> Lớp / Hàm trọng tâm

| File | Lớp / Hàm trọng tâm | Vai trò thực tế |
|---|---|---|
| `RwUnitDef.Aether.cs` | `ArmorClass`, `DamageType`, `TacticalTagMask`, `ComputeTacticalTags`, `BuildAetherCombatCaches` | Parse `eraTier`, `faction`, `armorClass`, `damageType`, `shieldWall`, `aegisLoadSharing`, `isSmartGate`, `isPalisade`, `cleave*`, `teamColoringMode`, `directional8`/`dirActionCols` |
| `RwIniDocument.cs`, `.Macros.cs` | `Load`, `ParseRaw`, `ResolveIniReference`, `ResolveIntraSectionCopies`, `EvaluateTemplates` | Nạp `.ini` đệ quy (`copyFrom`, `ROOT:` ưu tiên `assets/aether_crown/units/`), `@define`/`@global`, `@copyFromSection`, `${...}`, bỏ `# comment` nhưng giữ hex `#RRGGBB` |
| `RwUnitDef.cs` | `FromIniDocument`, `CoreDef`, `GraphicsDef`, `MovementDef`, `ParseBuildSpeed` | Parse `[core]`, `[graphics]`, `[movement]`, legacy `[core] action_<n>_*`, quy đổi `Xs` vs rate/frame |
| `RwUnitDef.Actions.cs` | `ResourceBundle`, `AttachmentDef`, `ActionDef` | Parse price/addResources, `unsetFlag`/`setFlag`, `[attachment_*]`, `[action_*]`/`[hiddenAction_*]` |
| `RwUnitDef.Animations.cs` | `AnimationDef`, `AnimationTrackDef`, `AnimationKeyframe` | Parse `[animation_*]` (`blendIn/Out`, `pingPong`, `onActions`, `leg1-4_0.5s`, `arm1_...`, `effect_...`) |
| `RwUnitDef.Combat.cs` | `AttackDef`, `AiDef`, `TurretDef`, `ProjectileDef`, `RwUnitDefCacheBuilder` | Parse hỏa lực + build bitmask `UnitCombatCacheFlags` & pre-parse color/SFX/beam cho hot loop |
| `RwUnitDef.Effects.cs`, `.Extras.cs` | `EffectDef`, `ActionEventType`, `CanBuildDef`, `ResourceDef` | Parse `[effect_*]` (`life`, `scaleFrom/To`, `physics`), 19 sự kiện `ActionEventType`, `[resource_*]`/`[global_resource_*]` |
| `RwUnitDef.Kinematics.cs` | `GraphicsAnimationDef`, `LimbDef`, `LegDef`, `ArmDef`, `DecalDef` | Parse sprite anim frames, thông số IK/giữ nhịp chân `[leg_*]` / tay `[arm_*]`, `[decal_*]` 6 layer |
| `RwUnitRegistry.cs`, `.Kinematics.cs` | `LoadAll`, `RegisterOrOverrideDef`, `ApplyLocalization`, `GetUnitById`, `RegisterDynamicDef`, `ResolveKinematicsImages` | Quản lý toàn bộ unit ID `O(1)`, localization, global resources, kiểm ảnh cho sprite & kinematics |
| `LogicBoolean.cs`, `.LexerParser.cs`, `.Builtins.cs` | `TryParse`, `Tokenize`, `Evaluate`, `EvaluateNumber`, `EvaluateString`, `EvaluateUnit`, `LogicEvalContext` | Lexer + parser đệ quy thành AST không cấp phát khi eval; chuỗi `self.attachment(slot=...).hasFlag(...)` |
| `VariableScope.cs` | `MemoryVarType`, `MemoryValue`, `UnitMemoryStore` | Lưu/ép kiểu `number`/`boolean`/`string`/`unit` cho `defineUnitMemory`/`setUnitMemory`/`readUnitMemory` |
| `UnitKinematicsState.cs`, `UnitKinematicsSolver.cs` | `LimbRuntimeState`, `UnitKinematicsRuntime`, `SpriteAnimationEval.Evaluate`, `UnitKinematicsSolver.Step` | Solver thưa bước chân nhện/mech (`HoldDisMin/Max`, `HardLimit`), keyframe `[animation_*]`, anim frame sprite |

---

## 3. Cơ chế chi tiết

### A. Solarian Cleanroom Roster (`T1–T4`), `5-Gen + FlipX`, `FactionPaletteLUT` & `ComputeTacticalTags`
- **Cấu trúc Roster `31` Unit (`assets/aether_crown/units/`)**:
  - `primal_t1/` (`6`): `t1_gatherer`, `t1_spear`, `t1_slinger`, `t1_scout`, `t1_shaman`, `t1_raft`.
  - `solarian/t2/` (`5`): `hum_knight`, `hum_arbalest`, `hum_lancer`, `hum_catapult`, `hum_frigate`.
  - `solarian/t3/` (`4`): `hum_cleric`, `hum_steamwagon`, `hum_mortar`, `hum_skyclipper`.
  - `solarian/t4/` (`2`): `hum_paladin_mech`, `hum_solaris` (`experimental: true`, Sky-Galleon carrier + twin beam/SkyPiercer).
  - `solarian/buildings/` (`6`): `bld_command_citadel`, `bld_barracks` (`T2`), `bld_shipyard` (`T2`), `bld_foundry` (`T4`), `bld_aether_sanctum` (`T4`), `bld_extractor`.
  - `fortifications/` (`8`): `bld_palisade`, `bld_bastion_wall`, `bld_aegis_wall`, `bld_smart_gate`, `bld_watchtower`, `bld_sky_spear`, `bld_inferno_tower`, `bld_oil_trench`.
- **Balance Anchor**: `hum_solaris` có `EHP/100 ValueScore <= t1_spear` để chống power-creep tuyệt đối ở T4. Mọi unit có `ComputeTacticalTags` tính bitmask `TacticalTagMask` (`Frontline`, `Skirmisher`, `AntiShield`, `Siege`, `AntiAir`, `Support`, `Transport`, `MythicCap`, `Wall`, `Fortification`).
- **8 Hướng `5-Gen + FlipX` & `FactionPaletteLUT` (`mode == 5`)**: `17` unit cơ động dùng sprite strip ngang `20` ô (`directional8: true`, `dirActionCols: 4`): 5 hàng góc gốc (`0=N, 1=NE, 2=E, 3=SE, 4=S`) lật `FlipX` cho `NW/W/SW`. `RwUnitBatchRenderer.ParallelSync` chọn góc 8 hướng, chọn cột anim (Idle/Move/Attack), đặt dấu `FlipX`, gửi `teamColoringMode = factionLut` cho shader `FactionPaletteLUT` và sắp `Y-Sort`.
- **Bẫy mất field mặc định khi viết `.ini`**:
  - Dùng `experimental: true` (KHÔNG phải `isExperimental: true`), `interceptProjectiles_withTags: nuke` (có gạch dưới).
  - `generation_resources: credits=12` fallback sang `GenerationCredits` nếu thiếu `generation_credits`; `IsBuilding: true` mặc định `Footprint = (-1,-1,1,1)`; `[action_*]` tức thì cần `buildSpeed: 0s`.

### B. `RwIniDocument` & Hệ thống Macro `.ini`
Thứ tự thực thi trong `RwIniDocument.Load`:
1. **`[core] copyFrom` (Kế thừa giữa nhiều file)**: Nạp đệ quy parent qua `visitedStack` chống vòng lặp; hỗ trợ `ROOT:` (tìm ở `modRootPrefix` rồi fallback `assets/aether_crown/units/`) và đường dẫn tương đối. Nếu section con có `@copyFrom_skipThisSection: true`, toàn bộ section trùng tên ở parent bị bỏ qua.
2. **Đè dữ liệu file con**: Đọc `rawDoc.Defines` và `rawDoc.Sections` đè lên parent.
3. **`ResolveIntraSectionCopies` (Tối đa 4 pass)**:
   - `@copyFromSection: secA, secB`: chép key chưa có ở section đích, **giữ cả key `@define:*`** cục bộ section (dùng cho `modularSpider`'s `action_selectSlot2..6`).
   - Section-level `copyFrom: x`: với `[turret_arc2] copyFrom: arc1`, tự suy prefix `turret_arc1` nếu `arc1` chưa tồn tại nguyên tên.
4. **`EvaluateTemplates` (Tối đa 3 pass)**: Thay `${...}` hỗ trợ:
   - Scope ưu tiên trong `TryResolveSymbol`: `@define:<var>` trong section hiện tại -> `doc.Defines` (`@global` / `@define`) -> `section.key` (chính section đó) -> `<tenSection>.key` -> key local.
   - Biểu thức số học `+ - * / ()` cho trường hợp như `${ projectile_nukeProjectile.areaRadius - 30 } / 50`.
5. **Quy tắc riêng của parser**:
   - `StripInlineComment` cắt `#` chỉ khi đứng sau khoảng trắng và **không** phải mã màu hex 6/8 ký tự `#RRGGBB` / `#AARRGGBB`. Hỗ trợ chuỗi nhiều dòng `"""..."""`.
   - `IsOwnDontLoad` quét text thô của chính file đang mở; nhờ vậy `template` / `baseSlot.ini` có `dont_load: true` bị bỏ qua nhưng unit con `copyFrom` từ nó vẫn load bình thường.

### C. `LogicBoolean`, `VariableScope`, `global_resource_*` & `ResourceBundle`
- **Cú pháp `LogicBoolean`**: `Tokenize` + recursive-descent parser (`ParseOr -> ParseAnd -> ParseCompare -> ParseAddSub -> ParseMulDiv -> ParseUnary -> ParsePrimary`) biên dịch 1 lần ra cây node bất biến (`ChainNode`, `CompareNode`, `ArithNode`, `SelectNode`, ...).
  - Hỗ trợ `select(cond, a, b)`, chuỗi truy cập `self.readUnitMemory(name='buddy', type='unit').hp`, `self.attachment(slot="unitSlot1").hasFlag(id=1)`, `self.memory.<var>`, `self.globalResource.*`, `self.resource.*`, `parent.*`, `game.*`.
  - Hỗ trợ 4 kiểu kết quả trên AST: `Evaluate` (`bool`), `EvaluateNumber` (`double`), `EvaluateString` (`string`), `EvaluateUnit` (`(Slot, Gen)`).
- **`VariableScope` (`VariableScope.cs`)**: Unit có `defineUnitMemory: number counter, boolean armed, unit buddy` được giữ schema & giá trị trong `UnitMemoryStore` (gắn trong `CustomUnitRuntime` ở `EconomyAndBuildSystem`). Có ép kiểu ngầm an toàn (`AsBool`, `AsNumber`, `AsString`), mặc định theo `MemoryVarType` nếu chưa set.
- **`[global_resource_*]` vs `[resource_*]`**: Parser phân biệt `isGlobal: true/false`; `RwUnitRegistry` gom các resource global vào `GlobalResources`. Khi chạy ở `EconomyAndBuildSystem`, global resource ghi/đọc trên `TeamState.GlobalResources` (cả đội dùng chung), còn local resource lưu riêng từng unit slot.
- **`ResourceBundle`**: Hỗ trợ `credits`, `energy`, `hp`, `shield`, `ammo`, `setFlag`/`unsetFlag`/`hasFlag`/`hasMissingFlag` (dải bit `1-10`) và custom resource bất kỳ. Luôn nhớ áp `UnsetFlags` **trước** `SetFlags` để pattern `unsetFlag=1-10, setFlag=2` hoạt động đúng.

### D. `UnitKinematicsSolver` & Pipeline Render Động Học
- **Chọn animation (`StepAnimations`)**: Ưu tiên theo thứ tự `onActionsQueuedUnitPlayAt` (đồng bộ theo tiến độ hàng đợi sản xuất của nhà máy) -> `underconstruction` -> `attack` -> `moving` (`speedSq > 4f`) -> `idle`/`created`. Cộng dồn `AnimOffsetX/Y/Dir/Height`, `AnimAlpha` lên từng `Leg`/`Arm` hoặc `BodyScale`/`BodyFrameOverride` lên thân.
- **Thuật toán bước chân `[leg_*]` / `[arm_*]` (`StepLimbArray` — 1:1 `custom.b.h`)**:
  - `ArmDef` mặc định `LockMovement = true` (đi theo thân + keyframe `arm1_*`); `LegDef` mặc định `LockMovement = false`.
  - Khi `!LockMovement`, tọa độ chân `RelX/RelY` trừ đi `bodyDx/bodyDy` để **ghim bàn chân xuống mặt đất**.
  - Điểm đích dự đoán: `lead = idealRotated + vel * 0.22f * EstimatingPositionMultiplier`. Nếu vượt `HardLimit`, kéo cứng chân vào vòng tròn `HardLimit` và ép `Stepping = true`.
  - Chỉ cho phép nhấc chân mới khi số chân đang bước `< HoldDisMinMaxMovingLegs`, thỏa `HoldMoveOnlyIfFurthest`, và khoảng cách vượt `HoldDisMin` (hoặc `HoldDisMax` nếu `HoldDisMinCheckNeighbours` thấy chân khác đang bước, có xét `FavourOppositeSideNeighbours`) hoặc góc lệch `> ResetAngle`.
  - Trong lúc bước: đếm `MoveWarmUpTicks`, nhấc cao `LiftingHeightOffset` theo `HeightSpeed`, bước theo `MoveSpeed`, xoay chân theo `RotateSpeed` về hướng thân (`LockLegRotationWithMainTurret` dùng góc turret chính).
- **Render batch**: `RwMegaAtlas.Kinematics.cs` pack sẵn vào Mega-Atlas (tách 5 layer decal `Shadow/BeforeBody/AfterBody/OnTop/BeforeUI`, bỏ `Inactive`) + `StrategicIconKind` + `CloudNoiseTexture`; `RwUnitBatchRenderer.Kinematics.cs` vẽ bằng 5 `MultiMeshInstance2D` (`_underMesh`, `_limbUnderMesh`, `_overMesh`, `_topDecalMesh`, `_iconMesh`).

---

## 4. Hợp đồng Hiệu năng & Các Bẫy (`Gotchas`)

1. **Tra cứu `O(1)` & mảng `_fastById[2048]`**:
   - `RwUnitRegistry.GetUnitById(typeId)` đọc thẳng mảng `_fastById` thay vì tra `Dictionary` trong vòng lặp `SimWorld.Step` và `SyncFromSim`.
   - **Bẫy**: Nếu tạo `RwUnitDef` động trong unit test hoặc mod loader, **bắt buộc** gọi `reg.RegisterDynamicDef(def)` (không tự `UnitsById.Add`), để cập nhật `_fastById`, `GlobalResources` và cache combat.
2. **Pre-compute string/color ngoài hot loop (`RwUnitDefCacheBuilder`)**:
   - Mọi kiểm tra tên kiểu `sub`, `lightning`, `laserDefence`, `NukeLaucher`, `torpedo`, `CUSTOM:` trên `ShootFlame`/`ExplodeEffect`, `Path.GetFileNameWithoutExtension(ShootSound)`, parse hex `Color`, projectile chính của turret đều được bake **1 lần lúc load** vào `AttackDef.CachedFlags` (`UnitCombatCacheFlags`), `TurretDef.Cached*` và `ProjectileDef.Cached*`. Cấm gọi string operations trên `RwUnitDef` trong `CombatSystem.Step`.
3. **Sparse `UnitKinematicsSolver` giữ nguyên ngân sách 50K unit `< 16.6ms`**:
   - `_activeSlots` chỉ chứa unit có `Legs.Count > 0 || Arms.Count > 0 || Animations.Count > 0`. Khi trận toàn tank/thuyền (`TrackedCount == 0`), `UnitKinematicsSolver.Step` thoát `O(1)` ngay dòng đầu; khi `TrackedCount > 128` tự đẩy vào `Parallel.For`. Chú ý kiểm tra `Gen` + swap-remove để không rò slot khi Spider chết.
4. **Zero-Alloc `LogicBoolean`**:
   - Biểu thức đã thành cây AST từ lúc parse `.ini`. Trong runtime, dùng `RwActionEvaluator.EvaluateAutoTriggers(def, ctx, dst)` với buffer `dst` dùng lại thay vì overload tạo `new List<ActionDef>()`. Tránh gọi `LogicBoolean.TryParse` mỗi frame cho `DecalDef.IsVisibleRaw` bên ngoài UI/cache.
5. **Bẫy parse `.ini` bản gốc hay gặp**:
   - **`buildSpeed` (RW `ab.d(isRate=true)`)**: Số trơn như `0.001` là tốc độ tăng tiến độ mỗi frame 60Hz (`secs = 1 / (rate * 60)`), chỉ khi có hậu tố `s` (như `1.5s`, `0s`) mới là số giây trực tiếp.
   - **Chính tả `alwayStartDirAtZero` vs `alwaysStartDirAtZero`**: `EffectDef` dùng key không có `'s'` (`alwayStartDirAtZero` khớp `modular_spider.ini`), còn `DecalDef` dùng `alwaysStartDirAtZero`.
   - **Fallback dịch thiếu key**: `StringsLoader.T(key, "")` trả lại chính `key` nếu không tìm thấy! Trong `RwUnitRegistry.TryTranslate` phải truyền fallback `"\0"` để unit chưa có entry trong `Strings.properties` (như `c_amphibiousJet`) không bị hiện nguyên chuỗi `"units.c_amphibiousJet.name"` lên HUD.
   - **`textAddUnitName` sau expand macro**: `${section.convertTo}` đã bị `EvaluateTemplates` biến thành tên unit đích (vd `"modularSpider_gunturret"`) trước khi HUD đọc; do đó HUD (`InGameHud.SelectionBar`) cần resolve tên unit trực tiếp qua registry chứ không so chuỗi `"convertTo"`.

---

## 5. Công thức Sửa / Thêm Nhanh (`How-To Recipes`)

### A. Thêm 1 unit mới (`.ini` theo chuẩn `SYS_10`) và nối vào `builtFrom`
1. **Tạo unit trong `game_data/assets/aether_crown/units/<nhóm>/<tên>/<tên>.ini`** (hoặc mod ngoài), đặt `[core] name:`, `eraTier:`, `faction: solarian`, `armorClass:`, `damageType:`, `tags:`, `builtFrom_1_name:`, `builtFrom_1_pos:`.
2. **Sprite `5-Gen + FlipX`**: xuất strip PNG `20` ô (`directional8: true`, `dirActionCols: 4`, `teamColoringMode: factionLut`), cấu hình `[attack]`, `[turret_*]`, `[projectile_*]` (trỏ VFX ở `assets/vfx/*.png`), `[movement]`. `MergeBuiltFromLinks()` tự nối nút mua vào factory/builder theo đúng `pos`.
3. Kiểm tra bằng `dotnet run --project tests/AetherCrown.Tests -c Release -- --phase3`, `--phase4`, `--phase21` (`ParseErrors == 0 && MissingImages == 0 && LegacyPurgedImages == 0`).

### B. Quy chuẩn Cleanroom IP & Thương mại hóa
1. **Không tái sử dụng unit/sprite RW cũ**: Mọi path thuộc `assets/units/*` hoặc `res/drawable/units*` sẽ kích `LegacyPurgedImages` lỗi ngay khi `LoadAll`.
2. **Đa ngôn ngữ & Mô tả**: Sửa trong `game_data/assets/translations/ac_*.json` hoặc trực tiếp `displayText:`/`displayDescription:` trong `.ini`; đóng gói phát hành qua `.ACPACK`.

### C. Hỗ trợ thêm 1 key `.ini` mới hoặc 1 hàm `self.*` mới cho `LogicBoolean`
1. **Key `.ini` mới**: Thêm property + `Parse*` trong class tương ứng ở `src/Units/RwUnitDef*.cs` (và lưu cache sang `UnitCombatCacheFlags` / `RwUnitDefCacheBuilder` nếu combat cần đọc mỗi tick). Nối hành vi ở `SimWorld` / `EconomyAndBuildSystem` / `CombatSystem` / `UnitKinematicsSolver`.
2. **Thuộc tính/hàm `LogicBoolean` mới**: Thêm field/delegate vào `LogicEvalContext` (`LogicBoolean.cs`) -> điền dữ liệu trong `EconomyAndBuildSystem.BuildEvalContext` (`EconomyAndBuildSystem.Eval.cs`) -> thêm `case "<tên_chữ_thường>":` trong `ResolveSegment` (`LogicBoolean.Builtins.cs`) -> bổ sung unit test vào `Phase3Tests.Parity.cs` và chạy `AetherCrown.Tests`.

---

## 6. Đối chiếu Game Gốc (`game-lib.jar`)

| Cơ chế C# trong Repo | Class / Method bản gốc Java | Ghi chú đồng bộ 1:1 |
|---|---|---|
| `RwUnitRegistry`, `VanillaUnitCatalog` | `com.AetherCrown.rts.game.units.ar` | Seed danh sách vanilla, giữ ID và alias `overrideAndReplace` |
| `RwIniDocument` + `.Macros` | `gameFramework.utility.ab` + `custom.l` | `copyFrom`, `ROOT:`, `@define`/`@global`, `@copyFromSection`, `${...}` |
| `RwUnitDef` + `ActionDef` + `ResourceBundle` | `custom.l`, `custom.a.d`, `custom.d.b`, `custom.e.*`, `custom.ay` | `ab.d(isRate)`, `unsetFlag` trước `setFlag`, 19 `ActionEventType`, `[effect_*]` |
| `LogicBoolean` + `VariableScope` | `custom.logicBooleans.LogicBoolean*`, `VariableScope*` | `select()`, `readUnitMemory`, `unitRef` chain `.attachment(slot=...)`, `globalResource` |
| `UnitKinematicsSolver` & `AnimationDef` | `custom.b.h`, `custom.b.i`, `custom.c` | Thuật toán giữ chân neo đất `HoldDisMin/Max`/`HardLimit` và keyframe animation |
