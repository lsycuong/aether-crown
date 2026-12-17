# 07 — AI 20 Factions (`AetherKingdomBrain` / `WWIntel` / `WWDoctrine` / `WWMacro` / `WWProduction` / `WWTactics` / `WWStrategicWeapons`)

> **Trạng thái**: `[Đã cập nhật theo Session #6 — tái cấu trúc WWBrain -> AetherKingdomBrain, xóa AetherAiConfig; xem thêm 12_LIVING_AI_DIPLOMACY.md cho 3-Tier Sim LOD, Vương quốc Fantasy, Ngoại giao 3 trục & Điệp báo]`

Tài liệu đặc tả lõi điều phối chiến thuật/kinh tế AI cho tối đa 20 phe đồng thời (`WWIntel.MaxTeams = 20`) theo chuẩn SoA/0-alloc của SimCore C#. Toàn bộ nằm trong `src/AI/` (tất cả file `<= 500` dòng, không phụ thuộc Godot SceneTree/Node). Phần mở rộng cấp Quốc gia (`3-Tier Sim LOD`, Chủng tộc, Convoy, Tường biên giới, Ngoại giao 3 trục, Điệp báo) được tách sang [12_LIVING_AI_DIPLOMACY.md](12_LIVING_AI_DIPLOMACY.md).

---

## 1. Tổng quan Kiến trúc & Luồng thực thi

`AetherKingdomBrain` (thay thế `WWBrain` cũ) là bộ điều phối trung tâm gắn trên `SimCore`, vận hành hoàn toàn trên dữ liệu SoA (`UnitStore`, `MapGrid`, `TeamState`) với PRNG xác định riêng cho từng đội (`TeamState.RngState`, xorshift64).

```text
GameBootstrap.NetAndReplay / Match / SandboxEditorPanel / AcSaveGame
  ├── AetherAiConfig.CreateDefault() ──► cấu hình thuần C# (đã xóa AetherAiConfig)
  ├── AetherKingdomBrain.Initialize / Reset ──► WWUnitCatalog.Build(registry) + ConfigureKingdom + Diplomacy/Espionage Reset
  ├── AetherKingdomBrain.Tick(world, registry, dt, currentFps)
  │     ├── Đồng bộ simTeam.IsAi & simTeam.AiDifficulty cho 20 team
  │     ├── Early-out: if (!anyAi) return; (bỏ qua EnsureUpdated & RefreshConnectivity)
  │     ├── Diplomacy.Tick & Espionage.Tick (nếu EnableLivingDiplomacy / EnableEspionage)
  │     ├── WWIntel.EnsureUpdated() ──► Reset/Rebuild lưới 32x32, BaseZoneIntel, phủ Turret/AntiNuke
  │     ├── UpdateLodTiersAndTierCSlice() ──► Tier A/B/C LOD + Lanchester abstract clashes + Materialize (<=12/tick)
  │     ├── RefreshConnectivity()   ──► Land/Hover tới địch, Pool reachability, HasWaterAccess (±25 tile)
  │     ├── WWMacro.TryExecuteReadyGoal() ► Khớp lệnh ngay nếu đủ Credits cho Treasury Goal
  │     └── Staggered Timers (nhân hệ số AetherAiConfig.GetDifficultyCadence & LOD cadence):
  │           ├── MacroTimer (1.2s)             ──► CachedThreat + WWMacro.TickMacro
  │           ├── ProdTimer (1.3s)              ──► WWDoctrine.UpdateEnemyTagExposure + WWProduction.ProduceUnits
  │           ├── TacticsTimer (2.0s)           ──► WWTactics.TickTactics(..., elapsed) + StepKingdomLivingActions
  │           └── StrategicTimer (max(2.2, 3s)) ──► WWStrategicWeapons.TickStrategicWeapons
  └── AetherKingdomBrain.SaveLoad   ──► ExportState / ImportState (BinaryWriter/Reader + LOD + Diplomacy + Espionage)
```

### Luồng phụ thuộc dữ liệu
- **Đọc tĩnh & cấu hình**: `AetherAiConfig` cung cấp thông số độ khó + LOD trong C# (xóa bỏ phụ thuộc `game_data/AetherAiConfig`); `WWUnitCatalog.Build(RwUnitRegistry)` phân loại tĩnh 29 `WWRole` kèm `AltNames`; `WWUnitBridge` cache hành động nâng cấp/xây dựng/đặc biệt theo tham chiếu `RwUnitRegistry`.
- **Nhận thức không gian**: `WWIntel` tổng hợp ảnh chụp trận địa mỗi đội (`TeamSnapshot`) và lưới `32x32` (`WWIntel.GridN = 32`); `WWMapBridge` + `WWPathBoost` cung cấp liên thông vùng địa hình và điểm đặt/tập kết hợp lệ; `WWDoctrine.UpdateEnemyTagExposure` cập nhật phơi nhiễm `TacticalTagMask` trung thực theo Fog-of-War.
- **Quyết định & ra lệnh**: `WWMacro`, `WWProduction`, `WWDoctrine`, `WWTactics`, `WWStrategicWeapons` và `AetherKingdomBrain.KingdomActions` phát lệnh qua `SimWorld` & `ColonySimulationSystem`.

---

## 2. Bản đồ File -> Class & Hàm cốt lõi

### 2.1. Điều phối, Cấu hình, Vương quốc, Ngoại giao & Bridges (`src/AI/*.cs`)

