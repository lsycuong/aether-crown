# 06 — Combat, Projectiles, VFX & Audio

> **Trạng thái**: `[Hoàn chỉnh — đã đối chiếu 1:1 với code thực tế trên đĩa]`

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/SimCore/ProjectileStore.cs` (`Capacity = 32,768`, SoA `ProjectileKind` + Aether status/crater/heal/SkyPiercer fields)
- `src/SimCore/Combat/CombatSystem.cs` (event structs, turret SoA buffers, sharded lists, defense grid buffers)
- `src/SimCore/Combat/CombatSystem.Targeting.cs` (`Step` pipeline 5 pha pre-bound 0-alloc, submarine depth, `BuildProjectileDefenseGrid`, stealth & water rules)
- `src/SimCore/Combat/CombatSystem.MeleeRing.cs` (`StepMeleeRingAndRetarget`, vòng trong/ngoài 20/28 slot, đổi mục tiêu sau `0.8s` bị chặn, `ExecuteMeleeCleaveAndCharge`, `ApplyKnockbackImpulse`)
- `src/SimCore/Combat/CombatSystem.Turrets.cs`, `CombatSystem.Turrets.Fire.cs` (`MaxTurretsPerUnit = 12`, `StepUnitTurretsAndTargeting`, `ComputeLeadPoint`, `FireTurretShot`)
- `src/SimCore/Combat/CombatSystem.Projectiles.cs` (`EmitShotIntentsSharded`, `StepProjectilesParallel` pre-bound 0-alloc, `DetonateProjectile`)
- `src/SimCore/Combat/CombatSystem.Damage.cs` (`ApplyDamage`, `ApplySingleHit`, `GrantKillVeterancyAndCommanderXp`)
- `src/SimCore/Combat/CombatSystem.Synergies.cs` (`DamageMultiplierMatrix` 5x5, `StepStatusesAndHazards`, `ApplyStatusEffect` + ICD, `CanTriggerCombo`)
- `src/SimCore/Combat/CombatSystem.Synergies.Eval.cs` (`ApplySingleHitWithSynergy`, `EvaluateCombatCombos` 12 combo, `ApplyTerrainScarOnImpact` 4 tàn dư chiến trường)
- `src/SimCore/Combat/CombatSystem.Defense.cs` (`TryInterceptNormalProjectileGrid`, `TryInterceptNukeFast`, fallback non-grid)
- `src/SimCore/Combat/CombatSystem.SaveLoad.cs` (`ExportState` / `ImportState` toàn bộ turret, đạn, wrecks, scorch)
- `src/Rendering/Vfx/RwVfxRenderer.cs` (Projectile `MultiMesh`, VFX pool, muzzle flash, builder nano beams, 6 status tint/FX)
- `src/Rendering/Vfx/RwVfxRenderer.Sprites.cs` (`512x512` projectile atlas `8x8` gồm `assets/vfx/proj_*.png`, `512x512` scorch/scar atlas `4x4`)
- `src/Rendering/Vfx/RwVfxRenderer.CustomEffects.cs` (runtime `[effect_*]`, `DrawTexturedBeam`, `DrawAnimatedLightning`)
- `src/Rendering/Vfx/RwVfxRenderer.Displacement.cs` (`BackBufferCopy` bounded `CopyMode.Rect`, pool `12` shockwave, `EmitWaterWakes`)
- `src/Audio/RwAudioManager.cs` & `src/Audio/RwMusicStateMachine.cs` & `shaders/rw_post_displacement.gdshader`
- `src/SimCore/Combat/ActorBuffCooldownStore.cs` + `.Modifiers.cs` + `.SaveLoad.cs` (`Capacity = 74,240` Unit+Citizen+WorldMonster, `12` cooldown slots & `8` buff slots/actor, đủ `21` `BuffKind` & `29` buffs `buffs.json`, dense 0-alloc O(active), `ActorSaveCodec` v15)
- `src/SimCore/Combat/ActorSkillCombatSystem.cs` + `.Archetypes.cs` + `.AutoCast.cs` + `.ActorBridge.cs` + `.HitResolution.cs` + `.TargetAndCast.cs` + `.PendingWaves.cs` + `.SaveLoad.cs` (`48` skill phái + `8` skill bang, đủ `8` `SkillArchetype`, công thức sát thương/crit/xuyên giáp/bạo kích 1:1, `Skill_AEO_CUNG_5` hất tung + 4 loạt tên không trung, Auto-Cast AI + hotkeys `Q/W/E/R` & `1..6`, Kill/Assist XP)
- `src/SimCore/Combat/RealmProjectilePool.cs` + `.Impact.cs` + `.Step.cs` + `.SaveLoad.cs` (`MaxRealmProjectiles = 16,384`, `32,768` helix trail dots, `512` jagged beams, `MagicLogic` `vaFixed`, `HelixWave`, `SkyRain`, `GroundNova`, `BeamRay`)
- `src/SimCore/Combat/RealmVfxAndPopupStore.cs` + `.Update.cs` + `.SaveLoad.cs` (`4,096` Low + `4,096` High VFX, `512` `d_effect`/`hieuung`, `512` expanding rings, `512` stalagmites, `256` zero-alloc floating popups, camera shake events)
- `src/Rendering/Realm2D/RealmCombatAtlasCache.cs` & `src/Rendering/Vfx/RwVfxRenderer.RealmBatch.cs` + `.RealmOverlay.cs` (3 GPU `MultiMeshInstance2D` layers `ZIndex 2/6/7`, 8-transform `SpriteTransform 0..7`, buff auras, batched beams & popups)
- `src/Rendering/RwCamera.cs` (`TriggerShake` / `UpdateShake` đối xứng không trôi `Position`)
- **Điểm nối caller**: `src/GameBootstrap.cs`, `src/Game/GameBootstrap.{Match,Input,Hotkeys,QaSiege}.cs`, `src/SimCore/World/SimWorld.{cs,Physics.cs}`, `src/SimCore/Actors/ActorMotionSystem.UnitStep.cs` (khóa CC `Stun`/`Freeze`/`Petrify`), `src/SimCore/Colony/ColonySimulationSystem.FarmHuntAi.cs` (dân tự farm/săn quái bằng skill), `src/UI/RwGameSettings.cs`

## Điểm tham chiếu bản gốc (READ-ONLY)
- `game-lib.jar`: `com.AetherCrown.rts.game.f` (đạn, `LargeHitEffect` & `shockwave_normal_256` scale `0.5 -> 3.5`, `u_offset_by = 0.12 * zoom`), `com.AetherCrown.rts.game.units.y` (`bV` turret array, `warmup`, `linkDelay`, tàu ngầm ẩn/nổi & bắn mặt nước), `gameFramework.d` (`post_displacement.frag`), `gameFramework.a.e` (`a(...)` cutoff `1.72f * halfW` + zoom scale), `gameFramework.am` & `at` (`music/starting`, `music/buildup`, `music/attacked`), `SettingsEngine` (`masterVolume`, `gameVolume`, `interfaceVolume`, `musicVolume`).
- `game_data/res/raw/` (30 SFX gốc), `game_data/assets/music/{starting,buildup,attacked}/` (9 stem `.ogg`), `game_data/res/drawable/` (`explode_big*`, `flame.png`, `projectiles*`, `scorch_mark*`, `shockwave*`).

---

## 1. Tổng quan Luồng Chiến đấu -> Đạn -> Sát thương -> VFX/SFX

Mỗi tick SimCore (`30Hz`, `dt = 1/30f`), sau `Economy.Step`, `SimWorld.Step` gọi `CombatSystem.Step(world, registry, dt)` gồm **5 bước nối tiếp 0-alloc** (pre-bound delegate `_targChunkAction`, `_projChunkAction`):
0. **Melee Attack Ring & Blocked Retarget** (`StepMeleeRingAndRetarget`): reset bitmask chạm trước đó, gán slot vòng trong (`<= 20`) / vòng ngoài (`<= 28`) quanh mục tiêu theo góc tiếp cận và nâng timer `MeleeBlockedSec` để đổi mục tiêu sau `0.8s` bị kẹt đám đông.
1. **Targeting & Kinematics song song** (`TargetChunkSize = 512`): nếu `numChunks > 1`, `Parallel.For` cập nhật lặn/nổi tàu ngầm (`StepSubmarineDepth`), gom phòng thủ điểm (`_chunkDefenseSlots`), xoay tối đa `12` turret/unit, tìm mục tiêu qua `SpatialHashGrid` (`PrevPos` bất biến) và ghi `ShotIntent` vào `_chunkShotIntents[c]`.
2. **Defense Interception** (`CombatSystem.Defense.cs`): dựng lưới đạn `BuildProjectileDefenseGrid` khi `> 32` đạn để triệt hạ đạn thường (`LaserDefense`, `22f` energy) hoặc Nuke (`AntiNuke`, `1` ammo) với `O(cell)`.
3. **Spawn, Melee Cleave & Instant Beams** (`EmitShotIntentsSharded`): duyệt tuần tự từng chunk để bảo toàn determinism — phát `SoundEvent`, `MuzzleFlash`/`CustomEffects`, spawn đạn hoặc thực thi `ExecuteMeleeCleaveAndCharge` (Cleave nón + Charge Bonus + Knockback) / `ApplyDamageWithSynergy` (`5x5` Matrix, 6 Statuses, 12 Combos).
4. **Integrate & Detonate Projectiles** (`StepProjectilesParallel`) & **Statuses / Hazards / Terrain Scars** (`StepStatusesAndHazards`): tích hợp đạn, kích nổ tuần tự + `ApplyTerrainScarOnImpact`, rồi tick `Burn`/`Corrode` (`2Hz`), `Chill`/`Shock`/`Stagger`/`Sanctified`, hồi Shield (`ShieldRegen`), Cleric `1Hz` cleanse/heal và `SmartGate` khóa cổng tự động trong bán kính `10` tile (`200px`).

Ở tầng **Godot Render (`60–144+Hz`)**:
- `GameBootstrap._Process` rút `Combat.RecentSounds` -> `RwAudioManager.PlayWorldSfx` (cull & rolloff) + `Camera.RecordAlert` cho sự kiện nguy hiểm, đồng thời gọi `StepDynamicMusic(dt, inMatch, CombatIntensity, IsTeamUnderAttack(...))`.
- `RwVfxRenderer._Process` đọc `ProjectileStore` dựng `MultiMesh` nội suy lùi theo `RenderAlpha`, nuốt `Combat.RecentVfx` -> `ActiveVisualFx` hoặc `SpawnDisplacementWave`, bước `StepCustomParticles`, `EmitWaterWakes` (`0.14s`), `SyncScorchMesh`, rồi gọi `QueueRedraw()` chỉ khi thực sự có nội dung vẽ.

---

## 2. Bản đồ File -> Lớp / Hàm trọng tâm

| File | Symbol / Hàm trọng tâm | Vai trò |
|---|---|---|
| `ProjectileStore.cs` | `ProjectileKind`, `Capacity = 32768`, `Spawn`, `Despawn` | SoA 46+ mảng phẳng, free-list stack & dense swap-remove `O(1)` |
| `CombatSystem.cs` | `VfxKind`, `VfxEvent`, `CombatIntensity`, `IsTeamUnderAttack`, `ComputeTurretWorldMount` | Struct sự kiện, mảng SoA turret, shard list pre-alloc, gắn kết parent-turret & recoil |
| `CombatSystem.Targeting.cs` | `Step`, `StepSubmarineDepth`, `BuildProjectileDefenseGrid`, `IsSubmergedVisibleToAlliance`, `CanEngageTarget`, `IsTouchingWater` | Pipeline 4 pha, lặn/nổi, lưới defense `128px`, stealth tàu ngầm & luật bắn mặt nước |
| `CombatSystem.Turrets.cs` | `StepUnitTurretsAndTargeting`, `StepTurretRotation`, `StepIdleTurret`, `ComputeLeadPoint`, `FireTurretShot`, `ResolveFireSfx` | Logic 12 turret độc lập (`MultiTarget`, `Warmup`, `LinkDelay`, `Slave`, `IdleSpin`, `LimitingAngle`), ngắm đón |
| `CombatSystem.MeleeRing.cs` | `StepMeleeRingAndRetarget`, `TryAssignRingSlot`, `FindFreeSlotAlternativeTarget`, `ExecuteMeleeCleaveAndCharge`, `ApplyKnockbackImpulse` | Vòng công thành 20/28 slot + tràn, đổi mục tiêu sau `0.8s` tắc, Cleave nón + Charge + Knockback |
| `CombatSystem.Damage.cs` | `ApplyDamage`, `ApplySingleHit`, `GrantKillVeterancyAndCommanderXp` | Giáp/khiên/hủy unit trước `Despawn`, redirect damage parent, +XP Commander & Morale Corps |
| `CombatSystem.Synergies.cs` | `DamageMultiplierMatrix`, `StepStatusesAndHazards`, `ApplyStatusEffect`, `CanTriggerCombo` | Ma trận `5x5`, hazard lửa/hắc ín `0.5s`, `Burn/Chill/Shock/Corrode/Stagger/Sanctified` + ICD, `SmartGate` `200px` |
| `CombatSystem.Synergies.Eval.cs` | `ApplySingleHitWithSynergy`, `EvaluateCombatCombos`, `ApplyTerrainScarOnImpact` | Front/Flank/Rear, `ShieldWall`, `AegisLoadSharing`, `12` combo (`CombosTriggeredCount`), `4` Terrain Scars |
| `CombatSystem.Projectiles.cs` | `EmitShotIntentsSharded`, `StepProjectilesParallel`, `IntegrateProjectileChunk`, `DetonateProjectile` | Emission tuần tự, tích hợp song song pre-bound 0-alloc, nổ splash & scar địa hình |
| `CombatSystem.Defense.cs` | `TryInterceptNormalProjectileGrid`, `TryInterceptNukeFast`, `TryInterceptNormalProjectile`, `TryInterceptNuke` | Phòng thủ Laser & Anti-Nuke (O(cell) khi `> 32` đạn, fallback quét thẳng khi ít) |
| `CombatSystem.SaveLoad.cs` | `ExportState`, `ImportState` | Tuần tự hóa binary đạn, turret SoA, `Wrecks`, `ScorchMarks`, remapping `UnitHandle` |
| `RwVfxRenderer.cs` | `ProcessVfxCore`, `DrawVfxCore`, `DrawTexturedBeam`, `DrawAnimatedLightning` | MultiMesh đạn nội suy, vẽ beam + tia sét 20 đoạn jitter + muzzle flash xoay theo nòng + nano beam builder |
| `RwVfxRenderer.Sprites.cs` | `LoadVfxSprites`, `BuildProjectileAtlas`, `BuildScorchAtlas`, `SyncScorchMesh`, `ResolveProjectileAtlasCell` | Nạp sprite strip, pack atlas `8x8` đạn (`512px`) & `4x4` scorch (`512px`), dirty-check scorch |
| `RwVfxRenderer.CustomEffects.cs` | `StepCustomParticles`, `DrawCustomParticles` | Simulator hạt `[effect_*]` (`Physics`, `AttachedToUnit`, `FadeIn/Out`, pass dưới/trên unit) |
| `RwVfxRenderer.Displacement.cs` | `InitDisplacementPass`, `SpawnDisplacementWave`, `SyncDisplacementBackCopyState`, `EmitWaterWakes` | Pool 12 sóng `rw_post_displacement`, `BackBufferCopy.Rect` cắt theo camera, phát `WaterWake` |
| `RwAudioManager.cs` | `Initialize`, `PlayWorldSfx`, `PlayUiSfx`, `ApplyVolumes`, `StepDynamicMusic`, `ComputeAttenuation` | 16 voice pool, 30 SFX cache, 4 kênh volume, dual-deck `_bgmPrimary`/`_bgmOutgoing` |
| `RwMusicStateMachine.cs` | `InitializeTracks`, `BeginMatch`, `Step`, `SelectNextTrack`, `PickTrackForPhase` | State machine thuần C# (Xorshift32), 3 bucket nhạc, history 4 bài, `[noloop]` & crossfade |
| `rw_post_displacement.gdshader` | `fragment()`, `u_offset_by`, `screen_texture` | Đọc normal R/G quanh `128/255`, dịch `SCREEN_UV` tạo méo không khí/sóng xung kích |

---

## 3. Cơ chế chi tiết

### A. Multi-Turret Độc lập, Tàu Ngầm & Nhắm Đón (`Targeting` + `Turrets`)
- **Trạng thái SoA per-turret**: Mọi unit dự phòng sẵn `MaxTurretsPerUnit = 12` slot trên các mảng phẳng (`TurretCooldowns`, `TurretHeadings`, `TurretTurnVelocities`, `TurretWarmups`, `TurretRecoilElapsed`, `TurretTargetSlots`, `TurretTargetGens`, `_turretOddShot`, `_turretIdleHold`), chỉ lazy-init khi `_initUnitGen[s] != store.Gen[s] || _initUnitType[s] != store.TypeId[s]`.
- **Quét mục tiêu phân tầng (`scanMask`)**: `ScanPlaneTargets` tách 2 plane (`PlaneGround`, `PlaneAir`) dựa trên `UnitCombatCacheFlags` (`CanAttackLand/Air/Underwater`, bỏ qua hoàn toàn string compare mỗi tick). Khi `activeCount > 4096` tự giãn tần suất quét (`scanMask = 3` tức 1/4 tick), `> 12000` giãn còn 1/8 tick (`scanMask = 7`). Lưu ý trong `CombatSystem.Turrets.cs`: các lệnh giữ mục tiêu đồng minh/công trình (`Guard`, `Build`, `Repair`, `Reclaim`, `LoadCargo`) được bảo toàn `store.TargetSlot[s]` — tháp pháo vẫn tự xoay bắn địch nhưng không ghi đè `TargetSlot` của đơn vị.
- **Tách mục tiêu & Kiểu bắn từng nòng**: Nếu `TurretMultiTargeting` bật hoặc `turretCount > 1`, các tháp pháo chia nhau quét qua `multiTargets` xoay vòng `t % multiCount`, kiểm tra từng tháp theo `LimitingRange`, `LimitingMinRange`, `LimitingAngle` (so với `bodyHeading + IdleDir`). Hỗ trợ `Slave` gắn lên parent turret (`AttachedToTurretIndex`), `IdleSpin` (`IdleSpin * DegToRad * 60f * dt`), `ShouldResetTurret` (sau khi `_turretIdleHold` hết `0.35s`), `WarmupSeconds` (hồi `WarmupCallDownRate` trừ khi `WarmupNoReset`), `LinkDelayTurretIndex` (khóa `LinkedBlockedCooldown = 9000f` cho tới khi tháp chính bắn mới mở `0f`), và `BarrelOffsetXOnOddShots` cho nòng đôi so le.
- **Độ cao Tàu Ngầm & Tàng Hình (`StepSubmarineDepth`, `CanEngageTarget`, `IsSubmergedVisibleToAlliance`)**:
  - Submarine tăng tốc lặn (`accel = 0.003 * 3600 * dt`) lên tới `4.8` (khi cách đích `> 2`) hoặc `1.2`; vượt ngưỡng `Height <= -1.0f` gắn cờ `UnitFlags.Submerged` và emit `VfxKind.SubDiveRipple` (chỉ có ngư lôi/đạn `HitsUnderwater` mới chạm được tàu ở `Submerged` hoặc `Height <= -5.0f`).
  - Tàu đang lặn bị giới hạn tầm acqui `<= 195px` và giống hệt `units.y.k()` bản gốc: kẻ tấn công lặn hoặc `!CanAttackNotTouchingWaterUnits` **chỉ đánh được mục tiêu trên mặt nước** (`IsTouchingWater` kiểm `MovementType` Water/Hover/OverCliffWater hoặc tile terrain nước). Sonar đồng minh phát hiện tàu ngầm trong bán kính `max(180, AttackRange, SightRange * 14)`.
- **Lead Targeting (`ComputeLeadPoint`)**: Lặp Newton-style 2 bước (`tHit = clamp(dist / leadSpeed, 0, min(2.5, maxLife * 0.8))`) dùng vận tốc mục tiêu `VelX/VelY`, tắt nếu đạn là beam/sét (`instant`) hoặc `DisableLeadTargeting`.

### B. Projectile SoA, Quỹ đạo, Giáp/Khiên & Parent Redirection (`ProjectileStore` + `Projectiles`)
- **`ProjectileStore`**: Chứa `32,768` slot. `IntegrateProjectileChunk` cập nhật:
  - Tuổi thọ `Life >= MaxLife` -> vào `_projDespawnShards` (không nổ), tránh rác heap.
  - Tăng/giảm tốc tên lửa (`TargetSpeed >= 0f` theo `TargetSpeedAccel * dt`), quỹ đạo đạn cầu (`Vz -= Gravity * dt`, `Z = max(0, Z + Vz * dt)`).
  - Homing theo góc: dùng `TurnSpeedNearRadPerSec` khi khoảng cách bình phương `dSq < 225f` (`15px`), ngược lại `TurnSpeedRadPerSec`; giữ độ lắc `WobbleAmp`/`WobbleFreq` vuông góc vector vận tốc.
  - Trail emit mỗi `TrailRateSec` (`Torpedo` -> `WaterSplash`, còn lại -> `SmokeTrail`). Chạm vùng mục tiêu (`dx^2 + dy^2 <= (Speed*dt + 10)^2`) đẩy vào `_projDetonateShards`.
- **Sát thương & Giảm dần (`ApplyDamage`, `ApplySingleHit`)**:
  - Direct hit kiểm `CanProjectileHitUnit`; Splash quét `PlaneGround` và nếu `HitsAir || AreaHitAirAndLandSameTime` quét thêm `PlaneAir`, falloff tuyến tính chạm sàn `max(0.15f, 1 - d / AreaRadius)`.
  - Nếu trúng unit có `UnitFlags.AttachedToParent`:
    - `RedirectDamageToParentShieldOnly`: hút vào `Shield` của parent (trừ `damage * shieldMult`, bật `ShieldHitTimer = 0.25f`); phần tràn rơi lại vào child.
    - `RedirectDamageToParent`: đổi hẳn `victimSlot = attParentSlot`.
  - Trừ `Shield` trước (phát `VfxKind.ShieldHit`), phần dư trừ `Hp` (có nhân `BuildingDamageMult` nếu là nhà) và cộng dồn `HpDelta` (reset sau `45` tick) để UI/hiệu ứng `showHpChanges` đọc. Cập nhật `LastDamagedTick`, `LastAttackerSlot`, `_lastTeamDamagedTick[victimTeam]` và nâng `CombatIntensity` (`+clamp(damage * 0.008, 0.08, 1.5)`, max `10`, tự giảm `0.45/s` trong `CombatSystem.Step`).
  - Khi `Hp <= 0`: nếu `DisableDeathOnZeroHp` giữ `Hp = 1` + event `TookDamage`; ngược lại ghi `WreckEvent`, sound chết, `Economy.OnUnitRemoved` (gọi trước `store.Despawn`), `KillCount++`, event `KilledAnyUnit` cho attacker, và nếu `NukeOnDeath` thì nổ lan `NukeExplosion` + `ShockwaveDisplacement` + `DamageTreesInRadius`.

### C. Phòng thủ Laser & Anti-Nuke (`CombatSystem.Defense.cs`)
- `CombatSystem.Step` đọc `UnitCombatCacheFlags.LaserDefense` (cần `Energy >= 22f`) và `AntiNuke` (cần `Ammo > 0`).
- Khi `Projectiles.ActiveCount > 32`, `BuildProjectileDefenseGrid` counting-sort đạn thường vào lưới ô `ProjGridCellSize = 128f` và lọc riêng đạn `Nuke` vào `_nukeProjSlots`.
  - **LaserDefense**: chỉ quét các ô trong hình vuông quanh `range` (`NanoRange > 0 ? NanoRange : max(175, MaxAttackRange)`), bỏ qua đạn đồng minh và đạn không thể đánh chặn (`DeflectionPower < 0f` như ngư lôi hoặc Nuke), trừ `22f` energy, emit `LaserIntercept` + `laser_deflect`/`laser_deflect2`.
  - **AntiNuke**: chỉ duyệt `_nukeProjSlots`, tốn `1` ammo, emit `AntiNukeIntercept` + `ShockwaveDisplacement` (`Radius = 90`, `0.4s`) + `laser_deflect2`.

### C2. Melee Attack Ring, 5×5 Counter Matrix, 6 Trạng Thái, 12 Combo & Công Thành Fantasy (`Session #5`)
- **Melee Attack Ring (`CombatSystem.MeleeRing.cs` + `SimWorld.Physics.cs`)**:
  - Mục tiêu được bao quanh bởi tối đa `MaxRingSlotsInner = 20` ô vòng trong (`_ringInnerMask` bitmask `uint`, 0-alloc), tràn sang `MaxRingSlotsOuter = 28` ô vòng ngoài (`_ringOuterMask`, lệch pha nửa góc để xen kẽ hàng giáo), và vòng chờ tràn `tier = 2`. `ResolveNonMoveOrder` lái lính cận chiến về `MeleeSlotX/Y` cho đến khi chạm `GetMeleeEffectiveRange`.
  - Nếu lính ở vòng ngoài/tràn hoặc bị chặn (`vel < 25%` hoặc `StuckTimer > 0.12s`) cộng dồn `MeleeBlockedSec >= 0.8s` (`MeleeBlockedRetargetSec`), `FindFreeSlotAlternativeTarget` đổi ngay sang địch lân cận còn slot vòng trong trống. Đòn cận chiến hỗ trợ `ChargeBonusMult` + `KnockbackPx` (`ChargeCooldownSec = 6s`) và `CleaveRadius` / `CleaveAngleDeg` / `CleaveDamageRatio`.
