using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Pathing;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Dungeons;
using AetherCrown.SimCore.Ecology;
using AetherCrown.SimCore.Empire;
using AetherCrown.SimCore.Naval;
using AetherCrown.SimCore.Terraforming;
using AetherCrown.SimCore.Titans;
using AetherCrown.Units;

namespace AetherCrown.Tests;

public static class Phase34Session18Tests
{
    public static int Run()
    {
        Console.WriteLine("[Phase34] Session #18: 4096x4096 Stress/Soak + Save/Load v12/Replay/Lockstep Audit...");

        string root = FindRepoRoot();
        using var vfs = RwAssetVfs.OpenFromDirectory(Path.Combine(root, "game_data"));
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);
        Assert(reg.ParseErrors.Count == 0 && reg.MissingImages.Count == 0, "Registry must load cleanly");

        VerifySensitiveSaveLoadParity(vfs, reg);
        RunMaxStressAndSoak3600Ticks(reg);
        VerifyDungeonStasisSaveLoadAndExtract(vfs, reg);
        VerifyCoopSnapshotChunkAndReplayParity(vfs, reg);

        Console.WriteLine("[Phase34] PASS: All Session #18 Stress/Soak & Save/Load/Lockstep checks passed!");
        return 0;
    }

    private static void RunMaxStressAndSoak3600Ticks(RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(OpenWorldGenerator.GrandWidth, OpenWorldGenerator.GrandHeight, matchSeed: 181818);
        using var world = new SimWorld { MatchSeed = 181818 };
        world.Initialize(map, reg, startingCredits: 500000, fogEnabled: true);

        var land = world.Pathing.GetLayer(MovementType.Land);
        int cxTile = map.Width / 2, cyTile = map.Height / 2;
        PathingWorld.TryFindNearestPassableTile(land, cxTile, cyTile, 96, out cxTile, out cyTile);
        float cx = (cxTile + 0.5f) * map.TileWidth;
        float cy = (cyTile + 0.5f) * map.TileHeight;

        // 6 T3 Settlements + 100 Chibi Citizens
        int[] sids = new int[6];
        for (int i = 0; i < 6; i++)
        {
            byte owner = (byte)(i < 3 ? 0 : 1);
            int stx = Math.Clamp(cxTile + (i - 2) * 18, 16, map.Width - 17);
            int sty = Math.Clamp(cyTile + ((i & 1) == 0 ? -12 : 12), 16, map.Height - 17);
            PathingWorld.TryFindNearestPassableTile(land, stx, sty, 24, out stx, out sty);
            float sx = (stx + 0.5f) * map.TileWidth, sy = (sty + 0.5f) * map.TileHeight;
            sids[i] = world.Colony.Settlements.CreateSettlement(owner, SettlementTier.CitadelT3, SettlementProfession.GranaryStead, sx, sy, stx, sty, 2500f, 2500f, 1200f);
            world.Colony.Settlements.Cohorts[sids[i]].AdultsCount = 90;
            world.Colony.TryConstructColonyBuilding(world, sids[i], ColonyBuildingKind.Kitchen);
            world.Colony.TryConstructColonyBuilding(world, sids[i], ColonyBuildingKind.DanceFloor);
            world.Colony.TryConstructColonyBuilding(world, sids[i], ColonyBuildingKind.Farm4Season);
        }
        for (int c = 0; c < ColonySimulationSystem.MaxVisualCitizens; c++)
        {
            int sid = sids[c % 3];
            world.Colony.SpawnVisualCitizen(0, (ushort)sid, (c & 1) == 0 ? CitizenGender.Male : CitizenGender.Female,
                (byte)(18 + (c % 30)), world.Colony.Settlements.PosX[sid] + (c % 5) * 14f, world.Colony.Settlements.PosY[sid] + (c / 5) * 8f, c);
        }

        // Bosses + Titan + Dragons + Winter + FloodWave Cataclysm + 3,200 fighting units
        world.Empire.ForceAdvanceToEra(world, 0, 4);
        world.Empire.ForceAdvanceToEra(world, 1, 4);
        world.Ecology.SpawnWorldBoss(world, WorldBossKind.VaelNyx, cx + 160f, cy - 40f);
        world.Ecology.SpawnWorldBoss(world, WorldBossKind.IgnisVex, cx - 120f, cy + 50f);
        UnitHandle titan = world.SpawnUnitByDef(reg.GetUnit("titan_strider")!, cx - 180f, cy, 0, builtInstant: true);
        world.Titans.RegisterTitanUnit(world, titan.Index, TitanArchetypeId.Strider);
        world.Ecology.SetSeason(world, SeasonKind.Winter, immediateVisual: true);
        world.Ecology.Season.BlizzardActive = 1;
        world.Terraforming.TryScheduleCataclysm(world, CataclysmKind.CAT_04_GlacialMeltSurge, cxTile + 4, cyTile, warnTicksOverride: 15, bypassGuardsForSandbox: true);

        string[] poolA = { "hum_knight", "hum_arbalest", "hum_paladin_mech", "elf_longbow", "dwf_ironbreaker", "hum_skyclipper" };
        string[] poolB = { "aby_knight", "aby_spitter", "aby_drake", "orc_wolfrider", "hum_steamwagon" };
        var s0 = new int[1600];
        var s1 = new int[1600];
        int n0 = 0, n1 = 0;
        for (int i = 0; i < 1600; i++)
        {
            UnitHandle h0 = world.SpawnUnitByDef(reg.GetUnit(poolA[i % poolA.Length])!, cx - 320f + (i % 40) * 18f, cy - 360f + (i / 40) * 18f, 0, builtInstant: true);
            if (h0.IsValid) s0[n0++] = h0.Index;
            UnitHandle h1 = world.SpawnUnitByDef(reg.GetUnit(poolB[i % poolB.Length])!, cx + 320f + (i % 40) * 18f, cy - 360f + (i / 40) * 18f, 1, builtInstant: true);
            if (h1.IsValid) s1[n1++] = h1.Index;
        }
        world.IssueAttackMoveOrder(s0.AsSpan(0, n0), cx + 120f, cy, waitForFlowField: false);
        world.IssueAttackMoveOrder(s1.AsSpan(0, n1), cx - 120f, cy, waitForFlowField: false);

        const float dt = 1f / 30f;
        for (int t = 0; t < 180; t++) world.Step(dt); // warmup JIT + pools

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        long heapStart = GC.GetTotalMemory(false);
        int g0Start = GC.CollectionCount(0), g1Start = GC.CollectionCount(1), g2Start = GC.CollectionCount(2);

        const int soakTicks = 3600;
        double[] tickMs = new double[soakTicks];
        double invFreq = 1000.0 / Stopwatch.Frequency;

        // Measure zero-alloc on steady RigEval & Colony.Step
        Span<RigPartDrawCmd> rigParts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        var rigInp = new RigEvalInput { Archetype = RigArchetypeKind.VehicleSteamWagon, State = RigAnimState.Walk, BaseSizePx = 48f, Dir5 = 2 };
        ProceduralBoneRigEvaluator.Evaluate(in rigInp, 1f, 1f, 1f, 1f, rigParts); // static cctor/JIT warmup
        long rigAlloc0 = GC.GetAllocatedBytesForCurrentThread();
        for (int r = 0; r < 500; r++) ProceduralBoneRigEvaluator.Evaluate(in rigInp, 1f, 1f, 1f, 1f, rigParts);
        long rigAllocDelta = GC.GetAllocatedBytesForCurrentThread() - rigAlloc0;
        Assert(rigAllocDelta == 0, $"RigEval must be 0-alloc (got {rigAllocDelta}B)");

        long gridTs = Stopwatch.GetTimestamp();
        for (int g = 0; g < 60; g++) world.SpatialGrid.Build(world.Store);
        double gridBuildAvgMs = (Stopwatch.GetTimestamp() - gridTs) * invFreq / 60.0;

        long stepAlloc0 = GC.GetAllocatedBytesForCurrentThread();
        double moveSum = 0, flowSum = 0;
        for (int t = 0; t < soakTicks; t++)
        {
            long ts = Stopwatch.GetTimestamp();
            world.Step(dt);
            tickMs[t] = (Stopwatch.GetTimestamp() - ts) * invFreq;
            moveSum += world.LastMovementMs;
            flowSum += world.LastFlowDrainMs;
        }
        long stepAllocBytes = GC.GetAllocatedBytesForCurrentThread() - stepAlloc0;

        int g0 = GC.CollectionCount(0) - g0Start;
        int g1 = GC.CollectionCount(1) - g1Start;
        int g2 = GC.CollectionCount(2) - g2Start;
        long heapEnd = GC.GetTotalMemory(true);
        double heapDeltaMb = (heapEnd - heapStart) / (1024.0 * 1024.0);

        Array.Sort(tickMs);
        double sum = 0;
        for (int i = 0; i < soakTicks; i++) sum += tickMs[i];
        double avg = sum / soakTicks;
        double p50 = tickMs[(int)(soakTicks * 0.50)];
        double p95 = tickMs[(int)(soakTicks * 0.95)];
        double p99 = tickMs[(int)(soakTicks * 0.99)];

        Console.WriteLine($"[SOAK_4096] ticks={soakTicks} active={world.Store.ActiveCount} citizens={world.Colony.VisualCitizenCount} | SimStep avg={avg:F2}ms (gridBuild={gridBuildAvgMs:F2}ms moveAvg={moveSum / soakTicks:F2}ms flowAvg={flowSum / soakTicks:F2}ms) p50={p50:F2}ms p95={p95:F2}ms p99={p99:F2}ms max={tickMs[^1]:F2}ms | alloc/tick={stepAllocBytes / (double)soakTicks:F0}B GC=({g0},{g1},{g2}) heapDelta={heapDeltaMb:+0.00;-0.00;0.00}MB");
        Assert(p95 < 16.6, $"4096x4096 Stress P95 SimStep ({p95:F2}ms) exceeded 16.6ms budget!");
        Assert(heapDeltaMb < 16.0, $"4096x4096 Soak heap grew unexpectedly ({heapDeltaMb:F2}MB)");
    }

    private static void VerifySensitiveSaveLoadParity(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, matchSeed: 18001);
        using var simA = new SimWorld { MatchSeed = 18001 };
        simA.Initialize(map, reg, startingCredits: 25000, fogEnabled: true);
        if (simA.Pathing.FlowCache != null) simA.Pathing.FlowCache.DeterministicSync = true;

        var land = simA.Pathing.GetLayer(MovementType.Land);
        PathingWorld.TryFindNearestPassableTile(land, 80, 80, 24, out int ax, out int ay);
        float wx = (ax + 0.5f) * map.TileWidth, wy = (ay + 0.5f) * map.TileHeight;

        // 1. Settlement + Academy Mentorship + Expedition
        int sid = simA.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.FoundryHamlet, wx, wy, ax, ay, 800f, 800f, 400f);
        simA.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, 22, wx + 20f, wy + 20f, 1);
        simA.Commanders.BootstrapDefaultCommanders(simA, 0);
        UnitHandle acad = simA.Store.Spawn(wx + 36f, wy + 36f, 0, MovementType.None, maxSpeed: 0f, turnRate: 0f, radius: 18f, maxHp: 1200f, typeId: 0, isBuilding: true);
        simA.Academy.TryBuildAcademy(simA, 0, acad.Index, wx + 36f, wy + 36f, bypassCost: true);
        UnitHandle vet = simA.SpawnUnitByDef(reg.GetUnit("hum_knight")!, wx + 24f, wy + 24f, 0, builtInstant: true);
        int offId = simA.Commanders.CommissionOfficerFromUnit(simA, vet.Index, bypassLv5ForSandbox: true);
        simA.Commanders.Store.Commanders[0].StarRank = 4;
        Assert(simA.Academy.TryStartMentorship(simA, 0, 0, offId, bypassCost: true), "Mentorship start failed");
        int exSlot = simA.Academy.TryDispatchExpedition(simA, 0, ExpeditionId.EXP_01_ProbeAncientVault, 2, ReadOnlySpan<int>.Empty, bypassCost: true);
        Assert(exSlot >= 0, "Expedition dispatch failed");

        // 2. Active Melee Combat + Burn/Chill statuses + Projectiles
        for (int i = 0; i < 12; i++)
        {
            UnitHandle a = simA.SpawnUnitByDef(reg.GetUnit("hum_knight")!, wx + 120f + (i % 4) * 20f, wy + (i / 4) * 20f, 0, builtInstant: true);
            UnitHandle e = simA.SpawnUnitByDef(reg.GetUnit("aby_knight")!, wx + 180f + (i % 4) * 20f, wy + (i / 4) * 20f, 1, builtInstant: true);
            if (i == 0 && a.IsValid)
            {
                simA.Store.StatusMask[a.Index] |= (byte)(UnitStatusFlags.Burn | UnitStatusFlags.Chill);
                simA.Store.StatusBurnTicks[a.Index] = 90;
                simA.Store.StatusChillTicks[a.Index] = 75;
            }
            if (a.IsValid) simA.IssueAttackMoveOrder(new[] { a.Index }, wx + 200f, wy, waitForFlowField: true);
            if (e.IsValid) simA.IssueAttackMoveOrder(new[] { e.Index }, wx + 100f, wy, waitForFlowField: true);
        }

        // 3. Hatchery Incubating Egg + Deployed Dragon + Titan
        simA.Empire.ForceAdvanceToEra(simA, 0, 4);
        simA.Empire.GrantEgg(0, BeastSpeciesId.DragonFire, 2);
        simA.Empire.InsertEggIntoIncubator(simA, 0, BeastSpeciesId.DragonFire);
        int nest1 = simA.Empire.InsertEggIntoIncubator(simA, 0, BeastSpeciesId.DragonFire);
        if (nest1 >= 0)
        {
            simA.Empire.TryInstantHatchForTestOrSandbox(simA, 0, nest1);
            simA.Empire.TamedBeasts[0].JuvenileTicksLeft = 0;
            simA.Empire.TamedBeasts[0].Role = BeastRoleKind.AdultIdle;
            simA.Empire.TryDeployBeastCombat(simA, 0, 0, wx + 60f, wy - 40f);
        }
        UnitHandle titan = simA.SpawnUnitByDef(reg.GetUnit("titan_strider")!, wx - 60f, wy - 40f, 0, builtInstant: true);
        simA.Titans.RegisterTitanUnit(simA, titan.Index, TitanArchetypeId.Strider);

        // 4. High Tide + Winter + GlacialMeltSurge Cataclysm
        simA.Naval.ForceSetTidalPhaseForTest(simA, TidalPhase.HighTide);
        simA.Ecology.SetSeason(simA, SeasonKind.Winter, immediateVisual: true);
        simA.Terraforming.TryScheduleCataclysm(simA, CataclysmKind.CAT_04_GlacialMeltSurge, ax + 6, ay + 6, warnTicksOverride: 10, bypassGuardsForSandbox: true);

        const float dt = 1f / 30f;
        for (int t = 0; t < 45; t++) simA.Step(dt);

        ulong preChecksum = AcReplayLog.ComputeStateChecksum(simA);
        byte[] saveBytes = AcSaveGame.SaveToBytes(simA);

        using var simB = new SimWorld();
        AcSaveGame.LoadFromBytes(saveBytes, simB, reg, new RwTmxLoader(vfs));
        if (simB.Pathing.FlowCache != null) simB.Pathing.FlowCache.DeterministicSync = true;

        ulong loadedChecksum = AcReplayLog.ComputeStateChecksum(simB);
        Assert(loadedChecksum == preChecksum, $"Save/Load v12 immediate checksum mismatch: 0x{loadedChecksum:X} != 0x{preChecksum:X}");
        Assert(simB.Commanders.Store.CommanderCount == simA.Commanders.Store.CommanderCount, "Commanders count mismatch after Load");
        Assert(simB.Titans.CountTeamTitans(0) == 1, "Titan missing after Load");
        Assert(simB.Naval.CurrentTide == TidalPhase.HighTide && simB.Naval.TideTicksLeft == simA.Naval.TideTicksLeft, "TideTicksLeft mismatch after Load");

        for (int t = 0; t < 600; t++)
        {
            simA.Step(dt);
            simB.Step(dt);
            ulong ca = AcReplayLog.ComputeStateChecksum(simA);
            ulong cb = AcReplayLog.ComputeStateChecksum(simB);
            if (ca != cb)
            {
                Console.Error.WriteLine($"[DESYNC_DIAG] tick={simA.TickNumber} active=({simA.Store.ActiveCount},{simB.Store.ActiveCount}) proj=({simA.Combat.Projectiles.ActiveCount},{simB.Combat.Projectiles.ActiveCount})");
                int minU = Math.Min(simA.Store.ActiveCount, simB.Store.ActiveCount);
                for (int ui = 0; ui < minU; ui++)
                {
                    int sa = simA.Store.ActiveIndices[ui], sb = simB.Store.ActiveIndices[ui];
                    if ((int)MathF.Round(simA.Store.PosX[sa]) != (int)MathF.Round(simB.Store.PosX[sb]) ||
                        (int)MathF.Round(simA.Store.PosY[sa]) != (int)MathF.Round(simB.Store.PosY[sb]) ||
                        (int)MathF.Round(simA.Store.Hp[sa]) != (int)MathF.Round(simB.Store.Hp[sb]) ||
                        simA.Store.Order[sa] != simB.Store.Order[sb] ||
                        simA.Store.StatusMask[sa] != simB.Store.StatusMask[sb] ||
                        simA.Store.Shield[sa] != simB.Store.Shield[sb] ||
                        simA.Store.VeterancyRank[sa] != simB.Store.VeterancyRank[sb])
                    {
                        Console.Error.WriteLine($"  unit[{ui}] A(s={sa},t={simA.Store.TypeId[sa]},pos=({simA.Store.PosX[sa]:F2},{simA.Store.PosY[sa]:F2}),hp={simA.Store.Hp[sa]:F2},ord={simA.Store.Order[sa]},ff={simA.Store.FlowFieldId[sa]},st={simA.Store.StatusMask[sa]}) vs B(s={sb},t={simB.Store.TypeId[sb]},pos=({simB.Store.PosX[sb]:F2},{simB.Store.PosY[sb]:F2}),hp={simB.Store.Hp[sb]:F2},ord={simB.Store.Order[sb]},ff={simB.Store.FlowFieldId[sb]},st={simB.Store.StatusMask[sb]})");
                    }
                }
                for (int c = 0; c < simA.Colony.VisualCitizenCount; c++)
                {
                    ref readonly var ca2 = ref simA.Colony.Citizens[c]; ref readonly var cb2 = ref simB.Colony.Citizens[c];
                    if (ca2.State != cb2.State || MathF.Abs(ca2.PosX - cb2.PosX) > 0.01f || MathF.Abs(ca2.Hunger - cb2.Hunger) > 0.01f)
                    { Console.Error.WriteLine($"  cit[{c}] A({ca2.State},{ca2.PosX:F2},{ca2.Hunger:F2}) vs B({cb2.State},{cb2.PosX:F2},{cb2.Hunger:F2})"); break; }
                }
                for (int c = 0; c < simA.Commanders.Store.CommanderCount; c++)
                {
                    var ca2 = simA.Commanders.Store.Commanders[c]; var cb2 = simB.Commanders.Store.Commanders[c];
                    if (ca2.RoleMode != cb2.RoleMode || ca2.Level != cb2.Level || MathF.Abs(ca2.Xp - cb2.Xp) > 0.01f || MathF.Abs(ca2.Energy - cb2.Energy) > 0.01f)
                    { Console.Error.WriteLine($"  cmd[{c}] A({ca2.RoleMode},lv={ca2.Level},xp={ca2.Xp:F2},en={ca2.Energy:F2}) vs B({cb2.RoleMode},lv={cb2.Level},xp={cb2.Xp:F2},en={cb2.Energy:F2})"); break; }
                }
                for (int i = 0; i < simA.Empire.TamedBeasts.Length; i++)
                {
                    if (simA.Empire.TamedBeasts[i].Role != simB.Empire.TamedBeasts[i].Role || simA.Empire.TamedBeasts[i].Bond != simB.Empire.TamedBeasts[i].Bond)
                        Console.Error.WriteLine($"  beast[{i}] A({simA.Empire.TamedBeasts[i].Role},{simA.Empire.TamedBeasts[i].Bond}) vs B({simB.Empire.TamedBeasts[i].Role},{simB.Empire.TamedBeasts[i].Bond})");
                }
                for (int i = 0; i < AcademyAndExpeditionSystem.MaxExpeditions; i++)
                {
                    if (simA.Academy.Expeditions[i].State != simB.Academy.Expeditions[i].State || simA.Academy.Expeditions[i].RemainingTicks != simB.Academy.Expeditions[i].RemainingTicks)
                        Console.Error.WriteLine($"  exp[{i}] A({simA.Academy.Expeditions[i].State},{simA.Academy.Expeditions[i].RemainingTicks}) vs B({simB.Academy.Expeditions[i].State},{simB.Academy.Expeditions[i].RemainingTicks})");
                }
                Console.Error.WriteLine($"  settleStock=({simA.Colony.Settlements.StockRations[0]:F2},{simB.Colony.Settlements.StockRations[0]:F2})");
            }
            Assert(ca == cb, $"Sensitive state post-load desync at tick={simA.TickNumber}: A=0x{ca:X} vs B=0x{cb:X}");
        }
        Console.WriteLine($"[AUDIT_SAVE_V12] 600-tick post-load parity 100% (melee+statuses+hatchery+mentorship+expedition+tide+cataclysm+titan) hash=0x{AcReplayLog.ComputeStateChecksum(simA):X}");
    }

    private static void VerifyDungeonStasisSaveLoadAndExtract(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(192, 192, matchSeed: 18002);
        using var simA = new SimWorld { MatchSeed = 18002 };
        simA.Initialize(map, reg, startingCredits: 15000, fogEnabled: false);
        if (simA.Pathing.FlowCache != null) simA.Pathing.FlowCache.DeterministicSync = true;

        var land = simA.Pathing.GetLayer(MovementType.Land);
        var poi = simA.Dungeons.VaultPois[0];
        PathingWorld.TryFindNearestPassableTile(land, poi.TileX, poi.TileY, 16, out int px, out int py);
        float wx = (px + 0.5f) * map.TileWidth, wy = (py + 0.5f) * map.TileHeight;

        simA.Commanders.SpawnHeroCommander(simA, 0, CommanderArchetype.Vaelen, wx, wy, createCorps: true);
        int cmdSlot = simA.Commanders.Store.Commanders[0].UnitSlot;
        UnitHandle k0 = simA.SpawnUnitByDef(reg.GetUnit("hum_knight")!, wx + 22f, wy, 0, builtInstant: true);
        UnitHandle k1 = simA.SpawnUnitByDef(reg.GetUnit("hum_arbalest")!, wx - 22f, wy, 0, builtInstant: true);
        UnitHandle overworldScout = simA.SpawnUnitByDef(reg.GetUnit("t1_spear")!, 300f, 300f, 0, builtInstant: true);
        simA.IssueMoveOrder(new[] { overworldScout.Index }, 900f, 900f, waitForFlowField: true);

        simA.Dungeons.VaultKeys[0] = 2;
        bool entered = simA.Dungeons.TryEnterVault(simA, 0, 0, new[] { cmdSlot, k0.Index, k1.Index });
        int arenaIdx = simA.Dungeons.FindActiveArenaForTeam(0);
        Assert(entered && arenaIdx == 0 && simA.Dungeons.IsOverworldStasisActive, "Must enter Dungeon with Tactical Stasis active");

        const float dt = 1f / 30f;
        for (int t = 0; t < 45; t++) simA.Step(dt);
        float scoutXBefore = simA.Store.PosX[overworldScout.Index];

        byte[] saveBytes = AcSaveGame.SaveToBytes(simA);
        using var simB = new SimWorld();
        AcSaveGame.LoadFromBytes(saveBytes, simB, reg, new RwTmxLoader(vfs));
        if (simB.Pathing.FlowCache != null) simB.Pathing.FlowCache.DeterministicSync = true;

        Assert(simB.Dungeons.IsOverworldStasisActive, "Tactical Stasis must stay active after Load");
        Assert(AcReplayLog.ComputeStateChecksum(simA) == AcReplayLog.ComputeStateChecksum(simB), "Dungeon Stasis checksum mismatch on Load");

        for (int t = 0; t < 180; t++)
        {
            simA.Step(dt);
            simB.Step(dt);
            Assert(AcReplayLog.ComputeStateChecksum(simA) == AcReplayLog.ComputeStateChecksum(simB),
                $"Dungeon Stasis post-load desync at tick={simA.TickNumber}");
        }
        Assert(MathF.Abs(simB.Store.PosX[overworldScout.Index] - scoutXBefore) < 0.01f, "Overworld unit must stay frozen during Stasis after Load");
        Console.WriteLine("[AUDIT_DUNGEON_STASIS] Save/Load v12 mid-Dungeon Tactical Stasis 180-tick parity 100%");
    }

    private static void VerifyCoopSnapshotChunkAndReplayParity(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(160, 160, matchSeed: 18003);
        using var hostWorld = new SimWorld { MatchSeed = 18003 };
        hostWorld.Initialize(map, reg, startingCredits: 10000, fogEnabled: false);
        if (hostWorld.Pathing.FlowCache != null) hostWorld.Pathing.FlowCache.DeterministicSync = true;
        hostWorld.Dungeons.IsCoopMode = true;

        var land = hostWorld.Pathing.GetLayer(MovementType.Land);
        PathingWorld.TryFindNearestPassableTile(land, 60, 60, 16, out int hx, out int hy);
        float wx = (hx + 0.5f) * map.TileWidth, wy = (hy + 0.5f) * map.TileHeight;
        UnitHandle u0 = hostWorld.SpawnUnitByDef(reg.GetUnit("hum_knight")!, wx, wy, 0, builtInstant: true);
        UnitHandle u1 = hostWorld.SpawnUnitByDef(reg.GetUnit("hum_arbalest")!, wx + 32f, wy, 1, builtInstant: true);

        using var hostNet = new AcLockstepNet(0, isHost: true) { HostName = "Host", MaxPlayers = 4, ModHash = "vanilla", InputDelayTicks = 2 };
        using var clientNet = new AcLockstepNet(0, isHost: false) { ModHash = "vanilla", InputDelayTicks = 2 };
        clientNet.SendJoinRequest("127.0.0.1", hostNet.LocalPort, "CoopAlly");
        for (int i = 0; i < 30; i++)
        {
            hostNet.PollIncoming();
            clientNet.PollIncoming();
            if (clientNet.IsConnectedToHost) break;
            Thread.Sleep(5);
        }
        Assert(clientNet.IsConnectedToHost, "Co-op client must connect");
        hostNet.BroadcastStartMatch();

        byte[] snapBytes = AcSaveGame.SaveToBytes(hostWorld);
        hostNet.SendHotReconnectSnapshot(clientNet.LocalPeerId, snapBytes);
        byte[] rxSnap = Array.Empty<byte>();
        for (int i = 0; i < 30; i++)
        {
            clientNet.PollIncoming();
            hostNet.PollIncoming();
            if (clientNet.TryConsumeReconnectedSnapshot(out rxSnap)) break;
            Thread.Sleep(5);
        }
        Assert(rxSnap.Length == snapBytes.Length, "SnapshotChunk transfer size mismatch");

        using var clientWorld = new SimWorld();
        AcSaveGame.LoadFromBytes(rxSnap, clientWorld, reg, new RwTmxLoader(vfs));
        if (clientWorld.Pathing.FlowCache != null) clientWorld.Pathing.FlowCache.DeterministicSync = true;
        Assert(AcReplayLog.ComputeStateChecksum(hostWorld) == AcReplayLog.ComputeStateChecksum(clientWorld),
            "SnapshotChunk post-load initial checksum mismatch");

        var replay = new AcReplayLog { MapVfsPath = map.FilePath };
        replay.Header.MatchSeed = 18003;
        replay.Header.StartingCredits = 10000;
        replay.Header.FogEnabled = false;

        const float dt = 1f / 30f;
        var issueCmd = new ReplayCommand(hostWorld.TickNumber + 2, ReplayCommandKind.Move, 0, wx + 180f, wy + 120f, new[] { u0.Index });
        var issueCmd2 = new ReplayCommand(hostWorld.TickNumber + 4, ReplayCommandKind.Move, 1, wx + 160f, wy + 80f, new[] { u1.Index });
        hostNet.SubmitLocalTurn(hostWorld.TickNumber, 0, AcReplayLog.ComputeStateChecksum(hostWorld), "", new[] { issueCmd });
        clientNet.SubmitLocalTurn(clientWorld.TickNumber, 1, AcReplayLog.ComputeStateChecksum(clientWorld), "", new[] { issueCmd2 });

        for (int t = 0; t < 180; t++)
        {
            for (int p = 0; p < 10; p++)
            {
                hostNet.PollIncoming();
                clientNet.PollIncoming();
                if (hostNet.CanAdvanceTick(hostWorld.TickNumber + 1) && clientNet.CanAdvanceTick(clientWorld.TickNumber + 1))
                    break;
                Thread.Sleep(1);
            }
            long nextTick = hostWorld.TickNumber + 1;
            foreach (var c in hostNet.DrainCommandsForTurn(nextTick))
            {
                AcReplayLog.ApplyCommand(hostWorld, reg, in c);
                replay.Record(c);
            }
            foreach (var c in clientNet.DrainCommandsForTurn(nextTick))
                AcReplayLog.ApplyCommand(clientWorld, reg, in c);

            hostWorld.Step(dt);
            clientWorld.Step(dt);

            ulong ch = AcReplayLog.ComputeStateChecksum(hostWorld);
            ulong cc = AcReplayLog.ComputeStateChecksum(clientWorld);
            Assert(ch == cc, $"Co-op Lockstep desync at tick={hostWorld.TickNumber}: Host=0x{ch:X} vs Client=0x{cc:X}");
            Assert(!hostNet.DesyncDetected && !clientNet.DesyncDetected, "Lockstep DesyncDetected triggered");

            ulong chk = (hostWorld.TickNumber % 60 == 0) ? ch : 0UL;
            hostNet.SubmitLocalTurn(hostWorld.TickNumber, 0, chk, "", Array.Empty<ReplayCommand>());
            clientNet.SubmitLocalTurn(clientWorld.TickNumber, 1, chk, "", Array.Empty<ReplayCommand>());
        }

        // Verify .acreplay binary roundtrip parity
        byte[] repBytes = replay.Serialize();
        AcReplayLog repLoaded = AcReplayLog.Deserialize(repBytes);
        Assert(repLoaded.Commands.Count == replay.Commands.Count, "Replay command count mismatch after Deserialize");
        Console.WriteLine($"[AUDIT_COOP_LOCKSTEP] SnapshotChunk + 180-tick Lockstep & Replay parity 100% (checksum=0x{AcReplayLog.ComputeStateChecksum(hostWorld):X})");
    }

    private static string FindRepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "AetherCrown.csproj"))) return dir;
            dir = Path.GetDirectoryName(dir) ?? "";
        }
        return Environment.CurrentDirectory;
    }

    private static void Assert(bool cond, string msg)
    {
        if (!cond) throw new InvalidOperationException($"[Phase34 FAIL] {msg}");
    }
}