| File (dòng) | Class / Struct chính | Hàm & Trách nhiệm cốt lõi |
|---|---|---|
| `src/AI/AetherKingdomBrain.cs` & `.Types.cs` (`316`+`280`) | `AetherKingdomBrain`, `TeamState`, `BaseZone`, `AiSquad` | `Initialize`, `Reset`, `ConfigureKingdom`, `Tick`, `RefreshConnectivity`, xorshift64 (`SeedRng`, `NextDouble/Float/Int`), `GetProtectedReserve`. |
| `src/AI/AetherKingdomBrain.Lod.cs` (`252`) & `.KingdomActions.cs` (`347`) | `AetherKingdomBrain` (partial) | `EvaluateAllTeamLodTiers` (Tier A/B/C), Lanchester border clashes, materialization `<=12/tick`, Tướng Chibi + Làng + Convoy + Tường biên giới (`IsFortificationWall`). |
| `src/AI/AetherKingdomBrain.SaveLoad.cs` (`354`) | `AetherKingdomBrain` (partial) | `ExportState`, `ImportState` lưu/khôi phục `MatchSeed`, 20 `TeamState`, `LodTier`, `EnemyTagExposure`, `Diplomacy`, `Espionage`, `BaseZones`, `Squads` + remap `UnitHandle`. |
| `src/AI/AetherAiConfig.cs` (`176`) | `AetherAiConfig`, `GamePhase` (`Early..WorldWar`) | `CreateDefault`, `GetPhase`, `ComputeDynamicUnitCap`, `ComputeDynamicFabCap`, `ShouldPauseProduction`; 6 mức `AiDifficulty` (`-2..3`) + tham số LOD (`2560px`/`5120px`). |
| `src/AI/KingdomIdentity.cs` (`183`), `DiplomacySystem*.cs`, `EspionageSystem.cs` | `KingdomCatalog`, `DiplomacySystem`, `EspionageSystem` | 12 Vương quốc Fantasy (6 Chủng tộc), Ngoại giao 3 trục, 10 Hiệp ước, `SpyNetwork` & 6 điệp vụ — xem chi tiết tại [12_LIVING_AI_DIPLOMACY.md](12_LIVING_AI_DIPLOMACY.md). |
| `src/AI/WWUnitCatalog.cs` (`437`) | `WWUnitCatalog`, `WWRole` (29 giá trị), `WWUnitProfile` | `Build`, `Get`, `Classify`, `DetermineRole`, `ClassifyFactoryByCapabilities`, `EnumerateBuildableNames` (`Core.CanBuildUnits`, `[canBuild_*]`, `SpawnUnits/ProduceUnits`). |
| `src/AI/WWUnitBridge.cs` (`404`) | `WWUnitBridge`, `SpecialActionKind` (9 giá trị), `WWActionMeta`, `WWBuildableBuildingsSet` | Cache theo `RwUnitRegistry`: `GetActionMeta` (cap 4096), `GetSpecialActions`, `GetBuildableBuildings`, `CanBuilderBuild`, `CanBaseBuild`, `GetTeamBuildableBuildings`, `GetTrainableUnits`, `FindProducibleBuilder`. |
| `src/AI/WWUnitBridge.Upgrades.cs` (`257`) | `WWUnitBridge` (partial), `WWUpgradeCandidate` | `GetUpgradeCandidates`, `HasUpgradeAction`, `PickBestUpgradeAction`, `CanAffordUpgradeNow`, `RunUpgradeAction`, `CanRunActionStructurally` (`LogicBoolean`), `HasFollowUpUpgrade` (`depth <= 4`). |
| `src/AI/WWIntel.cs` (`366`) | `WWIntel`, `GridCell`, `BaseZoneIntel`, `TeamSnapshot`, `AntiNukeBubble`, `ThreatBreakdown` | `EnsureUpdated` (refresh động `<600` quân), `Rebuild`, `IsBugFaction`, scratch arrays `_sumXScratch/_sumYScratch/_posCountScratch`, `MaxTeams = 20`, `GridN = 32`. |
| `src/AI/WWIntel.Spatial.cs` (`474`) | `WWIntel` (partial) | `AccumulateGridCellStats`, `SplashTurretCoverage`, `SplashAntiNukeCoverage`, `ClassifyUnitIntoSnapshot`, `FinalizeTeamSnapshots`, `PopulateBaseZoneAndForceSplit`. |
| `src/AI/WWIntel.Queries.cs` (`337`) | `WWIntel` (partial) | `MarkPoolOwner`, `FindNearestEnemyAnchor`, `GetCoveringEnemyAntiNukeAmmo`, `GetEnemyTurretDensityAt`, `GetEnemyThreatBreakdownAt`, `GetEnemyPowerAt`, `HasFriendlyNear`, `HasFreePoolInBase`, `HasEnemyNearBase`, `RefreshBaseUnitsFromIntel`. |
| `src/AI/WWMapBridge.cs` (`300`) | `WWMapBridge`, `WWConnectivityReport` | `CanReachSafe` (thoát footprint bán kính 6), `AnalyzeConnectivity`, `DetectChokepointAlongLine` (`Clearance <= 2`), `TryFindLandingShore`, `IsPoolFreeAtWorld`. |
| `src/AI/WWPathBoost.cs` (`155`) | `WWPathBoost` | `ComputeTargetSolverThreads`, `IsHighPriorityShortPath` (Manhattan `<120`), `TryClampToReachableTile`, `TryFindOpenTileInRegion`. |
| `src/AI/WWDoctrine.cs` (`198`) & `.CounterMemory.cs` (`108`) | `WWDoctrine`, `EnemyThreatProfile` | `AnalyzeThreats`, `UpdateEnemyTagExposure` (Fog-honest `TacticalTagMask`), `ComputeTacticalTagCounterMultiplier`, `GetTargetRatio`, `ComputeMixWeight`. |
| `src/AI/WWDoctrine.Selection.cs` (`328`) | `WWDoctrine` (partial) | `PickBestUnitForFactory`, `PickBestUnitForFactoryCore`, `ScoreCombatCandidate` (đảo, chủng tộc + `TacticalTagMask` counter, anti-monopoly). |
| `src/AI/WWProduction.cs` (`308`) | `WWProduction`, `PrioritizedFactory` | `ProduceUnits` (check `team.AiDisabled`), `CollectPrioritizedFactories`, `FindZoneForFactory`. |
| `src/AI/WWStrategicWeapons.cs` (`211`) | `WWStrategicWeapons` | `TickStrategicWeapons`, `IsWithinSiloRange`, `TryPickBestNukeSpot`: ưu tiên nạp đạn Anti-Nuke (`5/8/12`), đạn Nuke `13000` (max 4), salvo vượt lá chắn. |

