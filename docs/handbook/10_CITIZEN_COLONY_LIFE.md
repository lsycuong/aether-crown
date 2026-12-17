# 10 — Colony Settlements, Automated Convoys & Hybrid Citizen Sim (`AETHER CROWN`)

> **Trạng thái**: `[Đã cập nhật theo Phase 04B — SoA ActorProfileData (80B/slot, 0-alloc), nâng MaxVisualCitizens=512, giới tính ngẫu nhiên tất định khóa đồ theo class/giới tính, 5 phái Ngũ Hành, cấp độ Lv1->150 tự mở/cộng skill & tự nâng trang phục/vũ khí/cường hóa/thú cưỡi/pet]`

## Phạm vi file trên đĩa thuộc tài liệu này
- `src/SimCore/Actors/ActorProfileStore.cs` (`ActorProfileData` 80B blittable, `ActorProfileStore.UnitProfiles[65536]`, `ActorLevelUpEvent[256]`)
- `src/SimCore/Actors/ActorMotionStore.cs` + `ActorMotionSystem*.cs` + `ZeroAllocChunkPool.cs` (`ActorMotionState` 88B blittable, `IActorAttackTrigger`, di chuyển 1:1 `100f + distBoost (+80/60/40/20 px/s) + mount`, `JumpZ` 20Hz, FSM 20Hz, Mount `0.15s`, Pet 12Hz)
- `src/SimCore/Actors/GenderGearResolver.cs` (`ActorGearTierTable`, `RollDeterministicGender`, `ApplyClassDefaults`, `SetGender` counterpart, `TrySetPart`/`TrySetSkin`)
- `src/SimCore/Actors/ActorProgressionSystem.cs` + `.GearAndStats.cs` (`InitNewbornOrNovice`, `InitUnit`, `InitCommander`, `GrantExp`/`GrantCitizenExp`/`GrantUnitExp`, `AutoAllocateSkills`, `ApplyEquipmentProgressionForLevel`, `RecomputeStats`)
- `src/SimCore/Colony/ColonyEnumsAndStructs.cs` (`SettlementCohortSlot`, `VisualCitizenSlot` kèm `ActorProfileData Profile`, `SupplyRouteSlot`, `ColonyBuildingSlot`, enums `SettlementTier`, `SeasonKind`, `CitizenState` + `FarmResource`/`AutoHuntMonster`/`Attack`, `CitizenDisease`)
- `src/SimCore/Colony/SettlementStore.cs` (`MaxSettlements = 128`, `MaxColonyBuildings = 512`)
- `src/SimCore/Colony/ColonySimulationSystem.cs` + `.RoutesAndHelpers.cs` (`MaxVisualCitizens = 512`, `Step`, `StepSettlements`, `RebuildBlockingColonyBoxCache`, `GetSeasonFarmMultiplier`, `ComputeFacing5`)
- `src/SimCore/Colony/ColonySimulationSystem.Convoys.cs` (`StepConvoys`, `LoadConvoyAtSource`, `DeliverConvoyAtDest`, `DamageConvoy`, `ResumeSupplyRoute`)
- `src/SimCore/Colony/ColonySimulationSystem.Citizens.cs` + `.Citizens.Tasks.cs` + `.FarmHuntAi.cs` + `.FarmHuntAi.Attack.cs` (`SpawnVisualCitizenRandomGender`, `SpawnVisualCitizen`, `StepCitizens`, `StepCitizenFarmAndHuntAi`, work/combat XP -> `GrantCitizenExp`, `TentHeart` birth random gender)
- `src/SimCore/Colony/ColonySimulationSystem.Citizens.Lifecycle.cs` + `.Obstacles.cs` (`TryPairCourtshipCouples`, `HandleCitizenNaturalDeath`, `StepDistantCohort`, `SyncAllCohortStatsSinglePass`, O(N) spatial hash `ResolveCitizenPersonalSpace`, `MoveTowards`)
- `src/SimCore/Colony/ColonySimulationSystem.Careers.cs` (`RollCitizenPotentials`, `SelectBestJobByPotentialAndNeed`, `AdvanceCitizenJobXp`, `TryAssignCitizenJob`, `GetJobSpeedBonus`, `GetJobYieldBonus`)
- `src/SimCore/Colony/ColonySimulationSystem.Commands.cs` (`TryCommandVisualCitizenMove`, `TryUpgradeSettlement`, `TryConstructColonyBuilding`, `TryHoldFestival`, `TryPumpEmergencyRations`, `BootstrapDefaultColonyWorld`, `SyncToUiSnapshot`)
- `src/Rendering/ColonyAndCitizenRenderer.cs` + `ColonyAndCitizenRenderer.Rig.cs` + `shaders/ac_colony_instanced.gdshader`
- Asset `SYS_10`: `game_data/assets/realm_pack/` (render toàn bộ nhân vật/dân/tướng 100% qua KPAH `UnifiedYSortRenderer`), `game_data/assets/settlements/settlement_atlas.png`, `game_data/assets/rig_parts/vehicle_parts_atlas.png` (Convoy/Khí tài), `dynamic_fx_atlas.png` (`loadLegacyPropAtlas: false` khi `UnifiedYSortRenderer.IsActive` tránh nạp `living_resources_atlas.png`).