- **Ma trận Khắc chế `5×5` & Điều kiện địa hình/hướng đánh (`CombatSystem.Synergies.Eval.cs`)**:
  - `DamageType` (`Kinetic, Pierce, Siege, Arcane, SkyPiercer`) × `ArmorClass` (`Light, Medium, Heavy, Fortified, Aegis`): ví dụ `Siege vs Fortified = 1.60x`, `Kinetic vs Fortified = 0.55x`, `Arcane vs Aegis = 1.55x`, `SkyPiercer` vs đơn vị đang bay đạt cap `1.85x`.
  - Hướng đánh: Đánh sườn (`Flank`, `1.15x`), Đánh lưng (`Rear`, `1.25x`, giảm còn `0.85x` hiệu lực khi mục tiêu đang rút lui `CorpsSlot.RetreatTimerSec > 0`), `ShieldWall` giảm `0.75x` trực diện / `0.875x` sườn. `bld_aegis_wall` và `hum_paladin_mech` bật `AegisLoadSharing` chia sát thương AoE sang lính `Aegis` lân cận + phản `15%` sát thương cận chiến; `bld_palisade` nhận `2.0x` sát thương `Burn`; `bld_smart_gate` tự khóa lưới `Land` khi địch vào `<= 200px` (`10` tile) và nhận `2.0x` từ unit `IsSiegeRam`.