### 2.2. Kinh tế, Xây dựng & Mở rộng (`src/AI/Macro/*.cs` — 7 file)

| File (dòng) | Class / Struct chính | Hàm & Trách nhiệm cốt lõi |
|---|---|---|
| `src/AI/Macro/WWMacro.cs` (`320`) | `WWMacro` | `TickMacro`, `FindBuildableFabricatorType`, `FindBuildableExtractorType`, `FindBuildableRoleType` (lọc theo `CanBaseBuild` + fallback `IsBugFaction`), `UpdateFactoryRallyPoints`. |
| `src/AI/Macro/WWMacro.Zones.cs` (`484`) | `WWMacro` (partial) | `EnsureInitialBaseZones` (thăng cấp base phụ khi mất Main, quét mỏ `<=420px`), `UpdateBaseMaintenance` (sửa, tạo/chuyển thợ, hủy base rỗng sau `11000/60s`), `UpdateBaseZone` (1..4 công trình song song). |
| `src/AI/Macro/WWMacro.Placement.cs` (`355`) | `WWMacro` (partial) | `PickBuilding` (chấm điểm 14 `WWRole` công trình, ngưỡng `rearShielded`/`protectedMain`/`fortifiedMid` cho Fab, `HasOuterShieldBase`, `IsAntiNukeCovered`). |
| `src/AI/Macro/WWMacro.BuildSpots.cs` (`269`) | `WWMacro` (partial) | `FindBuildSpot` (36 góc cực có định hướng, `stackalloc float[16]` tránh mỏ `46px`), `IssueBuildOrder` (check biển `>=300` tile), `FindBestBuilderForBuilding`. |
| `src/AI/Macro/WWMacro.Expansion.cs` (`304`) | `WWMacro` (partial) | `ExpandTerritory` (`ResourceOutpost` & `ForwardOutpost`), `PickForwardAnchorUnit`, `IsSafeExpansionSpot`, `HasEnemyTurretInRange`, `IsSafeForwardSpot`, `TryPickBestResourcePool`. |
| `src/AI/Macro/WWMacro.Upgrades.cs` (`357`) | `WWMacro` (partial) | `TryExecuteReadyGoal` (chuỗi tối đa 3 nâng cấp eco liên tiếp), `PlanTreasuryGoal` (quét 64+16 nhà eco, Fab Boom, ExpFac, AntiNuke/Nuke, `TrainCapitalUnit`), `durTicks` `[360..1350]`. |
| `src/AI/Macro/WWMacro.BatchUpgrades.cs` (`170`) | `WWMacro` (partial), `PendingUpgrade` | `PerformBatchUpgrades` (`UpgradeScanCursor` quay vòng `maxCheck = min(n, 72)`, tối đa `4..40` nâng cấp/lượt), `ScoreUpgradePriority`, `IsUnitFrontline`. |

### 2.3. Tác chiến, Hộ tống & Đổ bộ (`src/AI/Tactics/*.cs` — 8 file)

