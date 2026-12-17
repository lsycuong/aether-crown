# 03 — SimCore 50K SoA, Movement, Steering, Separation & Physics

> **Trạng thái**: `[Hoàn chỉnh — đã đối chiếu 1:1 với code thực tế trên đĩa]`

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/SimCore/UnitEnums.cs` (`UnitFlags`, `OrderType`)
- `src/SimCore/UnitHandle.cs` (`UnitHandle`)
- `src/SimCore/RwTeamColors.cs` (20 phe + Neutral `-1` + Aggressive `-2` + per-slot override)
- `src/SimCore/UnitStore.cs` (`Capacity = 65,536`, SoA buffers, free-list + swap-remove)
- `src/SimCore/SpatialHashGrid.cs` (`CellSize = 64f`, `PlaneGround`/`PlaneAir`, counting-sort)
- `src/SimCore/World/SimWorld.cs` (Step pipeline & `Parallel.For` dispatch)
- `src/SimCore/World/SimWorld.Movement.cs`, `SimWorld.Movement.Collision.cs` (vòng lặp động học chính `RunMovementChunkFast` & tích hợp trượt va chạm)
- `src/SimCore/World/SimWorld.Steering.cs`, `SimWorld.Steering.Helpers.cs`, `SimWorld.Steering.Drain.cs` (`ResolveGroundSteer`, `TryResolveChaseSteer`, `TryCornerEscapeSlide`, `DrainPendingFlowRequests`)
- `src/SimCore/World/SimWorld.CrowdAvoidance.cs` (`TryContinueCachedDetour`, `TryPickCrowdFlankDetour`, `ApplyBuildingWallClearanceBias`, `ComputeIdleDispersal`, `ResolveColonyAndPropAvoidance`)
- `src/SimCore/World/SimWorld.Physics.cs` (`ResolveNonMoveOrder`, `HandleArrivalTransition`, `ComputeUnitSeparation`)
- `src/SimCore/World/SimWorld.Orders.cs`, `SimWorld.Orders.Helpers.cs` (phát lệnh, formation spread, `IsSingleSlotTargetOccupied`)
- `src/SimCore/World/SimWorld.QueuesAndSelection.cs` (`Shift`-queue `QueuedUnitOrder`, Smart Box-Select, Double/Triple click)
- `src/SimCore/World/SimWorld.Spawning.cs`, `SimWorld.Sandbox.cs`
- `src/SimCore/Actors/ActorMotionStore.cs`, `ActorMotionSystem.cs`, `.UnitStep.cs`, `.CitizenStep.cs`, `.PetAndCollision.cs`, `ZeroAllocChunkPool.cs` (RealmPhase 05: chuyển động nhân vật 1:1 `100f + distBoost + mount`, `JumpZ` 20Hz, Animation FSM 20Hz, Pet follower 12Hz, slide `8x6`)

## Điểm tham chiếu bản gốc (READ-ONLY)
- `game-lib.jar`: `com.AetherCrown.rts.game.units.y` (di chuyển `a(float)`, trượt cạnh tường `aq.a(...)`, tăng/giảm tốc & xoay thân `TurnAcceleration`, tách va chạm & nhường đường `bZ`/`ca` và `ay()`), `com.AetherCrown.rts.game.units.am` (`bU` domain, `bX` team), `ao` (8 lớp di chuyển), `e.c` (`Shielded Hovertank` `turnAccel=0.03, decel=0.02`).

---

## 1. Tổng quan & Thứ tự Thực thi trong 1 `SimWorld.Step(dt)`

`SimWorld` thuần C# (không phụ thuộc Godot), bước cố định `dt = 1/30f` (`rwDt = dt * 60f = 2.0f` chuẩn hóa theo 60Hz gốc RW):

1. `TickNumber++`; `Pathing.FlowCache?.AdvanceTick()` (phục vụ LRU lock-free theo tick).
2. `Store.SnapshotPositions()`: chép `PosX/PosY` -> `PrevPosX/PrevPosY` để mọi đọc song song (separation, combat, render interpolation `PrevPos -> Pos`) hoàn toàn an toàn không data race.
3. `SpatialGrid.Build(Store)`: counting-sort 3-pass trên mảng phẳng `ActiveIndices` (bỏ qua slot mang `UnitFlags.AttachedToParent`).
4. Khi `Registry != null`: `Economy.Step(...)` -> `Combat.Step(...)`.
5. `Fog.Step(this)` (refresh vision `~5Hz`, 6 tick/lần) -> `Triggers.Step(...)`.
6. **Movement Pass** (`RunMovementChunkFast`): nếu `ActiveCount <= 512` chạy tuần tự; `> 512` chia chunk `ParallelChunkSize = 512` qua `Parallel.For(0, numChunks, _movementChunkAction)` với delegate pre-bound `0-alloc`.
7. **Post-Movement Main Thread** (sau barrier `Parallel.For`):
   - `DrainPendingFlowRequests(flowCache)`: gom queue `_pendingFlowReqs`, sort theo slot cho tất định, clamp vùng, gọi `FlowCache.RequestOrGet(...)`, và gọi `flowCache.FlushPending()` nếu `DeterministicSync && ActiveCount <= 4096`.
   - `DrainPendingQueueAdvances()`: gom `_pendingQueueAdvance` vào `_pendingQueueSortBuf`, sort theo slot trước khi `TryPopNextQueuedOrder` để đảm bảo thứ tự tất định.
   - `Kinematics.Step(this, Registry, dt)`: cập nhật chân/tay/animation phụ kiện.

---

## 2. Bản đồ File -> Lớp / Hàm trọng tâm

| File | Symbol / Hàm chính | Vai trò |
|---|---|---|
| `UnitStore.cs` | `Spawn`, `Despawn`, `ApplyMovementDef`, `SnapshotPositions`, `IsAlive` | Kho 65,536 slot SoA; free-list stack + swap-remove `O(1)`; tăng `Gen[slot]` mỗi lần despawn tránh dùng nhầm slot cũ |
| `SpatialHashGrid.cs` | `Build`, `QueryRadius`, `GetCellCount`, `CellStartArray`, `SortedSlotsArray` | Lưới hash `64px` tách `PlaneGround(0)` & `PlaneAir(1)`; đọc mật độ cell O(1) & 0-alloc bằng `Span<int>` trong hot-loop |
| `SimWorld.Movement.cs` | `RunMovementChunkFast` | Xử lý unit không gắn `ActorProfileData.IsEnabled`: resolve lệnh -> `ResolveGroundSteer` -> `StepHeadingWithAccel` -> `ComputeUnitSeparation` -> slide bám biên tile |
| `ActorMotionStore.cs` / `ActorMotionSystem*.cs` | `StepUnits`, `StepCitizens`, `AdvanceAnimationAndMount`, `StepPetFollower`, `TrySlideMove`, `TriggerKnockUp` | RealmPhase 05/10 (`88B` blittable, 0-alloc `ZeroAllocChunkPool` khi `> 512`): di chuyển `100f + distBoost (+80/60/40/20 khi absDx/absDy > 100/70/50/30) + mount` không delay xoay thân, trượt `8x6`, `JumpZ` 20Hz, FSM 20Hz (`8/15/16/18/20`), Mount gallop `0.15s`, Pet follower 12Hz |
| `SimWorld.Steering.cs` / `.Helpers.cs` | `ResolveGroundSteer`, `TryResolveChaseSteer`, `TryCornerEscapeSlide`, `DrainPendingFlowRequests` | Điều hướng đa tầng có nhớ waypoint `DetourX/Y/Timer` chống giật: FlowField + Flank Detour + `LocalAStar` nhận thức mật độ & thoát cụm nhà dày |
| `SimWorld.CrowdAvoidance.cs` | `TryContinueCachedDetour`, `TryPickCrowdFlankDetour`, `ApplyBuildingWallClearanceBias`, `ComputeIdleDispersal` | Quét quạt `±45°/±90°/±135°/180°` giữ `FlankSide` né vùng đông đúc, đẩy nhẹ khỏi góc công trình (`Clearance < 2`), tự giải tán đám đông idle & tản cung bắn |
| `SimWorld.Physics.cs` | `ResolveNonMoveOrder`, `HandleArrivalTransition`, `ComputeUnitSeparation` | Máy trạng thái lệnh, tách va chạm gồm cả `MovementType.Building`, nhường đường `ay()`, lách ngang cộng gộp vector blocker chống tự triệt tiêu |
| `SimWorld.Orders.cs` | `IssueMoveOrder*`, `IssueAttackMoveOrder*`, `IssueOrder`, `IsSingleSlotTargetOccupied` | Rải đội hình `GoldenAngle` tự dò tiếp `12` bước nếu trúng nước/vách/nhà (không dồn về tâm), chống đè `SingleDeOverlapRadius = 20f` |
| `SimWorld.QueuesAndSelection.cs` | `EnqueueWaypointOrder`, `TryPopNextQueuedOrder`, `DrainPendingQueueAdvances`, `ClearUnitOrderQueue`, `SelectUnitsInWorldRectEx`, `SelectUnitsOfType`, `SurrenderTeam` | Hàng đợi `Shift`-click (`QueuedUnitOrder`), sort `_pendingQueueSortBuf` & pop waypoint an toàn ngoài `Parallel.For`, Smart Box-Select, chọn cùng `TypeId` theo màn hình/toàn map, đầu hàng team |
| `SimWorld.Spawning.cs` | `SpawnFromMapSpawns`, `FindMapSpawnAnchor`, `ClearTeamUnits`, `ApplyStartingUnitsPreset`, `SpawnDemoArmy` | Spawn đơn vị lớp `Units` TMX, dọn quân team, preset `StartingUnits` (`1=Normal, 2=SmallArmy, 3=ThreeEngineers, 4=ThreeEngineersNoCc, 5=ExperimentalSpider, 9=Custom`) khớp `game.i`, spawn đội 50K test |
| `SimWorld.Sandbox.cs` | `UnlockAllTech`, `ReassignSelectedTeam`, `ReassignUnitsInRadius`, `TeleportSelectedUnits`, `RevealAllMap`, `SpawnEnemyWave` | Lệnh Sandbox runtime: mở toàn bộ tech, đổi team theo selection/bán kính, dịch chuyển theo lưới `36px`, mở toàn map (`RevealAllActiveAlliances`), spawn wave có attack-move |

---

## 3. Cơ chế chi tiết

### A. SoA `UnitStore` & Quy đổi đơn vị RW -> World/sec
- `UnitStore.Capacity = 65536`; mọi luồng đọc `PrevPosX/Y` của unit khác và chỉ ghi vào slot `s` của chính mình (`PosX/Y`, `VelX/Y`, `Heading`, `CurrentThrottle`, `TurnVel`, `StuckTimer`).
- Quy đổi trong `ApplyMovementDef` (`60Hz` RW -> `px/s` & `rad/s`):
  - `Accel = MoveAccelerationSpeed * 3600` (`AccelRaw = accel * (1/3600)` dùng theo `rwDt = dt * 60`).
  - `Decel = MoveDecelerationSpeed * 3600`.
  - `TurnAccel = TurnAcceleration * (PI/180) * 3600` (`0` = xoay tức thời theo `TurnRate`).

### B. Steering & FlowField Lookahead (`SimWorld.Steering.cs`)
- **FlowField-First & Bypass cận đích (`SimWorld.Steering.cs`)**: Khi `ff.IsReady` và `ffStepClear == true`, ưu tiên tuyệt đối hướng FlowField (`k.h.a(am)`), không để `LocalAStar` (heuristic Octile xuyên vách) ghi đè; `TryPickCrowdFlankDetour` chỉ mở hình quạt hẹp `±45°` (`forwardConeOnly: true`) để không bao giờ quay ngược 90°–180° vào vách đá. `LocalAStar` chỉ chạy khi `ff` chưa sẵn sàng, trả rỗng, hoặc bước kế bị nhà mới xây chặn (`!ffStepClear`). Chỉ bỏ qua FlowField khi `|goalTx - curTx| <= 12 && |goalTy - curTy| <= 12`, tia thẳng thông và đủ `Clearance >= 2` (với unit lớn) hoặc sát đích `<= 3` ô.
- **Lượng tử hóa chia sẻ (`TryQuantizeFlowGoal` + `TrySnapQuantizedAnchor`)**: Snap mục tiêu theo khối `16x16` (`> 50` ô), `8x8` (`17..50` ô), `4x4` (`9..16` ô) — nếu tâm khối bị chắn thì quét vòng `±2..±4` cùng `unitRegion` để cả nhóm/20 AI luôn dùng chung FlowField (dùng chung cả khi `AcSaveGame.Load`).
- **Throttling `LocalAStar` & Chase**: `canRunAStar = ((s + tickNumber) & ((isSelected || activeCount <= 256) ? 7 : 15)) == 0`. Khi `Order == None`, nếu tia đuổi địch bị vách chắn thì xóa `TargetSlot = -1` ngay thay vì lặp đuổi vào vách đá.

### C. Động học thân, Rẽ & Trượt Tường Java (`SimWorld.Movement.cs` + `SimWorld.Physics.cs`)
- **Rẽ & Đảo chiều**: Khi góc lệch `|rawDiff| > 1.658 rad` (~95°) và `ReverseSpeedPct > 0.01`, cho phép đi lùi (`UnitFlags.Reversing`) nếu trong cự ly lùi (`400px`/`100px` hoặc không giới hạn nếu `> 0.95`).
- **`MoveIgnoringBody` & Body-Angle Gate (`y.java`)**: bỏ qua góc thân `moveAng = targetAng` (`targetThrottle = 1.0`). Không có cờ này: tính ngưỡng góc `maxAngleRad` (`89°` / `46°` / `20°`, siết `0.5x`/`17°` nếu `turnDegPerTick < 1.4`, thêm `0.7x` nếu `< 1.1`, và mở `180°` khi `curT > 0.4 && driveDistSq > 16900` để không phanh chết ở khúc cua); giảm ga khi vào sát đích `OrderType.Move` (`< 30px`).
- **Trượt biên tile chuẩn Java (`ResolveTileSlideJava` + `TrySlideAgainstTileJava`)**: Port 1:1 `units.y.a(float, l, float, float)` + `units.aq.a(...)`: giao đoạn thẳng với cạnh tile bị chặn để kẹp trục chặn về `tileEdge ± 0.01f` mà giữ nguyên vận tốc tiếp tuyến; nếu unit đang nằm trong ô bị chặn (`!IsPassable(oldTx, oldTy)`), cho phép thoát ra mọi ô có `StaticCost >= 0` (`!l.b(...)`). Fallback `TryCornerEscapeSlide` khi bị kẹp góc cả 2 trục.
- **`MoveSlidingMode`**: tích hợp vận tốc quán tính `velX/velY` theo gia tốc `accelRaw * 1.41 * 3600 * dt` (kéo lực cản `0.05 * rwDt` nếu vượt `maxSpeed`), giữ tách biệt khỏi lực đẩy va chạm (`storedVx = desiredVx`).
- **Tách va chạm, Nhường đường & Lách ngang (`ComputeUnitSeparation`)**:
  - Quét tối đa 4 cell lân cận (góc phần tư chứa `(px, py)` trong ô `64px`) với budget `hasDrive ? 20 : 48` neighbor để O(1)/unit.
  - Phân quyền đẩy theo `y.java`: unit đang đứng yên (`!otherMoving`) cùng phe khi bị unit đang chạy chạm -> unit đứng yên nhận lực đẩy `2.4x` + dạt ngang khỏi làn chạy (`sep` vuông góc vận tốc unit đi tới); unit đang chạy chỉ nhận lực bật ngược `0.25x–0.45x`.
  - **Lách tiếp tuyến (Right-Hand Rule + Lookahead `14px`)**: nếu có blocker phía trước (`ahead > 0.05f`), sinh lực né ngang `(-steerY * side, steerX * side)` (đối đầu nhau thì cả 2 né về bên phải của chính mình -> lướt qua 2 bên; vượt cùng hướng thì phân bên theo `s < other`). Khi `!deepOverlap`, giới hạn lực hãm ngược hướng tối đa `0.45 * spd` để không bao giờ triệt tiêu tốc độ về `(0,0)` thành cục kẹt 3–5 con.
- **Tầm dừng Builder, Tile Slide & Footprint Công Trình Colony / Props (`Session #4`)**: `isBuildOrder` lấy `arriveR = Max(95f, Store.Radius[ts] + rad + 65f)` phù hợp `NanoRange` thực tế; va vào tile tường sẽ trượt từng trục X/Y hoặc gọi `TryCornerEscapeSlide`. Các công trình Colony (`SettlementHall`, `Tent`, `Kitchen`, `DanceFloor`, `HospitalSanctum`, `Cemetery`) và cây/đá `Full/Half` (`BuildingAndPropStore.IsPropBlocking`) đăng ký footprint lên `PathLayerGrid` + được kiểm tra cận biên trong `ResolveColonyAndPropAvoidance` (`SimWorld.CrowdAvoidance.cs`) để `UnitStore` không bao giờ đè lên thân nhà hoặc gốc cây.
- **Trường SoA Command/Corps/Veterancy trong `UnitStore`**: `CorpsId[65536]`, `SquadCaptainId[65536]`, `ControlLockFlags[65536]` (`ManualLock > CaptainControlled > MarshalControlled`), `VeterancyRank[65536]`, `VeterancyXp[65536]`, `ActiveBuffMask[65536]`, `BuffTierPacked[65536]`, `CustomFlagCommander` (`1u << 28`). Tốc độ di chuyển nhận thưởng `BuffTierPacked` + `VeterancyRank >= 3` qua trần mềm `<= 30%`.

