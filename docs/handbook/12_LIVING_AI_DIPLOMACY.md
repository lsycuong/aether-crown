# 12 — Living AI Kingdoms, 3-Tier Sim LOD, 3-Axis Diplomacy & Espionage

> **Trạng thái**: `[Hoàn chỉnh theo Session #6 — đối chiếu code thật & Phase 22 + Godot QA]`

Tài liệu đặc tả hệ Quốc gia Fantasy AI sống của Project AETHER CROWN: kiến trúc tái cấu trúc từ `WWBrain` sang `AetherKingdomBrain` (`3-Tier Sim LOD`), 12 nguyên mẫu Vương quốc thuộc 6 Chủng tộc, cơ chế mở Làng / Convoy / Tường thủ biên giới / Tướng Chibi, Counter-Doctrine đọc `TacticalTagMask` trung thực với Fog-of-War, Ngoại giao 3 trục (`Trust`, `Threat`, `Grudge`) & Điệp báo qua `Dispatch Feed` + `RoyalCourt (F6)` + `Lens F3`.

---

## 1. Bản đồ File -> Class & Trách nhiệm

| File (`src/AI/*`, `src/SimCore/World/*`, `src/UI/*`) | Dòng | Class / Struct chính | Trách nhiệm |
|---|---|---|---|
| `src/AI/AetherAiConfig.cs` | `176` | `AetherAiConfig`, `GamePhase` | Cấu hình AI thuần C# (đã xóa `AetherAiConfig`), tham số LOD (`2560px` / `5120px`, `2.5x` cadence, `12/tick` materialize) & Living Kingdom |
| `src/AI/KingdomIdentity.cs` | `183` | `KingdomRace`, `SimLodTier`, `VassalBonusKind`, `PersonalityVector`, `KingdomCatalog` | 6 Chủng tộc (`Solarian`, `SylvanElf`, `IronDwarf`, `Orc`, `ArcaneConclave`, `SkyLeague`), 12 Vương quốc, `GetRaceRoleMultiplier`, `StrategicKingdomState` |
| `src/AI/AetherKingdomBrain.cs` & `.Types.cs` | `316` + `280` | `AetherKingdomBrain`, `TeamState`, `BaseZone`, `AiSquad` | Điều phối tổng thể AI, `ConfigureKingdom`, stagger timers, sync `DiplomacySystem` & `EspionageSystem`, `0-alloc` dispatch loop |
| `src/AI/AetherKingdomBrain.Lod.cs` | `252` | `AetherKingdomBrain` (partial) | `EvaluateAllTeamLodTiers`, Tier A (`<=2560px`), Tier B (`<=5120px`, `2.5x` cadence), Tier C time-sliced (`<=2 teams/tick`), Lanchester border clashes, materialization `<=12/tick` |
| `src/AI/AetherKingdomBrain.KingdomActions.cs` | `347` | `AetherKingdomBrain` (partial) | `EnsureKingdomCommanderAndCorps`, `CastAiCommanderCombatSkills`, `EnsureKingdomSettlementsAndConvoys`, `EnsureBorderDefenseWalls`, `IsFortificationWall`, `IsSpotClearOfBuildings` |
| `src/AI/AetherKingdomBrain.SaveLoad.cs` | `354` | `AetherKingdomBrain` (partial) | Export/Import nhị phân: `TeamState`, `StrategicKingdomState`, `EnemyTagExposure[16]`, `DiplomacySystem`, `EspionageSystem`, `LodTier` |
| `src/AI/WWDoctrine.CounterMemory.cs` | `108` | `WWDoctrine` (partial) | `UpdateEnemyTagExposure` (lọc Fog-of-War + `ScoutRevealSec`), `ComputeTacticalTagCounterMultiplier` (65% Race + 35% Counter) |
| `src/AI/DiplomacySystem.cs`, `.Types.cs`, `.Evaluation.cs` | `335` + `95` + `266` | `DiplomacySystem`, `DiplomaticState`, `DiplomaticTreatyMask`, `RelationPairState`, `DiplomaticReasonKind` | Ma trận `20x20` cố định không alloc; 3 trục `Trust (-100..+100)`, `Threat (0..100)`, `Grudge (0..100)`, 10 Hiệp ước, `WarScore`/`Truce`, `ReasonRing[6]`, `PendingDispatches[16]` |
| `src/AI/EspionageSystem.cs` | `276` | `EspionageSystem`, `EspionageOpKind` | 3 ô Spymaster / phe, tích lũy `SpyNetwork (0..100)`, 6 điệp vụ (`ScoutLedger`, `GranaryArson`, `InciteUnrest`, `SabotageSupply`, `SowDiscord`, `BribeGatekeeper`) |
| `src/SimCore/World/SimWorld.Diplomacy.cs` | `41` | `SimWorld` (partial) | `DiplomacyMaskActive`, `HostileTeamMask[20]`, `AlliedTeamMask[20]`, `AreTeamsHostile`, `AreTeamsAllied` |
| `src/UI/DispatchCatalog.cs` & `AetherInGameHud.DispatchFeed.cs` | — | `DispatchCatalog.Extended` (`DSP_19..27`) | 9 mẫu Dispatch Ngoại giao / Tối hậu thư / Điệp báo không popup; nút 1-click `Sign Pact` / `Join Ally` / `Send Aid` / `Accept Peace` / `Diplomacy` |
| `src/UI/Hud/AetherInGameHud.DiplomacyDrawer.cs` | `219` | `AetherInGameHud` (partial) | Tab 2 `"Diplomacy & Intel"` trong `RoyalCourt (F6)`: bảng quan hệ 3 trục, `ReasonRing`, nút ký ước/chiến tranh/chư hầu & 3 ô Spymaster |
| `src/UI/Hud/AetherInGameHud.PauseAndAtlas.cs` & `.Minimap.cs` | — | `EmpireAtlasOverlay`, `AetherMinimapControl` | `Lens F3` (`MapOverlayLens.DiplomacyAndRaces`): tô vòng lãnh thổ, tuyến Trade/Convoy, mũi tên chiến tuyến, nhãn Chủng tộc/Trust/SpyNet |