## Điểm tham chiếu thiết kế (`READ-ONLY`)
- `OpenWorldRtsDesign/phases/PHASE_02_VILLAGES_CITADELS_AND_LOGISTICS.md`
- `OpenWorldRtsDesign/phases/PHASE_24_CITIZEN_LIFE_FARMING_FESTIVALS_AND_DYNASTY.md`
- `F:\xampp\htdocs_bolac\source\src\modern\systems\StateSystem.js` (pattern `prevTaskState`, nhu cầu tự phục hồi, kết đôi tặng hoa vào lều sinh con)

---

## 1. Tổng quan Kiến trúc Colony & Hybrid Citizen Sim (`0-alloc` 30Hz)

```text
SimWorld.Step(dt)
  └── Colony.Step(this, dt)
        ├── StepColonyBuildings(dt)          ──► Tent HeartTimerSec, FlowerBush 45s regrow
        ├── StepSettlements(tick, dt)        ──► 1Hz lệch pha (tick + sid) % 30: Ruộng 4 mùa, Alloy/Fuel, Thuế Crowns, Famine/Strike flags
        ├── StepConvoys(dt)                  ──► Vận chuyển Rations/Alloy/Fuel (Materialized vs Virtual LOD), AutoReplace 30s, Suspend khi mất 2 đoàn/180s (DSP_08)
        └── StepCitizens(tick, dt)
              ├── StepDistantCohort (5s/lần) ──► Thành xa camera: tăng trưởng Cohort tất định (0-alloc)
              └── VisualCitizenSlot[100]     ──► Dân Chibi thật: Đói->Bếp, Mệt->Lều, Buồn->Sàn nhảy, Bệnh->Thánh địa, Tặng hoa->TentHeart->Age 0, Đình công từ chối lệnh, Già 0..100 -> Bia mộ
```

---

## 2. Cơ chế Chi tiết & Thông số Chuẩn

### 2.1 Định Cư (`SettlementStore`: `T0 -> T3`) & Ruộng 4 Mùa
- **Nâng cấp (`TryUpgradeSettlement`)**:
  - `OutpostT0` (`1,800 HP`, `0 PopCap`) -> `HamletT1` (`3,500 HP`, `18 base PopCap`) -> `MarketTownT2` (`7,500 HP`, `54 base PopCap`) -> `CitadelT3` (`16,000 HP`, `120 base PopCap`).
  - Mỗi `Tent` (`bld_tent`) cộng thêm `+6 PopCap`.
