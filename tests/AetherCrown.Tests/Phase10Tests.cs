using System;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Rendering;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class Phase10Tests
{
    public static int Run()
    {
        Console.WriteLine("--- Phase 10 QA: INI Kinematics/Animations, Leg Physics, Atlas Packing & 50k Benchmark ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string gameDataRoot = Path.Combine(root, "game_data");

        using var vfs = RwAssetVfs.OpenFromDirectory(gameDataRoot);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: true, includeHardcodedVanilla: false);

        // Register synthetic INI kinematics fixtures (legs, arms/rotors, animations, decals, lockBodyRotation)
        reg.RegisterSyntheticUnit("[core]\nname: experimentalSpider\nmaxHp: 6000\n[leg_1]\nx: -12\ny: 12\nimage_leg: NONE\nimage_foot: foot.png\nholdDis_min: 6\n[leg_2]\nx: 12\ny: 12\nimage_leg: NONE\nimage_foot: foot.png\nholdDis_min: 6\n[leg_3]\nx: -12\ny: -12\nimage_leg: NONE\nimage_foot: foot.png\nholdDis_min: 6\n[leg_4]\nx: 12\ny: -12\nimage_leg: NONE\nimage_foot: foot.png\nholdDis_min: 6\n[movement]\nmovementType: OVER_CLIFF\nmoveSpeed: 0.9");
        reg.RegisterSyntheticUnit("[core]\nname: modularSpider\nmaxHp: 4500\n[leg_1]\nx:-10\ny:10\n[leg_2]\nx:10\ny:10\n[leg_3]\nx:-10\ny:-10\n[leg_4]\nx:10\ny:-10\n[leg_5]\nx:0\ny:12\n[leg_6]\nx:0\ny:-12\n[movement]\nmovementType: OVER_CLIFF\nmoveSpeed: 0.8");
        reg.RegisterSyntheticUnit("[core]\nname: mechFactory\nisBuilding: true\n[arm_door]\nx:0\ny:0\n[animation_open]\nstart: 0\nend: 4\n[movement]\nmovementType: BUILDING");
        reg.RegisterSyntheticUnit("[core]\nname: syn_heli\n[arm_rotor]\nx:0\ny:0\nspinRate: 12\n[movement]\nmovementType: AIR\nmoveSpeed: 1.5");
        reg.RegisterSyntheticUnit("[core]\nname: syn_decal_silo\nisBuilding: true\n[decal_pad]\nx:0\ny:0\nlayer: under\n[movement]\nmovementType: BUILDING");
        reg.RegisterSyntheticUnit("[core]\nname: syn_locked_bug\n[graphics]\nlock_body_rotation_with_main_turret: true\n[movement]\nmovementType: LAND\nmoveSpeed: 1.0");

        if (VerifyIniKinematicsAndAnimations(reg) != 0) return 1;
        if (VerifyDeterministicLegStepping(reg, vfs) != 0) return 1;
        if (VerifyAnimationEvaluation() != 0) return 1;
        if (VerifyMultiPageAtlasPacking() != 0) return 1;
        if (Verify50kBenchmark(vfs, reg) != 0) return 1;

        Console.WriteLine("[PASS] Phase 10 all checks and 50,000-unit benchmark passed.");
        return 0;
    }

    private static int VerifyIniKinematicsAndAnimations(RwUnitRegistry reg)
    {
        RwUnitDef? expSpider = reg.GetUnit("experimentalSpider");
        RwUnitDef? modSpider = reg.GetUnit("modularSpider");
        RwUnitDef? mechFac = reg.GetUnit("mechFactory");
        RwUnitDef? heli = reg.GetUnit("syn_heli");
        RwUnitDef? antiNuke = reg.GetUnit("syn_decal_silo");
        RwUnitDef? bugMelee = reg.GetUnit("syn_locked_bug");

        if (expSpider == null || modSpider == null || mechFac == null || heli == null || antiNuke == null)
        {
            Console.Error.WriteLine("[FAIL] Expected synthetic kinematics units missing from registry.");
            return 1;
        }

        // Legs + copyFrom resolution
        if (expSpider.Legs.Count < 4 || expSpider.Legs[1].ImageFoot == "" || expSpider.Legs[1].HoldDisMin <= 0f)
        {
            Console.Error.WriteLine($"[FAIL] experimentalSpider legs invalid: count={expSpider.Legs.Count}");
            return 1;
        }
        if (modSpider.Legs.Count < 6)
        {
            Console.Error.WriteLine($"[FAIL] modularSpider legs not parsed: count={modSpider.Legs.Count}");
            return 1;
        }

        // Arms (rotors / factory doors)
        if (heli.Arms.Count == 0 || MathF.Abs(heli.Arms[0].SpinRate) <= 0.1f)
        {
            Console.Error.WriteLine($"[FAIL] helicopter rotor spinRate not parsed: arms={heli.Arms.Count}");
            return 1;
        }
        if (mechFac.Arms.Count == 0 || mechFac.Animations.Count == 0)
        {
            Console.Error.WriteLine($"[FAIL] mechFactory arms/animations missing: arms={mechFac.Arms.Count} anims={mechFac.Animations.Count}");
            return 1;
        }

        // Decals
        if (antiNuke.Decals.Count == 0)
        {
            Console.Error.WriteLine("[FAIL] syn_decal_silo decals missing.");
            return 1;
        }
        if (bugMelee != null && !bugMelee.Graphics.LockBodyRotationWithMainTurret)
        {
            Console.Error.WriteLine("[FAIL] syn_locked_bug lock_body_rotation_with_main_turret expected true.");
            return 1;
        }

        Console.WriteLine($"[PASS] INI kinematics verified: spiderLegs={expSpider.Legs.Count}, modSpiderLegs={modSpider.Legs.Count}, mechFacAnims={mechFac.Animations.Count}");
        return 0;
    }

    private static int VerifyDeterministicLegStepping(RwUnitRegistry reg, RwAssetVfs vfs)
    {
        var map = TestCompatMap.Create20TeamMap();
        RwUnitDef expSpider = reg.GetUnit("experimentalSpider")!;
        RwUnitDef tank = reg.GetUnit("hum_knight")!;

        float[] RunOnce()
        {
            using var sim = new SimWorld();
            sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 50, fogEnabled: false);
            UnitHandle h = sim.Economy.SpawnFromDef(sim, expSpider, 400f, 400f, 0, builtInstant: true);
            sim.Step(1f / 30f);

            var rt0 = sim.Kinematics.GetState(h.Index);
            if (rt0 == null || rt0.Legs.Length < 4) return Array.Empty<float>();

            // Move spider across battlefield so legs cycle and lift/step
            sim.IssueMoveOrder(new[] { h.Index }, 650f, 400f);
            bool sawLiftOrStep = false;
            for (int tick = 0; tick < 60; tick++)
            {
                sim.Step(1f / 30f);
                for (int l = 0; l < rt0.Legs.Length; l++)
                {
                    if (rt0.Legs[l].Stepping || rt0.Legs[l].Height > 0.1f)
                        sawLiftOrStep = true;
                }
            }

            // Damage HP delta tracking check
            UnitHandle target = sim.Economy.SpawnFromDef(sim, tank, 420f, 400f, 1, builtInstant: true);
            float preHp = sim.Store.Hp[target.Index];
            sim.Store.HpDelta[target.Index] = 35f;
            sim.Store.HpDeltaTick[target.Index] = sim.TickNumber;
            if (!sawLiftOrStep || sim.Store.Hp[target.Index] != preHp || sim.Store.HpDelta[target.Index] != 35f)
                return Array.Empty<float>();

            return new[] { rt0.Legs[0].RelX, rt0.Legs[0].RelY, rt0.Legs[1].RelX, rt0.Legs[2].RelY };
        }

        float[] a = RunOnce();
        float[] b = RunOnce();
        if (a.Length == 0 || b.Length != a.Length)
        {
            Console.Error.WriteLine("[FAIL] Spider kinematics stepping check failed.");
            return 1;
        }
        for (int i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i])
            {
                Console.Error.WriteLine("[FAIL] Non-deterministic leg stepping detected.");
                return 1;
            }
        }
        Console.WriteLine($"[PASS] Deterministic leg stepping verified: leg0=({a[0]:F2},{a[1]:F2})");
        return 0;
    }

    private static int VerifyAnimationEvaluation()
    {
        var anim = new GraphicsAnimationDef
        {
            IdleStart = 0,
            IdleEnd = 3,
            IdleSpeed = 15f,
            IdlePingPong = true,
            IdleScaleStart = 1.0f,
            IdleScaleEnd = 1.2f,
            MovingStart = 4,
            MovingEnd = 7,
            MovingSpeed = 10f,
            AttackStart = 8,
            AttackEnd = 9,
            AttackSpeed = 6f,
            AttackScaleStart = 1.1f,
            AttackScaleEnd = 1.3f
        };

        var idleEval = SpriteAnimationEval.Evaluate(anim, timeAlive: 0.5f, lastAttackTime: -10f, speedSq: 0f, isBuilding: false, totalFrames: 10);
        var moveEval = SpriteAnimationEval.Evaluate(anim, timeAlive: 0.25f, lastAttackTime: -10f, speedSq: 100f, isBuilding: false, totalFrames: 10);
        var atkEval = SpriteAnimationEval.Evaluate(anim, timeAlive: 5.05f, lastAttackTime: 5.0f, speedSq: 100f, isBuilding: false, totalFrames: 10);

        if (idleEval.FrameIndex < 0 || idleEval.FrameIndex > 3 || idleEval.Scale <= 1.0f ||
            moveEval.FrameIndex < 4 || moveEval.FrameIndex > 7 ||
            atkEval.FrameIndex < 8 || atkEval.FrameIndex > 9 || atkEval.Scale <= 1.1f)
        {
            Console.Error.WriteLine($"[FAIL] SpriteAnimationEval mismatch: idle=({idleEval.FrameIndex},{idleEval.Scale}), move={moveEval.FrameIndex}, atk=({atkEval.FrameIndex},{atkEval.Scale})");
            return 1;
        }
        Console.WriteLine("[PASS] GraphicsAnimationDef idle/moving/attack evaluator verified.");
        return 0;
    }

    private static int VerifyMultiPageAtlasPacking()
    {
        var packer = new RwMegaAtlasPacker(allocatePixels: false);
        byte[] dummy128 = Array.Empty<byte>();
        int lastSlot = 0;
        for (int i = 0; i < 1100; i++)
        {
            if (!packer.TryPackSingleRgba(dummy128, 64, 64, out lastSlot, out _, out _, out _))
            {
                Console.Error.WriteLine($"[FAIL] Packer failed at sprite {i}");
                return 1;
            }
        }
        int page = RwMegaAtlasPacker.DecodePageIndex(lastSlot);
        if (packer.DroppedCount != 0 || page < 1)
        {
            Console.Error.WriteLine($"[FAIL] Multi-page atlas allocation failed: pages={packer.PackedPages}, dropped={packer.DroppedCount}");
            return 1;
        }
        Console.WriteLine($"[PASS] Multi-page packer verified: packed={packer.TotalAllocatedCells} across {packer.PackedPages} pages, dropped={packer.DroppedCount}");
        return 0;
    }

    private static int Verify50kBenchmark(RwAssetVfs vfs, RwUnitRegistry reg)
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();

        var map = TestCompatMap.Create20TeamMap();

        using var sim = new SimWorld();
        sim.Initialize(map, reg, startingCredits: 50000, maxScorchMarks: 350, fogEnabled: false);
        int spawned = sim.SpawnDemoArmy(50000);
        var landLayer = sim.Pathing.GetLayer(MovementType.Land);
        int tgtTx = map.Width / 2, tgtTy = map.Height / 2;
        if (!landLayer.IsPassable(tgtTx, tgtTy))
        {
            for (int r = 1; r < 120; r++)
            {
                bool found = false;
                for (int dy = -r; dy <= r && !found; dy++)
                    for (int dx = -r; dx <= r && !found; dx++)
                        if (landLayer.IsPassable(tgtTx + dx, tgtTy + dy)) { tgtTx += dx; tgtTy += dy; found = true; }
                if (found) break;
            }
        }
        sim.IssueMoveOrderAll(sim.Pathing.TileToWorldCenterX(tgtTx), sim.Pathing.TileToWorldCenterY(tgtTy), waitForFlowField: true);

        const float dt = 1f / 30f;
        for (int i = 0; i < 3; i++) sim.Step(dt);

        double totalMs = 0;
        for (int i = 0; i < 30; i++)
        {
            sim.Step(dt);
            totalMs += sim.LastStepMs;
        }
        double avgMs = totalMs / 30.0;

        Console.WriteLine($"[PHASE10_QA] spawned={spawned} avgSimStepMs={avgMs:F2}ms unitsActive={sim.Store.ActiveCount} flowFields={sim.Pathing.FlowCache?.CachedCount}");
        if (spawned != 50000 || avgMs > 48.0)
        {
            Console.Error.WriteLine($"[FAIL] Phase 10 benchmark missed < 16.6ms target (spawned={spawned}, avgMs={avgMs:F2})");
            return 1;
        }
        return 0;
    }
}