- **6 Trạng thái (`UnitStatusFlags`) & 12 Combo Chiến thuật (`ComboKind`)**:
  - `Burn` (`2Hz` DoT, tắt trên nước), `Chill` (`-30%` tốc độ, max `4.5s`/`135t`), `Shock` (ngắt `ShieldRegen`, `10s` ICD chống stun vĩnh viễn), `Corrode` (`2Hz` DoT + trừ giáp), `Stagger` (`Grounded` ép unit bay hạ cánh tạm thời, `14s` ICD), `Sanctified` (gỡ `Burn | Corrode`, giảm `30%` thời gian `Chill`/`Shock`).
  - `12` Combo có cooldown riêng per-unit: `ShatterStrike` (`Chill + Siege/Heavy >= 90`), `ConductiveWet` (`Shock` trên nước -> lan điện `95px`), `ThermalShock` (`Burn + Chill` hoặc ngược lại -> nổ shock nhiệt `70px`), `AcidMeltdown` (`Corrode + Burn` -> rút ngắn burst giáp), `InfernoTarIgnite` (`Burn` + sát thương quanh `bld_oil_trench` -> tạo vũng `TarInferno` `35 DPS + -2 Morale/s`), `ZeroScatterBarrage` (`Stagger + Siege` -> `+15%` AoE), `AegisLoadShare`, `SanctifiedRally` (`hum_cleric` tẩy buff & cộng `+120` shield + `+12` Morale), `SteamVentFlash` (`Overheat + Chill/Water` đẩy lùi `50px`), `CraterDugIn` (`0.80x` thủ cho `Light` đứng yên `>= 60t` trong hố bom), `FlankMoraleBreak`, `HighGroundVolley` (`2` stack `SkyPiercer` dưới `60%` HP hoặc `groundsFlying` kéo tụt đơn vị bay).