---

## 2. Kiến trúc `3-Tier Sim LOD` (Hiệu năng `20+` Vương quốc trên Open-World)

- **Đánh giá lại mỗi `15` ticks (`0.5s`) hoặc ngay lập tức khi camera nhảy `> 250px`** (`EvaluateAllTeamLodTiers`):
  - **Tier A (`TierA_ActiveTactical`)**: Cách `CameraFocus` `<= LodTierARadiusPx` (`2560px`, ~2 sector), hoặc có đơn vị Player/Đồng minh ở gần, hoặc đang bị lực lượng Player/Đồng minh tấn công (`attackedByPlayerAlly`). Chạy đầy đủ `Macro`, `Production`, `Tactics`, `Living Actions`.
  - **Tier B (`TierB_RegionalSkirmish`)**: Trong bán kính `<= LodTierBRadiusPx` (`5120px`, 2..4 sector). Chạy mô phỏng thật nhưng giãn chu kỳ timer (`LodTierBCadenceMultiplier = 2.5x`).
  - **Tier C (`TierC_StrategicAbstract`)**: Ngoài `5120px` và không giáp chiến với Player. Chạy `StepTierCKingdomAbstract` dạng time-slice (`<= 2 teams/tick`, ~0.2Hz) tích lũy `PowerPool`, `FoodStock`, `AlloyStock`, `AetherStock`, `SettlementCount` và đánh trận biên giới tất định theo mô hình Lanchester mỗi `LodTierCClashIntervalTicks` (`150` ticks), không tạo micro squad thừa.
- **Materialization / Dematerialization có trần (`MaxMaterializeUnitsPerTick = 12`)**:
  - Khi Vương quốc chuyển `Tier C -> A/B`: tiêu dần `PowerPool` để hiện thực hóa tối đa `12` quân/tick tại khu an toàn (`TryFindNearestPassableTile`), tuyệt đối không gây lag spike khi kéo camera.
  - Khi quân AI ở Tier C đứng rảnh lâu hơn `DematerializeIdleTicks` (`5400` ticks = `180s`): thu hồi bớt lính thường (giữ nguyên Tướng, Thợ, Tàu chở, Nhà) quy đổi ngược vào `PowerPool`.

---

## 3. Hành vi Quốc gia Sống & Counter-Doctrine (`TacticalTagMask`)

1. **Vương quốc mở rộng như Đế chế thật (`AetherKingdomBrain.KingdomActions.cs`)**:
   - **Tướng & Quân đoàn (`Corps`)**: Tự chiêu mộ Tướng Chibi theo `PreferredCommander` của nguyên mẫu (`Vaelen`/`Lyra`/`Mira`), gán tối đa `12` quân chưa có Corps vào `CorpsId`, và tung kỹ năng `Q/W/E` khi giao chiến (`CastAiCommanderCombatSkills`).
   - **Mở Làng & Convoy (`EnsureKingdomSettlementsAndConvoys`)**: Mở Settlement `T2` tại thủ đô rồi mở thêm các Hamlet `T1` lân cận (`MaxAiSettlementsPerKingdom = 4`), nâng cấp `T1 -> T2 -> T3`, tự thiết lập `SupplyRoute` Rations/Alloy giữa các Settlement (bật `virtualLod` ở Tier B/C), và bơm Rations khẩn cấp khi thiếu lương (`Solarian`/`SylvanElf`/`IronDwarf`).
   - **Tường thủ biên giới (`EnsureBorderDefenseWalls`)**: Dựng hàng rào hướng về kẻ địch (`bld_aegis_wall` cho Iron Dwarf, `bld_bastion_wall` + `bld_aegis_wall` cho Solarian, `bld_palisade` cho Elf/Orc) có kiểm tra `IsSpotClearOfBuildings` tránh chồng công trình.
