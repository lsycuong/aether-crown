# 05 — Economy, Building, Actions, Reclaim & Transports

> **Trạng thái**: `[Đã cập nhật theo Session #3 — Tách luồng chơi chính sang Settlement (T1->T3), 4-Season Farm, Convoy & Hybrid Citizen Sim; giữ EconomyAndBuildSystem cho tương thích combat/actions]`

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/SimCore/Economy/EconomyAndBuildSystem*.cs` (giữ cho combat unit runtime, actions, reclaim, transports & test hồi quy)
- `src/SimCore/Colony/*` (hệ kinh tế chính của **AETHER CROWN** — xem chi tiết đầy đủ tại [10_CITIZEN_COLONY_LIFE.md](10_CITIZEN_COLONY_LIFE.md))
- `src/SimCore/Economy/EconomyAndBuildSystem.cs` (`431` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Step.cs` (`167` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Construction.cs` (`456` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Queues.cs` (`269` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Actions.cs` (`478` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.ActionEffects.cs` (`449` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Eval.cs` (`220` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.CustomRuntime.cs` (`397` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.MemoryAndBuffs.cs` (`443` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Reclaim.cs` (`250` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.Transports.cs` (`214` dòng)
- `src/SimCore/Economy/EconomyAndBuildSystem.SaveLoad.cs` (`373` dòng)
- Tham chiếu liên quan: `TeamState` trong `src/SimCore/RwTeamColors.cs` (`108-164`)

## Điểm tham chiếu bản gốc (READ-ONLY)
- `game-lib.jar`: `com.AetherCrown.rts.game.n` (`n.E()`), `com.AetherCrown.rts.game.units.d.*`, `d/a/*`, `com.AetherCrown.rts.game.units.y`, `com.AetherCrown.rts.game.units.custom.a.*`, `custom.e.*`

---

## 1. Tổng quan Luồng Kinh tế, Xây dựng & Hành động (`[action_*]`)

`EconomyAndBuildSystem` là một `public sealed partial class` giữ toàn bộ trạng thái kinh tế đội, xây dựng, hàng đợi nhà xưởng, transport, reclaim, custom runtime (`memory`, `tags`, `resources`, `attachments`, `status effects`), và bộ thực thi `[action_*]` trên nền SoA `UnitStore`.

```
UnitStore (SoA slots qua ActiveIndices[0..ActiveCount])
  ├── _hasQueueSlot[s]       ──► FactoryQueueState (Build/Upgrade queue, Rally, Infinite)
  ├── _needsCustomStep[s]    ──► CustomUnitRuntime (Actions, Cooldowns, Memory, Buffs, Attachments)
  ├── _reclaimTileTargets[s] ──► RwTmxMap TerrainGrid/PassabilityGrid + _clearedTerrainTiles
  ├── _pendingTargetedUnload ──► Transport cargo (CargoParentSlot == s)
  └── ActiveBuilderBeamSlots / ActiveAttachedSlots ──► Batch renderers (0-scan)
```

---

## 2. Bản đồ File -> Lớp / Hàm trọng tâm

| File | Lớp / Kiểu / Hằng số | Hàm chính & Trách nhiệm |
|---|---|---|
| `EconomyAndBuildSystem.cs` | `FactoryQueueState`, `ActionQueueEntry`, `CustomUnitRuntime`, `MaxTeams=20`, `TeamUnitCap=1000` | `Reset`, `SpawnFromDef`, `InitializeUnitLifecycle`, `OnUnitRemoved`, `CompleteAllBuilds`, `HealAllUnits`, `GetTeamIncomePerSecond` |
| `EconomyAndBuildSystem.Step.cs` | `_hasQueueSlot[]`, `_needsCustomStep[]`, `_autoTriggerScratch` | `Step` — vòng lặp chính theo tick: khóa vị trí passenger, O(1) fast-skip, income/energy/shield/regen, passive repair bay, auto-work, crush trees, builder/transport/queue/action/autoTrigger |
| `EconomyAndBuildSystem.Construction.cs` | `CanPlaceBuilding`, `TryFindFreeResPool`, `ApplyBuildingFootprint` | `TryStartBuild`, `TryStartUpgrade`, `TryCancelBuilding`, `ProcessBuilderOrder`, `ApplyNanoWorkStep`, `ProcessIdleBuilderAutoWork`, `ProcessRepairBayPassiveScan` |
| `EconomyAndBuildSystem.Queues.cs` | Cap `12` item/xưởng, `DoorHoldTimer = 1.6f` | `TryEnqueueProduction`, `SetFactoryRally`, `RestoreQueue`, `TryCancelQueueItem`, `TryCancelLastQueueItemByType`, `ToggleInfiniteQueue`, `StepFactoryQueue`, `StepBuildingUpgrade` |
| `EconomyAndBuildSystem.Actions.cs` | `ActionEventType`, `PendingEventTag/Data/TargetX/Y` | `GetVisibleUiActions`, `TryExecuteAction`, `ActivateHeadActionEffects`, `RestoreAfterActionInterruption`, `ApplyActionCooldowns`, `ConvertUnitTo`, `SendActionMessage`, `DispatchEvent` |
| `EconomyAndBuildSystem.ActionEffects.cs` | `ExecuteActionEffects` (14 bước), `SpawnUnitsSpec` | `ExecuteActionEffects`, `ExecuteTakeResources`, `ApplySetUnitStats`, `ExecuteFireTurretAtGround`, `AttachNewChildUnits` |
| `EconomyAndBuildSystem.Eval.cs` | `BuildEvalContext` | `UnitHasTag`, `CountAttachedMatching`, `CountTeamMatching` (`withinRange`, `incompleteBuildings`, `withTag`) |
| `EconomyAndBuildSystem.CustomRuntime.cs` | `ShouldRunCustomStep`, `HasLifecycleEvents` | `GetCustomResource`/`SetCustomResource`, `GetAttachments`, `TryCancelHeadAction`, `CanAffordResources`, `ApplyResourceBundle`, `StepAttachmentsAndCooldowns`, `StepTimedActionQueue` |
| `EconomyAndBuildSystem.MemoryAndBuffs.cs` | `UnitStatusEffect` (`MovementSpeed`, `SpecialActionBlock`, `TimedTagAdd`, `TimedTagRemove`) | `ReadUnitMemory`, `WriteUnitMemory`, `ApplySetUnitMemorySpec`, `IsGlobalResourceForUnit`, `ApplyMovementSpeedBuff`, `RecalculateUnitMoveSpeed`, `ApplyActionBlock`, `ApplyTimedTag`, `StepUnitStatusEffectsAndPhysics`, `SpawnCustomEffects`, `ChangeUnitTeam` |
| `EconomyAndBuildSystem.Reclaim.cs` | `ReclaimableTerrainMask` (`Tree \| SmallRock \| LargeRock`) | `DrainClearedTerrainTiles`, `IsReclaimableTile`, `TryFindNearbyReclaimableTile`, `AssignBuilderTileReclaim`, `ProcessTileReclaimOrder`, `ClearReclaimedTerrainTile`, `DamageTreesInRadius`, `CrushTreesNearUnit` |
| `EconomyAndBuildSystem.Transports.cs` | `MaxTransportingUnits`, `TransportSlotsNeeded` | `HasAnyTransportCargo`, `TryLoadIntoTransport`, `HasCargo`, `UnloadAllCargo`, `OrderTransportUnloadAt`, `TryGetTransportCargoSummary`, `RestoreTransportCargo`, `StepTargetedUnload`, `ProcessLoadCargoOrder` |
| `EconomyAndBuildSystem.SaveLoad.cs` | Full persistence snapshot | `SpawnSlotForRestore`, `ExportTeamAndCustomState`, `ImportTeamAndCustomState` |
| `src/SimCore/RwTeamColors.cs` | `TeamState` (`Tags`, `GlobalResources`, `Credits = 4000`) | `GetAiIncomeMultiplier`, `GetEffectiveIncomeMultiplier`, `Get/Set/AddGlobalResource` |

---

## 3. Cơ chế chi tiết

### `EconomyAndBuildSystem.Step` & Tối ưu O(1) Fast-Skip
1. Đầu tick, `ActiveBuilderBeamSlots.Clear()`, làm gọn `ActiveAttachedSlots` bằng swap-remove với slot không còn `Active | AttachedToParent`, và khóa `PosX/PosY` theo `CargoParentSlot` cho passenger đang nằm trong transport.
2. Quét `store.ActiveIndices[0..store.ActiveCount]`:
   - **Fast-skip path**: Nếu `!_needsCustomStep[s]`, không có `Building | Builder | UnderConstruction`, `Order` không phải `Build/Repair/Reclaim/LoadCargo`, `MaxShield[s] <= 0`, `MaxEnergy[s] <= 0`, `!_hasQueueSlot[s]`, không có `_pendingTargetedUnload[s]`, và `UpgradeTargetTypeId[s] == 0`, thì bỏ qua ngay (`continue`) — không chạm dictionary trong trận 50K unit.
3. **Kinh tế & Hồi phục** (chỉ khi `!underConstruct`):
   - `IncomeTimer[s] += dt`; khi đạt `MaxF(0.25f, def.Core.GenerationDelay)`, cộng `def.Core.GenerationCredits * team.GetEffectiveIncomeMultiplier(incomeMultiplier)` vào `team.Credits`.
   - Hồi `EnergyRegen * dt` (nếu `MaxEnergy[s] > 0`), `ShieldRegen * 60f * dt * 0.25f` (nếu `MaxShield[s] > 0`), và `SelfRegenRate * 60f * dt * 0.25f`.
   - `Experimental` không bay tự cán nát tile `Tree` lân cận qua `CrushTreesNearUnit`.
4. **Hàng đợi, Hành động & AutoTrigger**:
   - Công trình có `def.Core.IsBuilder && def.Core.NanoRepairSpeed > 0f` và chưa `Repair` gọi `ProcessRepairBayPassiveScan`: quét đồng minh HP thấp nhất trong `NanoRange` mỗi `0.35s` (qua `AttackCooldown`).
   - `ProcessIdleBuilderAutoWork`: builder cơ động đang rảnh (`Order == OrderType.None`, bỏ qua `Holding` / `HasQueuedWaypoint`) dùng `TargetSlot/TargetGen` để tự xây tiếp/sửa building đồng minh **tại chỗ trong `nanoR = Max(60f, NanoRange)`** qua `ApplyNanoWorkStep` (quét `SpatialGrid` so le mỗi `12` ticks `(TickNumber + s) % 12 == 0` khi chưa có mục tiêu hợp lệ, xóa `TargetSlot = -1` khi xong hoặc ra ngoài `nanoR`). Quan trọng: **vẫn giữ `Order = OrderType.None` và không đụng `AttackCooldown`**.
   - Chạy `ProcessBuilderOrder` / `ProcessLoadCargoOrder`, `StepTargetedUnload`, `StepFactoryQueue`, `StepBuildingUpgrade`, `StepTimedActionQueue`, `StepUnitStatusEffectsAndPhysics`.
   - `EvaluateAutoTriggers`: chạy so le mỗi `15` ticks (`((TickNumber + s) % 15) == 0`), ghi vào `_autoTriggerScratch` rồi thực thi các action đủ điều kiện.

### `Construction` & `Queues`
- **Đặt móng (`CanPlaceBuilding`)**:
  - Công trình có `ResourceRate > 0f` (extractor) bắt buộc snap vào `CurrentMap.ResourcePools` chưa bị `_occupiedResPools` chiếm trong bán kính `4` tiles (`TryFindFreeResPool`).
  - Công trình thường kiểm tra `Pathing.GetLayer(Water | Building)` theo `ConstructionFootprintMin/MaxX/Y`, và khoảng cách tối thiểu tới công trình khác (`18f` với `wall*`, `MaxF(14f, Radius) + store.Radius[s] + 18f` với công trình khác).
- **Khởi tạo & Sửa chữa (`TryStartBuild`, `ProcessBuilderOrder`)**:
  - `TryStartBuild` kiểm tra `TeamUnitCap` (`1000`, bỏ qua nếu `InstantBuildEnabled`) và `Credits`; nếu `appendQueue == true` (Shift-queue) thì đẩy lệnh `EnqueueWaypointOrder` thay vì ghi đè lệnh hiện tại.
  - Builder xây/sửa khi vào tầm `Max(90f, NanoRange + Radius[ts])`; nhiều builder cùng hỗ trợ được qua `ApplyNanoWorkStep`. Nếu `ts < 0` và builder có `_reclaimTileTargets[s]`, chuyển sang `ProcessTileReclaimOrder`.
  - `TryCancelBuilding` hoàn `Math.Round(def.Core.Price * 0.85 * (1.0 - progress))` vào `team.Credits`.
- **Hàng đợi xưởng (`TryEnqueueProduction`, `StepFactoryQueue`)**:
  - Tối đa `12` item/xưởng (`q.Items.Count >= 12`), kiểm tra `TeamUnitCap` trước khi trừ tiền.
  - `buildSec = Clamp(1f / Math.Max(0.0001f, BuildSpeed * 60f), 1.5f, 60f)` (hoặc hoàn tức thời theo tick khi `InstantBuildEnabled`).
  - `DoorOpenProgress` bắt đầu mở khi tiến độ `>= 0.78f` và giữ mở theo `DoorHoldTimer = 1.6f` để đồng bộ mesh cửa nhà xưởng.
  - Unit sinh ra quay hướng `+PI/2`, tìm ô thoát qua `PathingWorld.TryFindNearestPassableTile` và nếu xưởng có `HasRally` thì gán `HasQueuedWaypoint` + `WaypointX/Y`.
  - Hỗ trợ `TryCancelQueueItem`, `TryCancelLastQueueItemByType`, `ToggleInfiniteQueue`, `StepBuildingUpgrade` (`ConvertUnitTo`).

### `Actions`, `ActionEffects`, `Eval`
- **UI & Thực thi (`GetVisibleUiActions`, `TryExecuteAction`)**:
  - `GetVisibleUiActions` thu action của unit + các attachment có `ShowAllActionsFrom`, sắp xếp theo `Pos`.
  - `TryExecuteAction` chặn unit `UnderConstruction` (trừ logic nội bộ), kiểm tra recursion guard, global/per-action cooldown, `IsActive`, `IsLocked`, `RequireConditional`, `AllowMultipleInQueue` / `OnlyOneUnitAtATime`, `CanAffordResources`.
  - Action `ConvertTo` của building vanilla legacy được route sang `UpgradeTargetTypeId`.
  - Action ẩn hoặc `BuildSpeed <= 0.02s` chạy tức thời qua `ExecuteActionEffects`; ngược lại đẩy vào `ActionQueueEntry` (hỗ trợ `HighPriorityQueue` chen ngang và khôi phục bằng `ActivateHeadActionEffects` / `RestoreAfterActionInterruption`).
- **Thứ tự 14 bước trong `ExecuteActionEffects`** (rất quan trọng cho các INI phức tạp):
  1. `Add/RemoveTags`, `TemporarilyAdd/RemoveTags`
  2. `AddResources`, `AddEnergy`, `ResourceAmount`
  3. `TakeResources` (`ExecuteTakeResources`)
  4. `SetUnitStats` (`ApplySetUnitStats`) & `SetUnitMemory` (`ApplySetUnitMemorySpec`)
  5. `SpawnUnits` / `ProduceUnits`
  6. `DisconnectFromParent` / `AttachmentsAddNewUnits`
  7. `ConvertTo` (`ConvertUnitTo` giữ tỉ lệ HP, heading, cập nhật speed override/flags/footprint)
  8. `SetBuilt` (chạy **sau** `ConvertTo` để `ConvertTo` + `setBuilt` cùng action hoạt động đúng)
  9. `FireTurretXAtGround` (hỗ trợ `TeleportSource` blink, Nuke, đạn thường, check `onlyOverPassableTileOf`)
  10. `AddWaypoint*` / clear waypoints
  11. `SendMessageTo`
  12. `AlsoTriggerAction` / `AlsoQueueAction`
  13. `[effect_*]` & `PlaySoundAtUnit`
  14. `DeleteSelf`
- **Event & Eval**: `DispatchEvent` xử lý `19` `ActionEventType` và stack `PendingEventTag/Data/TargetX/Y` chống mất context khi lồng sự kiện. `BuildEvalContext` cấp dữ liệu cho `RwActionEvaluator` (cùng `CountAttachedMatching`, `CountTeamMatching`).

### `CustomRuntime` & `MemoryAndBuffs`
- **`CustomUnitRuntime`** giữ `Memory` (`VariableScope`), `Resources` cục bộ, `DynamicTags`, `ActionCooldowns`, `GlobalActionCooldown`, `ActionQueue`, `Attachments`, `StatusEffects`, `LastKnownHp` (để tự phát hiện `TookDamage`), `TargetDepthHeight`.
- **Tài nguyên cục bộ vs toàn đội**: `IsGlobalResourceForUnit` đọc định nghĩa custom resource (`Global` -> `TeamState.GlobalResources`, ngược lại -> `CustomUnitRuntime.Resources`). `ApplyResourceBundle` luôn chạy `UnsetFlags` **trước** `SetFlags`.
- **Attachment & Vật lý độ cao**: `StepAttachmentsAndCooldowns` đồng bộ tọa độ/heading attachment theo parent và tự build attachment đang `UnderConstruction` nếu parent đã built & `NanoBuildSpeed > 0`. `StepUnitStatusEffectsAndPhysics` nội suy mượt `Height -> TargetDepthHeight` và hết hạn `MovementSpeed` / `SpecialActionBlock` / `TimedTag*`.
- **Hiệu ứng**: `SpawnCustomEffects` ghi vào `RecentCustomEffects` (giới hạn buffer `2048 -> 1024`) với độ sâu đệ quy `AlsoEmitEffects <= 3`.

### `Reclaim`, `Transports` & `SaveLoad`
- **Reclaim (`EconomyAndBuildSystem.Reclaim.cs`)**:
  - Hỗ trợ reclaim unit/xác hoặc tile bản đồ `ReclaimableTerrainMask = Tree | SmallRock | LargeRock` (`LargeRock`: `150 HP / $100`, `SmallRock`: `100 HP / $60`, `Tree`: `100 HP / $50`), tốc độ rút HP = `160 * NanoBuildSpeed * dt`.
  - `ClearReclaimedTerrainTile` xóa object khỏi `TerrainGrid` (strips item layer / flagged GIDs, giữ ground), mở lại `PassabilityGrid` (Land/Hover/OverCliff/Building nếu không phải cliff/water/lava), gọi `world.Pathing.RefreshTilePassabilityFromMask`, và append vào `_clearedTerrainTiles` để renderer cập nhật via `DrainClearedTerrainTiles`.
  - `DamageTreesInRadius` phá cây theo vụ nổ (falloff `Max(0.25, 1 - dist/radius)`).
- **Transports (`EconomyAndBuildSystem.Transports.cs`)**:
  - `TryLoadIntoTransport` kiểm tra cùng team và tổng `TransportSlotsNeeded <= MaxTransportingUnits`; gán `CargoParentSlot`, bật `CarriedInTransport`, bắn `TransportingNewUnit` & `EnteredTransport` (vị trí được `Step` khóa theo parent mỗi tick).
  - `UnloadAllCargo` tìm tile đi được trong bán kính `12` tiles, rải quân xen kẽ hai bên (`±18`, lùi `28 + ...`), bắn `LeftTransport` & `TransportUnloadedOrRemovedUnit`. `OrderTransportUnloadAt` dùng `_pendingTargetedUnload` + `StepTargetedUnload`.
- **SaveLoad (`EconomyAndBuildSystem.SaveLoad.cs`)**:
  - `ExportTeamAndCustomState` / `ImportTeamAndCustomState` serialize `TeamUnitCap`, toàn bộ `20` `TeamState` (`Tags`, `GlobalResources`, stats), `_reclaimTileTargets` + `_reclaimTileHp` + `_clearedTerrainTiles` (re-apply `ClearReclaimedTerrainTile` khi load), `_pendingTargetedUnload`, và full `CustomUnitRuntime` (`Memory`, `StatusEffects`, `Attachments`, `DynamicTags`, `ActionQueue`).

---

## 4. Hợp đồng Hiệu năng & Các Bẫy (`Gotchas`)
- **0-alloc hot path**: `Step()` dùng mảng bool phẳng `_needsCustomStep[Capacity]` và `_hasQueueSlot[Capacity]` thay vì `.ContainsKey(s)` mỗi slot trên 50K unit; `_autoTriggerScratch` được clear và dùng lại, tuyệt đối không cấp phát `List<>` hay LINQ trong `Step`.
- **Staggered sparse ticks**: `AutoTrigger` chạy chu kỳ `15` ticks (`(TickNumber + s) % 15`), `IdleBuilderAutoWork` chạy chu kỳ `12` ticks (`(TickNumber + s) % 12`), `RepairBay` scan mỗi `0.35s`. Khi sửa tần suất không bỏ cơ chế lệch pha `+ s`, nếu không toàn bộ unit sẽ spike cùng 1 frame.
- **Active lists cho Renderer**: Renderer lấy chùm tia nano từ `ActiveBuilderBeamSlots` và attachment từ `ActiveAttachedSlots` (swap-remove) — mọi code gắn/tháo builder beam hoặc attachment ngoài `Step` cần giữ đồng bộ list này.
- **Bẫy `OrderType.None` & `AttackCooldown` ở `ProcessIdleBuilderAutoWork`**: Idle builder bắt buộc phải chạy nano-work **tại chỗ** với `Order == OrderType.None` (dùng `TargetSlot` + đếm nhịp `TickNumber`) và bỏ qua `Holding` / `HasQueuedWaypoint`. Nếu gán `OrderType.Build`/`Repair` sẽ khiến AI `WWMacro` (`BuildSpots`/`Expansion`/`Zones` chỉ tuyển builder `Order == None`) bị cướp hết thợ làm chậm đẻ quân ở 20p Crucible; còn nếu dùng `AttackCooldown` sẽ làm hỏng nhịp bắn của unit builder có súng (như `megaBuilder` hay `combatEngineer`), và nới bán kính quá `NanoRange` làm lệch test Multi-Builder Assist ở `Phase4Tests`.
- **Bẫy thứ tự `ConvertTo` -> `SetBuilt`**: Trong `ExecuteActionEffects`, `ConvertTo` reset/cập nhật def mới nên `SetBuilt` **phải** chạy sau `ConvertTo`; đảo thứ tự sẽ làm unit sau khi convert vẫn ở trạng thái chưa built.
- **Bẫy `ClearedTerrainTiles`**: Mọi chỉnh sửa xóa cây/đá trên map phải đi qua `ClearReclaimedTerrainTile` để đồng bộ cả `PassabilityGrid`, `Pathing`, `_clearedTerrainTiles` (renderer tilemap), và savegame.

---

## 5. Công thức Sửa / Thêm Nhanh (`How-To Recipes`)
- **Thêm tài nguyên custom hoặc sửa rule thu nhập / AI multiplier**:
  1. Nếu ảnh hưởng multiplier đội/AI, sửa `TeamState.GetAiIncomeMultiplier` / `GetEffectiveIncomeMultiplier` trong `src/SimCore/RwTeamColors.cs` (`Step.cs` & `GetTeamIncomePerSecond` dùng chung hàm này).
  2. Tài nguyên custom đi qua `IsGlobalResourceForUnit` (`MemoryAndBuffs.cs`) và `ApplyResourceBundle` (`CustomRuntime.cs`). Khi thêm biến thể scope/cap mới, cập nhật cả `CanAffordResources` và `ExportTeamAndCustomState` / `ImportTeamAndCustomState` (`SaveLoad.cs`).
- **Sửa tầm với builder, ưu tiên auto-work hoặc bốc/thả transport**:
  - Tầm xây/sửa/reclaim: chỉnh `Max(90f, NanoRange + Radius[ts])` trong `ProcessBuilderOrder` (`Construction.cs`) và `TryFindNearbyReclaimableTile` (`Reclaim.cs`).
  - Quy tắc bốc/thả transport: chỉnh check slot/elevation trong `TryLoadIntoTransport` và phân bố điểm thả trong `UnloadAllCargo` (`Transports.cs`), nhớ giữ cả hai event `EnteredTransport`/`TransportingNewUnit` và `LeftTransport`/`TransportUnloadedOrRemovedUnit`.
- **Thêm 1 action effect mới trong `[action_*]`**:
  1. Parse field mới trong `RwActionDef` (`Units/`).
  2. Thêm điều kiện kiểm tra (nếu là requirement) vào `RwActionEvaluator` & `BuildEvalContext` (`Eval.cs`).
  3. Thực thi effect đúng vị trí trong 14 bước của `ExecuteActionEffects` (`ActionEffects.cs`); nếu tạo trạng thái kéo dài qua nhiều tick, thêm vào `CustomUnitRuntime` (`MemoryAndBuffs.cs` / `CustomRuntime.cs`) và serialize trong `SaveLoad.cs`.

---

## 6. Đối chiếu Game Gốc (`game-lib.jar`)
- `com.AetherCrown.rts.game.n` (`n.E()`) <-> `TeamState.GetAiIncomeMultiplier` (`-2=0.4x`, `-1=0.7x`, `0=1.0x`, `1=1.4x`, `2=1.8x`, `3=3.7x`), `GlobalResources`, `Tags`.
- `com.AetherCrown.rts.game.units.d.*` & `d/a/*` (Factory, Fabricator, Extractor, RepairBay, Turret upgrades) <-> `Queues.cs`, `Construction.cs`, `Step.cs` (snap `res_pool`, `DoorOpenProgress`, `RepairBay` scan `0.35s`, upgrade `ConvertUnitTo`).
- `com.AetherCrown.rts.game.units.y` <-> `Construction.cs`, `Reclaim.cs`, `Transports.cs` (builder nano beam, tile/wreck reclaim, cargo slots & scatter unload).
- `com.AetherCrown.rts.game.units.custom.a.*` & `custom.e.*` <-> `Actions.cs`, `ActionEffects.cs`, `Eval.cs`, `CustomRuntime.cs`, `MemoryAndBuffs.cs` (`[action_*]`, `autoTrigger`, `setUnitMemory`, `StatusEffect`, attachments & event stack).
