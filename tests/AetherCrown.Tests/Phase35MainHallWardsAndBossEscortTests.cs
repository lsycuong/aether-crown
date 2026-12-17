using System;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase35MainHallWardsAndBossEscortTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 35: 10-Level Main Hall, Ward Banner, Merged Square Union & Boss Escort Tests ===");

        try
        {
            string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
            RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);
            var reg = new RwUnitRegistry(vfs);
            reg.LoadAll();

            TestMainHall10LevelRoKTimedUpgrades(reg);
            TestWardBannerCapAndTimedUpgrades(reg);
            TestMergedSquareWardUnionRemovesSharedEdges();
            TestWardBlocksNormalMonstersAndAllowsBossWithEscorts(reg, catalog);
            TestSaveLoadV18PreservesHallLevelsAndWardUpgrades(vfs, reg);
            TestMonsterDensityAndPeriodicWildSurge(reg, catalog);

            Console.WriteLine("PASS: Phase 35 Main Hall, Wards & Boss Escort tests ALL PASSED!");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"FAIL: Phase 35 — {ex.Message}\n{ex.StackTrace}");
            return 1;
        }
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException(msg);
    }

    private static SimWorld CreateTestWorld(RwUnitRegistry reg, int seed = 3501)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(220, 220, seed);
        var world = new SimWorld();
        world.Initialize(map, reg, startingCredits: 100000, fogEnabled: false);
        world.MatchSeed = seed;
        world.InstantBuildEnabled = false;
        return world;
    }

    private static (float X, float Y, int Tx, int Ty) GetSafeCenter(SimWorld world)
    {
        RwTmxMap map = world.CurrentMap!;
        int tx = map.Regions.Count > 0 ? map.Regions[0].CenterTileX : map.Width / 2;
        int ty = map.Regions.Count > 0 ? map.Regions[0].CenterTileY : map.Height / 2;
        return ((tx + 0.5f) * map.TileWidth, (ty + 0.5f) * map.TileHeight, tx, ty);
    }

    private static void TestMainHall10LevelRoKTimedUpgrades(RwUnitRegistry reg)
    {
        using SimWorld world = CreateTestWorld(reg, 3501);
        SettlementStore ss = world.Colony.Settlements;
        var (cx, cy, tx, ty) = GetSafeCenter(world);
        int sid = ss.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, cx, cy, tx, ty, initialRations: 50000f, initialAlloy: 50000f, initialFuel: 50000f, initialHallLevel: 1);
        world.Economy.GetTeam(0).Credits = 100000.0;

        Assert(ss.MainHallLevel[sid] == 1, $"Expected initial MainHallLevel=1, got {ss.MainHallLevel[sid]}");
        float prevHalf = SettlementStore.GetMainHallWardHalfExtentPx(1);
        float prevHp = ss.MaxHp[sid];

        for (byte lv = 1; lv < SettlementStore.MaxMainHallLevel; lv++)
        {
            ss.StockAlloy[sid] = 8000f;
            ss.StockRations[sid] = 4500f;
            ss.StockFuel[sid] = 4500f;
            SettlementStore.GetMainHallUpgradeCost(lv, out _, out _, out _, out _, out float durSec);
            Assert(durSec > 0f, $"Level {lv} upgrade duration must be > 0");
            double creditsBefore = world.Economy.GetTeam(0).Credits;
            float alloyBefore = ss.StockAlloy[sid];

            Assert(world.Colony.TryStartMainHallUpgrade(world, sid), $"Failed to start Main Hall upgrade from Lv {lv}");
            Assert(ss.IsMainHallUpgrading[sid] == 1, $"Main Hall should be upgrading at Lv {lv}");
            Assert(world.Economy.GetTeam(0).Credits < creditsBefore, "Credits must be deducted when starting upgrade");
            Assert(ss.StockAlloy[sid] < alloyBefore, "Alloy must be deducted when starting upgrade");
            Assert(!world.Colony.TryStartMainHallUpgrade(world, sid), "Cannot start second concurrent upgrade");

            int halfTicks = Math.Max(1, (int)(durSec * 15f));
            for (int t = 0; t < halfTicks; t++) world.Step(1f / 30f);
            Assert(ss.MainHallLevel[sid] == lv, $"Main Hall upgraded too early at Lv {lv}");
            Assert(ss.IsMainHallUpgrading[sid] == 1, $"Main Hall should still be upgrading mid-timer at Lv {lv}");

            int remTicks = (int)((durSec * 0.5f + 1.5f) * 30f);
            for (int t = 0; t < remTicks; t++) world.Step(1f / 30f);

            Assert(ss.MainHallLevel[sid] == lv + 1, $"Expected MainHallLevel={lv + 1}, got {ss.MainHallLevel[sid]}");
            Assert(ss.IsMainHallUpgrading[sid] == 0, "Upgrading flag should clear on completion");
            float newHalf = SettlementStore.GetMainHallWardHalfExtentPx((byte)(lv + 1));
            Assert(newHalf > prevHalf, $"Ward half-extent must grow at Lv {lv + 1}");
            Assert(ss.MaxHp[sid] >= prevHp, $"MaxHp must grow at Lv {lv + 1}");
            prevHalf = newHalf;
            prevHp = ss.MaxHp[sid];
        }

        Assert(ss.Tier[sid] == SettlementTier.CitadelT3, "Lv 10 Main Hall must promote Tier to CitadelT3");
        Assert(!world.Colony.TryStartMainHallUpgrade(world, sid), "Cannot upgrade past Lv 10");
        Console.WriteLine("  [OK] Main Hall Lv 1->10 RoK timed upgrades + growing square ward verified");
    }

    private static void TestWardBannerCapAndTimedUpgrades(RwUnitRegistry reg)
    {
        using SimWorld world = CreateTestWorld(reg, 3502);
        SettlementStore ss = world.Colony.Settlements;
        var (cx, cy, tx, ty) = GetSafeCenter(world);
        int sid = ss.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, cx, cy, tx, ty, initialRations: 50000f, initialAlloy: 50000f, initialFuel: 50000f, initialHallLevel: 1);
        world.Economy.GetTeam(0).Credits = 100000.0;

        int wardIdx = ss.AddBuilding(sid, ColonyBuildingKind.WardBanner, cx + 280f, cy, tx + 14, ty);
        Assert(wardIdx >= 0, "Should place WardBanner near settlement");
        Assert(ss.Buildings[wardIdx].Level == 1, "WardBanner must start at Lv 1");

        // Strict cap: Main Hall is Lv 1 -> WardBanner CANNOT upgrade to Lv 2!
        Assert(!world.Colony.TryStartWardBannerUpgrade(world, wardIdx), "WardBanner must NOT upgrade beyond Main Hall Lv 1");

        // Upgrade Main Hall to Lv 2 via timed upgrade
        Assert(world.Colony.TryStartMainHallUpgrade(world, sid), "Start Main Hall Lv 1->2");
        for (int t = 0; t < 450; t++) world.Step(1f / 30f);
        Assert(ss.MainHallLevel[sid] == 2, "Main Hall should reach Lv 2");

        // Now WardBanner CAN upgrade Lv 1 -> Lv 2 via timed upgrade
        Assert(world.Colony.TryStartWardBannerUpgrade(world, wardIdx), "WardBanner should start upgrading to Lv 2");
        Assert(ss.Buildings[wardIdx].IsUpgrading == 1, "WardBanner should be in timed upgrade state");
        for (int t = 0; t < 360; t++) world.Step(1f / 30f);
        Assert(ss.Buildings[wardIdx].Level == 2, $"Expected WardBanner Lv 2, got {ss.Buildings[wardIdx].Level}");
        Assert(ss.Buildings[wardIdx].IsUpgrading == 0, "WardBanner upgrading flag should clear");

        // Again capped at Main Hall Lv 2 -> cannot reach Lv 3
        Assert(!world.Colony.TryStartWardBannerUpgrade(world, wardIdx), "WardBanner must NOT exceed Main Hall Lv 2");
        Assert(SettlementStore.GetWardBannerHalfExtentPx(2) < SettlementStore.GetMainHallWardHalfExtentPx(2),
            "WardBanner square must be smaller than Main Hall square at same level");
        Console.WriteLine("  [OK] Ward Banner placement, RoK timed upgrade & strict Main Hall level cap verified");
    }

    private static void TestMergedSquareWardUnionRemovesSharedEdges()
    {
        Span<WardSquareRect> rects = stackalloc WardSquareRect[2];
        rects[0] = new WardSquareRect { MinX = 0f, MinY = 0f, MaxX = 200f, MaxY = 200f, TeamId = 0 };
        rects[1] = new WardSquareRect { MinX = 200f, MinY = 0f, MaxX = 400f, MaxY = 200f, TeamId = 0 };

        Span<WardFillSpan> fills = stackalloc WardFillSpan[32];
        Span<WardPerimeterEdge> edges = stackalloc WardPerimeterEdge[32];
        SettlementStore.BuildMergedWardUnion(rects, fills, out int fillCount, edges, out int edgeCount, 10f);

        Assert(fillCount == 1, $"Expected 1 merged fill span, got {fillCount}");
        Assert(edgeCount == 4, $"Expected 4 outer perimeter edges (shared internal wall removed), got {edgeCount}");
        for (int i = 0; i < edgeCount; i++)
        {
            if (edges[i].IsHorizontal == 0)
                Assert(MathF.Abs(edges[i].X0 - 200f) > 1f, "Shared middle vertical edge at X=200 must be eliminated!");
        }

        // Near-touching squares within snap tolerance merge cleanly into 4 outer edges
        rects[1].MinX = 206f;
        rects[1].MaxX = 406f;
        SettlementStore.BuildMergedWardUnion(rects, fills, out fillCount, edges, out edgeCount, 10f);
        Assert(edgeCount == 4, $"Expected near-touching squares within snap tolerance to merge into 4 edges, got {edgeCount}");
        Console.WriteLine("  [OK] Merged Square Ward Union eliminates shared internal walls cleanly");
    }

    private static void TestWardBlocksNormalMonstersAndAllowsBossWithEscorts(RwUnitRegistry reg, RealmMasterCatalog catalog)
    {
        using SimWorld world = CreateTestWorld(reg, 3503);
        world.Actors.BindCatalog(catalog);
        world.WorldEcology.WildSurgeIntervalSec = 9999f;
        SettlementStore ss = world.Colony.Settlements;
        var (cx, cy, tx, ty) = GetSafeCenter(world);
        int sid = ss.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, cx, cy, tx, ty, initialHallLevel: 1);
        int kitchenIdx = ss.AddBuilding(sid, ColonyBuildingKind.Kitchen, cx + 60f, cy, tx + 3, ty);
        Assert(kitchenIdx >= 0, "Kitchen placed inside Lv1 ward");
        float kitchenInitHp = ss.Buildings[kitchenIdx].Hp;

        MonsterTemplate? normalTpl = null;
        MonsterTemplate? bossTpl = null;
        for (int i = 0; i < catalog.AllMonsters.Length; i++)
        {
            var m = catalog.AllMonsters[i];
            if (normalTpl == null && !m.IsBoss && !WorldMonsterStore.IsAmbientNonThreat(m) && m.Ai.CanMove) normalTpl = m;
            if (bossTpl == null && m.IsBoss && m.Ai.CanMove) bossTpl = m;
            if (normalTpl != null && bossTpl != null) break;
        }
        Assert(normalTpl != null && bossTpl != null, "Catalog must contain movable normal monster and boss templates");

        // 1. Unescorted normal monster just outside Lv1 ward (half=180 -> right edge = cx + 180)
        int goblin = world.WorldEcology.Monsters.Spawn(normalTpl!, cx + 205f, cy, 0, 0, false);
        world.WorldEcology.Monsters.MoveSpeed[goblin] = 100f;
        world.WorldEcology.Monsters.IsFlying[goblin] = 1; // isolate ward check from map terrain obstacles
        Assert(!world.WorldEcology.CanMonsterEnterWard(goblin), "Unescorted normal monster must NOT enter ward");
        world.WorldEcology.Monsters.RoamTargetX[goblin] = cx;
        world.WorldEcology.Monsters.RoamTargetY[goblin] = cy;
        world.WorldEcology.Monsters.State[goblin] = MonsterState.Roam;
        world.WorldEcology.Monsters.StateTimerSec[goblin] = 4f;

        for (int t = 0; t < 60; t++) world.Step(1f / 30f);
        Assert(!ss.IsPointInsideAnyWard(world.WorldEcology.Monsters.PosX[goblin], world.WorldEcology.Monsters.PosY[goblin], 0f),
            $"Unescorted normal monster crossed into ward at ({world.WorldEcology.Monsters.PosX[goblin]}, {world.WorldEcology.Monsters.PosY[goblin]})!");
        Assert(ss.Buildings[kitchenIdx].Hp == kitchenInitHp, "Unescorted normal monster must NOT damage warded kitchen");

        // 2. Boss arrives at ward edge -> enters ward, rallies goblin escort into ward, and attacks warded kitchen
        int boss = world.WorldEcology.Monsters.Spawn(bossTpl!, cx + 195f, cy, 0, 0, false);
        world.WorldEcology.Monsters.MoveSpeed[boss] = 110f;
        world.WorldEcology.Monsters.IsFlying[boss] = 1;
        Assert(world.WorldEcology.CanMonsterEnterWard(boss), "Boss MUST be allowed inside ward");
        world.WorldEcology.Monsters.TargetColonyBuildingIdx[boss] = kitchenIdx;

        for (int t = 0; t < 120; t++) world.Step(1f / 30f);

        Assert(world.WorldEcology.IsLedByAliveBoss(goblin), "Boss raiding ward should rally nearby normal monster as escort");
        Assert(world.WorldEcology.CanMonsterEnterWard(goblin), "Boss-led escort monster MUST be allowed inside ward");
        Assert(ss.Buildings[kitchenIdx].Hp < kitchenInitHp, "Boss + Boss-led escorts must damage warded building");

        // 3. Kill Boss while escort is inside ward -> escort loses access and is immediately repelled outside
        world.WorldEcology.Monsters.PosX[goblin] = cx + 60f;
        world.WorldEcology.Monsters.PosY[goblin] = cy;
        world.WorldEcology.ApplyDamage(world, boss, 9_999_999.0, -1, 0, 0, false);
        Assert(world.WorldEcology.Monsters.State[boss] == MonsterState.Dead, "Boss should be dead");

        world.Step(1f / 30f);
        Assert(!world.WorldEcology.CanMonsterEnterWard(goblin), "After Boss dies, minion must lose ward access");
        Assert(!ss.IsPointInsideAnyWard(world.WorldEcology.Monsters.PosX[goblin], world.WorldEcology.Monsters.PosY[goblin], 0f),
            "After Boss dies, minion inside ward must be repelled outside!");
        Console.WriteLine("  [OK] Protective ward blocking, Boss entry, Boss escort rally & post-Boss repel verified");
    }

    private static void TestSaveLoadV18PreservesHallLevelsAndWardUpgrades(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        using SimWorld world = CreateTestWorld(reg, 3504);
        SettlementStore ss = world.Colony.Settlements;
        var (cx, cy, tx, ty) = GetSafeCenter(world);
        int sid = ss.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, cx, cy, tx, ty, initialRations: 50000f, initialAlloy: 50000f, initialFuel: 50000f, initialHallLevel: 5);
        world.Economy.GetTeam(0).Credits = 100000.0;
        int wardIdx = ss.AddBuilding(sid, ColonyBuildingKind.WardBanner, cx + 280f, cy, tx + 14, ty);
        Assert(world.Colony.TryStartMainHallUpgrade(world, sid), "Start Hall Lv 5->6");
        Assert(world.Colony.TryStartWardBannerUpgrade(world, wardIdx), "Start Ward Lv 1->2");
        for (int t = 0; t < 30; t++) world.Step(1f / 30f);

        float hallRemBefore = ss.MainHallUpgradeRemainingSec[sid];
        float wardRemBefore = ss.Buildings[wardIdx].UpgradeRemainingSec;
        byte[] bytes = AcSaveGame.SaveToBytes(world);

        using var loaded = new SimWorld();
        loaded.Initialize(world.CurrentMap!, reg, startingCredits: 100000, fogEnabled: false);
        loaded.MatchSeed = 3504;
        var loader = new RwTmxLoader(vfs);
        AcSaveGame.LoadFromBytes(bytes, loaded, reg, loader);

        Assert(loaded.Colony.Settlements.MainHallLevel[sid] == 5, "Loaded MainHallLevel mismatch");
        Assert(loaded.Colony.Settlements.IsMainHallUpgrading[sid] == 1, "Loaded IsMainHallUpgrading mismatch");
        Assert(MathF.Abs(loaded.Colony.Settlements.MainHallUpgradeRemainingSec[sid] - hallRemBefore) < 0.05f, "Loaded hall timer mismatch");
        Assert(loaded.Colony.Settlements.Buildings[wardIdx].IsUpgrading == 1, "Loaded ward IsUpgrading mismatch");
        Assert(MathF.Abs(loaded.Colony.Settlements.Buildings[wardIdx].UpgradeRemainingSec - wardRemBefore) < 0.05f, "Loaded ward timer mismatch");
        Console.WriteLine("  [OK] Save/Load v18 round-trip preserves 10-level halls and RoK upgrade timers");
    }

    private static void TestMonsterDensityAndPeriodicWildSurge(RwUnitRegistry reg, RealmMasterCatalog catalog)
    {
        using SimWorld world = CreateTestWorld(reg, 3505);
        world.Actors.BindCatalog(catalog);
        world.Colony.BootstrapDefaultColonyWorld(world, 0, 3505, spawnRivalSettlement: false);
        Assert(world.Colony.Settlements.CountTeamSettlements(0) == 1,
            $"Player must start with exactly 1 Main Hall, got {world.Colony.Settlements.CountTeamSettlements(0)}");
        Assert(!world.Colony.CanPlaceColonyBuildingAtWorld(world, 0, ColonyBuildingKind.SettlementHall, world.Colony.Settlements.PosX[0] + 500f, world.Colony.Settlements.PosY[0]),
            "Player must NOT be allowed to construct a 2nd Main Hall when SingleMainHallPerTeam=true");

        world.WorldEcology.PopulateFromCatalog(world, catalog, useOriginalBossStats: false);

        int initCount = world.WorldEcology.Monsters.ActiveCount;
        Assert(initCount >= 400, $"Expected boosted dense monster spawn (>=400), got {initCount}");

        // Verify ALL spawned monsters respect the clean buffer outside protective ward territory
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        SettlementStore ss = world.Colony.Settlements;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int s = wms.ActiveSlots[i];
            Assert(!ss.IsPointInsideAnyWard(wms.PosX[s], wms.PosY[s], WorldEcologySpawner.WardSpawnBufferPx - 2f),
                $"Monster slot {s} spawned too close to protective ward at ({wms.PosX[s]:0},{wms.PosY[s]:0})");
        }

        world.WorldEcology.WildSurgeIntervalSec = 1.0f;
        for (int t = 0; t < 40; t++) world.Step(1f / 30f);
        Assert(world.WorldEcology.WildSurgeWavesSpawned >= 1, "Expected periodic wild monster surge wave to spawn");
        Assert(world.WorldEcology.Monsters.ActiveCount > initCount, "Expected active monster count to increase after surge");
        Console.WriteLine($"  [OK] Single Main Hall + 260px ward buffer + boosted monster spawn ({initCount} -> {world.WorldEcology.Monsters.ActiveCount}, surges={world.WorldEcology.WildSurgeWavesSpawned}) verified");
    }
}