### D. `Shift`-Queue Waypoints, Selection & Surrender (`SimWorld.QueuesAndSelection.cs`)
- **Hàng đợi lệnh & Thread-Safety `Parallel.For`**: `HandleArrivalTransition` (`SimWorld.Physics.cs`) chạy bên trong `Parallel.For`, nên **tuyệt đối không** truy cập trực tiếp `Dictionary _queuedUnitOrders`. Khi unit tới nơi có `UnitFlags.HasQueuedWaypoint`, worker chỉ xóa cờ, đặt `Order = None`, rồi đẩy `s` vào `_pendingQueueAdvance` (`ConcurrentQueue<int>`); main thread gọi `DrainPendingQueueAdvances()` -> `TryPopNextQueuedOrder(s)` sau barrier `Parallel.For` (cập nhật `WaypointX/Y` cho segment kế tiếp và gọi `PreserveQueueAfterInternalIssue` giữ queue không bị `IssueOrder` xóa mất). `ClearUnitOrderQueue` xóa queue khi nhận lệnh mới (`clearQueue: true`), `Stop`, `HoldPosition`, hoặc khi unit chết (`Economy.OnUnitRemoved`).
- **Smart Selection & Multi-Click**:
  - `SelectUnitsInWorldRectEx`: khi `smartSelection && isBoxDrag`, quét trước hộp — nếu có bất kỳ unit di động nào không phải pure builder (`(Builder && AttackRange <= 0)`), lượt chọn sẽ bỏ qua pure builder; nếu kéo nhỏ `<= 44x44` (`!isBoxDrag`) và không trúng unit di động nào, fallback chọn tối đa 1 building giao vòng tròn `Radius + 8f`.
  - `SelectUnitsOfType`: gom toàn bộ unit sống (ngoài transport) cùng `TypeId`, có thể giới hạn trong viewport (`clampToRect: true` cho double-click) hoặc quét toàn map (`Ctrl` / triple-click).