- **Nông nghiệp 4 mùa (`GetSeasonFarmMultiplier`)**:
  - `Spring = 1.40x` · `Summer = 1.10x` · `Autumn = 1.35x` · `Winter = 0.0f` (đóng băng đồng lộ thiên, tiêu thụ lương sưởi ấm tăng).
  - **Bia Mộ Di Sản (`TombstoneCount`)**: mỗi cụ già qua đời tự nhiên (`90–100` tuổi) tăng `+1` bia (tối đa `5` bia buff = `+10%` năng suất).

### 2.2 Tuyến Tiếp Tế Tự Động (`SupplyRouteSlot[256]`)
- Vận chuyển `ColonyResourceKind` (`Rations`, `Alloy`, `AetherFuel`) giữa `SourceSettlementId` và `DestSettlementId` ở tốc độ `64 px/s` (`3.2 tiles/s`).
- Hỗ trợ chế độ `VirtualLod` (tính `VirtualProgress01` khi xa giao tranh) và chế độ vật chất hóa (`ConvoyX/Y`, `ConvoyDir5`, `ConvoyFlipX`).
- **Chống nướng đoàn hàng (`DamageConvoy`)**:
  - Mất đoàn #1 trong cửa sổ `180s` -> bật `RespawnTimerSec = 30f` (`AutoReplace`).
  - Mất **đoàn #2 trong vòng `180s`** -> gắn cờ `SupplyRouteFlags.Suspended` và phát `PendingColonyDispatchKind.ConvoyThreatened` (`DSP_08`).

### 2.3 Đời Sống Dân Chibi (`VisualCitizenSlot[100]`) & 8 Hướng (`5-Gen + FlipX`)
- **4 nhóm nhân khẩu**: `Male` (`Gender=0`), `Female` (`Gender=1`), `Child` (`AgeYears 0..11`), `Elder` (`AgeYears >= 70`, tốc độ chậm, aura kinh nghiệm).
- **Hướng 8 chiều (`ComputeFacing5`)**: lượng tử hóa `(dx, dy)` sang `Dir5 (0=N..4=S)` + `FlipX` cho 3 hướng Tây (`NW/W/SW`); shader `ac_colony_instanced.gdshader` đảo U khi `INSTANCE_CUSTOM.z < 0`.
- **Chu trình Nhu Cầu & Tự Phục Hồi**: Lưu `PrevTaskState` trước khi rẽ sang `Eat` (`Hunger >= 75` -> `Kitchen`, trừ `1 Rations`), `Rest` (`Fatigue >= 80` -> `Tent`), `Dance` (`Mood <= 30` -> `DanceFloor`), hoặc `Heal` (`DiseaseId != None` / `HP < 66%` -> `HospitalSanctum`).
- **Kết Đôi 5 Bước & Sinh Con (`Age 0`)**:
  - `TryPairCourtshipCouples`: Khi `TotalPopulation < PopCap`, tìm Nữ (`14..45`) và Nam (`14..50`) đủ điều kiện + `FlowerBush` chưa cạn + `Tent`:
  - Nam chạy tới `FlowerBush` (`PickFlower`, chuyển bụi hoa thành `IsDepleted = 1`, hồi lại sau `45s`) -> ôm hoa về cửa Lều (`CarryFlower`) -> `GiftFlower` (`1.6s`) -> vào Lều `TentHeart` (`4.5s`, bật sprite `Tent_Heart` + bubble tim) -> sinh `1` trẻ `AgeYears = 0` (`VisualBirthCount++`), đặt `CourtshipCdSec = 180s`.
- **Đình Công Từ Chối Lệnh (`CitizenState.Strike`)**:
  - Kích hoạt khi `(Hunger >= 95 && (KitchenSlots == 0 || StockRations <= 0.1))` hoặc `(Mood <= 5 && DanceSlots == 0 && !FestivalActive)`.
  - Dân hiện bong bóng `Strike`, ngừng sản xuất, và `TryCommandVisualCitizenMove()` trả về `false` (từ chối mọi lệnh di chuyển của người chơi) đồng thời đẩy `DSP_17`.