| File (dòng) | Class / Struct chính | Hàm & Trách nhiệm cốt lõi |
|---|---|---|
| `src/AI/Tactics/WWTactics.cs` (`400`) | `WWTactics` | `TickTactics`, `RecallStrayBuildersAndStuckUnits`, `ClearUnitOrder`, `IssueBatchOrder` (`CollectionsMarshal.AsSpan`), `GetValidatedStagingSpot`. |
| `src/AI/Tactics/WWTactics.Attack.cs` (`331`) | `WWTactics` (partial) | `UpdateAttackSquad`, `PickFlankStagingSpot` (`±48°`), `ShouldRetreat` (`<45%` HP & `<0.28x` lực địch, `enemyPower > 35`), `FindSafeRepairBase`. |
| `src/AI/Tactics/WWTactics.Defense.cs` (`310`) | `WWTactics` (partial) | `DefendAllies`, `AssignSectorPatrols`, `DefendThreatenedOutposts`, `DispatchBaseDefense`, `ScrambleDefendersToPoint`, `RetreatDamagedTitans`. |
| `src/AI/Tactics/WWTactics.Escorts.cs` (`265`) | `WWTactics` (partial) | `EstimateVipEscortCap` (`3` cho >=12k, `2` cho pháo >=2500), `CleanupAndCountEscorts`, `AssignEscorts`, `PushEscortedVipsToFront` (`pushed < 4`). |
| `src/AI/Tactics/WWTactics.Helpers.cs` (`302`) | `WWTactics` (partial) | `FindBaseZoneIndexNeedingBuilder`, `IsAirWing`, `InferSquadDomain`, `IsSeaCapableGround`, `CanVipOperateAcrossMap`, `FindBestFrontRallyBase` (strided scan), `FindEnemyNearPoint`. |
| `src/AI/Tactics/WWTactics.Squads.cs` (`345`) | `WWTactics` (partial) | `PruneAndAssignSquadSet`, `RecruitSquad` (VIP + pháo `<=30%` + AA `<=28%` + thợ `1/14`), `DispatchAirWings` (5..20 chiếc), `StepSquads`, `UpdateDefenseSquad`. |
| `src/AI/Tactics/WWTactics.Targeting.cs` (`430`) | `WWTactics` (partial) | `PickStrategicTarget`, `PickTargetForSquad` (`topK=10`, phạt `TeamAA * 110f` cho AirWing, fallback quét có chặn 8 slot), `PickFirstReachable`, `TryPickStrategicTarget`, `FindReachableTargetForUnit`. |
| `src/AI/Tactics/WWTactics.Transports.cs` (`258`) | `WWTactics` (partial) | `ManageCargoTransportsAndFortresses` (bảo vệ chiến hạm `>=12000`/Exp khỏi bị dùng làm transport), `TryBoardWaitingCrossingSquads`, `TryBoardIdleLandUnits`, `StepAmphibiousCrossingSquad`. |

---

## 3. Chi tiết Cơ chế Hoạt động

### 3.1. `AetherAiConfig` & 6 mức `AiDifficulty` (`-2..+3`)
`AetherAiConfig` (`src/AI/AetherAiConfig.cs`) cấu hình thuần C# không còn phụ thuộc `game_data/AetherAiConfig`:
- Default: `MaxUnitsPerAi = 0` (auto-split động theo `MaxUnitsPerAiBase = 700` & `AliveTeamCount`), `MaxFabricatorsPerAi = 150`, `MaxQueuePerFactory = 5`, `IntelRefreshTicks = 90`, `MinFpsForUnitProduction = 30`, `NukeMinCredits = 35000`, `NukeMinIncome = 120`, `BaseZoneRadiusMain = 680f`, `AggressionScale = 1.0f`, kèm bộ tham số `3-Tier Sim LOD` (`LodTierARadiusPx = 2560f`, `LodTierBRadiusPx = 5120f`).
- **Pha trận đấu (`GetPhase`)**: xét cả `Credits`, `EstimatedIncome`, `TotalCombatUnits`, `BaseCount`, `TickNumber` (`3900` / `11400` / `25500` ticks @30Hz) -> `Early` / `Mid` / `Late` / `WorldWar`.
- **6 mức `AiDifficulty` (`-2..+3`)**:
  - `GetAiIncomeMultiplier` (`WWConfig.cs` -> `TeamState.GetAiIncomeMultiplier` tại `src/SimCore/RwTeamColors.cs`): `-2 = 0.4x`, `-1 = 0.7x`, `0 = 1.0x`, `1 = 1.4x`, `2 = 1.8x`, `3 = 3.7x` (`+1.5f` ở mức `3`). Hệ số này nhân trực tiếp vào **thu nhập thật** trong `EconomyAndBuildSystem.Step.cs` (`team.GetEffectiveIncomeMultiplier`) lẫn `EstimatedIncome` của `WWIntel.Spatial.cs`.
  - `GetDifficultyCadence`: `-2: 1.75x`, `-1: 1.35x`, `0: 1.0f`, `1: 0.88f`, `2: 0.76f`, `3: 0.65f`; kèm `GetEffectiveAggressionScale`, `GetMaxTechTierForDifficulty` (`-2 -> 1`, `-1 -> 2`, `>= 0 -> 3`), `AllowExperimentalForDifficulty` (`>= 0`), `AllowNukesForDifficulty` (`AllowNukes && aiDifficulty >= 0`), `ShouldPauseProduction` (`MinFpsForUnitProduction > 0 && currentFps < MinFpsForUnitProduction`).

### 3.2. `WWUnitCatalog` & `WWUnitBridge` (Hỗ trợ Mod & Bug Faction)
Không hard-code danh sách unit name cố định:
1. `WWUnitCatalog.Build(registry)` index `Core.Name`, `LowerName`, và `Core.AltNames` vào `_byName`. Quét `Core`, `Movement`, `Attack` và `EnumerateBuildableNames` (`Core.CanBuildUnits`, `[canBuild_*]`, `SpawnUnits`/`ProduceUnits` trong `Actions`) để gán `WWRole` gồm **29 vai trò**:
   - Lính & Thợ: `FRONTLINE_ARMOR`, `SIEGE_ARTILLERY`, `ANTI_AIR_GROUND`, `AIR_INTERCEPTOR`, `AIR_GUNSHIP`, `AIR_BOMBER`, `NAVAL_SURFACE`, `NAVAL_AA`, `NAVAL_SUB`, `NAVAL_SIEGE`, `TITAN_EXP`, `BUILDER_BASIC`, `COMBAT_ENGINEER`, `TRANSPORT`.
   - Công trình: `FACTORY_LAND`, `FACTORY_AIR`, `FACTORY_SEA`, `FACTORY_MECH`, `FACTORY_EXP`, `TURRET_GROUND`, `TURRET_AA`, `DEFENSE_LASER`, `DEFENSE_REPAIR`, `ECON_EXTRACTOR`, `ECON_FABRICATOR`, `SUPER_NUKE`, `SUPER_ANTINUKE`, `OUTPOST`, `OTHER`.
