# PHASE 07 — Thay Thế 100% Hệ Chiến Đấu: 48+8 Skill, 8 Archetypes, 29 Buffs, Projectiles, VFX & Floating Damage

> **Hướng dẫn chạy**: Dán toàn bộ nội dung file này vào **Session Chat #7 (mới sạch)** sau khi Phase 06 đã PASS.

---

## Prompt Gửi Cho Agent (Session #7)

Bạn là kỹ sư hệ thống chiến đấu thực hiện **Phase 07/10**: thay thế toàn bộ hệ thống đánh nhau/đạn/buff/VFX cũ bằng **100% Hệ Chiến Đấu Skill-Based** (`SkillExecutor`, `SkillCatalog`, `BuffSystem`, `ProjectileSystem`, `VfxSystem`) được thiết kế lại chuẩn SoA `0-alloc` chạy `30Hz` trong `SimWorld.Step` và render GPU batch `60–144+ FPS` — hoạt động đồng bộ cho **Dân tự farm/tự vệ, Lính RTS, Tướng, 20 phe AI, và giao tranh PvE với Quái/Boss**.

> **Quy tắc đặt tên sạch**: Không dùng từ `kpah` hay `hso` trong bất kỳ file, folder, namespace, class, struct, hàm, hay shader mới nào (`ActorBuffCooldownStore.cs`, `ActorSkillCombatSystem*.cs`, `RealmProjectilePool.cs`, `RealmVfxAndPopupStore.cs`, `RwVfxRenderer.RealmBatch.cs`, `RealmPhase07SkillCombatTests.cs`).

