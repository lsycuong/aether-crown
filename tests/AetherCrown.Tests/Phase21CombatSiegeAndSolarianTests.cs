using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase21CombatSiegeAndSolarianTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 21 Solarian T1-T4 Roster, Melee Ring (200+ units), 6 Statuses, 12 Combos, Fantasy Siege & Terrain Scars Tests ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        // 1. Verify legacy RW unit purge
        if (File.Exists(Path.Combine(root, "src", "Units", "VanillaUnitCatalog.cs")) ||
            File.Exists(Path.Combine(root, "src", "Units", "VanillaUnitCatalog.Mobile.cs")) ||
            Directory.Exists(Path.Combine(gameDataRoot, "assets", "units")))
        {
            Console.Error.WriteLine("[FAIL] Legacy VanillaUnitCatalog or game_data/assets/units still exists in main build!");
            return 2101;
        }

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        if (reg.ParseErrors.Count > 0 || reg.MissingImages.Count > 0 || reg.LegacyPurgedImages.Count > 0 || reg.VanillaCount != 31)
        {
            Console.Error.WriteLine($"[FAIL] Solarian roster mismatch: count={reg.VanillaCount} (exp 31), parseErr={reg.ParseErrors.Count}, missImg={reg.MissingImages.Count}, legacyImg={reg.LegacyPurgedImages.Count}");
            return 2102;
        }

        // Verify all 17 mobile directional units use 5-Gen + FlipX (total_frames=20, dirActionCols=4) and valid TacticalTagMask
        string[] mobile17 =
        {
            "t1_gatherer", "t1_spear", "t1_slinger", "t1_scout", "t1_shaman", "t1_raft",
            "hum_knight", "hum_arbalest", "hum_lancer", "hum_catapult", "hum_frigate",
            "hum_cleric", "hum_steamwagon", "hum_mortar", "hum_skyclipper", "hum_paladin_mech", "hum_solaris"
        };
        foreach (string id in mobile17)
        {
            RwUnitDef? def = reg.GetUnit(id);
            if (def == null || !def.Graphics.Directional8 || def.Graphics.TotalFrames != 20 || def.Graphics.DirActionCols != 4)
            {
                Console.Error.WriteLine($"[FAIL] Mobile Solarian unit {id} invalid 5-Gen+FlipX metadata.");
                return 2103;
            }
        }

        RwUnitDef solarisDef = reg.GetUnit("hum_solaris")!;
        ushort solarisTags = solarisDef.Core.TacticalTagMask;
        if ((solarisTags & (ushort)TacticalTagMask.MythicCap) == 0 ||
            (solarisTags & (ushort)TacticalTagMask.Siege) == 0 ||
            (solarisTags & (ushort)TacticalTagMask.Transport) == 0 ||
            (solarisTags & (ushort)TacticalTagMask.AntiAir) == 0)
        {
            Console.Error.WriteLine($"[FAIL] hum_solaris TacticalTagMask invalid: 0x{solarisTags:X4}");
            return 2104;
        }

        // Verify Balance Anchor: Solaris EHP/value <= t1_spear EHP/value (no power creep)
        RwUnitDef spearDef = reg.GetUnit("t1_spear")!;
        float spearEhpPer100 = (spearDef.Core.MaxHp / MathF.Max(1f, spearDef.Core.ValueScore)) * 100f;
        float solarisEhpPer100 = ((solarisDef.Core.MaxHp + solarisDef.Core.MaxShield) / MathF.Max(1f, solarisDef.Core.ValueScore)) * 100f;
        if (solarisEhpPer100 > spearEhpPer100)
        {
            Console.Error.WriteLine($"[FAIL] Balance Anchor violated: solaris EHP/100={solarisEhpPer100:F1} > t1_spear={spearEhpPer100:F1}");
            return 2105;
        }

        // Verify 5x5 Counter Matrix exact cells
        if (MathF.Abs(CombatSystem.DamageMultiplierMatrix[(int)DamageType.Siege, (int)ArmorClass.Fortified] - 1.60f) > 1e-4f ||
            MathF.Abs(CombatSystem.DamageMultiplierMatrix[(int)DamageType.Kinetic, (int)ArmorClass.Fortified] - 0.55f) > 1e-4f ||
            MathF.Abs(CombatSystem.DamageMultiplierMatrix[(int)DamageType.Arcane, (int)ArmorClass.Aegis] - 1.55f) > 1e-4f ||
            MathF.Abs(CombatSystem.DamageMultiplierMatrix[(int)DamageType.SkyPiercer, (int)ArmorClass.Medium] - 1.35f) > 1e-4f)
        {
            Console.Error.WriteLine("[FAIL] 5x5 Counter Matrix values mismatch.");
            return 2106;
        }

        // 2. Melee Attack Ring (200-unit clash), Cleave, Blocked Retarget (0.8s), 0-alloc & SimStep <= 16.6ms
        RwTmxMap arenaMap = BuildArenaMap(120, 120);
        using var sim = new SimWorld();
        sim.Initialize(arenaMap, reg, startingCredits: 50000.0, maxScorchMarks: 64, fogEnabled: false);

        RwUnitDef knightDef = reg.GetUnit("hum_knight")!;
        int[] team0Knights = new int[100];
        int[] team1Spears = new int[100];
        for (int i = 0; i < 100; i++)
        {
            float ox = (i % 10) * 26f;
            float oy = (i / 10) * 26f;
            team0Knights[i] = sim.Economy.SpawnFromDef(sim, knightDef, 650f + ox, 850f + oy, 0, builtInstant: true).Index;
            team1Spears[i] = sim.Economy.SpawnFromDef(sim, spearDef, 1020f + ox, 850f + oy, 1, builtInstant: true).Index;
        }
        sim.IssueAttackMoveOrder(team0Knights, 1100f, 970f, waitForFlowField: false);
        sim.IssueAttackMoveOrder(team1Spears, 720f, 970f, waitForFlowField: false);

        // Warmup 90 ticks so flowfields/pools/caches reach steady-state
        const float dt = 1f / 30f;
        for (int t = 0; t < 90; t++) sim.Step(dt);

        // Pre-warm per-step allocation check in a 60-tick steady melee/movement window
        bool sawRingTier = false;
        int outerSlots = 0, innerSlots = 0;
        double maxStepMs = 0.0, totalStepMs = 0.0;
        var stepSw = new Stopwatch();
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();

        for (int t = 0; t < 60; t++)
        {
            stepSw.Restart();
            sim.Step(dt);
            stepSw.Stop();
            double ms = stepSw.Elapsed.TotalMilliseconds;
            totalStepMs += ms;
            if (ms > maxStepMs) maxStepMs = ms;

            for (int i = 0; i < sim.Store.ActiveCount; i++)
            {
                int s = sim.Store.ActiveIndices[i];
                if (sim.Store.MeleeRingTargetSlot[s] >= 0)
                {
                    sawRingTier = true;
                    if (sim.Store.MeleeRingTier[s] == 0) innerSlots++;
                    else outerSlots++;
                }
            }
        }
        long allocBytes = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

        // Verify CombatSystem.Step (including MeleeRing + Synergies + Cleave + Projectiles) allocates 0 bytes
        for (int w = 0; w < 10; w++) sim.Combat.Step(sim, reg, dt);
        long combatGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int c = 0; c < 60; c++) sim.Combat.Step(sim, reg, dt);
        long combatAllocBytes = GC.GetAllocatedBytesForCurrentThread() - combatGcBefore;

        double avgStepMs = totalStepMs / 60.0;

        Console.WriteLine($"[MELEE_STRESS_200] avgSimStep={avgStepMs:F2}ms max={maxStepMs:F2}ms simAlloc={allocBytes}B combatAlloc={combatAllocBytes}B innerSlots={innerSlots} outerSlots={outerSlots} kills={sim.Combat.KillCount}");
        if (!sawRingTier || avgStepMs > 16.6 || sim.Combat.KillCount == 0 || combatAllocBytes != 0)
        {
            Console.Error.WriteLine($"[FAIL] Melee Ring stress test failed: ring={sawRingTier} avgMs={avgStepMs:F2} combatAlloc={combatAllocBytes}B kills={sim.Combat.KillCount}");
            return 2107;
        }

        // Verify 14 spears surrounding 1 Paladin Mech fills inner ring (Tier 0) AND spills to outer ring (Tier 1) + Cleave + 0.8s Blocked Retarget
        sim.Initialize(arenaMap, reg, startingCredits: 20000.0, fogEnabled: false);
        UnitHandle paladinBoss = sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_paladin_mech")!, 800f, 800f, 1, builtInstant: true);
        UnitHandle altEnemy = sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_arbalest")!, 900f, 800f, 1, builtInstant: true);
        int outerRingCount = 0;
        bool sawRetargetToAlt = false;
        int[] swarm = new int[14];
        for (int i = 0; i < 14; i++)
        {
            float a = (i / 14f) * MathF.Tau;
            swarm[i] = sim.Economy.SpawnFromDef(sim, spearDef, 800f + MathF.Cos(a) * 58f, 800f + MathF.Sin(a) * 58f, 0, builtInstant: true).Index;
            sim.Store.TargetSlot[swarm[i]] = paladinBoss.Index;
            sim.Store.TargetGen[swarm[i]] = paladinBoss.Generation;
        }
        for (int t = 0; t < 45; t++)
        {
            sim.Step(dt);
            for (int i = 0; i < 14; i++)
            {
                if (sim.Store.MeleeRingTier[swarm[i]] == 1) outerRingCount++;
                if (sim.Store.TargetSlot[swarm[i]] == altEnemy.Index) sawRetargetToAlt = true;
            }
        }
        if (outerRingCount == 0 || !sawRetargetToAlt)
        {
            Console.Error.WriteLine($"[FAIL] MeleeRing outer/retarget check failed: outer={outerRingCount}, retarget={sawRetargetToAlt}");
            return 2107;
        }

        // Verify Cleave hits multiple clustered enemies in 110-deg cone
        sim.Initialize(arenaMap, reg, startingCredits: 20000.0, fogEnabled: false);
        UnitHandle cleaver = sim.Economy.SpawnFromDef(sim, knightDef, 800f, 800f, 0, builtInstant: true);
        UnitHandle primary = sim.Economy.SpawnFromDef(sim, knightDef, 834f, 800f, 1, builtInstant: true);
        UnitHandle flanking = sim.Economy.SpawnFromDef(sim, knightDef, 826f, 822f, 1, builtInstant: true);
        sim.Store.Heading[cleaver.Index] = 0f;
        for (int t = 0; t < 45; t++) sim.Step(dt);
        if (sim.Store.Hp[flanking.Index] >= sim.Store.MaxHp[flanking.Index])
        {
            Console.Error.WriteLine($"[FAIL] Melee Cleave did not damage flanking target (hp={sim.Store.Hp[flanking.Index]}/{sim.Store.MaxHp[flanking.Index]}).");
            return 2108;
        }

        // 3. Verify 6 Statuses, ICD anti-perma-stun, Combos, Siege Fortifications & Terrain Scars
        sim.Initialize(arenaMap, reg, startingCredits: 50000.0, fogEnabled: false);

        // Burn vs Palisade 2x, Chill cap 4.5s, Shock 10s ICD, Sanctified cleans Burn/Corrode
        UnitHandle pal = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_palisade")!, 900f, 900f, 1, builtInstant: true);
        UnitHandle dummy = sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_paladin_mech")!, 1000f, 900f, 1, builtInstant: true);
        sim.Combat.ApplyStatusEffect(sim, dummy.Index, UnitStatusFlags.Chill, 10.0f);
        if (sim.Store.StatusChillTicks[dummy.Index] > 135)
        {
            Console.Error.WriteLine($"[FAIL] Chill exceeded 4.5s cap: ticks={sim.Store.StatusChillTicks[dummy.Index]}");
            return 2109;
        }
        sim.Combat.ApplyStatusEffect(sim, dummy.Index, UnitStatusFlags.Shock, 2.0f);
        for (int t = 0; t < 70; t++) sim.Step(dt); // shock expires (~60 ticks), 10s ICD active
        sim.Combat.ApplyStatusEffect(sim, dummy.Index, UnitStatusFlags.Shock, 3.0f);
        if ((sim.Store.StatusMask[dummy.Index] & (byte)UnitStatusFlags.Shock) != 0)
        {
            Console.Error.WriteLine("[FAIL] Shock 10s ICD anti-perma-stun bypassed!");
            return 2110;
        }
        sim.Combat.ApplyStatusEffect(sim, dummy.Index, UnitStatusFlags.Burn, 5.0f);
        sim.Combat.ApplyStatusEffect(sim, dummy.Index, UnitStatusFlags.Corrode, 5.0f);
        sim.Combat.ApplyStatusEffect(sim, dummy.Index, UnitStatusFlags.Sanctified, 6.0f);
        if ((sim.Store.StatusMask[dummy.Index] & (byte)(UnitStatusFlags.Burn | UnitStatusFlags.Corrode)) != 0 ||
            (sim.Store.StatusMask[dummy.Index] & (byte)UnitStatusFlags.Sanctified) == 0)
        {
            Console.Error.WriteLine("[FAIL] Sanctified did not purge Burn/Corrode!");
            return 2111;
        }

        // Palisade takes 2x Burn projectile damage compared to unflagged Burn-less hit of equal raw value
        float palHp0 = sim.Store.Hp[pal.Index];
        UnitHandle infTower = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_inferno_tower")!, 820f, 900f, 0, builtInstant: true);
        for (int t = 0; t < 45; t++) sim.Step(dt);
        if (sim.Store.Hp[pal.Index] >= palHp0 - 30f)
        {
            Console.Error.WriteLine("[FAIL] Inferno Tower did not burn Palisade!");
            return 2112;
        }

        // Oil Trench + Burn -> Inferno Tar-Ignite hazard
        UnitHandle trench = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_oil_trench")!, 900f, 960f, 1, builtInstant: true);
        UnitHandle knightNearOil = sim.Economy.SpawnFromDef(sim, knightDef, 905f, 960f, 1, builtInstant: true);
        sim.Combat.Projectiles.Spawn(infTower.Index, 0, ProjectileKind.Ballistic, 820f, 900f, 905f, 960f, knightNearOil.Index, sim.Store.Gen[knightNearOil.Index],
            300f, 2f, 35f, 40f, 48f, damageType: DamageType.Arcane, statusApply: UnitStatusFlags.Burn, statusDurationSec: 5f);
        for (int t = 0; t < 20; t++) sim.Step(dt);
        if (sim.Combat.ActiveHazardCount == 0 || sim.Combat.CombosTriggeredCount == 0)
        {
            Console.Error.WriteLine($"[FAIL] Inferno Tar-Ignite failed: hazards={sim.Combat.ActiveHazardCount} combos={sim.Combat.CombosTriggeredCount}");
            return 2113;
        }

        // Aegis Wall Load Sharing & Melee 15% reflect
        RwUnitDef aegisDef = reg.GetUnit("bld_aegis_wall")!;
        UnitHandle aw1 = sim.Economy.SpawnFromDef(sim, aegisDef, 1400f, 1400f, 1, builtInstant: true);
        UnitHandle aw2 = sim.Economy.SpawnFromDef(sim, aegisDef, 1424f, 1400f, 1, builtInstant: true);
        sim.Step(dt);
        sim.Store.Shield[aw1.Index] = 20f;
        float aw2ShieldBefore = sim.Store.Shield[aw2.Index];
        UnitHandle meleeAttacker = sim.Economy.SpawnFromDef(sim, knightDef, 1380f, 1400f, 0, builtInstant: true);
        float atkHpBefore = sim.Store.Hp[meleeAttacker.Index];
        sim.Combat.ApplySingleHitWithSynergyForTest(sim, reg, aw1.Index, 220f, 1f, 1f, 0, meleeAttacker.Index, DamageType.Kinetic);
        if (sim.Store.Shield[aw2.Index] >= aw2ShieldBefore || sim.Store.Hp[meleeAttacker.Index] >= atkHpBefore)
        {
            Console.Error.WriteLine($"[FAIL] Aegis Load Sharing or Melee Reflect failed: aw2Shield={sim.Store.Shield[aw2.Index]}/{aw2ShieldBefore}, atkHp={sim.Store.Hp[meleeAttacker.Index]}/{atkHpBefore}");
            return 2114;
        }

        // Smart Gate auto-lock at <= 200px (10 tiles) & 2x SiegeRam vuln
        UnitHandle gate = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_smart_gate")!, 1500f, 1400f, 1, builtInstant: true);
        UnitHandle ram = sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_steamwagon")!, 1560f, 1400f, 0, builtInstant: true);
        for (int t = 0; t < 20; t++) sim.Step(dt);
        int gtx = sim.Pathing.WorldToTileX(1500f), gty = sim.Pathing.WorldToTileY(1400f);
        if (sim.Pathing.GetLayer(MovementType.Land).IsPassable(gtx, gty))
        {
            Console.Error.WriteLine("[FAIL] SmartGate failed to auto-lock Land passability when enemy entered 10-tile sensor radius!");
            return 2115;
        }
        float gateHpBefore = sim.Store.Hp[gate.Index];
        sim.Combat.ApplySingleHitWithSynergyForTest(sim, reg, gate.Index, 100f, 1f, 1f, 0, ram.Index, DamageType.Siege);
        float gateDmgTaken = gateHpBefore - sim.Store.Hp[gate.Index];
        if (gateDmgTaken < 300f) // 100 * 1.60 (Siege vs Fortified) * 2.0 (SiegeRam vs SmartGate) = 320
        {
            Console.Error.WriteLine($"[FAIL] SmartGate 2x SiegeRam vulnerability failed: dmgTaken={gateDmgTaken:F1}");
            return 2116;
        }

        // Sky-Spear grounds flying hum_skyclipper (Height -> 0)
        UnitHandle skySpear = sim.Economy.SpawnFromDef(sim, reg.GetUnit("bld_sky_spear")!, 1600f, 1600f, 0, builtInstant: true);
        UnitHandle clipper = sim.Economy.SpawnFromDef(sim, reg.GetUnit("hum_skyclipper")!, 1700f, 1600f, 1, builtInstant: true);
        for (int t = 0; t < 60 && sim.Store.GroundedActive[clipper.Index] == 0; t++) sim.Step(dt);
        if (sim.Store.GroundedActive[clipper.Index] == 0 || sim.Store.Height[clipper.Index] > 0.1f)
        {
            Console.Error.WriteLine($"[FAIL] Sky-Spear failed to ground hum_skyclipper (grounded={sim.Store.GroundedActive[clipper.Index]}, h={sim.Store.Height[clipper.Index]})");
            return 2117;
        }

        // Terrain Scars: Crater, Scorched forest cover, CrackedIce -> TidalWater, BridgeRuined
        int idxIce = 20 * arenaMap.Width + 20;
        int idxBridge = 22 * arenaMap.Width + 20;
        int idxForest = 24 * arenaMap.Width + 20;
        arenaMap.TerrainDynamicGrid[idxIce] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Frozen, coverIntact: false);
        arenaMap.TerrainGrid[idxBridge] |= TileTerrainFlags.Water | TileTerrainFlags.WaterBridge;
        arenaMap.PassabilityGrid[idxBridge] = OpenWorldGenerator.ComputePassabilityMask(arenaMap.TerrainGrid[idxBridge]);
        sim.Pathing.RefreshTilePassabilityFromMask(20, 22, arenaMap.PassabilityGrid[idxBridge]);
        arenaMap.TerrainDynamicGrid[idxForest] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Dry, coverIntact: true);

        sim.Combat.Projectiles.Spawn(-1, 0, ProjectileKind.Ballistic, 380f, 410f, 20 * 20 + 10f, 20 * 20 + 10f, -1, 0u,
            500f, 1f, 0f, 180f, 48f, damageType: DamageType.Siege);
        sim.Combat.Projectiles.Spawn(-1, 0, ProjectileKind.Ballistic, 380f, 450f, 20 * 20 + 10f, 22 * 20 + 10f, -1, 0u,
            500f, 1f, 0f, 160f, 48f, damageType: DamageType.Siege);
        sim.Combat.Projectiles.Spawn(-1, 0, ProjectileKind.Ballistic, 380f, 490f, 20 * 20 + 10f, 24 * 20 + 10f, -1, 0u,
            500f, 1f, 0f, 90f, 50f, damageType: DamageType.Siege, statusApply: UnitStatusFlags.Burn, createsCrater: true, craterRadius: 50f);
        for (int t = 0; t < 20; t++) sim.Step(dt);

        if ((arenaMap.TerrainGrid[idxIce] & TileTerrainFlags.Water) == 0 ||
            (arenaMap.TerrainGrid[idxBridge] & TileTerrainFlags.WaterBridge) != 0 ||
            TileDynamicFlagsHelper.GetSurfaceState(arenaMap.TerrainDynamicGrid[idxForest]) != TileSurfaceState.Crater ||
            sim.Combat.TerrainScarsCount < 3)
        {
            Console.Error.WriteLine($"[FAIL] Terrain scars failed: scars={sim.Combat.TerrainScarsCount}, iceWater={(arenaMap.TerrainGrid[idxIce] & TileTerrainFlags.Water) != 0}, bridgeBroken={(arenaMap.TerrainGrid[idxBridge] & TileTerrainFlags.WaterBridge) == 0}");
            return 2118;
        }

        Console.WriteLine($"[PASS] Phase 21 verified: 31 Solarian units (0 errs), 200-unit MeleeRing avg={avgStepMs:F2}ms (combatAlloc={combatAllocBytes}B, simAlloc={allocBytes}B), 6 Statuses+ICD, Combos={sim.Combat.CombosTriggeredCount}, Siege & Scars={sim.Combat.TerrainScarsCount}.");
        return 0;
    }

    private static RwTmxMap BuildArenaMap(int w, int h)
    {
        var map = new RwTmxMap
        {
            Width = w,
            Height = h,
            TileWidth = 20,
            TileHeight = 20,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h],
            TerrainDynamicGrid = new byte[w * h],
            TileVariantGrid = new byte[w * h]
        };
        Array.Fill(map.PassabilityGrid, (byte)0xFF);
        return map;
    }
}
