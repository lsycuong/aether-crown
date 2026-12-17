using System;
using System.Diagnostics;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Tests;

internal static partial class RealmPhase05MotionFarmTests
{
    private static int VerifyCitizenFarmLevelUpAndHunt(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatTestMap(120, 120, 24);
        using var world = new SimWorld { MatchSeed = 50504 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);

        var probe = new TestAttackProbe();
        world.ActorMotions.AttackTrigger = probe;

        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 1200f, 1200f, 50, 50);
        world.Colony.Settlements.StockRations[sid] = 50f;
        world.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Kitchen, 1130f, 1200f, 47, 50);
        world.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Tent, 1270f, 1200f, 52, 50);
        world.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.HospitalSanctum, 1200f, 1130f, 50, 47);
        world.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Farm4Season, 1100f, 1100f, 45, 45);

        for (int p = 0; p < 6; p++)
        {
            world.Props.SpawnProp(
                p < 3 ? PropKind.Tree : PropKind.AetherDeposit,
                BiomeId.WindmillHeartlands,
                tileX: 46 + (p * 2),
                tileY: 54 + (p & 1) * 2,
                24, 24, map.Width, maxAmount: 250f, blocksLand: false);
        }
        world.Props.BuildSectorIndex(map.Width, map.Height);

        int[] citIdx = new int[20];
        for (int i = 0; i < 20; i++)
        {
            citIdx[i] = world.Colony.SpawnVisualCitizenRandomGender(
                0, (ushort)sid, ageYears: 20, 1160f + (i % 5) * 18f, 1170f + (i / 5) * 18f, seedSalt: 100 + i);
            if (citIdx[i] < 0)
            {
                Console.Error.WriteLine($"[FAIL] Realm-05: Failed to spawn citizen #{i}");
                return 5040;
            }
        }

        for (int t = 0; t < 1800; t++)
            world.Step(TickDt);

        int leveledUpCount = 0;
        int skilledCount = 0;
        for (int i = 0; i < 20; i++)
        {
            ref readonly var c = ref world.Colony.Citizens[citIdx[i]];
            if (c.Profile.Level >= 2) leveledUpCount++;
            if (c.Profile.GetTotalSkillLevels() >= 2) skilledCount++;
        }

        if (leveledUpCount < 15 || skilledCount < 15)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Expected 20 Lv1 villagers to farm & reach Lv2+ with skills in 1800 ticks (leveled={leveledUpCount}, skilled={skilledCount})");
            return 5041;
        }

        int hunterIdx = citIdx[0];
        ref var hunter = ref world.Colony.Citizens[hunterIdx];
        hunter.JobId = CitizenJobKind.MilitiaSoldier;
        hunter.JobManualLock = 1;
        hunter.Hp = hunter.MaxHp;
        hunter.Hunger = 10f;
        hunter.Fatigue = 10f;
        int hLv = hunter.Profile.Level;

        UnitHandle highBoss = world.Store.Spawn(hunter.PosX + 95f, hunter.PosY, EcologySystem.AbyssalTeamId, MovementType.Land, maxHp: 5000f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, highBoss.Index, null, world.MatchSeed, 99, overrideStartLevel: 50);

        UnitHandle matchMob = world.Store.Spawn(hunter.PosX + 120f, hunter.PosY + 12f, EcologySystem.AbyssalTeamId, MovementType.Land, maxHp: 80f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, matchMob.Index, null, world.MatchSeed, 100, overrideStartLevel: (byte)Math.Clamp(hLv + 1, 1, 20));
        world.Store.MaxHp[matchMob.Index] = 80f;
        world.Store.Hp[matchMob.Index] = 80f;

        world.ActorMotions.CitizenMotions[hunterIdx].HuntSearchCooldown = 0;
        hunter.State = CitizenState.Idle;

        bool attackedMatchedMob = false;
        for (int t = 0; t < 240; t++)
        {
            world.Step(TickDt);
            if (probe.CitizenAttackCount > 0 && probe.LastCitizenTargetSlot == matchMob.Index)
                attackedMatchedMob = true;
            if ((world.Store.Flags[matchMob.Index] & UnitFlags.Active) == 0)
                break;
        }

        if (!attackedMatchedMob || probe.LastCitizenTargetSlot == highBoss.Index)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: AutoHunt failed level band check (attackedMatched={attackedMatchedMob}, lastTgt={probe.LastCitizenTargetSlot}, mob={matchMob.Index}, boss={highBoss.Index})");
            return 5042;
        }

        UnitHandle retreatMob = world.Store.Spawn(hunter.PosX + 40f, hunter.PosY, EcologySystem.AbyssalTeamId, MovementType.Land, maxHp: 300f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, retreatMob.Index, null, world.MatchSeed, 101, overrideStartLevel: (byte)Math.Clamp(hLv, 1, 20));
        world.Store.MaxHp[retreatMob.Index] = 300f;
        world.Store.Hp[retreatMob.Index] = 300f;
        world.ActorMotions.CitizenMotions[hunterIdx].HuntTargetKind = 1;
        world.ActorMotions.CitizenMotions[hunterIdx].HuntTargetSlot = (short)retreatMob.Index;
        hunter.State = CitizenState.AutoHuntMonster;
        hunter.Hp = hunter.MaxHp * 0.20f;
        world.Step(TickDt);
        if (hunter.State is CitizenState.AutoHuntMonster or CitizenState.Attack)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Citizen below 35% HP failed to retreat (state={hunter.State})");
            return 5043;
        }

        Console.WriteLine($"  [OK] Farm & AutoHunt AI: {leveledUpCount}/20 villagers leveled Lv2+ & allocated skills in 1800 ticks; matched-level hunt & <35% HP retreat OK");
        return 0;
    }

    private static int VerifyZeroAllocAndDeterminism(RealmMasterCatalog catalog, out double unitStepMs, out double citizenStepMs)
    {
        unitStepMs = 0;
        citizenStepMs = 0;

        RwTmxMap map = CreateFlatTestMap(160, 160, 24);
        using var worldA = new SimWorld { MatchSeed = 777555 };
        worldA.BindRealmCatalog(catalog);
        worldA.Initialize(map, null, fogEnabled: false);

        using var worldB = new SimWorld { MatchSeed = 777555 };
        worldB.BindRealmCatalog(catalog);
        worldB.Initialize(map, null, fogEnabled: false);

        PopulateBenchmarkWorld(worldA, catalog);
        PopulateBenchmarkWorld(worldB, catalog);

        for (int t = 0; t < 10; t++)
        {
            ActorMotionSystem.StepUnits(worldA, TickDt);
            ActorMotionSystem.StepCitizens(worldA, TickDt);
        }

        const int benchTicks = 30;
        long allocStartU = GC.GetAllocatedBytesForCurrentThread();
        long tU0 = Stopwatch.GetTimestamp();
        for (int t = 0; t < benchTicks; t++)
            ActorMotionSystem.StepUnits(worldA, TickDt);
        unitStepMs = Stopwatch.GetElapsedTime(tU0).TotalMilliseconds / benchTicks;
        long allocUnits = GC.GetAllocatedBytesForCurrentThread() - allocStartU;

        long allocStartC = GC.GetAllocatedBytesForCurrentThread();
        long tC0 = Stopwatch.GetTimestamp();
        for (int t = 0; t < benchTicks; t++)
            ActorMotionSystem.StepCitizens(worldA, TickDt);
        citizenStepMs = Stopwatch.GetElapsedTime(tC0).TotalMilliseconds / benchTicks;
        long allocCitizens = GC.GetAllocatedBytesForCurrentThread() - allocStartC;

        if (allocUnits != 0 || allocCitizens != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: 0-alloc violation (StepUnits={allocUnits}B, StepCitizens={allocCitizens}B)");
            return 5050;
        }

        for (int t = 0; t < 10; t++)
        {
            ActorMotionSystem.StepUnits(worldB, TickDt);
            ActorMotionSystem.StepCitizens(worldB, TickDt);
        }
        for (int t = 0; t < benchTicks; t++)
            ActorMotionSystem.StepUnits(worldB, TickDt);
        for (int t = 0; t < benchTicks; t++)
            ActorMotionSystem.StepCitizens(worldB, TickDt);

        for (int i = 0; i < 2000; i++)
        {
            if (worldA.Store.PosX[i] != worldB.Store.PosX[i] ||
                worldA.Store.PosY[i] != worldB.Store.PosY[i] ||
                worldA.ActorMotions.UnitMotions[i].AnimState != worldB.ActorMotions.UnitMotions[i].AnimState ||
                worldA.ActorMotions.UnitMotions[i].CharFrame != worldB.ActorMotions.UnitMotions[i].CharFrame ||
                worldA.ActorMotions.UnitMotions[i].PetX != worldB.ActorMotions.UnitMotions[i].PetX)
            {
                Console.Error.WriteLine($"[FAIL] Realm-05: Unit determinism mismatch at slot {i}");
                return 5051;
            }
        }
        for (int i = 0; i < ColonySimulationSystem.MaxVisualCitizens; i++)
        {
            if (worldA.Colony.Citizens[i].PosX != worldB.Colony.Citizens[i].PosX ||
                worldA.Colony.Citizens[i].PosY != worldB.Colony.Citizens[i].PosY ||
                worldA.Colony.Citizens[i].Profile.Exp != worldB.Colony.Citizens[i].Profile.Exp ||
                worldA.Colony.Motions.CitizenMotions[i].CharFrame != worldB.Colony.Motions.CitizenMotions[i].CharFrame)
            {
                Console.Error.WriteLine($"[FAIL] Realm-05: Citizen determinism mismatch at index {i}");
                return 5052;
            }
        }

        Console.WriteLine($"  [OK] 0-Alloc & Determinism: 2,000 units StepUnits={unitStepMs:F3}ms/tick (0B), 512 citizens StepCitizens={citizenStepMs:F3}ms/tick (0B), 100% deterministic");
        return 0;
    }

    private static int VerifyAvoidanceDetourAndTaskCancel(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatTestMap(96, 96, 24);
        // Carve a vertical barrier (ty=16..26 at tx=28) so citizens & units must A* detour around it
        for (int ty = 16; ty <= 26; ty++)
        {
            int idx = ty * map.Width + 28;
            map.TerrainGrid[idx] = TileTerrainFlags.Cliff;
            map.PassabilityGrid[idx] = 0;
        }

        using var world = new SimWorld { MatchSeed = 50999 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);

        // 1. Unit fighting enemy: manual Move must cancel skill approach & target without snapping back
        UnitHandle hero = world.Store.Spawn(300f, 300f, 0, MovementType.Land, maxSpeed: 80f, maxHp: 50000f);
        UnitHandle foe = world.Store.Spawn(420f, 300f, 1, MovementType.Land, maxSpeed: 80f, maxHp: 50000f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, hero.Index, null, 50999, 1, overrideStartLevel: 10);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, foe.Index, null, 50999, 2, overrideStartLevel: 10);
        world.Actors.UnitProfiles[hero.Index].MountIndex = -1;
        world.Actors.UnitProfiles[hero.Index].MountKind = 0;
        world.Store.Flags[hero.Index] |= UnitFlags.Selected;
        world.IssueAttackTargetOrder(new[] { hero.Index }, foe);
        world.SkillCombat.TryCastSkill(world, hero.Index, 0, foe.Index);
        for (int t = 0; t < 4; t++) world.Step(TickDt);

        world.IssueMoveOrderSelected(120f, 300f);
        for (int t = 0; t < 110; t++) world.Step(TickDt);
        if ((world.Store.Flags[hero.Index] & UnitFlags.Dead) != 0 ||
            world.Store.PosX[hero.Index] > 165f || world.Store.TargetSlot[hero.Index] >= 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Unit manual move snapped back to enemy (posX={world.Store.PosX[hero.Index]:F1}, tgt={world.Store.TargetSlot[hero.Index]}, ord={world.Store.Order[hero.Index]}, hp={world.Store.Hp[hero.Index]:F0})");
            return 5060;
        }

        // 2. Citizen busy farming/attacking: manual move cancels attack/farm AND stays put at target
        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 480f, 960f, 20, 40);
        world.Colony.Settlements.StockRations[sid] = 300f;
        int c0 = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 480f, 980f, 11);
        ref var cit0 = ref world.Colony.Citizens[c0];
        cit0.Profile.MountIndex = -1;
        cit0.Profile.MountKind = 0;
        ActorMotionSystem.StartAttack(ref world.Colony.Motions.CitizenMotions[c0], in cit0.Profile, catalog, 0, 16);
        cit0.State = CitizenState.FarmResource;
        world.Colony.TryCommandVisualCitizenMove(c0, 320f, 980f);
        for (int t = 0; t < 160; t++) world.Step(TickDt);
        if (MathF.Abs(world.Colony.Citizens[c0].PosX - 320f) > 16f || world.Colony.Citizens[c0].ManualLocked == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Citizen did not stay at manual destination (posX={world.Colony.Citizens[c0].PosX:F1}, lock={world.Colony.Citizens[c0].ManualLocked}, state={world.Colony.Citizens[c0].State})");
            return 5061;
        }

        // 3. Citizen mutual avoidance: two citizens crossing head-on avoid stacking onto same spot
        int ca = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 300f, 1280f, 21);
        int cb = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 460f, 1280f, 22);
        world.Colony.Citizens[ca].Profile.MountIndex = -1; world.Colony.Citizens[ca].Profile.MountKind = 0;
        world.Colony.Citizens[cb].Profile.MountIndex = -1; world.Colony.Citizens[cb].Profile.MountKind = 0;
        world.Colony.TryCommandVisualCitizenMove(ca, 460f, 1280f);
        world.Colony.TryCommandVisualCitizenMove(cb, 300f, 1280f);
        float minPairDist = float.MaxValue;
        for (int t = 0; t < 90; t++)
        {
            world.Step(TickDt);
            float adx = world.Colony.Citizens[ca].PosX - world.Colony.Citizens[cb].PosX;
            float ady = world.Colony.Citizens[ca].PosY - world.Colony.Citizens[cb].PosY;
            float d = MathF.Sqrt(adx * adx + ady * ady);
            if (d < minPairDist) minPairDist = d;
        }
        if (minPairDist < 9.5f || world.Colony.Citizens[ca].PosX < 420f || world.Colony.Citizens[cb].PosX > 340f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Mutual head-on avoidance failed (minPairDist={minPairDist:F2}, caX={world.Colony.Citizens[ca].PosX:F1}, cbX={world.Colony.Citizens[cb].PosX:F1})");
            return 5062;
        }

        // 4. Citizen & Unit A* / building detour around Cliff barrier (tx=28) and SettlementHall
        int cDet = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 620f, 504f, 31);
        world.Colony.Citizens[cDet].Profile.MountIndex = -1; world.Colony.Citizens[cDet].Profile.MountKind = 0;
        world.Colony.TryCommandVisualCitizenMove(cDet, 740f, 504f);

        int cHall = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 410f, 960f, 32);
        world.Colony.Citizens[cHall].Profile.MountIndex = -1; world.Colony.Citizens[cHall].Profile.MountKind = 0;
        world.Colony.TryCommandVisualCitizenMove(cHall, 560f, 960f);

        for (int t = 0; t < 280; t++) world.Step(TickDt);
        if (world.Colony.Citizens[cDet].PosX < 715f || world.Colony.Citizens[cHall].PosX < 530f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Citizen failed detour (cliffPos=({world.Colony.Citizens[cDet].PosX:F1},{world.Colony.Citizens[cDet].PosY:F1}), hallPos=({world.Colony.Citizens[cHall].PosX:F1},{world.Colony.Citizens[cHall].PosY:F1}))");
            return 5063;
        }

        Console.WriteLine($"  [OK] Navigation Upgrade: Cancel/No-Snapback + Mutual Avoidance (minDist={minPairDist:F1}px) + A* Detour OK");
        return 0;
    }

    private static void PopulateBenchmarkWorld(SimWorld world, RealmMasterCatalog catalog)
    {
        for (int i = 0; i < 2000; i++)
        {
            float sx = 300f + (i % 50) * 48f;
            float sy = 300f + (i / 50) * 48f;
            UnitHandle h = world.Store.Spawn(sx, sy, i & 1, MovementType.Land, maxSpeed: 100f);
            ActorProgressionSystem.InitUnit(world.Actors, world.Store, h.Index, null, world.MatchSeed, i + 1, overrideStartLevel: 15);
            int squad = i & 3;
            world.Store.Order[h.Index] = OrderType.Move;
            world.Store.TargetX[h.Index] = sx + 220f + squad * 15f;
            world.Store.TargetY[h.Index] = sy + 120f;
        }

        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.CitadelT3, SettlementProfession.GranaryStead, 1800f, 1800f, 75, 75);
        world.Colony.Settlements.StockRations[sid] = 500f;
        for (int i = 0; i < ColonySimulationSystem.MaxVisualCitizens; i++)
        {
            world.Colony.SpawnVisualCitizenRandomGender(
                0, (ushort)sid, ageYears: 20, 1400f + (i % 32) * 24f, 1400f + (i / 32) * 24f, seedSalt: 300 + i);
        }
        _ = catalog;
    }

    private static int FindMountByFlight(RealmMasterCatalog catalog, bool wantFlying)
    {
        for (int i = 0; i < catalog.AllMounts.Length; i++)
        {
            if (catalog.AllMounts[i].IsFlying == wantFlying)
                return i;
        }
        return -1;
    }

    private static int VerifyNarrowCorridorPassThrough(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatTestMap(64, 64, 24);
        // Carve a 1-tile (24px) horizontal cliff corridor at ty=20, tx=9..31
        for (int tx = 9; tx <= 31; tx++)
        {
            for (int ty = 12; ty <= 28; ty++)
            {
                if (ty == 20) continue;
                int idx = ty * map.Width + tx;
                map.TerrainGrid[idx] = TileTerrainFlags.Cliff;
                map.PassabilityGrid[idx] = 0;
            }
        }

        using var world = new SimWorld { MatchSeed = 50777 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);

        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 1400f, 1400f, 58, 58);
        world.Colony.Settlements.StockRations[sid] = 500f;
        // Idle blocker standing squarely inside the 1-tile corridor center
        world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 24, 492f, 492f, 77);

        int[] eastCits = new int[4];
        int[] westCits = new int[4];
        for (int i = 0; i < 4; i++)
        {
            eastCits[i] = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 260f + i * 16f, 492f, 10 + i);
            westCits[i] = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, 22, 720f - i * 16f, 492f, 30 + i);
            world.Colony.TryCommandVisualCitizenMove(eastCits[i], 700f, 492f);
            world.Colony.TryCommandVisualCitizenMove(westCits[i], 280f, 492f);
        }

        UnitHandle eastUnit = world.Store.Spawn(250f, 492f, 0, MovementType.Land, maxSpeed: 80f);
        UnitHandle westUnit = world.Store.Spawn(730f, 492f, 0, MovementType.Land, maxSpeed: 80f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, eastUnit.Index, null, 50777, 1, overrideStartLevel: 1);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, westUnit.Index, null, 50777, 2, overrideStartLevel: 1);
        world.Actors.UnitProfiles[eastUnit.Index].MountIndex = -1;
        world.Actors.UnitProfiles[eastUnit.Index].MountKind = 0;
        world.Actors.UnitProfiles[westUnit.Index].MountIndex = -1;
        world.Actors.UnitProfiles[westUnit.Index].MountKind = 0;
        world.IssueMoveOrder(new[] { eastUnit.Index }, 710f, 492f);
        world.IssueMoveOrder(new[] { westUnit.Index }, 270f, 492f);

        for (int t = 0; t < 360; t++)
            world.Step(TickDt);

        for (int i = 0; i < 4; i++)
        {
            if (world.Colony.Citizens[eastCits[i]].PosX < 620f || world.Colony.Citizens[westCits[i]].PosX > 360f)
            {
                Console.Error.WriteLine(
                    $"[FAIL] Realm-05: Narrow corridor citizen pass-through jammed (i={i}, eastX={world.Colony.Citizens[eastCits[i]].PosX:F1}, westX={world.Colony.Citizens[westCits[i]].PosX:F1})");
                return 5066;
            }
        }
        if (world.Store.PosX[eastUnit.Index] < 630f || world.Store.PosX[westUnit.Index] > 350f)
        {
            Console.Error.WriteLine(
                $"[FAIL] Realm-05: Narrow corridor unit pass-through jammed (eastX={world.Store.PosX[eastUnit.Index]:F1}, westX={world.Store.PosX[westUnit.Index]:F1})");
            return 5067;
        }

        Console.WriteLine("  [OK] Narrow Corridor Pass-Through: 4+4 head-on citizens + 2 opposing units + idle blocker phased cleanly through 1-tile tunnel OK");
        return 0;
    }

    private static int VerifyGroupConvergeAndLiveObstacleBypass(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatTestMap(64, 64, 24);
        map.TerrainGrid[20 * 64 + 18] = TileTerrainFlags.Cliff;
        map.PassabilityGrid[20 * 64 + 18] = 0;
        for (int ty = 18; ty <= 21; ty++) { map.TerrainGrid[ty * 64 + 22] = TileTerrainFlags.Cliff; map.PassabilityGrid[ty * 64 + 22] = 0; }
        map.TerrainGrid[18 * 64 + 23] = TileTerrainFlags.Cliff;
        map.PassabilityGrid[18 * 64 + 23] = 0;

        using var world = new SimWorld { MatchSeed = 50888 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        if (world.Pathing.FlowCache != null) world.Pathing.FlowCache.DeterministicSync = true;
        world.Props.SpawnProp(PropKind.AetherDeposit, BiomeId.WindmillHeartlands, 20, 20, 24, 24, 64, 400f, blocksLand: false);
        world.Props.SpawnProp(PropKind.Tree, BiomeId.WindmillHeartlands, 25, 20, 24, 24, 64, 150f, blocksLand: true);
        world.Props.BuildSectorIndex(64, 64);
        world.Props.SyncAllPropObstacles(world);
        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 1400f, 1400f, 58, 58);
        world.Colony.Settlements.AddBuilding(sid, ColonyBuildingKind.Tent, 660f, 492f, 27, 20);
        world.Colony.Settlements.SyncBuildingFootprints(world);

        int[] hIdx = new int[3];
        float[] sx = { 427f, 400f, 400f }, sy = { 492f, 440f, 540f };
        for (int i = 0; i < 3; i++)
        {
            UnitHandle h = world.Store.Spawn(sx[i], sy[i], 0, MovementType.Land, maxSpeed: 80f);
            hIdx[i] = h.Index;
            ActorProgressionSystem.InitUnit(world.Actors, world.Store, hIdx[i], null, 50888, 1 + i, overrideStartLevel: 1);
            world.Actors.UnitProfiles[hIdx[i]].MountIndex = -1;
            world.Actors.UnitProfiles[hIdx[i]].MountKind = 0;
            world.Store.Flags[hIdx[i]] |= UnitFlags.Selected;
        }

        world.IssueMoveOrderSelected(740f, 492f);
        for (int i = 1; i < 3; i++)
        {
            if (MathF.Abs(world.Store.TargetX[hIdx[i]] - world.Store.TargetX[hIdx[0]]) > 0.01f ||
                MathF.Abs(world.Store.TargetY[hIdx[i]] - world.Store.TargetY[hIdx[0]]) > 0.01f)
            {
                Console.Error.WriteLine($"[FAIL] Realm-05: Multi-unit move split into diverging targets ({world.Store.TargetX[hIdx[0]]:F1},{world.Store.TargetY[hIdx[0]]:F1} vs {world.Store.TargetX[hIdx[i]]:F1},{world.Store.TargetY[hIdx[i]]:F1})");
                return 5070;
            }
        }

        for (int t = 0; t < 240; t++) world.Step(TickDt);
        for (int i = 0; i < 3; i++)
        {
            float dGoal = MathF.Sqrt((world.Store.PosX[hIdx[i]] - 740f) * (world.Store.PosX[hIdx[i]] - 740f) + (world.Store.PosY[hIdx[i]] - 492f) * (world.Store.PosY[hIdx[i]] - 492f));
            if (dGoal > 36f || world.Store.Order[hIdx[i]] != OrderType.None)
            {
                Console.Error.WriteLine($"[FAIL] Realm-05: Live-step obstacle bypass stalled on unit {i} (pos=({world.Store.PosX[hIdx[i]]:F1},{world.Store.PosY[hIdx[i]]:F1}), dGoal={dGoal:F1}, ord={world.Store.Order[hIdx[i]]})");
                return 5071;
            }
        }

        world.Store.PosX[hIdx[0]] = 400f; world.Store.PosY[hIdx[0]] = 492f;
        world.IssueMoveOrder(new[] { hIdx[0] }, 492f, 492f); // Directly inside AetherDeposit
        for (int t = 0; t < 120; t++) world.Step(TickDt);
        if (world.Store.Order[hIdx[0]] != OrderType.None)
        {
            Console.Error.WriteLine($"[FAIL] Realm-05: Click inside solid AetherDeposit kept grinding (pos=({world.Store.PosX[hIdx[0]]:F1},{world.Store.PosY[hIdx[0]]:F1}), ord={world.Store.Order[hIdx[0]]})");
            return 5072;
        }

        Console.WriteLine("  [OK] Group Converge & Live Obstacle Bypass: 3 selected heroes share 1 target, escape corner clip & bypass Aether/Cliff/Tree/Building cleanly OK");
        return 0;
    }

    private static RwTmxMap CreateFlatTestMap(int w, int h, int tilePx)
    {
        var map = new RwTmxMap
        {
            CustomDisplayName = "realm05_flat_test",
            Width = w,
            Height = h,
            TileWidth = tilePx,
            TileHeight = tilePx,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h],
            TerrainDynamicGrid = new byte[w * h]
        };
        byte landMask = (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air) | (1 << (int)MovementType.Building));
        Array.Fill(map.PassabilityGrid, landMask);
        return map;
    }
}