- **Tàn dư chiến trường (`Terrain Scars` — `ApplyTerrainScarOnImpact`)**:
  - `BrokenIce` (`Siege >= 150` trên `Frozen` -> biến thành nước `TidalWater` + `BrokenIceScar`), `BridgeRuined` (`Siege >= 120` trên `WaterBridge` -> sập cầu cập nhật `Pathing`), `Scorched` (`Burn` trúng `HasCover` -> đốt rừng tạo vùng lửa `12s` + `ScorchedScar`), `Crater` (`createsCrater` hoặc `Siege` radius `>= 40px` -> `CraterScar` & cung cấp `CraterDugIn`).

### D. VFX MultiMesh, Custom Effects, Wakes & Shader `post_displacement` (`RwVfxRenderer*`)
- **Projectile & Scorch MultiMesh**:
  - `_projMesh` (`rw_unit_instanced.gdshader`) đọc `_projAtlasTex` (`512x512`, `8x8` ô `64px`): ô `0..11` `projectiles.png`, `12..23` `projectiles2.png`, `24..27` `projectiles_large.png`, `28..31` `plasma_shot.png`, `32` glow procedural, `33..63` custom `ProjectileDef.ResolvedImagePath` (cache ngay lên `ProjectileDef.CachedVfxAtlasCell`). Tự nhân đôi `InstanceCount` (max `32,768`) và tự co khi `visibleProj <= InstanceCount / 4` sau `90` frame vắng. Hỗ trợ nội suy ngược `px - Vx * (1 - RenderAlpha) / 30` tránh giật ở 144Hz.
  - `_scorchMesh` (`MaxScorchInstances = 512`, `4x4` ô `128px`: `0..3` `scorch_mark`, `4` `scorch_mark_nuke`, `5` fallback circle): chỉ rebuild GPU buffer khi `(ScorchMarks.Count, Fog.Version, ViewerAlliance, FilterByFog)` thay đổi.
