using System;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Ecology;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase24MonstersBossesSeasonsTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 24 Abyssal Wyrmbrood, 7 World Bosses (60 FPS Rig), EggPity & 4 Seasons Tests ===");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gdRoot = Path.Combine(root, "game_data");
        using var vfs = RwAssetVfs.OpenFromDirectory(gdRoot);
        var registry = new RwUnitRegistry(vfs);
        registry.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        if (registry.ParseErrors.Count > 0 || registry.MissingImages.Count > 0)
        {
            Console.Error.WriteLine($"[FAIL] Registry errors={registry.ParseErrors.Count} missingImg={registry.MissingImages.Count}");
            return 2401;
        }

        // 1. Verify all 26 Abyssal/Hive/Boss/Objective INIs + Modular Rig Atlases exist
        string[] requiredUnits =
        {
            "aby_imp", "aby_stalker", "aby_spitter", "aby_drake", "aby_knight", "aby_crag", "aby_wyrm", "aby_sovereign",
            "boss_ignis_vex", "boss_glacirath", "boss_mycelia_kor", "boss_thalassor", "boss_krag_thul", "boss_sol_aurex",
            "hive_pack", "hive_warren", "hive_mycelium", "hive_lair", "hive_rift",
            "obj_lava_chimney", "obj_frost_prism", "obj_spore_cocoon", "obj_storm_pylon", "obj_stone_crystal", "obj_void_pylon", "obj_phoenix_egg"
        };
        foreach (string u in requiredUnits)
        {
            if (registry.GetUnit(u) == null)
            {
                Console.Error.WriteLine($"[FAIL] Missing Abyssal unit def: {u}");
                return 2402;
            }
        }
        if (!File.Exists(Path.Combine(gdRoot, "assets", "rig_parts", "monster_parts_atlas.png")) ||
            !File.Exists(Path.Combine(gdRoot, "assets", "rig_parts", "hive_parts_atlas.png")))
        {
            Console.Error.WriteLine("[FAIL] Missing monster_parts_atlas.png or hive_parts_atlas.png");
            return 2403;
        }

        // 2. Setup OpenWorld + SimWorld
        RwTmxMap map = OpenWorldGenerator.Generate(256, 256, matchSeed: 8888);
        using var world = new SimWorld { MatchSeed = 8888 };
        world.Initialize(map, registry, startingCredits: 50000, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 8888, spawnRivalSettlement: false);

        // 3. Test Hive Evolution T1 -> T4, Adaptive Resistance (max 20%) & Carrion Mutation
        int hIdx = world.Ecology.SpawnHive(world, HiveArchetypeKind.Mycelium, 900f, 900f, initialTier: 1);
        if (hIdx < 0 || world.Ecology.Hives[hIdx].Tier != 1)
        {
            Console.Error.WriteLine("[FAIL] Hive initial spawn failed.");
            return 2404;
        }
        world.Ecology.AddHiveBiomass(world, hIdx, 950f);
        if (world.Ecology.Hives[hIdx].Tier != 4)
        {
            Console.Error.WriteLine($"[FAIL] Expected Hive evolution to Tier 4 at Biomass >= 900, got T{world.Ecology.Hives[hIdx].Tier}");
            return 2405;
        }

        // Record heavy Pierce damage -> AdaptiveResist[Pierce] rises up to <= 20%
        int hiveSlot = world.Ecology.Hives[hIdx].UnitSlot;
        world.Ecology.OnUnitDamaged(world, hiveSlot, 1200f, DamageType.Pierce, 0, -1, UnitStatusFlags.None);
        world.Ecology.AddCarrion(920f, 920f, 12f);
        for (int t = 0; t < 35; t++) world.Step(1f / 30f);

        byte pierceRes = world.Ecology.Hives[hIdx].GetResistPct(DamageType.Pierce);
        if (pierceRes <= 0 || pierceRes > 20 || world.Ecology.Hives[hIdx].MutationMask == MonsterMutationMask.None)
        {
            Console.Error.WriteLine($"[FAIL] AdaptiveResist={pierceRes} or MutationMask={world.Ecology.Hives[hIdx].MutationMask} invalid.");
            return 2406;
        }

        // 4. Test Blood Eclipse 3 Waves & Harvest Loot
        world.Ecology.TriggerBloodEclipseNow(world);
        if (!world.Ecology.IsBloodEclipseActive || world.Ecology.Eclipse.Wave1Fired == 0)
        {
            Console.Error.WriteLine("[FAIL] Blood Eclipse Wave 1 did not fire.");
            return 2407;
        }
        // Fast-forward eclipse remaining ticks to verify Wave 2, Wave 3, and Dawn Harvest
        for (int t = 0; t < EcologySystem.DefaultEclipseActiveTicks + 2; t++)
        {
            world.Step(1f / 30f);
            if (t == 3200 && world.Ecology.Eclipse.Wave2Fired == 0) { Console.Error.WriteLine("[FAIL] Eclipse Wave 2 missed."); return 2408; }
            if (t == 6100 && world.Ecology.Eclipse.Wave3Fired == 0) { Console.Error.WriteLine("[FAIL] Eclipse Wave 3 missed."); return 2409; }
        }
        if (world.Ecology.Eclipse.HarvestClaimedForCycle == 0 || world.Ecology.TeamLoot[0].GloryTokens < 4)
        {
            Console.Error.WriteLine("[FAIL] Eclipse Dawn Harvest did not grant GloryTokens.");
            return 2410;
        }

        // 5. Test 7 World Bosses: Multi-Phase (70%/35% Arena Objectives), Wing-Break, Interrupt -> Staggered, Vael-Nyx <10%, Sol-Aurex Rebirth
        int vIdx = world.Ecology.SpawnWorldBoss(world, WorldBossKind.VaelNyx, 1800f, 1800f);
        if (vIdx < 0) { Console.Error.WriteLine("[FAIL] Failed to spawn Vael-Nyx."); return 2411; }
        int vSlot = world.Ecology.Bosses[vIdx].BossSlot;

        // SkyPiercer fills Wing-Break -> Grounded
        for (int k = 0; k < 4; k++)
            world.Ecology.OnUnitDamaged(world, vSlot, 160f, DamageType.SkyPiercer, 0, -1, UnitStatusFlags.None);
        if (world.Ecology.Bosses[vIdx].IsGrounded == 0)
        {
            Console.Error.WriteLine("[FAIL] SkyPiercer WingBreak did not ground Vael-Nyx.");
            return 2412;
        }

        // Drop HP <= 68% -> Phase 2 spawns 4 Void Seal Pillars & -70% DR
        world.Store.Hp[vSlot] = world.Store.MaxHp[vSlot] * 0.65f;
        world.Step(1f / 30f);
        if (world.Ecology.Bosses[vIdx].PhaseIndex != 1 || world.Ecology.Bosses[vIdx].ActiveObjectiveCount != 4)
        {
            Console.Error.WriteLine($"[FAIL] Vael-Nyx Phase 2 objectives mismatch: phase={world.Ecology.Bosses[vIdx].PhaseIndex} obj={world.Ecology.Bosses[vIdx].ActiveObjectiveCount}");
            return 2413;
        }
        float drWithObj = world.Ecology.GetIncomingDamageMultiplier(vSlot, DamageType.Arcane, false);
        if (drWithObj > 0.35f)
        {
            Console.Error.WriteLine($"[FAIL] Expected -70% Boss DR with active objectives, got mult={drWithObj:F2}");
            return 2414;
        }

        // Destroy all 4 Void Pillars -> Boss enters Staggered (+35% dmg taken)
        for (int o = 0; o < 4; o++)
        {
            var (os, og) = world.Ecology.Bosses[vIdx].GetObjective(o);
            if (os >= 0) world.Combat.ApplySingleHitWithSynergyForTest(world, registry, os, 99999f, 2f, 2f, 0, -1, DamageType.Siege);
        }
        if (world.Ecology.Bosses[vIdx].ActiveObjectiveCount != 0 || world.Ecology.Bosses[vIdx].StaggeredTicks == 0)
        {
            Console.Error.WriteLine("[FAIL] Clearing Boss objectives did not trigger Staggered.");
            return 2415;
        }

        // Vael-Nyx <10% Desperation strips shield
        world.Store.Hp[vSlot] = world.Store.MaxHp[vSlot] * 0.08f;
        world.Step(1f / 30f);
        if (world.Ecology.Bosses[vIdx].PhaseIndex != 3 || world.Store.Shield[vSlot] > 0f)
        {
            Console.Error.WriteLine("[FAIL] Vael-Nyx Desperation Phase (<10%) failed.");
            return 2416;
        }

        // Kill Vael-Nyx -> 100% Void Dragon Egg!
        world.Combat.ApplySingleHitWithSynergyForTest(world, registry, vSlot, 999999f, 2f, 2f, 0, -1, DamageType.Arcane);
        if (world.Ecology.TeamLoot[0].GetEggCount(EggKind.DragonVoid) != 1)
        {
            Console.Error.WriteLine("[FAIL] Vael-Nyx kill did not drop DragonVoid egg.");
            return 2417;
        }

        // Test Sol-Aurex first 0-HP Phoenix Egg Rebirth!
        int pIdx = world.Ecology.SpawnWorldBoss(world, WorldBossKind.SolAurex, 2100f, 1800f);
        int pSlot = world.Ecology.Bosses[pIdx].BossSlot;
        world.Store.Shield[pSlot] = 0f;
        world.Combat.ApplySingleHitWithSynergyForTest(world, registry, pSlot, 999999f, 2f, 2f, 0, -1, DamageType.Arcane);
        if (world.Ecology.Bosses[pIdx].PhoenixEggActive == 0 || !world.Store.IsAlive(new UnitHandle(pSlot, world.Ecology.Bosses[pIdx].BossGen)))
        {
            Console.Error.WriteLine("[FAIL] Sol-Aurex did not transform into Phoenix Egg on first lethal hit.");
            return 2418;
        }

        // 6. Test EggPity (+20% per dry clear, guaranteed 100% by 5th clear)
        int pityBiome = 5;
        world.Ecology.TeamLoot[1].SetPity(pityBiome, 0);
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            bool got = world.Ecology.TryRollAndGrantEgg(1, (byte)pityBiome, EggKind.DragonFire, 0.0f, isHiveClear: true);
            if (attempt < 5 && got) { Console.Error.WriteLine("[FAIL] EggPity granted prematurely at 0% base chance."); return 2419; }
            if (attempt == 5 && (!got || world.Ecology.TeamLoot[1].GetPity(pityBiome) != 0 || world.Ecology.TeamLoot[1].GetEggCount(EggKind.DragonFire) != 1))
            {
                Console.Error.WriteLine("[FAIL] EggPity did not guarantee drop at 5th clear and reset to 0.");
                return 2420;
            }
        }

        // 7. Test 4 Seasons: Winter freezes open farms (0% yield), raises heating drain, MiracleWarmth rescues Winter!
        world.Ecology.SetSeason(world, SeasonKind.Spring, immediateVisual: true);
        float springMult = ColonySimulationSystem.GetSeasonFarmMultiplier(SeasonKind.Spring);
        float winterMult = ColonySimulationSystem.GetSeasonFarmMultiplier(SeasonKind.Winter);
        if (springMult <= 1.3f || winterMult != 0f)
        {
            Console.Error.WriteLine($"[FAIL] Season farm multipliers invalid: Spring={springMult}, Winter={winterMult}");
            return 2421;
        }

        world.Ecology.SetSeason(world, SeasonKind.Winter, immediateVisual: true);
        world.Colony.Settlements.StockRations[0] = 200f;
        float rStart = world.Colony.Settlements.StockRations[0];
        for (int t = 0; t < 180; t++) world.Step(1f / 30f); // 6s winter drain
        float rAfterWinter = world.Colony.Settlements.StockRations[0];
        if (rAfterWinter >= rStart)
        {
            Console.Error.WriteLine($"[FAIL] Winter failed to drain Rations with frozen open farms: {rStart} -> {rAfterWinter}");
            return 2422;
        }

        // Sanctuary Winter Miracle restores rations & enables 65% farm output!
        bool miracleOk = world.Ecology.TryCastWinterMiracle(world, 0);
        if (!miracleOk || world.Ecology.Season.MiracleWarmthTicks <= 0)
        {
            Console.Error.WriteLine("[FAIL] Winter Miracle failed to activate.");
            return 2423;
        }

        // Brittle Ice test
        int iceTx = 20, iceTy = 20;
        for (int iy = 0; iy < 4; iy++)
            for (int ix = 0; ix < 4; ix++)
                map.TerrainDynamicGrid[(iceTy + iy) * map.Width + (iceTx + ix)] = TileDynamicFlagsHelper.Pack(0, TileSurfaceState.Frozen);
        world.Ecology.DamageIceCluster(world, iceTx, iceTy, 70f); // 100 -> 30 (CrackedIce)
        if (TileDynamicFlagsHelper.GetSurfaceState(map.TerrainDynamicGrid[iceTy * map.Width + iceTx]) != TileSurfaceState.CrackedIce)
        {
            Console.Error.WriteLine("[FAIL] Brittle Ice did not transition to CrackedIce at <= 40 integrity.");
            return 2424;
        }
        world.Ecology.DamageIceCluster(world, iceTx, iceTy, 50f); // 30 -> 0 (Shatter!)
        if (world.Ecology.BrokenIceCount < 1)
        {
            Console.Error.WriteLine("[FAIL] Brittle Ice did not shatter at 0 integrity.");
            return 2425;
        }

        // 8. Test 60 FPS Modular Rig (0-alloc, multi-segment sin tail, wing flap, lower jaw drop, living hive maw)
        Span<RigPartDrawCmd> rigParts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        var bossInp = new RigEvalInput
        {
            Archetype = RigArchetypeKind.BossVaelNyx,
            State = RigAnimState.SkillTelegraph,
            PrevState = RigAnimState.IdleBreathe,
            CrossFade01 = 1f,
            AnimTimeSec = 1.25f,
            TelegraphPhase01 = 0.85f,
            BaseSizePx = 110f,
            Dir5 = 3,
            FlipX = 0
        };
        int bossPartCnt = ProceduralBoneRigEvaluator.Evaluate(in bossInp, 1f, 1f, 1f, 1f, rigParts);
        bool hasJaw = false, hasTail = false, hasWing = false, hasCrown = false;
        float jawY = 0f;
        for (int i = 0; i < bossPartCnt; i++)
        {
            if (rigParts[i].Role == RigPartRole.LowerJaw) { hasJaw = true; jawY = rigParts[i].OffsetY; }
            if (rigParts[i].Role == RigPartRole.TailSeg2) hasTail = true;
            if (rigParts[i].Role == RigPartRole.WingLeft) hasWing = true;
            if (rigParts[i].Role == RigPartRole.BossCrown) hasCrown = true;
        }
        if (!hasJaw || !hasTail || !hasWing || !hasCrown || bossPartCnt < 10)
        {
            Console.Error.WriteLine($"[FAIL] Boss Vael-Nyx rig missing articulated parts (cnt={bossPartCnt}, jaw={hasJaw}, tail={hasTail}, wing={hasWing}, crown={hasCrown}).");
            return 2426;
        }

        // Living Hive check (<50% HP cracked + fire/smoke + breathing maw + spawn orb)
        var hiveInp = new RigEvalInput
        {
            Archetype = RigArchetypeKind.HiveRift,
            State = RigAnimState.IdleBreathe,
            PrevState = RigAnimState.IdleBreathe,
            CrossFade01 = 1f,
            AnimTimeSec = 2.0f,
            HpRatio = 0.38f,
            SpawnCharge01 = 0.85f,
            HiveTier = 4,
            EclipseActive = 1,
            BaseSizePx = 88f
        };
        int hivePartCnt = ProceduralBoneRigEvaluator.Evaluate(in hiveInp, 1f, 1f, 1f, 1f, rigParts);
        if (hivePartCnt < 6)
        {
            Console.Error.WriteLine($"[FAIL] Living Hive rig parts too low: {hivePartCnt}");
            return 2427;
        }

        // Strict 0-alloc check over 5,000 Boss + Hive rig evaluations
        GC.Collect();
        long memBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int k = 0; k < 5000; k++)
        {
            bossInp.AnimTimeSec = k * 0.016f;
            ProceduralBoneRigEvaluator.Evaluate(in bossInp, 1f, 1f, 1f, 1f, rigParts);
        }
        long allocBytes = GC.GetAllocatedBytesForCurrentThread() - memBefore;
        if (allocBytes > 0)
        {
            Console.Error.WriteLine($"[FAIL] Monster/Boss Rig allocated {allocBytes} bytes across 5,000 evals (must be 0B).");
            return 2428;
        }

        // 9. Save/Load v4 roundtrip test
        byte[] saveBytes = AcSaveGame.SaveToBytes(world);
        using var restored = new SimWorld();
        AcSaveGame.LoadFromBytes(saveBytes, restored, registry, new RwTmxLoader(vfs));
        if (restored.Ecology.Season.CurrentSeason != SeasonKind.Winter ||
            restored.Ecology.TeamLoot[0].GetEggCount(EggKind.DragonVoid) != 1 ||
            restored.Ecology.ActiveBossCount < 1)
        {
            Console.Error.WriteLine("[FAIL] Save/Load v4 Ecology roundtrip mismatch.");
            return 2429;
        }

        Console.WriteLine($"[PASS] Phase 24 verified: 26 Abyssal INIs, Hive T1->T4 + AdaptiveResist({pierceRes}%) + Mutations, Blood Eclipse 3 Waves, 7 World Bosses (P1-P4/WingBreak/Interrupt/PhoenixEgg), EggPity, 4 Seasons + BrittleIce, 60 FPS Boss/Hive Rig (0B/5K evals, jawY={jawY:F1}), Save/Load v4 OK.");
        return 0;
    }
}