2. `ClassifyFactoryByCapabilities`: phân loại chính xác các nhà lai có vũ khí tự vệ như `bugNest` thành `FACTORY_LAND`; đồng thời gắn cờ `IsBug`, `IsModUnit`, `IsModularSpider`, `IsCommandCenter`, `TechTier`, `PowerScore`.
3. `WWUnitBridge`: cache theo `RwUnitRegistry` (`_upgradeCache`, `_buildableCache`, `_actionMetaCache`, `_followUpCache`). `GetActionMeta` phân loại 9 `SpecialActionKind` (`Upgrade`, `ModeTransform`, `BuildNukeAmmo`, `LaunchNuke`, `BuildAntiNukeAmmo`, `Unload`, `Toggle`, `RefundOrDowngrade`). `CanRunActionStructurally` đánh giá `IsActive`/`IsLocked`/`RequireConditional` via `EconomyAndBuildSystem.BuildEvalContext`; `RunUpgradeAction` đi fast-path `TryStartUpgrade` nếu thuần Credits, hoặc `TryExecuteAction` nếu có custom resources/effects.

### 3.3. `WWIntel`, `WWMapBridge` & `WWPathBoost`
- **`WWIntel`**: Lưới `GridN = 32` (`1024` `GridCell`). Khi `Store.ActiveCount < 600`, `EnsureUpdated` giới hạn `effectiveRefresh = Math.Min(refreshTicks, 30)`. `SplashTurretCoverage` (`falloff = 1.0 - 0.45 * dist / rad`, trọng số AA `0.85f`, ground `1.0 + TechTier * 0.25f`) & `SplashAntiNukeCoverage` (`DefaultAntiNukeCoverRadius = 1150f`) tính giao điểm hình tròn với từng cell AABB; `GetCoveringEnemyAntiNukeAmmo` lấy `Math.Max(exactCover, cellCover)` theo `AntiNukeBubbles`. `FinalizeTeamSnapshots` tính `IsBugFaction` (`BugUnitCount > 0 && BugUnitCount >= NonBugUnitCount`), `EstimatedIncome` (tổng `GenerationCredits / MaxF(0.3f, GenerationDelay)` đã xây xong, nhân `GetEffectiveIncomeMultiplier`), `UnderMajorAttack` (`DistressThreat >= 10.0f`), lan `AllyUnderAttack`, check `HasSafeNearbyPool` (`<= 1500f`), và chia lực lượng gần/xa base (`PopulateBaseZoneAndForceSplit`).
- **`WWMapBridge` & `WWPathBoost`**: `CanReachSafe` thoát footprint bán kính `6` tile; `AnalyzeConnectivity` báo cáo `CanReachLand/Hover/Water/Air`, `HasCliffBarrier/WaterBarrier/Chokepoint` (`Clearance <= 2`); `TryFindLandingShore` tìm bãi cạn thuộc cùng `Land` region với mục tiêu và giáp `Water/Hover` đi tới được từ điểm xuất phát; `WWPathBoost` cấp `ShortPathManhattanThreshold = 120` và `TryFindOpenTileInRegion`.

### 3.4. `WWMacro`, `WWProduction` & `WWDoctrine`
- **`WWMacro.TickMacro`**:
  1. `EnsureInitialBaseZones`: thăng cấp base phụ đông nhà nhất thành `Main` nếu `Main` bị phá; tự tạo lại từ CC/Factory/Builder nếu mất hết; scan mỏ an toàn `<= 420px`.
  2. `UpdateBaseMaintenance` & `UpdateBaseZone`: sửa nhà, đẻ/điều chuyển thợ, thăng hạng `Expanding -> Active`, hủy base rỗng (`EmptyAbandonTimerSec > 11000f / 60f`, nhân tốc độ khi có địch), và đặt tối đa 1..4 công trình/lượt. `FindBuildableFabricatorType`/`ExtractorType`/`RoleType` ưu tiên đồ base xây được (`CanBaseBuild`), fallback đúng phe `IsBug == isBugTeam`. `PickBuilding` áp `rearShielded`/`protectedMain`/`fortifiedMid` cho Fab; `FindBuildSpot` thử **36 góc cực** + `stackalloc float[16]` tránh mỏ `46f`, và `IssueBuildOrder` chặn xây Naval Yard ở vũng nước `< 300` tiles.
  3. `ExpandTerritory`: mở `ResourceOutpost` và `ForwardOutpost` qua `IsSafeExpansionSpot` + `HasEnemyTurretInRange`.
  4. `PlanTreasuryGoal` / `TryExecuteReadyGoal`: đặt mục tiêu tiết kiệm (nâng cấp chuỗi tối đa 3 eco upgrades, Fab Boom, ExpFac, AntiNuke/Nuke, `TrainCapitalUnit`) với `GetProtectedReserve`.
  5. `PerformBatchUpgrades`: dùng `UpgradeScanCursor` quay vòng (`maxCheck = min(n, 72)`), chạy 4..40 nâng cấp khi dư tiền ngoài `goalReserve`/`fabBuildReserve`.