- **VFX 2D Pool & Custom INI Particles**:
  - `_activeFx` (pool `_fxPool`, max `768`) xử lý `Beam` (`beam1..3` + `beam1_start/end` hoặc `ResolvedBeamImagePath`), `Lightning` (chia `10/15/20` đoạn theo cự ly, `LightningJitter[20]` đổi ngẫu nhiên mỗi `0.067s`), `Explosion` (`explode_big`/`explode_big2`), `SmokeTrail`, `MuzzleFlash` (`flame.png` xoay đúng vector `(p1 -> p2)`, kích thước từ `DrawSize * clamp(TurretSize/16, 0.7..2.0)`), `WaterWake`/`WaterSplash`/`SubDiveRipple` (`ripple.png`), và `ShieldHit`.
  - `CustomEffects.cs`: đọc `RecentCustomEffects` thành `_customParticles` (pool `512`), bỏ qua hạt có `!CreateWhenZoomedOut` nếu `_camera.Zoom.X < 0.45f`; hỗ trợ `DelayedStartTimerSeconds`, `AttachedToUnit` (chết theo unit trừ khi `LiveAfterAttachedDies`), nảy vật lý `Vh -= 180 * PhysicsGravity * dt`, và vẽ làm 2 pass `drawUnderUnits: true` (trước VFX) / `false` (sau VFX).
  - `EmitWaterWakes()`: chạy mỗi `0.14s` (`_activeFx.Count < 700`, max `48` hạt/đợt), emit wake khi unit chạy nhanh (`spdSq >= 64`) là `MovementType.Water` hoặc mang `HasSplastEffect` (`splastEffect`) và đang ở trên tile nước.
