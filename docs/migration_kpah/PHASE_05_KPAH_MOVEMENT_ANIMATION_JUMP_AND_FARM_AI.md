# PHASE 05 — Thay Thế 100% Logic Di Chuyển, Chạy Nhảy (JumpZ/KnockZ), Cưỡi Thú, Pet, Animation & AI Farm

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #5 (mới sạch)** sau khi **Phase 04B (Dọn Tên Sạch)** đã PASS.

---

## Prompt Gửi Cho Agent (Session #5)

Bạn là kỹ sư gameplay & physics thực hiện **Phase 05/10**: thay thế **100%** logic di chuyển, chạy, nhảy/hất tung, cưỡi thú, pet bám đuôi, máy trạng thái animation (`Idle/Walk/Ride/Attack/Dead`), và vòng lặp **dân tự farm tài nguyên + săn quái lên cấp** trong `RustedWarfareClone` bằng logic chuẩn 1:1 từ source tham chiếu, chạy Data-Oriented SoA `30Hz` `0-alloc`.

> **Quy tắc đặt tên sạch**: Không dùng từ `kpah` hay `hso` trong bất kỳ file, folder, namespace, class, struct, hàm, hay test mới nào (`ActorMotionStore.cs`, `ActorMotionSystem.cs`, `ColonySimulationSystem.FarmHuntAi.cs`, `RealmPhase05MotionFarmTests.cs`).

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md` (đặc biệt **§4.3 Hằng số 1:1**).
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\03_SIMCORE_MOVEMENT_AND_PHYSICS.md` và `10_CITIZEN_COLONY_LIFE.md`.
3. Đọc nguồn tham chiếu (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\Character\CharacterAnimator.cs` (đọc đủ 501 dòng — toàn bộ FSM, single-step anti-leg-freeze, distance speed boost, 4-dir `DirectionFromDelta`, `StandFrames`, `RunFramesWalk`, `RunFramesRide`, `attackSteps` 8/15/16/18/20 ticks, `LightFrames`, `AuraFrameIndex`)
   - `Core\Companion\MountSystem.cs` (đọc đủ 352 dòng — `SpeedBonusPxPerLevel = 20f`, `DefaultMountStepSec = 0.15`, gallop frame `1` ngay khi bắt đầu chạy chống trượt cứng, `IsFlying` hover tại chỗ, `FlyBobBody`/`FlyBobWeapon`, Dragon & SpiritBeast frame)
   - `Core\Companion\PetFollower.cs` (đọc đủ 305 dòng — `Idle/Follow/Return`, `FollowRadius`, `MaxDistanceX/Y`, sinusoidal `CurrentBobOffsetY`, anchor phía sau chủ theo 4 hướng)
   - `Core\World\CollisionGrid.cs` (đọc đủ 313 dòng — `TrySlideMove` axis-sliding)
   - `Core\World\MonsterController.cs` (đoạn `KnockZ`, `_knockDz`, `TriggerKnockUp`, `SetAirborneKnockZ` — vật lý nhảy / hất tung trên trục Z)
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\SimCore\World\SimWorld.cs`, `SimWorld.Movement.cs`, `SimWorld.Physics.cs`, `SimWorld.CrowdAvoidance.cs`
   - `src\SimCore\Colony\ColonySimulationSystem.Citizens.cs` & `.Lifecycle.cs`
   - `src\SimCore\Actors\ActorProfileStore.cs` & `ActorProgressionSystem.cs` (đã chuẩn hóa tên sạch ở Phase 04B)

### 2. Nhiệm vụ chi tiết (Thay Thế Hoàn Toàn Logic Di Chuyển, Nhảy, Animation & Farm)

#### A. SoA Animation, Vận Động, Nhảy/Hất Tung, Thú Cưỡi & Pet (`src/SimCore/Actors/ActorMotionStore.cs`)
Lưu toàn bộ trạng thái động học trong mảng phẳng `0-alloc` (cho cả `UnitStore[65536]` và `VisualCitizenSlot[MaxVisualCitizens]`):
```csharp
public struct ActorMotionState // value type thuần, 0-alloc
{
    public byte AnimState;        // 0=Idle, 1=Walk, 2=Ride, 3=Attack, 4=Dead
    public byte Direction;        // 0=Down, 1=Up, 2=Left, 3=Right (4 hướng)
    public byte CharFrame;        // 0..5
    public byte WeaponFrame;      // 0..7
    public byte MountFrameIndex;  // 0..N
    public byte LightFrameIndex;  // xoay vòng LightFrames
    public byte AuraFrameIndex;   // 0..9
    public byte ActiveSplashType; // slash variant của đòn đang đánh
    public byte WasMoving;        // chống trượt cứng trên ngựa/hổ & chống đóng băng chân
    public byte IsJumpingOrAir;   // 0=mặt đất, 1=đang nhảy/hất tung, 2=treo không trung
    public ushort AnimTickIndex;
    public ushort AttackTickIndex;
    public ushort ActiveAttackTickCount; // 8 / 15 / 16 / 18 / 20
    public ushort LightTick;
    public float AnimStepAccum;   // tích lũy bước 20Hz (0.05s)
    public float MountStepAccum;  // tích lũy bước 0.15s (DefaultMountStepSec)
    // Nhảy & Hất tung (trục Z ảo vẽ dịch lên Y khi render):
    public float JumpZ;           // <= 0 (âm là bay lên cao khỏi mặt đất)
    public float JumpVz;          // vận tốc trục Z
    public float JumpCooldownSec; // nhảy vượt chướng ngại / nhảy vui / nhảy né đòn
    public float HitFlashSec;     // 0.30s chớp trắng 20Hz khi trúng đòn
    // Trạng thái Pet Follower gắn liền với chủ (0-alloc, không cần object riêng):
    public float PetX, PetY, PrevPetX, PrevPetY;
    public float PetBobOffsetY;
    public float PetSineTime;
    public float PetAnimAccum;
    public byte PetDirection;     // 0..3
    public byte PetMotionState;   // 0=Idle, 1=Follow, 2=Return
    public byte PetFrameIndex;
    public byte PetInitialized;
}
```

#### B. Port 1:1 `CharacterAnimator` + `MountSystem` + `PetFollower` sang `src/SimCore/Actors/ActorMotionSystem.cs` (0-Alloc)
1. **Di Chuyển & Chạy 1:1 (Thay thế hoàn toàn gia tốc xoay thân kiểu xe tăng cũ)**:
   - Nhân vật **không quay đầu chậm kiểu xe tăng (`TurnRate`/`Body-Angle Gate`/`MoveSlidingMode`)**!
   - Thay thế nhánh di chuyển trong `SimWorld.Movement.cs` (cho mọi unit có `ActorProfileData.IsEnabled`) và `ColonySimulationSystem.MoveTowards` (cho mọi dân) bằng **đúng 100% hằng số & công thức từ `CharacterAnimator.cs` + `MountSystem.cs` + `CollisionGrid.cs`**:
     - **Tốc độ đi bộ cơ bản**: `DefaultBaseWalkSpeedPxPerSec = 80f px/s` (`4 px/tick @ 20Hz` chuẩn `char.js`, chuẩn hóa vector chéo không cộng dồn 2 trục, không cộng distance-boost vào đi bộ).
     - **Tốc độ cưỡi thú (`MountSystem.cs:15, 80-84`)**: `80f + ActiveMount.SpeedBonus * 20f px/s` (`120..180 px/s`, `SpeedBonusPxPerLevel = 20f`) giúp cưỡi thú luôn nhanh hơn rõ rệt (`1.50x–2.25x`) so với đi bộ. Khi `ActiveMount.IsFlying == true`, bay lướt không bị chậm nước nông.
     - **Khóa di chuyển khi `Dead` hoặc `Attack`**: khớp 1:1 `CharacterAnimator.UpdateMovement`.
     - **Hướng 4 chiều (`DirectionFromDelta`)**: CHÍNH XÁC `MathF.Abs(dx) >= MathF.Abs(dy) ? (dx >= 0f ? Right : Left) : (dy >= 0f ? Down : Up)`.
     - **Trượt biên va chạm 1:1 `CollisionGrid.TrySlideMove`**: kiểm `CanStandAt(x ± HalfWidth, y ± HalfHeight)` với **`HalfWidth = 8f, HalfHeight = 6f`** (`TileSize = 24`), trượt độc lập trục X rồi trục Y, kết hợp tránh cụm công trình Colony + separation nhẹ giữa đồng đội để hàng nghìn nhân vật không dẫm chồng thành 1 điểm mà vẫn giữ nguyên cảm giác di chuyển/tốc độ gốc!
2. **Logic Nhảy, Hất Tung & Bay Lơ Lửng 1:1 (`JumpZ` / `KnockZ`)**:
   - Dùng **đúng 100% phương trình tích phân liên tục 20Hz**:
     - `float tickFrac = dt / 0.05f; JumpZ += JumpVz * tickFrac; JumpVz += 2f * tickFrac; if (JumpZ >= 0f) { JumpZ = 0f; JumpVz = 0f; }`
     - Nhảy thường / trúng đòn nảy (`TriggerKnockUp(doubleJump: false)`): `JumpVz = -4f`, `JumpZ = -3f`.
     - Nhảy cao / hất tung mạnh (`TriggerKnockUp(doubleJump: true)`): `JumpVz = -6f`, `JumpZ = -5f`.
     - Treo lơ lửng không trung (`SetAirborneSuspension(knockZ, suspended: true)`): giữ `JumpZ = MathF.Min(0f, knockZ)` và `JumpVz = 0f` cho tới khi thả rơi!
     - Nhảy chủ động (`TriggerActiveJump` khi dân vui lễ hội / nhân vật nhảy vượt bước / bấm phím nhảy): kích đúng `TriggerKnockUp(doubleJump: true)`.
   - Khi `JumpZ < 0`, bóng đổ vẫn bám mặt đất `(PosX, PosY)` còn toàn bộ thân/mũ/vũ khí/thú cưỡi vẽ lệch lên `PosY + JumpZ`.
3. **Animation FSM 20Hz Chuẩn 1:1 `CharacterAnimator.cs`**:
   - Tích lũy `AnimStepAccum += dt` với bước `0.05s` (`20 FPS`) hoàn toàn độc lập với tốc độ tick `30Hz` của `SimWorld`:
     - **Idle**: chạy vòng `ClassesConfig.StandFrames`.
     - **Walk**: ngay tick đầu khi chuyển từ đứng sang chạy, nhảy thẳng vào `RunFramesWalk[0]`, lặp vòng `RunFramesWalk`, `WeaponFrame = ClampWeaponIdleFrame(CharFrame)`.
     - **Ride**: `CharFrame = 0`, `WeaponFrame = 0`; khi bắt đầu chạy với thú mặt đất (`!IsFlying`) nhảy ngay vào `MountFrameIndex = 1`, mỗi `0.15s` tăng `(MountFrameIndex + 1) % mount.FrameCount`. Nếu `IsFlying` (Phượng Hoàng/Hạc/Rồng) thì đập cánh liên tục kể cả lúc đứng yên!
     - **Attack**: chạy chính xác `attackSteps` theo `classes.json` và 5 profile tick `8 / 15 / 16 / 18 / 20` (`CharFrame 4..5`, `WeaponFrame 4..7`), xong `ActiveAttackTickCount` tự trả về `Idle` hoặc `Ride`!
     - **Dead**: khóa `AnimState = Dead`, `CharFrame = 0`, `WeaponFrame = 0`.
     - **Light & Aura**: mỗi 2 tick animation tăng `LightFrameIndex` và `AuraFrameIndex` (`0..9`).
4. **Pet Follower 42 Loài (`StepPetFollower`)**:
   - Với mọi nhân vật có `PetIndex >= 0`: chạy đúng thuật toán `PetFollower.Update` (lưu `PrevPetX/Y` trước khi update để nội suy 60–144 FPS): bám theo anchor sau lưng chủ theo `Direction`, nhảy trạng thái `Idle -> Follow -> Return`, dao động hình sin `PetBobOffsetY = sin(2π * f * t) * amp`, cập nhật `PetFrameIndex` từ `StandFramesPerDir`/`MoveFramesPerDir`.

#### C. Thay Thế Logic Farm Của Dân & Quân (`src/SimCore/Colony/ColonySimulationSystem.FarmHuntAi.cs`)
Thay vòng lặp dân cũ bằng **AI Đời Sống + Farm + Săn Quái Lên Cấp RTS**:
1. **Trạng thái Dân Mở Rộng (`CitizenState`)**: giữ đầy đủ nhu cầu Colony (`Eat -> Kitchen`, `Rest -> Tent`, `Dance -> DanceFloor`, `Heal -> HospitalSanctum`, `PickFlower/CarryFlower/GiftFlower/TentHeart` kết đôi sinh con `Lv 1` giới tính ngẫu nhiên, `Strike`, `Flee`), và bổ sung/nâng cấp:
   - **`FarmResource`**: dân đi tới ruộng `Farm4Season` / cây / mỏ tài nguyên gần làng, chạy animation **vung vũ khí/dụng cụ (`Attack` 8-tick)** để thu hoạch Rations/Alloy/AetherFuel và **nhận XP tăng cấp liên tục từ `Lv 1`**.
   - **`AutoHuntMonster` (Tự động đi Farm Quái Lên Cấp)**:
     - Dân trưởng thành (`Age >= 12` hoặc đạt `Lv >= 1` khi làng đủ ăn, ưu tiên `MilitiaSoldier`/`HealerMage` hoặc dân nhàn rỗi) tự kéo ra **vùng bãi quái phù hợp cấp độ (`|mob.Level - citizen.Level| <= 8`)** quanh làng để **auto-farm quái**!
     - Khi tiếp cận quái: chuyển sang trạng thái `Attack` (tạo interface `IActorAttackTrigger` + basic melee/ranged hook sạch để Phase 07 cắm trọn bộ 48+8 skills vào mà không sửa lại AI!).
     - Khi HP `< 35%` hoặc Đói `>= 75` hoặc Mệt `>= 80`: tự chạy về làng ăn/nghỉ/hồi máu.
     - Khi hạ quái / hoàn thành đợt farm: nhận XP -> tự lên `Lv 2, 3, ..., 50, 100` -> tự cộng skill -> tự lên giáp/vũ khí/thú cưỡi/pet!
2. **Tích hợp vào `SimWorld.Step`**:
   - Bước `ActorMotionSystem.StepUnits(this, dt)` song song (`Parallel.For` khi `ActiveCount > 512`, `0-alloc`) và `StepCitizens(this, dt)` trong mỗi fixed tick `30Hz`.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/RealmPhase05MotionFarmTests.cs`:
   - Test **ActorAnimator Parity**: single-tick walk bắt đầu ngay ở `RunFramesWalk[0]`, đủ 5 profile attack (`8/15/16/18/20` ticks), chuyển `Ride` khi có thú cưỡi (ngựa nhảy frame `1` ngay khi chạy, phượng hoàng đập cánh khi đứng yên).
   - Test **Jump & KnockZ Physics**: `TriggerJump` / `TriggerKnockUp` / `SetAirborneSuspension` khớp đúng công thức 20Hz.
   - Test **Pet Follower**: chủ chạy `300px` -> Pet chuyển `Follow/Return` và đuổi kịp + `PetBobOffsetY` dao động đúng.
   - Test **Citizen Lv1 Farm -> Level Up**: chạy 1,800 ticks mô phỏng 1 làng có 20 dân `Lv 1` -> dân tự di chuyển/vung vũ khí farm, tăng XP lên `Lv >= 2`, tự cộng skill.
   - Test **0-Alloc & Determinism**: `StepUnits` + `StepCitizens` trên 2,000 nhân vật tiêu tốn **0 bytes** heap allocation và kết quả vị trí/frame giống hệt 100% giữa 2 lần chạy cùng `MatchSeed`.
2. Chạy build & test:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/03_SIMCORE_MOVEMENT_AND_PHYSICS.md`, `10_CITIZEN_COLONY_LIFE.md`, và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #5
Báo cáo: xác nhận 100% logic di chuyển/nhảy/animation/mount/pet/farm đã thay thế, số `ms/tick` của `StepUnits` ở 2,000 nhân vật, kết quả 0-alloc & `ALL TESTS PASSED`.