- **`SurrenderTeam(int teamId)`**: Đánh dấu `Defeated = IsSpectator = AiDisabled = true`, gọi `ClearTeamUnits(..., keepCommandCenter: false)` và báo `Triggers.NotifyTeamDefeated`.

---

## 4. Hợp đồng Hiệu năng (`50K < 16.6ms`) & Determinism

- **0-Allocation Hot Loop**: `RunMovementChunkFast` và `ComputeUnitSeparation` chỉ dùng biến stack, `stackalloc Span<int>`, và đọc trực tiếp mảng SoA / `SpatialHashGrid`. Không tạo `List`, `Dictionary`, lambda hay LINQ trong `Step` (lưu ý `EnqueueWaypointOrder`/`CollectSelectedSlots` cấp phát `List` ngắn hạn chỉ chạy theo thao tác chuột của người chơi, ngoài `Step`).
- **Cache-Hot & False-Sharing Free**: Mỗi unit ghi độc lập vị trí `Pos` mới trong khi đọc chung `PrevPos` bất biến; delegate `_movementChunkAction` khởi tạo 1 lần; chỉ bật `Parallel.For` khi `ActiveCount > 512`.
- **Giới hạn LocalAStar**: Không bao giờ cho phép mọi unit gọi `LocalAStar` (768 expansions) mỗi tick; chỉ chạy 1/8 hoặc 1/16 chu kỳ kết hợp trượt tiếp tuyến tường.
- **Determinism**: `DrainPendingFlowRequests` và `DrainPendingQueueAdvances` đều sort slot trước khi request `FlowField` / pop queue; `FlowFieldCache.DeterministicSync` chạy `FlushPending()` ở `ActiveCount <= 4096`; `UnitStore.Clear` nạp free-list thứ tự cố định; separation tie-break dựa trên index slot tất định (`s < other`, `GoldenAngle * s`), tuyệt đối không phụ thuộc thứ tự thread hoàn thành của `Parallel.For`.