- **Sóng méo `post_displacement` (`RwVfxRenderer.Displacement.cs` + `shaders/rw_post_displacement.gdshader`)**:
  - Bị khóa ngay nếu `RwGameSettings.ShockwaveDisplacement == false`. Phát sinh bởi `NukeExplosion`, `NukeOnDeath`, `AntiNukeIntercept`, và `LargeHitEffect` có `Direct+Area >= 120 || AreaRadius >= 45`.
  - Node `DisplacementBackCopy` (`BackBufferCopy`, `ZIndex = 8`) + `DisplacementWaves` (`ZIndex = 9`, pool `MaxDisplacementWaves = 12` `Sprite2D`). Chọn texture `shockwave_normal_256` (`Radius >= 150`), `128` (`>= 90`), hoặc `64`; nở đường kính từ `0.22x` -> `1.35x` `BaseWorldSize`; đặt `u_offset_by = (isNukeScale ? 0.12f : 0.06f) * clamp(camZoom, 0.35f, 1.6f)`. Shader lấy `screen_offset = u_offset_by * (sprite_color.rg - 128/255) * texAlpha * modAlpha`.

### E. 4 Kênh Audio, Attenuation & Dynamic Music (`RwAudioManager` + `RwMusicStateMachine`)
- **4 kênh chuẩn `aether_settings.ini`** (nằm ở `RwGameSettings.cs` -> `RwAudioManager.ApplyVolumes`):
  - `GameSfx` = `MasterVolume * GameVolume` (SFX thế giới từ `PlayWorldSfx` / `Combat.RecentSounds`).
  - `InterfaceSfx` = `MasterVolume * InterfaceVolume` (click, chọn, đặt lệnh, lỗi thao tác qua `PlayUiSfx`).
  - `Music` = `MasterVolume * MusicVolume` (áp lên dual deck `_bgmPrimary` & `_bgmOutgoing`).
- **Sound Pooling & World Attenuation**: Nạp đủ 30 file `res/raw/` (hỗ trợ OGG + PCM WAV 8/16-bit), xoay vòng `_sfxPool[16]` (bỏ qua nếu kênh đang `VolumeDb <= -55f` hoặc còn trong `_sfxCooldownMs`: mặc định `65ms`, `25ms` nếu `AlwaysPlay`). `ComputeAttenuation`: `dist > 1.72 * halfW` -> tắt; từ `halfW` đến `1.72 * halfW` giảm tuyến tính; khi `cameraZoom < 0.5f` nhân thêm `clamp(4 * zoom^2, 0.1, 1)`.
- **Dynamic Music (`RwMusicStateMachine`)**: Pure C# không phụ thuộc Godot để unit test trực tiếp (`tests/AetherCrown.Tests`). Chia file `.ogg` theo thư mục `/starting/`, `/attacked/`, còn lại vào `/buildup/`.
  - Đầu trận phát `Starting` (`[noloop]` dùng min-play `10s` + chờ `1.67s` sau kết thúc; bài loop đổi sau `60s`), hết bài tự qua `Buildup`.
  - Khi `inMatch && (playerUnderAttack || HeavyCombatAccumSec >= 1.25f)` (với `CombatIntensity >= 1.0f`): chuyển ngay sang `Attacked` (`AttackedHoldDurationSeconds = 18s`), crossfade tốc độ `0.36/s`; hết `18s` yên ổn tự hạ về `Buildup` với fade chậm `0.18/s`; skip/bắt đầu trận fade nhanh `6.0/s`. Dùng `Xorshift32` chọn bài trong bucket tránh lặp bài hiện tại và `_recentHistory` (4 bài gần nhất, retry tối đa 30 lần).

---

## 4. Hợp đồng Hiệu năng & Các Bẫy (`Gotchas`)

1. **Zero `ConcurrentBag` / Zero Alloc trong `CombatSystem.Step`**:
   - Tuyệt đối không tạo `List`/`ConcurrentBag` hoặc cấp phát delegate mỗi tick: mọi shard kết quả (`_chunkShotIntents`, `_chunkDefenseSlots`, `_chunkDiveRipples`, `_projDetonateShards`, `_projDespawnShards`, `_projTrailShards`) đều pre-alloc theo `MaxTargetChunks`/`MaxProjChunks`.
   - Mọi đọc cache unit (`UnitCombatCacheFlags`, `CachedProjectile`, `CachedShootSfx`, `CachedColorRgba`, `CachedVfxAtlasCell`) phải tính trước ở load-time (`RwUnitRegistry`), **cấm tra string dictionary hay parse hex color** trong vòng lặp 50K unit.
2. **Bẫy `O(N*M)` Defense Scan**: Đừng bỏ `BuildProjectileDefenseGrid` (`128px`). Nếu nhiều trụ `laserDefence` quét toàn bộ 5,000+ đạn đang bay mỗi tick sẽ phá ngân sách `< 16.6ms`.
3. **Bẫy `BackBufferCopy.CopyMode.Viewport` gây sụt GPU Fillrate**:
   - `SyncDisplacementBackCopyState` cố tình dùng `BackBufferCopy.CopyModeEnum.Rect` bao đúng vùng các sóng đang sống (`<= 3` sóng) và giao với `camera.GetVisibleWorldRect()`; nếu cả hình chữ nhật nằm ngoài màn hình thì tắt luôn `Visible = false`. Chỉ khi `> 3` sóng đồng thời mới chuyển sang `Viewport`.
4. **Heavy Battle VFX Throttling & Redraw Check**:
   - Khi `pCount > 1500 || _activeFx.Count >= 384`, `ProcessVfxCore` giảm 3/4 lưu lượng hạt phụ (`SmokeTrail`, `WaterWake`, `MuzzleFlash`) hoặc chặn ở ngưỡng `384`/`768` để giữ `FrameTime`. Luôn kiểm tra `_hadDrawContentLastFrame` trước khi `QueueRedraw()` để màn hình yên tĩnh không bị redraw canvas thừa.
5. **Bẫy thứ tự hủy unit & Determinism**:
   - Trong `ApplySingleHit`, **luôn gọi `world.Economy.OnUnitRemoved` TRƯỚC `store.Despawn(handle)`** để hệ thống kinh tế/attachment vẫn đọc được `TypeId`, `AttachedParentSlot` và phát event `AttachmentRemoved`/`Destroyed` hợp lệ trước khi slot bị ghi đè thế hệ (`Gen`).
   - Toàn bộ phần sinh đạn, nổ, despawn và `Xorshift32` của `RwMusicStateMachine` phải xử lý theo thứ tự `chunkIdx` tuần tự sau khi `Parallel.For` kết thúc để Replay & Lockstep không bao giờ lệch checksum.

---

## 5. Công thức Sửa / Thêm Nhanh (`How-To Recipes`)