- **Tuổi Thọ `0..100` & Di Sản**: `AgeTickAcc` tăng theo `AgeTicksPerYear` (`5,400` ticks mặc định = 3 phút/tuổi); đạt `12` thành `Adult`, đạt `70` thành `Elder`, mất tự nhiên ở `90 + Hash % 11` -> `TombstoneCount++` + phát `DSP_55`.

---

## 3. Hợp Đồng Hiệu Năng & Kiểm Chứng (Đã Vá QA Session #3 -> #4)
- **Zero-Allocation**: Toàn bộ `ColonySimulationSystem.Step` chạy trên các mảng struct cố định (`SettlementCohortSlot[128]`, `VisualCitizenSlot[512]`, `SupplyRouteSlot[256]`, `ColonyBuildingSlot[512]`) kết hợp spatial hash O(N) (`CitizenGridBuckets = 256`, `BlockingColonyBox[]`, `SyncAllCohortStatsSinglePass`), **0 bytes heap allocation/tick** và `~0.38ms/tick` ở `512` dân trong `Phase19ColonyAndBrandingTests`.
- **GPU MultiMesh Batching & Unified `BottomY` Y-Sort**: `ColonyAndCitizenRenderer` gom toàn bộ `ColonyBuildingSlot`, `BuildingAndPropStore` (Cây/Nấm/Đá/Aether), `SupplyRouteSlot`, `VisualCitizenSlot` và `CommanderSlot` vào **1 `MultiMeshInstance2D` (`_ySortMesh`)** dùng `ac_colony_instanced.gdshader` (`u_citizen_tex`, `u_prop_tex`, `u_commander_tex`) sắp xếp tất định bằng `Array.Sort(_sortBottomY, _sortIndices)` (0-alloc), cộng `_bubMesh` (Z=4) và `RouteLinesNode` (Z=-1).
- **Footprint Blocking & Vòng Tương Tác Cửa Nhà (Vá Session #4)**:
  1. `SettlementStore.GetBuildingFootprint` & `SyncBuildingFootprints` đăng ký footprint chặn di chuyển cho `SettlementHall`, `Tent`, `Kitchen`, `DanceFloor`, `HospitalSanctum`, `Cemetery` lên `Pathing.SetBuildingFootprint`, và `BeginBuildingVisit` / `TryPairCourtshipCouples` / `TentHeart` trỏ đích về `GetBuildingInteractionPoint` (vòng tương tác trước cửa nhà).
  2. `ColonySimulationSystem.MoveTowards` dùng `IsCitizenPointBlocked` + `ClampPointOutsideObstacles` kiểm tra AABB công trình Colony, vòng tròn gốc cây/đá `Full/Half` trong `BuildingAndPropStore`, và terrain `Land`, trượt tiếp tuyến qua 7 góc thử (`0°, ±35°, ±70°, ±105°`) để dân không đi xuyên nóc nhà hay gốc cây.
  3. `slice_world_assets.ps1` + `RwMapRenderer.Procedural.cs` áp dụng chuẩn `SYS_10 §1, §4.4` mới cho `biome_terrain_atlas.png`: swatch seamless `80x80` (`320x640`), khử nhiễu nhẹ (`smoothAlpha 0.18`), giữ màu ấm tự nhiên (`Desaturate 10%`, `ContrastScale 0.62`, sàn khe tối `>= 0.68 * meanL`), lấy mẫu theo tọa độ thế giới và blend viền hữu cơ.
- **Đã Triển Khai Session #7 (Khung Xương Bộ Phận Rời `60–144 FPS` + Hệ Tiềm Năng Nghề Nghiệp)**:
  1. `VisualCitizenSlot`, `Commander`, `SupplyRoute` & `ColonyBuilding` đã chuyển sang **Modular Skeletal Rig (`ProceduralBoneRigEvaluator` + `RigRuntimeTracker` + `game_data/assets/rig_parts/*.png`)** nội suy `PrevPos -> Pos` và đường cong Keyframe + Cross-Fade ở `60–144 FPS` (`0-alloc`), đủ `7+` trạng thái (`IdleBreathe`, `Walk`, `Run`, `AttackWorkFire`, `Hurt`, `Wounded < 30%`, `DeathCollapse`), đổi nghề/ôm hoa tự đổi dụng cụ trên đúng khung xương (chi tiết xem [13_MODULAR_RIG_ANIMATION.md](13_MODULAR_RIG_ANIMATION.md)).
  2. `VisualCitizenSlot` bổ sung `Pot0..Pot5` (`Potential[6]` `1..5★`), `JobId`, `JobLevel (1..10)`, `JobXp` (`0.8x..2.0x`), và `JobManualLock`; trẻ chạm `Age = 12` tự chọn nghề theo `Potential * VillageNeed` (báo `DSP_56`) hoặc giữ nghề chỉ định tay trên Selection Bar / `Drawer 2 (Society F7)`, với trần thưởng cứng `+35%` tốc độ & `+20%` sản lượng.
- **Đã Triển Khai Session #16 (Click Chọn & Tương Tác Trực Tiếp Công Trình Colony)**:
  1. `SettlementStore.FindColonyBuildingAtWorldPoint` & `GetVisualHitBounds` hỗ trợ click chuột trái chọn mọi công trình Colony (`SettlementHall`, `Tent`, `Kitchen`, `Farm4Season`, `DanceFloor`, `HospitalSanctum`, `Cemetery`, `GrandSanctum`, `Enclave*`) kèm vòng sáng highlight và vòng bán kính làng trong `ColonyAndCitizenRenderer`.
  2. `ColonySimulationSystem.Commands.cs` bổ sung `KitchenMealMode` (`0`=Tiết Kiệm, `1`=Đủ Chất, `2`=Thịnh Soạn ảnh hưởng tiêu hao Lương/hồi Đói/Tâm trạng trong `CitizenState.Eat`), `CanPlaceColonyBuildingAtWorld`, `TryConstructColonyBuildingAtWorld`, cùng đặt Ghost bằng chuột & nối tuyến Convoy click-to-link từ SelectionBar.
- **Chốt Cân Bằng Kinh Tế, Mùa Đông & SFX Đời Sống (Session #17)**:
  1. **Đầu game ấm & Nhịp Đói/Tâm Trạng (`ColonySimulationSystem.cs`, `SettlementStore.cs`, `.Commands.cs`)**: `CitizenHungerRatePerSec = 0.16f`, `CitizenMoodDecayPerSec = 0.032f`; sản lượng nông trại nền `0.95f/s` (hệ số Mùa Hè `1.15f`); Lương khởi điểm `CreateSettlement = 260f`, bootstrap `sid0 = 360f`, `sid1 = 200f`.
  2. **Mở rộng theo Tier & Mùa Đông gắt giữa game**: Nhân sản lượng `alloyRate` / `fuelRate` theo Tier làng (`T0 = 0.75x`, `T1 = 1.00x`, `T2 = 1.25x`, `T3 = 1.50x`). Áp lực Mùa Đông: `winterDrain = max(0.45f, baseDrain * 1.35f + TotalPopulation * 0.045f)`, cảnh báo `WinterCold` kích hoạt khi `StockRations < 15f || (StockRations < 35f && MedSlots == 0)` (nếu `MiracleWarmthTicks == 0`), khuyến khích dựng Phép Màu Ấm Áp hoặc `Farm4Season` + Đoàn Xe tiếp vận.
  3. **Phủ Aether-Fuel cho AI (`AetherKingdomBrain.KingdomActions.cs`)**: AI mở làng mới xoay vòng `(ownedCount % 3)`: `1 => FoundryHamlet`, `2 => AetherWellspring`, `0 => GranaryStead` bảo đảm mọi phe có đủ Fuel lên Kỷ nguyên III/IV.
  4. **Âm Thanh & VFX Đời Sống Zero-Alloc**: Nối `civ_hoe_dig` / `civ_axe_chop`, `civ_kitchen_sizzle`, `civ_dance_flute_loop`, `civ_strike_grumble`, `civ_tent_birth_chime`, `dynasty_succession_bell`, `forge_anvil_clang` qua `TryAddCitizenSound` (chặn ngưỡng `< 96` trước cap `128`) giữ `0B` heap alloc trong `Phase19ColonyAndBrandingTests`. Kiểm chứng cân bằng bởi `Phase33Session17Tests` (`--phase33`) & `--qa-session17`.
- **Đã Triển Khai RealmPhase 04 (SoA Nhân Vật Realm: Giới Tính Ngẫu Nhiên, 5 Phái, Lv 1->150, Tự Cộng Skill, Trang Phục/Thú Cưỡi/Pet)**:
  1. **`ActorProfileData` (`80 bytes/slot`, blittable `0-alloc`)**: Nhúng trực tiếp trong `VisualCitizenSlot.Profile` (`MaxVisualCitizens = 512`) và lưu phẳng trong `SimWorld.Actors.UnitProfiles[65536]` cho toàn bộ quân lính & Tướng (`Vaelen -> KiemKhach`, `Lyra -> PhapSu`, `Mira -> CungThu`).
  2. **Giới Tính Ngẫu Nhiên Tất Định & Khóa Đồ theo Giới Tính (`GenderGearResolver`)**: `RollDeterministicGender(MatchSeed, Tick, Serial)` sinh Nam/Nữ 50/50 đồng bộ `VisualCitizenSlot.Gender <-> Profile.Gender`; mọi part (`Head/Body/Leg/Hat`) & `SkinIndex` đi qua `IsPartAllowedForGender` / `IsSkinAllowedForGender` + bảng `counterparts` của `parts_index.json` khi đổi giới tính; tôn trọng cờ `ManualGearLock`.
  3. **Tiến Hóa Tự Động `Lv 1 -> Lv 100+` (`ActorProgressionSystem`)**: Dân bắt đầu `Lv 1` nhận work XP mỗi giây khi làm việc (`GrantCitizenExp`), lính/tướng nhận combat XP khi hạ địch/Boss (`GrantUnitExp`), `ExpToNext(lv) = 80 + lv * lv * 28`; tự mở khóa & cộng `SkillLv0..10` đúng `RequiredLevelsByLevel` của `skills.json` + mở `ClanSkillId` ở `Lv 40+` / Sĩ quan; tự nâng bậc trang bị/vũ khí/cường hóa (`0/3/6/9(+aura)/12/15`), thú cưỡi (`horse -> combat -> flying/Dragon/ThanThu`) & `42` Pet. Phong Sĩ quan từ dân (`CommissionOfficerFromCitizen`) giữ nguyên 100% `ActorProfileData`. Kiểm chứng tại `tests/AetherCrown.Tests/RealmPhase04ActorProgressionTests.cs` (`--realm04`).
- **Đã Triển Khai RealmPhase 05 (Di Chuyển 1:1, Animation FSM 20Hz, JumpZ, Mount/Pet, Farm & Auto-Hunt AI)**:
  1. **`ActorMotionState` (`88 bytes/slot`, blittable `0-alloc`) & `ZeroAllocChunkPool`**: Thay thế gia tốc/xoay thân xe tăng trên mọi unit `Enabled != 0` và toàn bộ dân Colony bằng chuẩn **`DefaultBaseWalkSpeedPxPerSec = 100f` (5 px/tick @ 20Hz) + click-to-move `ComputeDistanceSpeedBoostPxPerSec` (`+80/+60/+40/+20 px/s` theo `absDx > ... || absDy > ...`) + Mount bonus (`SpeedBonus * 20f`)** không delay xoay thân, trượt địa hình `[x±8, y±6]` (`TrySlideMove`), nhảy/hất tung `JumpZ/KnockZ` 20Hz (`0.30s` hit-flash), Mount gallop `0.15s` (thú bay đập cánh liên tục kể cả đứng yên & không giảm tốc qua nước nông), Pet follower 12Hz (`Idle/Follow/Return` + `PetBobOffsetY`). Kiểm chứng bởi `--realm05` & `--realm10`.
  2. **`FarmResource` & `AutoHuntMonster` (`ColonySimulationSystem.FarmHuntAi.cs`)**: Thay vòng lặp tuần tra dân cũ; dân trưởng thành tự tìm `Farm4Season`/cây/mỏ gần làng, vung vũ khí `Attack` 8-tick thu Rations/Alloy/Fuel và nhận XP tăng từ `Lv 1 -> Lv 2..100+`; dân `Age >= 12` khỏe mạnh tự ra bãi quái phù hợp cấp (`|mobLv - citizenLv| <= 8`), đánh qua interface sạch `IActorAttackTrigger` (sẵn sàng cho hệ skill Phase 07) và rút lui về làng ăn/nghỉ/hồi máu khi `HP < 35% || Hunger >= 75 || Fatigue >= 80`. Kiểm chứng 0-alloc & tất định 2,000 actor tại `tests/AetherCrown.Tests/RealmPhase05MotionFarmTests*.cs` (`--realm05`).
- **Đã Triển Khai Phase 35 (Nhà Chính 10 Cấp, Cờ/Tháp Trận Pháp Bảo Hộ, Nâng Cấp Hẹn Giờ kiểu RoK & Ghép Cạnh Ô Vuông)**:
  1. **1 Nhà Chính duy nhất 10 Cấp (`SingleMainHallPerTeam = true`, `MainHallLevel 1..10`) & 10 ảnh Pixel Art chuẩn SNES/GBA (`main_halls_atlas.png` 512x512, `atlas_id = 11`)**: Người chơi chỉ có đúng **1 Nhà Chính duy nhất** (mở rộng lãnh thổ bảo hộ bằng `WardBanner`), ảnh tạo mới bằng `gemini-3-pro-image-preview` (`/v1/images/edits` theo `ref_cottage_lv1.png`), thay luôn 3 ô cũ trong `settlement_atlas.png`. Nâng cấp tốn tài nguyên (`Alloy`, `Crowns`, `Rations`, `AetherFuel` từ Lv 5+) và chạy bộ đếm thời gian kiểu Rise of Kingdoms (`12s -> 120s`, thanh tiến độ trên mái nhà + đồng hồ HUD).
  2. **Công trình Trận Pháp Phụ (`ColonyBuildingKind.WardBanner = 16`, 3 bậc sprite T1/T2/T3, 10 cấp `Lv 1..10`)**: Tạo vùng vuông bảo hộ nhỏ hơn Nhà Chính (`108 -> 324 px` bán kính trục vs Nhà Chính `180 -> 540 px`), **khóa cấp cứng `<= MainHallLevel`**, nâng cấp tốn tài nguyên + thời gian (`8s -> 76s`), và cho phép nối dài ra ngoài biên trận pháp hiện có.
  3. **Liên kết ô vuông loại bỏ cạnh ghép giữa (`SettlementStore.BuildMergedWardUnion` + `ColonyAndCitizenRenderer.WardOverlay.cs`)**: Hợp nhất các hình vuông trận pháp cùng phe (snap-merge viền sát nhau `<= 10px`) bằng nén tọa độ `0-alloc` -> chỉ vẽ viền ngoài mềm nhẹ (`alpha 0.30` + gạch đứt cổ ngữ bên trong, lớp phủ `0.042` không chồng alpha) và xóa sạch cạnh chung ở giữa. Lưu/nạp trọn bộ qua `.acsave v18`. Kiểm chứng bởi `--phase35`.