- **`WWProduction` & `WWDoctrine`**: `ProduceUnits` kiểm tra `team.AiDisabled`, FPS throttle, `ComputeDynamicUnitCap`, giữ `econFloor = max(builderFloor, fabFloor)`, sắp `PrioritizedFactory` (`+1000` đang bị đánh, `+400` thiếu thủ, `-queueDepth * 150`), và bóp T1 fodder ở mid/late. `ScoreCombatCandidate` nhân `x4.2` cho Hover/Amphibious khi `!LandConnectedToEnemy`, cộng điểm `IsModUnit`, counter Air/Sub/Turret/Exp, và giảm trọng số khi unit đó đang xếp hàng sẵn trong xưởng.

### 3.5. `WWTactics` & `WWStrategicWeapons`
- **Thứ tự bắt buộc trong `WWTactics.TickTactics`** (`dtRw = Max(1f, elapsedSec * 60f)`):
  1. `RecallStrayBuildersAndStuckUnits`: xóa `AttackMove`/`AttackTarget`/`Patrol` hoặc `Guard` ngoài base trên builder; gỡ kẹt (`StuckTimer > 40f` hoặc `> 28f` cho `Build`, `> 150f` cho lính không phải `Patrol`/`Guard`); gọi idle builder về base thiếu thợ qua `IssueBatchOrder`. Kết hợp `RetreatDamagedTitans` (`<45%` HP về `RepairBayList` / base an toàn khi cách `> 340f`).
  2. `ManageCargoTransportsAndFortresses`: trước hết kiểm tra `LoadedTransports`, ép thả ngay nếu unit `IsExperimental` hoặc `Price >= 12000f` bị lọt vào transport; tiếp theo ưu tiên bốc squad `AmphibiousCrossing`, rồi tới lính lục địa bị kẹt đảo (`inSquad` bị bỏ qua), bay tới `TryFindLandingShore` (`<= 800f` khi gom batch) và gọi `TryUnloadAllCargo`.
  3. **Hộ tống / Cứu đồng minh / Tuần tra chạy TRƯỚC tuyển squad**:
     - `EscortTimerRw >= 360f`: `CleanupAndCountEscorts` dọn `Guard`/`Repair` hỏng/quá trần, `AssignEscorts` (bán kính `1600f`) gán `Guard` (hoặc `AssistBuildOrRepair` cho Titan `<85%` HP) tới `cap = 1/2/3`, và `PushEscortedVipsToFront` đẩy tối đa `4` VIP (`>=60%` HP) nhập squad đang đánh (`<= 3200f`) hoặc lập spearhead mới cùng `<= 6` quân rảnh.
     - `AllyRescueTimerRw >= 420f`: `DefendAllies` gửi tối đa `2` squad (`<= 4200f`), `<= 8` lính rảnh và `1` builder sửa CC đồng minh `<78%` HP.
     - `PatrolTimerRw >= 600f`: `AssignSectorPatrols` (chỉ khi `IdleCombatUnits.Count >= 18`) điều tối đa `4` đơn vị tuần tra tuyến đầu.
     - Lý do đặt bước (3) trước bước (4): VIP và lính hộ tống đã gắn `Guard`/`Patrol` sẽ không bị `RecruitSquad` bắt làm lính trơn.
  4. **Tuyển & Điều phối Squad (khi `!simTeam.AiDisabled`)**:
     - `PruneAndAssignSquadSet`, giữ `1..5 (+1)` squad thủ quanh base chính/tiền tuyến hở sườn.
     - Spawn Attack Squad (`airHint = squadId % 4 == 2`, `hoverHint`, `titanHint = squadId % 5 == 4`), chấp nhận cả lính đang `OrderType.Move` (để gom lính mới xuất xưởng ra rally point). Phối hợp pháo `<= 30%`, AA `<= 28%`, thợ sửa `1/14`; dựng điểm tập kết qua `GetValidatedStagingSpot` (`WWPathBoost.TryFindOpenTileInRegion`, `minClearance = 2`).
     - `DispatchAirWings` (5..20 chiếc, tối đa `2` wing/lượt, trần `3/6/9/14` theo phase) và Naval Squad (`>= 4` tàu, size `6/10/14`).
     - `StepSquads`: `UpdateAttackSquad` chờ tối đa `GatherTimerRw > 1800f` nếu `< 4` quân; squad `> 10` quân đánh xa `> 2400f` bật `StagingActive` (`PickFlankStagingSpot` `±48°`, thoát khi `>= 55%` tới `480f`, bị bắn trong `30` tick, hoặc timeout `700f`); `ShouldRetreat` (`4..14` quân, `<45%` HP & `squadPower < enemyPower * 0.28f` với `enemyPower > 35f`, `ActiveAgeRw <= 2800f`) rút `Move` về `FindSafeRepairBase` (đặt `ActiveAgeRw = 2900f` chống lặp); `PickTargetForSquad` (`topK = 10`, phạt `TeamAA * 110f` cho AirWing) kiểm cả `CanSquadReach` và `CanUnitEngageTarget` (đối không/đất/ngầm); phát `82%` `AttackMove` / `18%` `AttackTarget`, ghi nhận `AttackSquadsLaunched++`. Nếu bị cô lập bởi biển chuyển `AmphibiousCrossing` (timeout `> 900f` hạ về `Defending`).
  5. **Vét quân dự bị thủ điểm nóng (`OutpostDefendTimerRw >= 220f`)**: `DefendThreatenedOutposts` -> `ScrambleDefendersToPoint` chạy **SAU** bước tuyển squad (chỉ rút `OrderType.None`/`Move` ngoài squad, `<= 6` quân/đợt) để không cướp lính khỏi squad vừa lập.