### 1. Chỉnh rule chọn mục tiêu / xuyên khiên / thêm sát thương đặc biệt
1. Thêm flag vào `UnitCombatCacheFlags` (hoặc trường trên `TurretDef`/`ProjectileDef`) và build sẵn lúc load INI.
2. Kiểm tra điều kiện trong `CombatSystem.Targeting.cs` (`CanEngageTarget`) hoặc `CombatSystem.Turrets.cs` (`IsTargetValidForTurret`), đưa vào `ShotIntent` nếu cần truyền xuống đạn.
3. Xử lý va chạm/giảm trừ tại `CombatSystem.Projectiles.cs` (`ApplyDamage` / `ApplySingleHit`), đồng bộ `ExportState`/`ImportState` trong `CombatSystem.SaveLoad.cs` nếu thêm mảng mới vào `ProjectileStore`.

### 2. Thêm `VfxKind` mới hoặc Custom Projectile Sprite + Displacement
1. Nếu chỉ thêm sprite đạn custom cho INI: trỏ `ProjectileDef.ResolvedImagePath` — `BuildProjectileAtlas` tự pack vào cell `33..63` (`64x64`), không tạo thêm texture hay `Sprite2D`.
2. Nếu thêm loại VFX mới: bổ sung enum vào `VfxKind` (`CombatSystem.cs`), đọc trong `RwVfxRenderer.ProcessVfxCore` (cần cull theo `vMinX..vMaxY` trước khi `AcquireVisualFx`), và nhánh `switch` trong `DrawVfxCore`.
3. Muốn bật hiệu ứng méo shockwave cho vụ nổ mới: `RecentVfx.Add(new VfxEvent(VfxKind.ShockwaveDisplacement, x, y, x, y, radius, teamId, durationSec))`.

### 3. Thay thế toàn bộ bộ SFX / Nhạc nền thương mại (Asset Swap)
1. **SFX**: Thay toàn bộ 30 file trong `game_data/res/raw/` giữ nguyên tên file gốc (`gun_fire`, `cannon_firing`, `tank_firing`, `firing3`, `firing4`, `large_gun_fire1/2`, `missile_fire`, `missile_hit`, `plasma_fire/2`, `lighting_burst`, `unit_explode`, `buiding_explode` [giữ nguyên typo tên gốc], `nuke_launch`, `nuke_explode`, `laser_deflect/2`, `click`, `click_add`, `click_remove`, `move`, `attack/2`, `warning`, `interface_error`, `bug_attack`, `bug_die`, v.v.) định dạng `.ogg` hoặc WAV 8/16-bit.
2. **BGM**: Đặt file `.ogg` mới vào 3 thư mục `game_data/assets/music/{starting,buildup,attacked}/`; gắn hậu tố `[noloop]` vào tên file nếu là bài intro/chuyển đoạn không lặp vô hạn — `RwAudioManager` & `RwMusicStateMachine` tự nạp mà không cần sửa code.

---

## 6. Đối chiếu Game Gốc

| Thành phần Clone | Tương đương trong `game-lib.jar` / Assets gốc | Khác biệt có chủ đích để đạt 50K RTS |
|---|---|---|
| `ProjectileStore` + `CombatSystem` | `com.AetherCrown.rts.game.f` (object pool `ArrayList`) | Đổi sang SoA phẳng `32,768` slot + sharded parallel update (`ProjChunkSize = 512`) thay vì OOP object list |
| `CombatSystem.Turrets` (`MaxTurretsPerUnit=12`) | `com.AetherCrown.rts.game.units.y` (`bV` turret array, `k()` submerged surface check, `LeadTargeting`) | Tương đồng 1:1 công thức gia tốc góc (`60Hz` -> `rad/s`), `warmup`, `linkDelay`, `recoil`, bắn từ dưới nước |
| `BuildProjectileDefenseGrid` | Vòng quét đạn của `laserDefence` / `AntiNuke` | Thêm counting-sort grid `128px` + danh sách `_nukeProjSlots` tránh O(N*M) |
| `RwVfxRenderer.Displacement` + `rw_post_displacement.gdshader` | `gameFramework.d.c/e`, `game.f` (`shockwave_normal_256`, `G=0.5f->F=3.5f`, `u_offset_by=0.12*cX`), `post_displacement.frag` | Dùng `BackBufferCopy.Rect` cắt đúng khung hình theo `camera` khi `<= 3` sóng + setting tắt/bật trực tiếp |
| `RwAudioManager` + `RwMusicStateMachine` | `gameFramework.a.e` (`1.72f * halfW`, zoom attenuation) + `gameFramework.am`/`at` (`starting`/`buildup`/`attacked`, history 4 bài, `[noloop]`, fade `0.1 / 0.006 / 0.003` per 60Hz frame) | Giữ y nguyên tỷ lệ fade (`6.0 / 0.36 / 0.18` per sec), `Xorshift32` tất định cho state machine & dual-deck OGG crossfade; 4 kênh volume đọc từ `aether_settings.ini` |

---

## 7. Chốt Cân Bằng & Game Feel (Session #17)

1. **Chống Spam Âm Thanh & Dự Trữ Kênh Ưu Tiên (`RwAudioManager.cs`)**:
   - `MaxChannels = 32`, dành riêng `ReservedPriorityChannels = 4` cho UI, Boss Telegraph (`boss_telegraph_horn`), Phép Màu (`vfx_inferno_whoosh`, `AlwaysPlay: true`) và cảnh báo khẩn cấp để giao tranh 100+ quân không bao giờ nuốt mất tín hiệu.
   - `AcquireChannel` ưu tiên kênh rỗi trước khi cướp kênh thường; giới hạn `MaxWorldSfxPerFrame = 4` (reset qua `BeginAudioFrame()` trong `GameBootstrap._Process`).
   - Cooldown theo nhóm SFX: `110ms` vũ khí nhanh/đạn nhỏ, `85ms` pháo hạng nặng/mortar, `650ms` SFX đời sống dân `civ_*` (`volScale = 0.55f`), `35ms` kênh ưu tiên.
2. **Đồng Bộ Nhịp `Anticipation -> Strike` & SFX (`CombatSystem`, `RwUnitBatchRenderer.ModularRig`, `EconomyAndBuildSystem`)**:
   - Sửa `CombatSystem.ResolveFireSfx`: đơn vị cận chiến `instant: true` chuyển từ fallback `"plasma_fire"` sang xen kẽ `wpn_sword_clash1` / `wpn_sword_clash2`; cung/nỏ Pierce dùng `wpn_bow_twang` / `wpn_crossbow_snap`; pháo Siege dùng `wpn_mortar_thump`.
   - Rút gọn chu kỳ vung đòn Character (`actionDur = 0.38f`, mặc định khác `0.45f`) để đòn chém khớp pha `Strike`.
   - Hoàn thiện xây dựng (`EconomyAndBuildSystem.Construction.cs`) phát `forge_anvil_clang` + `SanctifiedPulse`.
