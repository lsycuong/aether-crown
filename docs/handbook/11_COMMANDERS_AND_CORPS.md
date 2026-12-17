# 11 — Chibi Commanders, Corps, Standing Orders & 3-Tier ManualLock (`AETHER CROWN`)

> **Trạng thái**: `[Hoàn chỉnh — đã đối chiếu code thật trên đĩa ngày 2026-12-01]`

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/SimCore/Command/CommandEnumsAndStructs.cs` (`CommanderArchetype`, `CommanderRoleMode`, `StandingOrderStance`, `StandingOrderFlags`, `ControlLockFlags`, `RoyalCabinetRole`, `CommanderSlot`, `CorpsSlot`)
- `src/SimCore/Command/CommanderStore.cs` (`MaxCommanders = 128`, `MaxCorps = 64`, `EquippedItems[128*6]`, `RoyalCabinet[20*4]`)
- `src/SimCore/Command/CommanderSimulationSystem.cs` (`BootstrapDefaultCommanders`, `SpawnHeroCommander`, `Step`, `HandleCommanderZeroHp`, `AddCommanderXp`, `TryEquipItem`, `ApplyCommanderDamage`)
- `src/SimCore/Command/CommanderSimulationSystem.Skills.cs` (`TryCastSkill` `Q/W/E`, `StepPendingTelegraphs` `1.5s`, `ComputeSoftCappedBonus`, `StepCorpsMoraleAndAura` `2Hz`)
- `src/SimCore/Command/CommanderSimulationSystem.Governance.cs` (`ApplyManualLock`, `ReleaseManualLockSelectedOrAll`, `AssignUnitsToCorps`, `SetCorpsStandingOrder`, `AssignGovernor`, `IssueOrderedRetreat`, `CommissionOfficerFromUnit`, `CommissionOfficerFromCitizen`, `StepGovernorsAndMarshals`, `SyncToUiSnapshot`)
- `src/SimCore/UnitStore.cs` (`CorpsId`, `SquadCaptainId`, `ControlLockFlags`, `VeterancyRank`, `VeterancyXp`, `ActiveBuffMask`, `BuffTierPacked`, `CustomFlagCommander`)
- `src/Rendering/ColonyAndCitizenRenderer.cs` + `shaders/ac_colony_instanced.gdshader` (`atlasId = 3` Chibi Commanders Y-Sort `BottomY`)
- `src/UI/Hud/AetherInGameHud.RoyalCourtDrawer.cs` + `.TopBar.cs` (`Corps Dock C1..C4`) + `.SelectionBar.cs` (`Q/W/E`, `Shift+G`)
- Asset `SYS_10`: `game_data/assets/commanders/commander_chibi_atlas.png` (`768x320`, `12x5 @ 64px`) + `commander_chibi_manifest.json`

## Điểm tham chiếu thiết kế (`READ-ONLY`)
- `OpenWorldRtsDesign/phases/PHASE_03_COMMANDERS_GOVERNORS_AND_ARMY.md`
- `OpenWorldRtsDesign/phases/PHASE_23_OFFICER_ACADEMY_VETERANCY_AND_WAR_EXPEDITIONS.md`

---

## 1. Tổng quan Kiến trúc Hệ Tướng & Giao Quyền (`0-alloc` 30Hz)

```text
SimWorld.Step(dt)
  └── Commanders.Step(this, dt)
        ├── StepPendingTelegraphs(dt)          ──► Tuyệt kỹ E trễ 1.5s có cảnh báo Telegraph
        ├── Per-Commander Loop (128 slots)     ──► Hồi Energy (3.5/s), CD Q/W/E, Medevac Wounded (180s), Basic Attack
        ├── StepCorpsMoraleAndAura (2Hz % 15)  ──► Non-Stacking Aura (Max theo kênh) + Hyperbolic Soft-Cap -> UnitStore.BuffTierPacked
        └── StepGovernorsAndMarshals (0.5Hz % 60)
              ├── Governor CivicCare           ──► Tự bơm Rations / mở Festival chống đói/đình công + cộng Prosperity/Loyalty
              └── StepCorpsStandingOrder       ──► Chỉ điều khiển lính có (ControlLockFlags & ManualLock) == 0
```

---

## 2. Cơ chế Cốt lõi & Hợp đồng Cân Bằng

1. **3 Tướng Khởi Đầu (`Vaelen`, `Lyra`, `Mira`)**:
   - Đóng gói 8 hướng (`5-Gen N/NE/E/SE/S + FlipX`) trong `commander_chibi_atlas.png` (`64x64`/cell), hiển thị Y-Sort `BottomY` qua `ColonyAndCitizenRenderer`.
   - Gắn `UnitStore` slot mang `CustomFlagCommander` để tái sử dụng trọn vẹn box-select, FlowField pathing, obstacle sliding và `ManualLock`.
   - **Medevac (`HandleCommanderZeroHp`)**: Khi HP về `0`, không xóa vĩnh viễn Tướng — rút về Thành gần nhất với `RoleMode = Wounded (180s)` và trừ `-20 Morale` Quân đoàn.
2. **Kỹ năng `Q / W / E` & Trần Mềm (`Soft-Cap`)**:
   - `Q` (`30 Energy`, `18s` CD): *Aegis Shield* / *Verdant Mist* / *Runic Repair*.
   - `W` (`45 Energy`, `24s` CD): *Concussive Slam* / *Astral Bolt* / *Steam Barrage*.
   - `E` (`80 Energy`, `90s` CD, mở ở `Lv 10`, khóa đối với `IsFieldOfficer == 1`): phóng tuyệt kỹ có `Telegraph 1.5s`.
   - **Soft-Cap (`ComputeSoftCappedBonus`)**: `cap * (raw / (raw + cap * 0.65))` khi `raw > cap * 0.5`; trần tuyệt đối `Damage <= +45%`, `FireRate <= +35%`, `MoveSpeed <= +30%`, `DR <= 60%`.
3. **3 Tầng Khóa Quyền (`ManualLock > SquadCaptain > GrandMarshal`)**:
   - Mọi lệnh tay (`IssueMoveOrderSelected`, `IssueAttackMoveOrderSelected`, `IssuePatrolOrderSelected`, `IssueHoldPositionSelected`, `IssueStopOrderSelected`) tự động bật `ControlLockFlags.ManualLock`.
   - `StepCorpsStandingOrder` & `IssueOrderedRetreat` bỏ qua tuyệt đối mọi đơn vị đang có `ManualLock`.
   - Phím `Shift+G` hoặc nút `[Return AI (Shift+G)]` gọi `ReleaseManualLockSelectedOrAll` để trả quân về quyền Sĩ quan / Quân đoàn.
4. **Phong Sĩ Quan (`Lv5` & Dân Chibi) & `Governor`**:
   - `CommissionOfficerFromUnit`: thăng cấp lính `VeterancyRank >= 5` thành `FieldOfficer` (giới hạn `<= 8`/phe, trần `Lv 20`, `4` ô đồ `0..3`, không có `E`).
   - `CommissionOfficerFromCitizen`: thăng cấp dân Chibi trưởng thành thành `CivicOfficer` + gán giữ làng (`Governor`).