### 1. Tài liệu & Source bắt buộc đọc trước khi làm
1. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\migration_kpah\00_MASTER_MIGRATION_PLAN.md`.
2. Đọc `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\docs\handbook\06_COMBAT_PROJECTILES_VFX_AND_AUDIO.md`.
3. Đọc nguồn tham chiếu (CHỈ ĐỌC) tại `E:\Download\kpah\kpah_on_hso_map\godot_desktop_build\`:
   - `Core\Combat\CombatSchemas.cs`
   - `Core\Combat\SkillCatalog.cs` (công thức `CalculateDamage`: Miss/Blind/Dodge, Attack/Defense/MagicDefense, Crit, Bạo Kích, Xuyên Giáp, `damagePercentByLevel`)
   - `Core\Combat\BuffSystem.cs` (toàn bộ 21 `BuffKind` & 29 buffs trong `buffs.json`, DoT Poison/DeepWound, Stun/Freeze/Petrify, Electrified, ThornsReflect, MpShield, Lifesteal, Passive buffs)
   - `Core\Combat\SkillExecutor.cs` (đọc ĐỦ — toàn bộ `PendingCastRelease`, `PendingMultiBurst`, `PendingIceRainWave`, `PendingCung5Lift`, `KiemType3Angles`, 8 `SkillArchetype`s, windup-release timing, auto-approach, `consumesElectrified`, `detonatesPoison`, `lifestealPercentByLevel`)
   - `Core\Combat\ProjectileSystem.cs` (đọc ĐỦ — `MagicLogic` fixed-point accel `va`, `Homing16`, `HelixWave` song long + trail phía sau đầu rồng, `SkyRain` mưa băng chéo + kiếm rơi + thiên thạch, `GroundNova`, `BeamRay` tia sét jagged)
   - `Core\Combat\VfxSystem.cs` (Low/High effects, `classicEffects`, `d_effect`, `hieuung`, `ScheduledExpandingRing`, `ScheduledStalagmiteWave`, `FloatingTextInstance`)
   - `Godot\KpahCombatRenderer2D.cs`
4. Đọc đích hiện tại trong `E:\Download\Rusted.Warfare.RTS\RustedWarfareClone\`:
   - `src\SimCore\Combat\CombatSystem*.cs`
   - `src\SimCore\ProjectileStore.cs`
   - `src\Rendering\Vfx\RwVfxRenderer*.cs`
   - `src\SimCore\Actors\ActorProfileStore.cs` & `ActorMotionSystem.cs` (Phase 04 & 05)

### 2. Nhiệm vụ chi tiết (100% Skill Combat Parity ở Quy Mô RTS)

#### A. SoA Buff & Cooldown Store (`src/SimCore/Combat/ActorBuffCooldownStore.cs`)
- Lưu toàn bộ cooldown skill & buff đang hoạt động của từng thực thể (Dân, Lính, Tướng, Quái) trong mảng phẳng cố định (`0-alloc`):
  - `SkillCooldowns` (`Capacity * 12` `float` cho 11 skill phái + 1 skill bang).
  - Fixed-size active buff slots per entity (`MaxActiveBuffsPerActor = 8` trong mảng phẳng `ActorActiveBuff[Capacity * 8]`): hỗ trợ trọn vẹn **29 buff/debuff từ `buffs.json`** và đủ 21 `BuffKind` (`Stun`, `Poison`, `DefenseUp`, `AttackUp`, `DodgeUp`, `Petrify`, `Freeze`, `ArmorBreak`, `Blind`, `DeepWound`, `Electrified`, `ThornsReflect`, `MpShield`, `HpMpBoost`, `CurrentHpDamage`, `PoisonArrow`, `MaxHpRegenPassive`, `ArmorPiercePassive`, `MaxMpDamagePassive`, `PoisonCritPassive`, `ClanBuff`).
  - Tính `BuffModifiers` nhanh O(1) không cấp phát heap với **đúng 100% công thức `BuffSystem.cs`**:
    - `PeriodicIntervalSec = 1.0s` cho `Poison` (trừ `Math.Max(1, b.Value)`) và `MaxHpRegenPassive` (chỉ hồi `b.SecondaryValue` khi không bị đánh trong `>= 10.0s`).
    - `ThornsReflect`: `reflectChance = 25 + (level - 1) * 5`, `reflectDmg = SecondaryValue`, giảm sát thương `Value`.
    - `ArmorPiercePassive`: `armorPiercePct += Value`, `trueFlat += 10 + (level - 1) * 2`, `trueAtkPct += 2`.
    - Khóa hành động khi dính `Stun` / `Freeze` / `Petrify`; vẽ aura buff trên nhân vật theo `BuffDefinition.EffectId` & `IsCenter`!
  - Port hiệu ứng **rung màn hình `CameraController.TriggerShake`**: khi tung skill lớn / Crit / Bạo Kích gần camera (`durationSec = 0.40f, intensityPx = 2.0f`, dao động đối xứng `ShakeOffsetX = sign * amp, ShakeOffsetY = -sign * amp * 0.75f` tắt sạch về `0` không trôi).

#### B. Bộ Thực Thi Kỹ Năng (`src/SimCore/Combat/ActorSkillCombatSystem.cs` + `.Archetypes.cs` + `.AutoCast.cs`)
Port 100% logic từ `SkillExecutor.cs` + `SkillCatalog.CalculateDamage` vào kiến trúc `SimWorld.Step` (dùng pool struct cố định cho `PendingCastRelease`, `PendingMultiBurst`, `PendingIceRainWave`, `PendingAerialVolleyLift` — **0-alloc** và dùng PRNG tất định `MatchSeed` thay cho `Random.Shared`!):
1. **Đủ 8 `SkillArchetype` từ `skills.json` (48 class skills + 8 clan skills)**:
   - `MeleeStrike`: đánh cận chiến, kích slash, multi-hit, knock-up.
   - `HomingBolt`: đạn đuổi 16 góc (`MagicLogic` + `arrows.json` `FrameMap`/`TransformMap` 0..7).
   - `MultiDragonBurst`: bắn liên hoàn nhiều tia/rồng theo góc `KiemType3Angles` (`3..8` tia theo cấp skill `1..10`) hoặc loạt đa đòn.
   - `HelixWave`: song long xoắn ốc (`Skill_AEO_DUA_DAO_5`) kèm chuỗi điểm đuôi (`HelixTrailDot`) vẽ sạch phía sau đầu rồng.
   - `SkyRainAoe`: mưa băng chéo (`Skill_Dua_Type4` + vỡ băng), kiếm treo trời rơi xuống (`Skill_Kiem_Down`), thiên thạch (`ThienThach_Skill`), và tuyệt kỹ **Cung 5 (`Skill_AEO_CUNG_5` — hất tung nhiều mục tiêu treo lơ lửng trên không `SetAirborneKnockZ` rồi bắn 4 loạt tên không trung!)**.
   - `BeamRay`: tia năng lượng / tia sét phân đoạn giật (`BeamChain` nhảy mục tiêu qua `SpatialHashGrid`).
   - `GroundNova`: vòng sóng địa chấn nở dần (`ScheduledExpandingRing`), măng đá (`ScheduledStalagmiteWave`), cột lửa (`Dao5FireColumn`).
   - `SelfBuff`: tự buff bản thân & buff đồng đội gần (`CanBuffAlly` cho đội hình/Quân đoàn RTS!).
2. **Tương Tác Buff Đặc Trưng**:
   - `ConsumesElectrified`, `DetonatesPoison`, `LifestealPercentByLevel`, `ThornsReflect` (kèm popup `Reflect`), `MpShield`.
3. **Auto-Cast AI Theo Cấp Độ & Skill Đã Tự Cộng (`ActorSkillCombatSystem.AutoCast.cs`)**:
   - Dân, Lính, Tướng và 20 phe AI khi vào tầm chiến đấu (hoặc đang farm quái) **tự động chọn skill tốt nhất đã mở khóa** (`SkillLv > 0`, đủ MP, hết Cooldown, ưu tiên `SelfBuff` khi sắp giao tranh, ưu tiên AoE khi `>= 2` địch trong bán kính, ưu tiên skill cấp cao hơn, fallback về skill cơ bản `skillId = 0` khi hết MP/đang hồi chiêu!).
   - Nếu mục tiêu ngoài tầm `skill.Range`, tự kích hoạt **auto-approach** chạy tới đủ tầm rồi mới phóng chiêu kèm animation `StartAttack` (`attackTickCount` & `releaseTick` chính xác).
   - Hỗ trợ người chơi bấm phím nóng kỹ năng (`Q/W/E/R` hoặc `1..6`) để tung đúng skill cho đơn vị/nhóm đang chọn!
   - Khi hạ gục địch/quái: thưởng ngay XP (và chia nhẹ XP cho đồng đội hỗ trợ) qua `ActorProgressionSystem.GrantExp(...)`.

#### C. Pool Đạn & Hệ VFX (`RealmProjectilePool.cs` + `RealmVfxAndPopupStore.cs` + `RwVfxRenderer.RealmBatch.cs`)
1. **Pool Đạn (`MaxRealmProjectiles = 16,384` struct phẳng `0-alloc`)**:
   - Port 100% toán học quỹ đạo từ `ProjectileSystem.cs` (`VaFixed`, `+1024/tick` tối đa `8192`, `HelixWave`, `SkyRain`, `IceShard`, `SwordDrop`, `MeteorDrop`, `BoulderArc`, `Dao5FireColumn`, `BeamRay` jagged lightning) tích hợp liên tục theo `dt` + nội suy `renderAlpha`.
2. **VFX Low/High Layers & `d_effect`/`hieuung`**:
   - Tách 2 `MultiMeshInstance2D` vẽ từ `RealmSpriteAtlas`:
     - **`_realmLowVfxMesh`** (`ZIndex` nằm DƯỚI nhân vật — vòng đất, aura skill, ground nova, măng đá).
     - **`_realmProjMesh`** & **`_realmHighVfxMesh`** (`ZIndex` nằm TRÊN nhân vật — mũi tên/chưởng 8 phép biến đổi `SpriteTransform 0..7`, nổ trúng đích `classicEffects`, `d_effect` multi-part, `hieuung`, mưa băng/thiên thạch).
   - **Tia sét & Beam**: vẽ batched trên Canvas/Mesh theo `CombatBeamDrawOp`.
   - **Floating Damage & Status Popups (`MaxPopups = 256` pool `0-alloc`, tự throttle khi đánh lớn)**: `Normal`, `Crit`, `Miss`, `Heal`, `TrueDamage`, `Reflect`, `Execute`, `Status`, + `"LÊN CẤP!"` vàng rực!
   - Gắn âm thanh SFX tương ứng qua `RwAudioManager`.

### 3. Yêu cầu Kiểm Chứng Bắt Buộc (Verification Gate)
1. Tạo `tests/AetherCrown.Tests/RealmPhase07SkillCombatTests.cs`:
   - Test đủ **8 `SkillArchetype`** (`MeleeStrike`, `HomingBolt`, `MultiDragonBurst`, `HelixWave`, `SkyRainAoe`, `BeamRay`, `GroundNova`, `SelfBuff`) với dữ liệu thật từ `skills.json` cho cả **5 phái Ngũ Hành**.
   - Test riêng tuyệt kỹ treo không trung (`Skill_AEO_CUNG_5`): mục tiêu bị nâng `JumpZ < 0` treo trên không rồi nhận loạt đòn tên không trung trước khi rơi xuống.
   - Test các cơ chế Buff: `Stun`/`Freeze` khóa hành động, `Poison` + `DetonatesPoison`, `Electrified` + `ConsumesElectrified`, `ThornsReflect`, `MpShield`, `Lifesteal`.
   - Test **Auto-Cast & Kill -> XP -> LevelUp**: 2 đội nhân vật đánh nhau tự dùng skill đã mở, nhận XP, lên cấp và mở thêm skill mới.
   - Test **0-Alloc & Determinism**: chạy 600 ticks giao tranh 200 vs 200 nhân vật xả skill liên tục -> **0 bytes** heap alloc trong hot path & checksum trạng thái trùng khớp 100% giữa 2 lần chạy cùng `MatchSeed`.
2. Chạy build & test:
   ```powershell
   dotnet build .\AetherCrown.csproj -c Release
   dotnet run --project .\tests\AetherCrown.Tests\AetherCrown.Tests.csproj -c Release
   ```
3. Cập nhật `docs/handbook/06_COMBAT_PROJECTILES_VFX_AND_AUDIO.md` và `00_INDEX_AND_INVARIANTS.md`.

### 4. Báo cáo bàn giao cuối Session #7
Báo cáo: xác nhận 48 class skills + 8 clan skills + 29 buffs + 8 archetypes hoạt động đầy đủ, thời gian `CombatStep` ở 400 nhân vật xả skill, kết quả 0-alloc & `ALL TESTS PASSED`.