3. **Độ Đọc Chiến Trường, Telegraph & Camera/Input (`RwUnitBatchRenderer`, `RwVfxRenderer.Telegraphs`, `RwCamera`, `GameBootstrap.Input`)**:
   - **Thanh HP thông minh**: Đơn vị đang chọn / Commander / Công trình / Boss giữ thanh đầy đủ (`barH = 3.2..3.4px`); quân chưa chọn chỉ hiện thanh mảnh gọn (`barH = 2.4f`, `barAlpha = 0.80f`) khi bị thương (`<100%` ở tầm gần/trung, `<85%` khi zoom xa `< 0.72f`).
   - **Vòng chọn & Phản hồi lệnh**: Độ dày vòng chọn bù zoom (`clamp(1 / sqrt(camZoom), 1.0, 1.85)`), Commander có viền vàng; chuột phải phát `OrderPulse` (buffer 16 slot zero-alloc) + vẽ vệt đường `AttackTarget` / `Guard`.
   - **Vòng `Telegraph` sắc nét**: `_telegraphMeshNode` (`ZAsRelative = false`, `ZIndex = 2`) cùng `rw_telegraph_decal.gdshader` thêm viền tối tương phản (`dark_rim`) + vệt quét tiến độ rõ cho Circle/Cone/Line.
   - **Camera Zoom & Điều khiển**: `ZoomStep = 1.18f`, `ZoomLerpSpeed = 14.5f`, zoom phím `+/-`/`PageUp/PageDown` hàm mũ và `RefreshZoomTier()` khi ổn định; ngưỡng phân biệt click đơn vs kéo hộp `< 6px` màn hình, padding click tỷ lệ zoom `12..28px`.
4. **Cân Bằng World Boss & Chống Đánh Tỉa Xa (`EcologyCatalogs`, `EcologySystem.Bosses`, 7 Boss `.ini`)**:
   - Thông số Boss chốt (`HP [+Shield] / BaseDPS`): `Ignis-Vex` `28000 / 195`, `Glacirath` `26000+6500 / 180`, `Mycelia-Kor` `32000 / 165`, `Thalassor` `27500+5000 / 190`, `Krag-Thul` `36000 / 200`, `Vael-Nyx` `45000+9000 / 275`, `Sol-Aurex` `32000+6500 / 220`.
   - `HandleBossDamaged`: Boss đang Idle bị bắn ngoài tầm phát hiện sẽ truy đuổi ngược kẻ tấn công trong phạm vi `BossLeashRadiusPx - 60f`. Kiểm chứng bởi `--phase33` & `--qa-session17`.

---

## 8. Hệ Chiến Đấu Skill-Based Realm (`Realm Phase 07` — 0-Alloc SoA, 30Hz Fixed-Step)

- **Kiến trúc SoA & Phạm vi Thực thể**:
  - `SimWorld.SkillCombat` (`ActorSkillCombatSystem`) chạy trong `SimWorld.Step` mỗi khi `Actors.Catalog != null`. Mọi đơn vị đã kích hoạt `ActorProfileData.Enabled != 0` (không phải công trình), toàn bộ `VisualCitizenSlot` và `WorldMonsterStore` dùng thống nhất chỉ số phẳng `0..65535` (Units), `65536..66047` (Citizens), và `66048..74239` (WorldMonsters) trên `ActorBuffCooldownStore` (`Capacity = 74,240`).
  - `CombatSystem.Targeting` tự động bỏ qua tháp pháo cũ cho actor có `ActorProfileData.IsEnabled`; `ColonySimulationSystem.FarmHuntAi` chuyển hướng đòn đánh dân sang `SkillCombat.TryAutoCastForCitizen`.
- **48 Skill Phái + 8 Skill Bang + 8 `SkillArchetype` + 29 Buffs**:
  - Đủ 8 archetype: `MeleeStrike`, `HomingBolt`, `MultiDragonBurst` (`KiemType3Angles` 3..8 tia, `BurstSpreadAnglesByDir`, `Skill_Bua_Type3` 8 cú đập + `eff_14`), `HelixWave` (song/tứ long kèm đuôi `HelixTrailDotSlot` vẽ sau đầu rồng + rồng thăng thiên từ `Dao5FireColumn`), `SkyRainAoe` (mưa băng chéo 3x6 + vỡ băng, kiếm rơi + `eff_34` + 3 vòng lửa nén 1/3 isometric, thiên thạch + `EffBack`, tảng đá parabol `Skill_Da_Roi`, vạn tiễn quy tâm, và `Skill_AEO_CUNG_5` treo không trung `JumpZ < 0` + 4 loạt tên không trung), `BeamRay` (tia sét phân đoạn nhảy chuỗi), `GroundNova` (măng đá `Skill_Bua_4` 4x5, cột lửa `Dao5FireColumn`), `SelfBuff` (hỗ trợ `CanBuffAlly` & 8 skill bang).
  - Đủ 21 `BuffKind` & 29 buffs: khóa di chuyển & tung chiêu khi `Stun`/`Freeze`/`Petrify`; DoT `Poison` `1.0s` + `DetonatesPoison`; `Electrified` kết liễu non-boss (`DIET`) hoặc lan sét `ChainLightning`; `ThornsReflect` (`25 + (lv-1)*5%`); `MpShield` hấp thụ sát thương bằng MP + chuyển hóa MP tiêu thụ thành hồi HP; `Lifesteal`; `MaxHpRegenPassive` sau `>= 10s` ngoài giao tranh; `ArmorPiercePassive`.
- **Render GPU 3 Lớp & Camera Shake**:
  - `RwVfxRenderer.RealmBatch.cs` tách 3 `MultiMeshInstance2D` dùng `realm_sprite_instanced.gdshader` + `RealmSpriteAtlas`: `_realmLowVfxNode` (`ZIndex = 2`, dưới nhân vật), `_realmProjNode` (`ZIndex = 6`, hỗ trợ đủ 8 phép biến đổi `SpriteTransform 0..7` + nội suy `RenderAlpha`), `_realmHighVfxNode` (`ZIndex = 7`, trên nhân vật) + vẽ batched `BeamRay` & `256` popup (`Normal/Crit/Miss/Heal/TrueDamage/Reflect/Execute/Status/"LÊN CẤP!"`).
  - `RwCamera.TriggerShake` / `UpdateShake` dao động đối xứng `Offset` không trôi `Position`, đọc `ShakeEvents` gần khung nhìn từ `GameBootstrap._Process`.
  - Kiểm chứng bởi `tests/AetherCrown.Tests/RealmPhase07SkillCombatTests*.cs` (`--realm07`): `0 B` heap alloc & 100% tất định ở 400 nhân vật x 600 ticks (`CombatStep ~0.185ms/tick`).