- **`WWStrategicWeapons.TickStrategicWeapons`**:
  - Giữ `>= 1` Anti-Nuke nạp đủ `desiredAntiAmmo` (`12` khi `threat.NukeThreat > 0`, `8` khi `>= 40000` credits, mặc định `5`) trước khi chi `13000` credits mua đạn Nuke (max `4`/silo).
  - `IsWithinSiloRange` yêu cầu cự ly `>= 300f` và `<= Max(400f, AttackRange - 160f)`. `TryPickBestNukeSpot` lọc cụm có `TeamBuildingValue + TeamPower * 400 >= 4500f` và chặn friendly-fire O(1) qua `HasFriendlyNear(..., 1)`. Bắn đơn mục tiêu chưa có `GetCoveringEnemyAntiNukeAmmo`, hoặc chờ đủ `Max(2, coverAmmo + 1)` silo cùng tầm để phóng salvo tối đa `Min(inRange, coverAmmo + 2)` quả kèm nhiễu `[-55f, 55f]`.

---

## 4. Quy tắc Hiệu năng RTS & Bẫy cần tránh

1. **0-Allocation trên đường nóng vs Timer chậm**:
   - `WWIntel` tái sử dụng `_sumXScratch`, `_sumYScratch`, `_posCountScratch` (`MaxTeams = 20`); `CanUnitEngageTarget` đọc thẳng `UnitStore` & `world.Registry` không tạo `WWUnitCatalog`.
   - `WWMacro.BuildSpots` & `Expansion` dùng `stackalloc float[16]` / `stackalloc int[16..32]` kết hợp `SpatialGrid.QueryRadius`; `GetValidatedStagingSpot` dùng `stackalloc float[]` tránh heap alloc.
   - `WWTactics` truyền thẳng `CollectionsMarshal.AsSpan(slots)` qua `IssueBatchOrder` / `IssueAttackTargetOrder` / `IssueAssistBuildOrRepairOrder` để spread đội hình 1 lần thay vì lặp `IssueMoveOrder(1 unit)` gây kẹt thành chùm. Các `List<>`, `HashSet<int>` (`BuildInSquadSet`), `new int[topK]` trong `Tactics` / `WWStrategicWeapons` chỉ chạy ở timer chậm `2.0s–3.0s`, **tuyệt đối không** đưa vào đường nóng 30Hz hay vòng lặp từng unit.
2. **Tránh `O(N^2)` & Early-out không AI**:
   - `AetherKingdomBrain.Tick` thoát sớm ngay khi `!anyAi` trước `WWIntel.EnsureUpdated` và `RefreshConnectivity` để trận PvP không tốn chi phí quét intel.
   - Truy vấn turret/Anti-Nuke/sức mạnh địch đi qua `WWIntel.Grid` (`32x32`) O(1). `PerformBatchUpgrades` giới hạn `<= 72` nhà/lượt via `UpgradeScanCursor`; `PlanTreasuryGoal` giới hạn `64 + 16` nhà; `FindBestFrontRallyBase` stride-scan (`availSize / 60`) khi `AvailableCombatUnits.Count > 80`.
3. **Bẫy Snapshot-vs-Mutation & Khế ước với `SimCore`**:
   - **`AvailableCombatUnits` là snapshot đầu tick**: `WWIntel.Rebuild` chụp `AvailableCombatUnits` trước khi `TickTactics` chạy. Khi `AssignEscorts`, `DefendAllies`, `AssignSectorPatrols`, `PushEscortedVipsToFront`, hoặc `RecruitSquad` đổi `store.Order[s]` thành `Guard`/`Patrol`/`AttackMove`, mọi bước kế tiếp trong cùng tick **bắt buộc kiểm lại `world.Store.Order[s]` & `BuildInSquadSet`**.
   - **Bảo toàn `TargetSlot` của `Guard`/`Repair` (`src/SimCore/Combat/CombatSystem.Turrets.cs`)**: `StepUnitTurretsAndTargeting` cấm ghi đè `store.TargetSlot[s]` khi `store.Order[s]` là `Guard`, `Build`, `Repair`, `Reclaim`, `LoadCargo`; nếu sửa `CombatSystem` làm mất guard này, lính hộ tống sẽ quên VIP ngay khi bắn trả.
   - **Hoàn tất `AttackMove` (`SimWorld.Movement.cs` & `SimWorld.Physics.cs`)**: `HandleArrivalTransition` xóa `Order = None` cho cả `AttackMove` lẫn `Move` và hỗ trợ `crowdedArrived` (`distSq <= 110^2 && stuckTimer >= 1.2s`) để lính tới `StagingSpot` tự trả về rảnh thay vì kẹt đội hình.
