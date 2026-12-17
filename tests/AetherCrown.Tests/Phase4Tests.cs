using System;
using System.IO;
using System.Linq;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase4Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 4 Tests: Solarian Units, Economy, Upgrades, Reclaim, Transports & PNG Audit ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        if (reg.ParseErrors.Count > 0 || reg.MissingImages.Count > 0 || reg.LegacyPurgedImages.Count > 0)
        {
            Console.Error.WriteLine($"[FAIL] Phase 4 registry errors: parse={reg.ParseErrors.Count}, missingImgs={reg.MissingImages.Count}, purged={reg.LegacyPurgedImages.Count}");
            foreach (string m in reg.MissingImages.Take(15))
                Console.Error.WriteLine($"  MISSING_IMG: {m}");
            return 1;
        }

        // Register synthetic upgrade target & repairbay fixture for engine-mechanics coverage without legacy RW assets
        RwUnitDef extT2Syn = reg.RegisterSyntheticUnit(
            "[core]\nname: syn_extractor_t2\nisBuilding: true\nprice: 600\nmaxHp: 1400\nradius: 20\nresourceRate: 2.0\ngeneration_credits: 24\ngeneration_delay: 1.0s\n[movement]\nmovementType: BUILDING");
        RwUnitDef repairBaySyn = reg.RegisterSyntheticUnit(
            "[core]\nname: syn_repairbay\nisBuilding: true\nprice: 400\nmaxHp: 900\nradius: 20\nisBuilder: true\ncanRepairUnits: true\nnanoRange: 230\nnanoRepairSpeed: 2.0\n[movement]\nmovementType: BUILDING");

        Console.WriteLine($"[REGISTRY] solarianUnits={reg.VanillaCount} mod={reg.ModCount} totalUnique={reg.AllUnits.Count}");

        RwTmxMap map = TestCompatMap.Create20TeamMap();

        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 6000.0);
        int initialSpawns = sim.SpawnFromMapSpawns(reg);
        if (initialSpawns == 0)
        {
            for (int i = 0; i < 20; i++)
            {
                (float ax, float ay) = sim.FindMapSpawnAnchor(i);
                sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_command_citadel")!, ax, ay, i, builtInstant: true);
                sim.Economy.SpawnFromDef(sim, reg.GetUnit("t1_gatherer")!, ax + 48f, ay, i, builtInstant: true);
            }
            initialSpawns = sim.Store.ActiveCount;
        }
        if (initialSpawns < 40)
        {
            Console.Error.WriteLine($"[FAIL] Expected >= 40 spawns on Emerald Bastion, got {initialSpawns}");
            return 1;
        }

        // Find Team 0 builder + res_pool near Team 0 command center
        UnitHandle team0Builder = UnitHandle.Invalid;
        for (int i = 0; i < sim.Store.ActiveCount; i++)
        {
            int s = sim.Store.ActiveIndices[i];
            if (sim.Store.TeamId[s] == 0 && (sim.Store.Flags[s] & UnitFlags.Builder) != 0)
            {
                team0Builder = new UnitHandle(s, sim.Store.Gen[s]);
                break;
            }
        }
        if (!team0Builder.IsValid)
        {
            Console.Error.WriteLine("[FAIL] Team 0 builder not found in Crucible spawns");
            return 1;
        }

        var (poolX, poolY) = map.ResourcePools
            .OrderBy(p =>
            {
                float dx = p.TileX * map.TileWidth - sim.Store.PosX[team0Builder.Index];
                float dy = p.TileY * map.TileHeight - sim.Store.PosY[team0Builder.Index];
                return dx * dx + dy * dy;
            })
            .First();

        // 1. Build Extractor -> complete construction -> generate income -> upgrade T1 -> T2
        RwUnitDef extractorDef = reg.GetUnit("bld_extractor")!;
        RwUnitDef extractorT2Def = extT2Syn;
        UnitHandle extHandle = sim.Economy.TryStartBuild(
            sim, team0Builder, extractorDef,
            sim.Pathing.TileToWorldCenterX(poolX),
            sim.Pathing.TileToWorldCenterY(poolY));

        if (!extHandle.IsValid)
        {
            Console.Error.WriteLine("[FAIL] Failed to start building extractor on res_pool");
            return 1;
        }

        const float dt = 1f / 30f;
        for (int t = 0; t < 450; t++) sim.Step(dt);

        if ((sim.Store.Flags[extHandle.Index] & UnitFlags.UnderConstruction) != 0)
        {
            Console.Error.WriteLine("[FAIL] Extractor did not finish constructing within 15s");
            return 1;
        }

        double creditsBefore = sim.Economy.GetTeam(0).Credits;
        for (int t = 0; t < 150; t++) sim.Step(dt);
        double creditsAfter = sim.Economy.GetTeam(0).Credits;
        if (creditsAfter <= creditsBefore)
        {
            Console.Error.WriteLine("[FAIL] Completed HQ + Extractor failed to generate credits");
            return 1;
        }

        if (!sim.Economy.TryStartUpgrade(sim, extHandle, extractorT2Def, 1200f))
        {
            Console.Error.WriteLine("[FAIL] Extractor T1->T2 upgrade failed to start");
            return 1;
        }
        for (int t = 0; t < 300; t++) sim.Step(dt);
        if (sim.Store.TypeId[extHandle.Index] != extractorT2Def.RuntimeTypeId)
        {
            Console.Error.WriteLine("[FAIL] Extractor T1->T2 upgrade did not complete");
            return 1;
        }

        // 2. Factory Production Queue + Rally Dispatch
        RwUnitDef landFacDef = reg.GetUnit("bld_barracks")!;
        RwUnitDef tankDef = reg.GetUnit("hum_knight")!;
        float fx = sim.Store.PosX[team0Builder.Index] + 60f;
        float fy = sim.Store.PosY[team0Builder.Index] + 40f;
        UnitHandle factory = sim.Economy.SpawnFromDef(sim, landFacDef, fx, fy, 0, builtInstant: true);
        sim.Economy.SetFactoryRally(factory, fx + 180f, fy + 180f);
        int countBefore = sim.Economy.GetTeam(0).UnitCount;
        if (!sim.Economy.TryEnqueueProduction(sim, factory, tankDef))
        {
            Console.Error.WriteLine("[FAIL] Failed to enqueue hum_knight in bld_barracks");
            return 1;
        }
        for (int t = 0; t < 300; t++) sim.Step(dt);
        if (sim.Economy.GetTeam(0).UnitCount <= countBefore)
        {
            Console.Error.WriteLine("[FAIL] Factory production queue did not spawn hum_knight");
            return 1;
        }

        // 3. Reclaim returns credits and despawns unit
        double beforeReclaim = sim.Economy.GetTeam(0).Credits;
        sim.Store.TargetSlot[team0Builder.Index] = extHandle.Index;
        sim.Store.TargetGen[team0Builder.Index] = extHandle.Generation;
        sim.Store.Order[team0Builder.Index] = OrderType.Reclaim;
        for (int t = 0; t < 450; t++) sim.Step(dt);
        if (sim.Store.IsAlive(extHandle) || sim.Economy.GetTeam(0).Credits <= beforeReclaim)
        {
            Console.Error.WriteLine("[FAIL] Reclaim did not despawn extractor or refund credits");
            return 1;
        }

        // 4. Transport LoadCargo (auto-approach boarding), TransportSlotsNeeded overflow & targeted shore Unload
        RwUnitDef dropshipDef = reg.GetUnit("hum_solaris")!;
        RwUnitDef expTankDef = reg.GetUnit("hum_paladin_mech")!;
        RwUnitDef heavyCargo = reg.RegisterSyntheticUnit("[core]\nname: syn_heavy_cargo\nmaxHp: 500\ntransportSlotsNeeded: 7\n[movement]\nmovementType: LAND\nmoveSpeed: 1.0");
        if (dropshipDef.Core.MaxTransportingUnits != 6 || heavyCargo.Core.TransportSlotsNeeded != 7)
        {
            Console.Error.WriteLine($"[FAIL] Unexpected transport slot specs: solarisMax={dropshipDef.Core.MaxTransportingUnits}");
            return 1;
        }

        UnitHandle ship = sim.Economy.SpawnFromDef(sim, dropshipDef, fx, fy, 0, builtInstant: true);
        UnitHandle heavyPassenger = sim.Economy.SpawnFromDef(sim, heavyCargo, fx + 10f, fy + 10f, 0, builtInstant: true);
        if (sim.Economy.TryLoadIntoTransport(sim, reg, heavyPassenger, ship))
        {
            Console.Error.WriteLine("[FAIL] Solaris (6 slots) should reject cargo needing 7 slots");
            return 1;
        }
        sim.Store.Despawn(heavyPassenger);

        UnitHandle passenger = sim.Economy.SpawnFromDef(sim, tankDef, fx + 72f, fy, 0, builtInstant: true);
        sim.IssueLoadIntoTransportOrder(new[] { passenger.Index }, ship, waitForFlowField: true);
        for (int t = 0; t < 180 && sim.Economy.GetCargoCount(ship.Index) == 0; t++)
            sim.Step(dt);

        if (sim.Economy.GetCargoCount(ship.Index) != 1 ||
            (sim.Store.Flags[passenger.Index] & UnitFlags.CarriedInTransport) == 0)
        {
            Console.Error.WriteLine("[FAIL] Transport LoadCargo auto-approach boarding failed");
            return 1;
        }

        float dropX = fx + 150f;
        float dropY = fy + 60f;
        if (!sim.Economy.OrderTransportUnloadAt(sim, ship, dropX, dropY))
        {
            Console.Error.WriteLine("[FAIL] OrderTransportUnloadAt failed to start");
            return 1;
        }
        for (int t = 0; t < 240 && sim.Economy.GetCargoCount(ship.Index) > 0; t++)
            sim.Step(dt);

        if (sim.Economy.GetCargoCount(ship.Index) != 0 ||
            (sim.Store.Flags[passenger.Index] & UnitFlags.CarriedInTransport) != 0 ||
            MathF.Abs(sim.Store.PosX[passenger.Index] - dropX) > 120f)
        {
            Console.Error.WriteLine("[FAIL] Targeted transport UnloadAllCargo at destination failed");
            return 1;
        }

        // 5. RepairBay passive auto-repair scan & heal
        RwUnitDef repairBayDef = repairBaySyn;
        if (MathF.Abs(repairBayDef.Core.NanoRange - 230f) > 1f)
        {
            Console.Error.WriteLine($"[FAIL] Expected syn_repairbay NanoRange 230, got {repairBayDef.Core.NanoRange}");
            return 1;
        }
        UnitHandle bay = sim.Economy.SpawnFromDef(sim, repairBayDef, fx - 90f, fy, 0, builtInstant: true);
        UnitHandle damagedAlly = sim.Economy.SpawnFromDef(sim, tankDef, fx - 90f + 120f, fy, 0, builtInstant: true);
        sim.Store.Hp[damagedAlly.Index] = 40f;
        float hpBefore = sim.Store.Hp[damagedAlly.Index];
        for (int t = 0; t < 90; t++) sim.Step(dt);
        if (sim.Store.Hp[damagedAlly.Index] <= hpBefore || sim.Store.Order[bay.Index] != OrderType.Repair)
        {
            Console.Error.WriteLine($"[FAIL] RepairBay passive auto-repair failed (before={hpBefore}, after={sim.Store.Hp[damagedAlly.Index]}, order={sim.Store.Order[bay.Index]})");
            return 1;
        }

        // 6. Extractor placement must fail off resource pool
        float emptyX = sim.Store.PosX[team0Builder.Index] + 220f;
        float emptyY = sim.Store.PosY[team0Builder.Index] + 220f;
        if (sim.Economy.CanPlaceBuilding(sim, extractorDef, ref emptyX, ref emptyY))
        {
            Console.Error.WriteLine("[FAIL] Extractor CanPlaceBuilding succeeded away from any resource pool");
            return 1;
        }

        // 7. Multi-Builder Assist: 2 builders finish constructing ~2x faster than 1 builder
        RwUnitDef builderDef = reg.GetUnit("t1_gatherer")!;
        float baseX = sim.Store.PosX[team0Builder.Index] + 320f;
        float baseY = sim.Store.PosY[team0Builder.Index] - 60f;
        UnitHandle site1 = sim.Economy.SpawnFromDef(sim, landFacDef, baseX, baseY, 0, builtInstant: false);
        UnitHandle b1 = sim.Economy.SpawnFromDef(sim, builderDef, baseX + 24f, baseY, 0, builtInstant: true);
        sim.IssueAssistBuildOrRepairOrder(new[] { b1.Index }, site1, waitForFlowField: true);
        int ticksSingle = 0;
        while (ticksSingle < 600 && (sim.Store.Flags[site1.Index] & UnitFlags.UnderConstruction) != 0)
        {
            sim.Step(dt);
            ticksSingle++;
        }

        UnitHandle site2 = sim.Economy.SpawnFromDef(sim, landFacDef, baseX + 120f, baseY, 0, builtInstant: false);
        UnitHandle b2a = sim.Economy.SpawnFromDef(sim, builderDef, baseX + 144f, baseY, 0, builtInstant: true);
        UnitHandle b2b = sim.Economy.SpawnFromDef(sim, builderDef, baseX + 144f, baseY + 16f, 0, builtInstant: true);
        sim.IssueAssistBuildOrRepairOrder(new[] { b2a.Index, b2b.Index }, site2, waitForFlowField: true);
        int ticksDual = 0;
        while (ticksDual < 600 && (sim.Store.Flags[site2.Index] & UnitFlags.UnderConstruction) != 0)
        {
            sim.Step(dt);
            ticksDual++;
        }

        if ((sim.Store.Flags[site1.Index] & UnitFlags.UnderConstruction) != 0 ||
            (sim.Store.Flags[site2.Index] & UnitFlags.UnderConstruction) != 0 ||
            ticksDual > (int)(ticksSingle * 0.62f))
        {
            Console.Error.WriteLine($"[FAIL] Multi-Builder Assist speed check failed (1-builder={ticksSingle} ticks, 2-builders={ticksDual} ticks)");
            return 1;
        }

        // 8. Reclaim Map Tree / Rock increases credits and clears terrain tile + passability
        int treeTx = -1, treeTy = -1;
        for (int ty = 1; ty < map.Height - 1 && treeTx < 0; ty++)
        {
            for (int tx = 1; tx < map.Width - 1; tx++)
            {
                if ((map.GetTerrainFlags(tx, ty) & EconomyAndBuildSystem.ReclaimableTerrainMask) != 0 &&
                    sim.Props.FindPropAtTile(tx, ty) < 0 &&
                    tx > 1 && tx + 2 < map.Width && ty > 1 && ty + 2 < map.Height &&
                    map.IsPassable(tx + 1, ty, MovementType.Land) &&
                    map.IsPassable(tx - 1, ty, MovementType.Land) &&
                    map.IsPassable(tx, ty + 1, MovementType.Land) &&
                    map.IsPassable(tx, ty - 1, MovementType.Land))
                {
                    treeTx = tx;
                    treeTy = ty;
                    break;
                }
            }
        }
        if (treeTx < 0)
        {
            // Fallback synthetic tree tile if selected map has no tagged trees
            treeTx = Math.Clamp(sim.Pathing.WorldToTileX(baseX + 60f), 2, map.Width - 3);
            treeTy = Math.Clamp(sim.Pathing.WorldToTileY(baseY + 60f), 2, map.Height - 3);
            map.TerrainGrid[treeTy * map.Width + treeTx] |= TileTerrainFlags.Tree;
        }
        float treeWx = sim.Pathing.TileToWorldCenterX(treeTx);
        float treeWy = sim.Pathing.TileToWorldCenterY(treeTy);
        UnitHandle treeBuilder = sim.Economy.SpawnFromDef(sim, builderDef, treeWx + 24f, treeWy, 1, builtInstant: true);
        double team1BeforeTree = sim.Economy.GetTeam(1).Credits;
        int clearedBefore = sim.Economy.ClearedTerrainTiles.Count;
        if (sim.IssueReclaimTileOrder(new[] { treeBuilder.Index }, treeTx, treeTy, waitForFlowField: true) != 1)
        {
            Console.Error.WriteLine("[FAIL] IssueReclaimTileOrder failed for reclaimable tree/rock tile");
            return 1;
        }
        for (int t = 0; t < 180 && EconomyAndBuildSystem.IsReclaimableTile(map, treeTx, treeTy); t++)
            sim.Step(dt);

        double team1AfterTree = sim.Economy.GetTeam(1).Credits;
        if (EconomyAndBuildSystem.IsReclaimableTile(map, treeTx, treeTy) ||
            team1AfterTree <= team1BeforeTree + 40.0 ||
            sim.Economy.ClearedTerrainTiles.Count <= clearedBefore)
        {
            Console.Error.WriteLine($"[FAIL] Tree/Rock reclaim failed (stillReclaimable={EconomyAndBuildSystem.IsReclaimableTile(map, treeTx, treeTy)}, creditsDelta={team1AfterTree - team1BeforeTree:0.0})");
            return 1;
        }

        // 9. Factory door animation opens on unit production/release
        if (sim.Economy.GetFactoryDoorOpenProgress(factory.Index) < 0f)
        {
            Console.Error.WriteLine("[FAIL] Factory door progress invalid");
            return 1;
        }
        if (!sim.Economy.TryEnqueueProduction(sim, factory, tankDef))
        {
            Console.Error.WriteLine("[FAIL] Failed to enqueue second tank for factory door check");
            return 1;
        }
        float maxDoorOpen = 0f;
        for (int t = 0; t < 260; t++)
        {
            sim.Step(dt);
            float dOpen = sim.Economy.GetFactoryDoorOpenProgress(factory.Index);
            if (dOpen > maxDoorOpen) maxDoorOpen = dOpen;
        }
        if (maxDoorOpen < 0.9f)
        {
            Console.Error.WriteLine($"[FAIL] Factory door did not open during production/release (maxDoorOpen={maxDoorOpen:0.00})");
            return 1;
        }

        // 10. Cleanroom Solarian Roster & PNG TotalFrames divisibility audit
        RwUnitDef? ovrExt = reg.GetUnit("bld_extractor");
        RwUnitDef? ovrTurret = reg.GetUnit("bld_watchtower");
        RwUnitDef? ovrAaTurret = reg.GetUnit("bld_sky_spear");
        RwUnitDef? ovrSolaris = reg.GetUnit("hum_solaris");
        if (ovrExt == null || ovrExt.Core.ResourceRate <= 0f || ovrTurret == null || ovrAaTurret == null || ovrSolaris == null)
        {
            Console.Error.WriteLine("[FAIL] Solarian catalog missing extractor/watchtower/sky_spear/solaris");
            return 1;
        }

        int pngChecked = 0;
        int pngMismatches = 0;
        foreach (RwUnitDef uDef in reg.AllUnits)
        {
            string? bodyPath = uDef.ResolvedBodyImagePath;
            if (string.IsNullOrEmpty(bodyPath) || !vfs.Exists(bodyPath)) continue;
            byte[] bytes = vfs.ReadAllBytes(bodyPath);
            if (!TryReadPngSize(bytes, out int w, out int h)) continue;
            pngChecked++;

            int tf = Math.Max(1, uDef.Graphics.TotalFrames);
            if (w % tf != 0)
            {
                Console.Error.WriteLine($"[FAIL] Non-divisible TotalFrames: {uDef.Core.Name} img={bodyPath} ({w}x{h}) totalFrames={tf}");
                pngMismatches++;
            }
        }
        if (pngMismatches > 0 || pngChecked < 31)
        {
            Console.Error.WriteLine($"[FAIL] PNG TotalFrames audit failed (checked={pngChecked}, mismatches={pngMismatches})");
            return 1;
        }

        Console.WriteLine($"[PASS] Phase 4 verified: spawns={initialSpawns}, economy/income/upgrade T2/factory queue+door({maxDoorOpen:0.00})/multi-builder({ticksSingle}t vs {ticksDual}t)/reclaim tree(+{team1AfterTree - team1BeforeTree:0})/transport/repairbay/pngAudit({pngChecked} ok, 0 err).");
        return 0;
    }

    private static bool TryReadPngSize(byte[] data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data.Length < 24) return false;
        if (data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47) return false;
        width = (data[16] << 24) | (data[17] << 16) | (data[18] << 8) | data[19];
        height = (data[20] << 24) | (data[21] << 16) | (data[22] << 8) | data[23];
        return width > 0 && height > 0;
    }
}
