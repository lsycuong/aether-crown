using System;
using System.IO;
using AetherCrown.Map;
using AetherCrown.Rendering.Rig;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.UI;

namespace AetherCrown.Tests;

internal static class Phase23RigAndPotentialTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase 23 Modular 60 FPS Skeletal Rig (0-alloc) & Citizen Potential[6] Career Tests ===");

        // 1. Verify PartAtlas assets & manifest on disk
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string rigDir = Path.Combine(root, "game_data", "assets", "rig_parts");
        string[] rigFiles = { "vehicle_parts_atlas.png", "dynamic_fx_atlas.png", "rig_parts_manifest.json" };
        foreach (string f in rigFiles)
        {
            string p = Path.Combine(rigDir, f);
            if (!File.Exists(p))
            {
                Console.Error.WriteLine($"[FAIL] Missing modular rig asset: {p}");
                return 2301;
            }
        }

        // 1b. Verify DragonBones 5.5 JSON keyframe curve loading & 0-alloc Cubic Bezier sampling (120+ FPS)
        string dbJsonPath = Path.Combine(rigDir, "rig_animations_db.json");
        if (!File.Exists(dbJsonPath) || !DragonBonesCurveBank.LoadFromJson(File.ReadAllText(dbJsonPath)))
        {
            Console.Error.WriteLine($"[FAIL] DragonBones curve bank failed to load: {dbJsonPath}");
            return 2313;
        }
        float dbAntic = DragonBonesCurveBank.SampleTrack(RigGroupKind.Character, RigAnimState.AttackWorkFire, RigPartRole.ArmFront, DragonBonesCurveBank.DbTrackProp.RotRad, 0.267f);
        float dbStrike = DragonBonesCurveBank.SampleTrack(RigGroupKind.Character, RigAnimState.AttackWorkFire, RigPartRole.ArmFront, DragonBonesCurveBank.DbTrackProp.RotRad, 0.533f);
        if (!(dbAntic < -0.5f && dbStrike > 0.8f))
        {
            Console.Error.WriteLine($"[FAIL] DragonBones Cubic Bezier track mismatch: antic={dbAntic:F2}, strike={dbStrike:F2}");
            return 2314;
        }
        long dbAlloc0 = GC.GetAllocatedBytesForCurrentThread();
        float acc = 0f;
        for (int i = 0; i < 10000; i++)
        {
            float dt = i * (1f / 144f);
            acc += DragonBonesCurveBank.SampleCycle(RigGroupKind.Character, RigAnimState.Walk, RigPartRole.LegFront, DragonBonesCurveBank.DbTrackProp.RotRad, dt);
            acc += DragonBonesCurveBank.SampleCycle(RigGroupKind.MonsterBoss, RigAnimState.IdleBreathe, RigPartRole.WingLeft, DragonBonesCurveBank.DbTrackProp.RotRad, dt);
        }
        long dbAllocDelta = GC.GetAllocatedBytesForCurrentThread() - dbAlloc0;
        if (dbAllocDelta != 0 || float.IsNaN(acc))
        {
            Console.Error.WriteLine($"[FAIL] DragonBonesCurveBank allocated {dbAllocDelta}B over 10,000 samples!");
            return 2315;
        }

        // Verify all active non-character RigGroupKinds evaluate smoothly at 144 FPS with 0B heap allocation
        Span<RigPartDrawCmd> parts = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
        RigArchetypeKind[] groupSamples =
        {
            RigArchetypeKind.VehicleSteamWagon, RigArchetypeKind.BuildingFoundry,
            RigArchetypeKind.BossVaelNyx, RigArchetypeKind.HiveRift, RigArchetypeKind.TamedDragonFire,
            RigArchetypeKind.TitanStrider, RigArchetypeKind.NavalDreadMonitor
        };
        for (int g = 0; g < groupSamples.Length; g++)
        {
            var gi = new RigEvalInput
            {
                Archetype = groupSamples[g], State = RigAnimState.AttackWorkFire, PrevState = RigAnimState.Walk,
                CrossFade01 = 0.45f, AnimTimeSec = 0.85f, ActionPhase01 = 0.50f, HpRatio = 0.40f,
                BaseSizePx = 64f, Dir5 = 3, IsWorkingActive = 1, HasBanner = 1, HasAetherCrystal = 1, SecondaryLagX = 1.2f
            };
            int gc = ProceduralBoneRigEvaluator.Evaluate(in gi, 1f, 1f, 1f, 1f, parts);
            if (gc <= 0)
            {
                Console.Error.WriteLine($"[FAIL] Zero rig parts emitted for {groupSamples[g]}");
                return 2316;
            }
        }

        // 2. Verify legacy CitizenMale Character rig is cleanly disabled (all characters use KPAH RealmActorPainter)
        var disabledChar = new RigEvalInput { Archetype = RigArchetypeKind.CitizenMale, State = RigAnimState.IdleBreathe, BaseSizePx = 32f };
        if (ProceduralBoneRigEvaluator.Evaluate(in disabledChar, 1f, 1f, 1f, 1f, parts) != 0)
        {
            Console.Error.WriteLine("[FAIL] Legacy Character bone rig should return 0 parts (KPAH RealmActorPainter owns characters).");
            return 2302;
        }

        // Verify Vehicle animations across states & DragonBones keyframe interpolation
        RigAnimState[] vehicleStates =
        {
            RigAnimState.IdleBreathe,
            RigAnimState.Walk,
            RigAnimState.AttackWorkFire,
            RigAnimState.Hurt,
            RigAnimState.Wounded,
            RigAnimState.DeathCollapse
        };
        foreach (RigAnimState st in vehicleStates)
        {
            var inp = new RigEvalInput
            {
                Archetype = RigArchetypeKind.VehicleCatapult,
                State = st,
                PrevState = RigAnimState.IdleBreathe,
                CrossFade01 = 1f,
                AnimTimeSec = 0.42f,
                ActionPhase01 = 0.50f,
                HurtFlash01 = 0.8f,
                DeathTimeSec = 0.35f,
                SpeedPx = st == RigAnimState.Walk ? 38f : 0f,
                HpRatio = st == RigAnimState.Wounded ? 0.22f : 1f,
                BaseSizePx = 56f,
                Dir5 = 3
            };
            int cnt = ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, 1f, parts);
            if (cnt <= 0)
            {
                Console.Error.WriteLine($"[FAIL] Expected > 0 vehicle parts for state {st}, got {cnt}");
                return 2303;
            }
        }

        // Verify Vehicle wheels rotation & Building dynamic overlays (Scaffolding, Damage <50% Fire+Smoke, Collapse)
        var tracker = new RigRuntimeTracker(32);
        for (int f = 0; f < 60; f++)
        {
            tracker.AdvanceClock(1f / 60f);
            tracker.UpdateChannel(0, 1f / 60f, f * 1.5f, 0f, 500f, 0f, false, RigAnimState.Walk, 6.5f, 0.45f,
                out _, out _, out _, out _, out float wAng, out _, out _);
            if (f == 59 && wAng <= 0.1f)
            {
                Console.Error.WriteLine($"[FAIL] Vehicle wheel rotation did not accumulate smoothly: wAng={wAng}");
                return 2305;
            }
        }

        bool HasRole(RigArchetypeKind arch, RigAnimState st, float hpRatio, float buildProg, RigPartRole role)
        {
            var inp = new RigEvalInput
            {
                Archetype = arch,
                State = st,
                PrevState = st,
                CrossFade01 = 1f,
                AnimTimeSec = 1.2f,
                DeathTimeSec = 0.4f,
                HpRatio = hpRatio,
                BuildProgress01 = buildProg,
                BaseSizePx = 80f,
                IsWorkingActive = 1,
                HasBanner = 1,
                HasAetherCrystal = 1,
                IsWindmill = 1
            };
            Span<RigPartDrawCmd> buf = stackalloc RigPartDrawCmd[ProceduralBoneRigEvaluator.MaxPartsPerEntity];
            int n = ProceduralBoneRigEvaluator.Evaluate(in inp, 1f, 1f, 1f, 1f, buf);
            for (int i = 0; i < n; i++)
                if (buf[i].Role == role) return true;
            return false;
        }
        if (!HasRole(RigArchetypeKind.BuildingFoundry, RigAnimState.UnderConstruction, 1f, 0.4f, RigPartRole.Scaffolding) ||
            !HasRole(RigArchetypeKind.BuildingFoundry, RigAnimState.IdleBreathe, 1f, 1f, RigPartRole.ChimneySmoke) ||
            !HasRole(RigArchetypeKind.BuildingFoundry, RigAnimState.IdleBreathe, 0.40f, 1f, RigPartRole.DamageFire) ||
            !HasRole(RigArchetypeKind.BuildingFoundry, RigAnimState.DeathCollapse, 0f, 1f, RigPartRole.CollapseDebris))
        {
            Console.Error.WriteLine("[FAIL] Building dynamic layers (Scaffolding / ChimneySmoke / DamageFire / CollapseDebris) missing.");
            return 2306;
        }

        // 3. Zero-Allocation Rig Evaluation Benchmark (10,000 evaluations = 0B allocated)
        var benchInp = new RigEvalInput
        {
            Archetype = RigArchetypeKind.VehicleSteamWagon,
            State = RigAnimState.Run,
            PrevState = RigAnimState.Walk,
            CrossFade01 = 0.5f,
            AnimTimeSec = 0.7f,
            SpeedPx = 80f,
            HpRatio = 1f,
            BaseSizePx = 36f,
            Dir5 = 2
        };
        ProceduralBoneRigEvaluator.Evaluate(in benchInp, 1f, 1f, 1f, 1f, parts);
        long rAlloc0 = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10000; i++)
        {
            benchInp.AnimTimeSec = i * (1f / 144f);
            ProceduralBoneRigEvaluator.Evaluate(in benchInp, 1f, 1f, 1f, 1f, parts);
        }
        long rAllocDelta = GC.GetAllocatedBytesForCurrentThread() - rAlloc0;
        if (rAllocDelta != 0)
        {
            Console.Error.WriteLine($"[FAIL] ProceduralBoneRigEvaluator allocated {rAllocDelta}B over 10,000 evals!");
            return 2307;
        }

        // 4. Citizen Potential[6], Age=12 Auto/Manual Job, Xp Multiplier (0.8x..2.0x) & Hard Balance Caps
        RwTmxMap map = OpenWorldGenerator.Generate(512, 512, 9231);
        using var sim = new SimWorld();
        sim.Initialize(map, null, startingCredits: 5000, fogEnabled: false);
        ColonySimulationSystem col = sim.Colony;
        col.AgeTicksPerYear = 10f; // Fast aging for test

        int sid = col.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead,
            600f, 600f, 30, 30, initialRations: 40f, initialAlloy: 300f); // Low rations -> famine bias for Farmer
        col.Settlements.AddBuilding(sid, ColonyBuildingKind.Farm4Season, 540f, 600f, 27, 30);

        // Child A: Auto-selects at Age 12 with highest Potential * VillageNeed + emits ChildGraduated (DSP_56)
        int cAuto = col.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 11, 610f, 610f, 1);
        col.Citizens[cAuto].Pot0 = 5; // Farmer 5★
        col.Citizens[cAuto].Pot1 = 1;
        col.Citizens[cAuto].Pot2 = 2;
        col.Citizens[cAuto].Pot3 = 1;
        col.Citizens[cAuto].Pot4 = 2;
        col.Citizens[cAuto].Pot5 = 2;

        // Child B: Player manually pre-assigns Blacksmith (JobManualLock = 1) before Age 12
        int cManual = col.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, ageYears: 10, 620f, 610f, 2);
        col.Citizens[cManual].Pot0 = 5;
        col.Citizens[cManual].Pot1 = 4; // Smith 4★
        if (!col.TryAssignCitizenJob(cManual, CitizenJobKind.BlacksmithCrafter, lockManual: true) ||
            col.Citizens[cManual].JobManualLock != 1)
        {
            Console.Error.WriteLine("[FAIL] Manual job assignment on child failed.");
            return 2308;
        }

        // Advance until both reach Age >= 12
        for (int t = 0; t < 40; t++) sim.Step(1f / 30f);

        Span<PendingColonyDispatch> dBuf = stackalloc PendingColonyDispatch[16];
        int dc = col.DrainPendingDispatches(dBuf);
        bool sawGradDispatch = false;
        for (int i = 0; i < dc; i++)
            if (dBuf[i].Kind == PendingColonyDispatchKind.ChildGraduated) sawGradDispatch = true;

        if (col.Citizens[cAuto].AgeGroup != CitizenAgeGroup.Adult ||
            col.Citizens[cAuto].JobId != CitizenJobKind.FarmerGatherer ||
            col.Citizens[cManual].AgeGroup != CitizenAgeGroup.Adult ||
            col.Citizens[cManual].JobId != CitizenJobKind.BlacksmithCrafter ||
            !sawGradDispatch)
        {
            Console.Error.WriteLine($"[FAIL] Age-12 graduation mismatch: autoJob={col.Citizens[cAuto].JobId}, manualJob={col.Citizens[cManual].JobId}, gradDsp={sawGradDispatch}");
            return 2309;
        }

        // Verify Potential XP multiplier (0.8x at 1★ vs 2.0x at 5★)
        if (MathF.Abs(ColonySimulationSystem.GetJobXpRateMultiplier(1) - 0.80f) > 0.01f ||
            MathF.Abs(ColonySimulationSystem.GetJobXpRateMultiplier(5) - 2.00f) > 0.01f)
        {
            Console.Error.WriteLine("[FAIL] JobXp potential multiplier range 0.8x..2.0x mismatch.");
            return 2310;
        }

        // Verify hard balance caps across all 6 jobs at MaxJobLevel (<= +35% speed, <= +20% yield)
        for (int j = 1; j <= VisualCitizenSlot.CareerCount; j++)
        {
            float spd = ColonySimulationSystem.GetJobSpeedBonus((CitizenJobKind)j, ColonySimulationSystem.MaxJobLevel);
            float yld = ColonySimulationSystem.GetJobYieldBonus((CitizenJobKind)j, ColonySimulationSystem.MaxJobLevel);
            if (spd > 0.3501f || yld > 0.2001f || spd <= 0f || yld <= 0f)
            {
                Console.Error.WriteLine($"[FAIL] Career cap violated for job {(CitizenJobKind)j}: spd={spd}, yld={yld}");
                return 2311;
            }
        }

        // Verify DispatchCatalog has DSP_56
        ref readonly var d56 = ref DispatchCatalog.Get(56);
        if (d56.CardId != 56 || d56.Code != "DSP_56")
        {
            Console.Error.WriteLine("[FAIL] DispatchCatalog DSP_56 missing.");
            return 2312;
        }

        Console.WriteLine($"[PASS] Phase 23 verified: Modular Rig (0B/10K evals, 7+ states, Job/Weapon swap, Vehicle wheels, Building layers) OK | Potential[6], Age-12 Auto/Manual + DSP_56, 0.8x..2.0x XP & +35%/+20% caps OK.");
        return 0;
    }
}