2. **Đọc `TacticalTagMask` trung thực với Fog-of-War (`WWDoctrine.CounterMemory.cs`)**:
   - `UpdateEnemyTagExposure` chỉ quét các đơn vị địch nằm trong ô `FogOfWarSystem.StateVisible` (hoặc đang bật `ScoutLedger` từ `EspionageSystem`).
   - Cập nhật EMA (`alpha = 0.25f`) vào `TeamState.EnemyTagExposure[16]`.
   - `ComputeTacticalTagCounterMultiplier` kết hợp `65%` bản sắc chủng tộc (`GetRaceRoleMultiplier`) + `35%` nhu cầu khắc chế tag đang đối đầu (`AntiArmor`, `AntiAir`, `SwarmClear`, `Detector`, `Raider`, `AntiShield`).

---

## 4. Ngoại giao 3 Trục, Điệp báo & Nối SimWorld/HUD

- **3 Trục Quan hệ (`RelationPairState`)**:
  - **Thương mại / Tin cậy (`Trust`: `-100..+100`)**: Chi phối `TradePact`, `OpenBorders`, thuế quan & viện trợ; tăng qua giao thương/cứu trợ (`ReliefAidSent`), tụt khi vi phạm hiệp ước hoặc lộ gián điệp (`TreatyBroken`, `SpyCaught`).
  - **Đe dọa / Liên minh (`Threat`: `0..100`)**: Chi phối `DefensivePact`, `MilitaryAlliance`, `VassalOf` (12 loại `VassalBonusKind`).
  - **Thù hận / Chiến tranh (`Grudge`: `0..100`, `WarScore`: `-100..+100`, `WarExhaustion`, `TruceTicksLeft`)**: Khi Iron Dwarf bị phản bội, tốc độ giảm thù chỉ còn `0.25x` (`GetGrudgeDecayMultiplier`).
  - Mỗi thay đổi đều ghi vào `ReasonRing[6]` để người chơi kiểm tra minh bạch tại `RoyalCourt (F6) -> Diplomacy & Intel`.
- **Liên kết `SimWorld` & Combat**:
  - `DiplomacySystem.SyncWorldMasks` ghi trực tiếp bitmask `HostileTeamMask[20]` và `AlliedTeamMask[20]` lên `SimWorld`, bật `DiplomacyMaskActive = true`.
  - Mọi pha chọn mục tiêu & bắn tháp pháo kiểm tra qua `world.AreTeamsHostile(a, b)` — thay đổi chiến tranh/hòa ước có hiệu lực tức thì dưới `SimCore` trong khi các bài test Skirmish cũ (`DiplomacyMaskActive = false`) vẫn giữ nguyên ngữ nghĩa `Alliance` ban đầu.
- **Điệp báo (`EspionageSystem`)**: Mỗi phe có `3` ô `Spymaster`, tự tích lũy `SpyNetwork (0..100)` theo thời gian; hỗ trợ 6 lệnh chiến lược không cần micro bản đồ: `ScoutLedger` (lộ thông số & mở tag 300s), `GranaryArson` (đốt 40% Rations), `InciteUnrest` (-Loyalty/-Mood), `SabotageSupply` (cắt Alloy/tạm nghẽn), `SowDiscord` (phá Trust giữa địch và đồng minh), `BribeGatekeeper` (rút giáp khiên tường).

---

## 5. Kiểm chứng (`Phase22LivingAiDiplomacyTests` & Godot QA)

- **Unit & Simulation Tests (`--phase22`, thuộc full suite)**:
  1. `VerifyThreeTierSimLod`: Khẳng định Tier A/B/C phân tầng đúng khoảng cách, Tier C đánh nhau trừu tượng không sinh micro squad, và chuyển về Tier A khi camera nhảy tới với số quân materialization có kiểm soát.
  2. `VerifyLivingKingdomsDiplomacyAndEspionage`: Khẳng định 3 trục Ngoại giao, chuyển trạng thái `AreTeamsHostile`/`AreTeamsAllied` tức thời, phát thẻ `Dispatch Feed`, 4 Vương quốc AI tự mở Settlement + Convoy + Border Wall + Tướng, và thực thi `ScoutLedger` / `GranaryArson` / `SignPeaceTreaty` + `Truce`.
  3. `VerifyTacticalTagCounterDoctrine`: Đối phương dùng lực lượng bay -> AI cập nhật `EnemyTagExposure[14]` và đẩy hệ số ưu tiên chọn `hum_arbalest` (`AntiAir`) vượt trội.
  4. `VerifyBrainSaveLoadRoundtrip`: Khẳng định bảo toàn toàn bộ `TeamState`, `LodTier`, `RelationPairState`, `SpyNetwork` sau Export/Import nhị phân.
- **Godot Headless/Visual QA (`--qa-ai=<dir>`)**: Sinh ván 5 phe (`Player` + `4` Vương quốc AI trên `2560x2560` tiles = `51,200x51,200 px`), chụp `ai01_strategic_lens_f1.png`, `ai02_strategic_lens_f3_diplo.png`, `ai03_royal_court_diplomacy_intel.png`, `ai04_ai_kingdom_clash_and_walls.png`.