4. **Staggered Timers & Lưu ý `AiDisabled`**:
   - 20 AI lệch pha sẵn trong `AetherKingdomBrain.Reset` & `Tick`: `MacroTimer` `% 1.2f`, `ProdTimer` `% 1.4f` (chu kỳ chạy `1.3f`), `TacticsTimer` `% 2.0f`, `StrategicTimer` `% 3.0f`, `ConnectivityTimer` khởi tạo `Max(0.4f, 8.0f - ((t * 0.40f) % 8.0f))`. Ở `Tier B LOD`, cadence nhân theo `AetherAiConfig.LodTierBCadenceMultiplier`.
   - Khi tạm tắt AI qua `TeamState.AiDisabled`, `WWProduction` dừng hoàn toàn nhưng `WWTactics.TickTactics` chỉ khóa bước tạo/điều squad; bảo dưỡng builder, transport và scramble thủ vẫn hoạt động trừ khi dùng `AetherKingdomBrain.GlobalPaused = true`.
5. **Bẫy Determinism & Save/Load**:
   - Tuyệt đối dùng `TeamState.NextDouble/NextFloat/NextInt` (xorshift64 seed từ `MatchSeed`, tránh `RngState == 0`); `WWStrategicWeapons.NextRange` ưu tiên `state.NextFloat` và chỉ fallback `_rng` khi `state == null`.
   - Thêm field vào `TeamState`, `BaseZone`, `AiSquad`, `DiplomacySystem` hoặc `EspionageSystem` bắt buộc cập nhật đồng bộ `AetherKingdomBrain.SaveLoad.cs` (`ExportState`/`ImportState`) theo đúng thứ tự binary và remap mọi `UnitHandle` qua `slotToIdx` / `spawnedHandles`.

---

## 5. Công thức How-To khi sửa / thêm mới

- **Thêm config / tinh chỉnh độ khó**: Thêm field + logic trong `AetherAiConfig` (`src/AI/AetherAiConfig.cs`). Toàn bộ tham số độ khó `aiDifficulty` (`-2..+3`) và `3-Tier Sim LOD` sống thuần trong C# (đã xóa `AetherAiConfig`).
- **Thêm `WWRole` / đơn vị mod mới**: Thêm giá trị vào `WWRole` (`src/AI/WWUnitCatalog.cs`) và nhận diện thuần theo capability (`Core`, `Movement`, `Attack`, `EnumerateBuildableNames`, `TacticalTagMask`) trong `Classify`. Cập nhật chấm điểm ở `WWMacro.Placement.cs` (nếu là building), `WWMacro.BuildSpots.cs` (luật góc/clearance), `WWDoctrine.Selection.cs` / `WWDoctrine.CounterMemory.cs` (nếu là lính), và `WWUnitBridge.Upgrades.cs` (`PickBestUpgradeAction`).
- **Mở rộng logic Kingdom / Diplomacy / Tactics**: Luôn giữ mỗi file `<= 500` dòng; tạo file `partial class` mới thay vì nhồi vào file cũ (ví dụ `WWMacro.Zones.cs`, `WWIntel.Spatial.cs`). Phần `3-Tier Sim LOD`, Quốc gia AI & Ngoại giao đọc tại [12_LIVING_AI_DIPLOMACY.md](12_LIVING_AI_DIPLOMACY.md).

---

## 6. Cleanroom IP & Tham chiếu Kiến trúc

Kiến trúc AI Session #6 tuân thủ quy tắc Cleanroom IP (§5 `AETHER_CROWN_MIGRATION_BLUEPRINT.md`):
- Đã xóa `WWBrain.cs`, `WWBrain.SaveLoad.cs`, `WWConfig.cs` và `game_data/AetherAiConfig`, thay bằng `AetherKingdomBrain` + `AetherAiConfig` (`3-Tier Sim LOD`, 12 Vương quốc Fantasy, Ngoại giao 3 trục, Điệp báo, Counter-Doctrine `TacticalTagMask`).
- Các module chiến thuật `Macro/*` (`7` file) và `Tactics/*` (`8` file) vận hành thuần trên `SimCore` SoA, deterministically seeded qua `TeamState.RngState`, giữ hợp đồng `< 500` dòng/file.

---

## 7. Tích Hợp Tiến Hóa Actor Ngũ Hành & Săn World Boss (Phase 09)

- Module `src/AI/WWBrain.ActorProgression.cs` (`WWBrainActorProgression`, `0-alloc`, tôn trọng `3-Tier Sim LOD`):
  - **Settlement Citizens**: Mọi Làng AI (`Team 1..18`) tự động sinh Dân Chibi `Lv 1` giới tính ngẫu nhiên (`SpawnVisualCitizenRandomGender`), tự farm tài nguyên và săn quái `WorldMonsterStore` đúng bậc cấp (`Lv 1 -> Lv 60+`), tự nâng cấp kỹ năng/trang bị/thú cưỡi.
  - **Cân Bằng Đội Hình 5 Phái**: `RebalanceNoviceClasses` & `ComputeUnitClassBalanceMultiplier` (trong `WWDoctrine.Selection.cs`) phân bổ cân bằng quân AI giữa 5 phái Ngũ Hành (`Kiếm Khách`, `Chiến Binh`, `Pháp Sư`, `Đấu Sĩ`, `Cung Thủ`) khi không khóa `ManualGearLock`.
  - **World Boss Raid (`Lv 40+`)**: Đội quân AI đạt `Lv >= 40` tự tìm `WorldMonsterStore` Boss gần nhất và xuất kích tập thể bằng `OrderType.AttackMove` kết hợp `ActorSkillCombatSystem` auto-cast.
  - **LOD & Determinism**: `TierC_StrategicAbstract` bỏ qua mô phỏng công dân/quái vật chi tiết; `TierB` giãn nhịp 2x; dùng `TeamState.RngState`.