---

## 5. Công thức Sửa / Thêm Nhanh (`How-To Recipes`)

### 1. Thêm trường SoA mới cho Unit vào `UnitStore`
1. Khai báo mảng `public readonly T[] MyField = new T[Capacity];` trong `src/SimCore/UnitStore.cs` và reset giá trị mặc định trong `Clear()`, `Spawn(...)`, `Despawn(...)` (nếu cần), plus `ApplyMovementDef` nếu đọc từ `RwUnitDef`.
2. Nếu cần bảo toàn qua Save/Load -> đọc/ghi đồng bộ trong `src/Net/AcSaveGame.cs` (tăng/giữ `FormatVersion` tương thích).
3. Nếu liên quan checksum Lockstep -> cân nhắc cập nhật `src/Net/AcReplayLog.ComputeStateChecksum`.

### 2. Thêm `OrderType` mới
1. Thêm giá trị vào enum `OrderType` trong `src/SimCore/UnitEnums.cs`.
2. Thêm API `Issue...Order` trong `src/SimCore/World/SimWorld.Orders.cs` (và hỗ trợ Shift-queue trong `SimWorld.QueuesAndSelection.cs` -> `EnqueueWaypointOrder` / `TryPopNextQueuedOrder` nếu xếp hàng được).
3. Xử lý hành vi di chuyển/dừng trong `ResolveNonMoveOrder` & `HandleArrivalTransition` (`SimWorld.Physics.cs`).
4. Cập nhật hiển thị đường kẻ / icon lệnh nếu cần tại `RwUnitBatchRenderer.Overlay.cs` và `AcReplayLog.ApplyCommand` nếu đồng bộ mạng/replay.

### 3. Tinh chỉnh cảm giác rẽ, lách va chạm hoặc dãn đội hình
- **Độ tản khi click nhóm / 1 lính**: sửa `spacing` & `GoldenAngle` trong `SimWorld.Orders.cs` (`IssueOrder`, `SingleDeOverlapRadius = 20f`).
- **Độ mượt tránh nhau / né trước**: chỉnh `lookPad = 14f`, ngưỡng `maxBrake = spd * 0.45f`, và trọng số `pushWeight` trong `SimWorld.Physics.cs` (`ComputeUnitSeparation`).
- **Lệnh giữ quân / chống vây nhà**: chỉnh `arriveR` trong `ResolveNonMoveOrder` (`SimWorld.Physics.cs`) và `crowdedArrived` trong `SimWorld.Movement.cs`.

---

## 6. Đối chiếu Game Gốc

| Thành phần Clone | Tương ứng `game-lib.jar` | Ghi chú parity |
|---|---|---|
| `UnitStore` SoA 65K | Các field trong `units/am.java`, `units/y.java` | Thay OOP object graph bằng SoA tách `PrevPos`/`Pos` để chạy `50,000` quân `< 16.6ms` với `0 GC` |
| `StepHeadingWithAccel` & `MoveSlidingMode` | `units/y.a(float)` & `a(FFZZ)` | Giữ nguyên hệ số `1.41f`, drag `0.05`, góc mở ga `89°/46°/20°` và đảo chiều `ReverseSpeedPercentage` |
| `ComputeUnitSeparation` & yield | `units/y.a(am, float, boolean)` (`bZ`/`ca`/`ay()`) | Tái tạo cơ chế unit đứng yên nhường unit đang chạy (`1.7x–5.0x`) + mở rộng thêm lookahead `14px` & né phải tiếp tuyến chống khóa chết 180° |
| `SpatialHashGrid` 2 plane | Partition 2D + check `bU` (`h()`) domain | Chỉ va chạm cùng plane Air hoặc cùng `GetDomainMask` Land/Water (`Hover` giao cả 2) |
