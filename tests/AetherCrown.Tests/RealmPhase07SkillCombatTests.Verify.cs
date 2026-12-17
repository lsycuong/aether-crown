using System;
using System.Diagnostics;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static partial class RealmPhase07SkillCombatTests
{
    private static int VerifyBuffMechanicsAndSynergies(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(80, 80, 24);
        using var world = new SimWorld { MatchSeed = 70703 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = false;

        UnitHandle a = SpawnEquippedActor(world, catalog, 400f, 400f, team: 0, ClassId.KiemKhach, level: 60, hp: 5000f);
        UnitHandle b = SpawnEquippedActor(world, catalog, 425f, 400f, team: 1, ClassId.ChienBinh, level: 40, hp: 4000f);
        UnitHandle b2 = SpawnEquippedActor(world, catalog, 445f, 400f, team: 1, ClassId.ChienBinh, level: 40, hp: 4000f);
        world.Store.SnapshotPositions();
        world.SpatialGrid.Build(world.Store);

        // 1. Stun & Freeze lock both casting and movement
        BuffDefinition stunDef = catalog.GetBuff(3)!;
        BuffDefinition freezeDef = catalog.GetBuff(8)!;
        world.SkillCombat.Buffs.ApplyBuff(a.Index, stunDef, 5, b.Index);
        SkillCastOutcome stunnedCast = world.SkillCombat.TryCastSkill(world, a.Index, 0, b.Index, false, 10);
        world.Store.Order[a.Index] = OrderType.Move;
        world.Store.TargetX[a.Index] = 600f;
        world.Store.TargetY[a.Index] = 400f;
        float posBeforeStun = world.Store.PosX[a.Index];
        world.Step(TickDt);
        if (stunnedCast.Accepted || MathF.Abs(world.Store.PosX[a.Index] - posBeforeStun) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Stun failed to lock action/movement (cast={stunnedCast.Status}, dx={world.Store.PosX[a.Index] - posBeforeStun})");
            return 7030;
        }
        world.SkillCombat.Buffs.TryConsumeBuff(a.Index, BuffKind.Stun, out _);
        world.SkillCombat.Buffs.ApplyBuff(a.Index, freezeDef, 5, b.Index);
        if (world.SkillCombat.TryCastSkill(world, a.Index, 0, b.Index, false, 10).Accepted)
        {
            Console.Error.WriteLine("[FAIL] Realm-07: Freeze failed to lock skill cast");
            return 7031;
        }
        world.SkillCombat.Buffs.TryConsumeBuff(a.Index, BuffKind.Freeze, out _);
        world.Store.Order[a.Index] = OrderType.None;

        // 2. Poison DoT (1.0s periodic) + DetonatesPoison
        BuffDefinition poisonDef = catalog.GetBuff(4)!;
        world.SkillCombat.Buffs.ApplyBuff(b.Index, poisonDef, 10, a.Index, overrideValue: 120, overrideDurationSec: 5f);
        float hpBeforePoison = world.Store.Hp[b.Index];
        for (int t = 0; t < 35; t++) world.Step(TickDt);
        float hpAfterPoisonTick = world.Store.Hp[b.Index];
        if (hpAfterPoisonTick >= hpBeforePoison)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Poison DoT did not tick after 1s (before={hpBeforePoison}, after={hpAfterPoisonTick})");
            return 7032;
        }
        // Find a skill with DetonatesPoison (or CungThu c4_s6/c4_s9/etc.)
        SkillDefinition? poisonDetSkill = null;
        for (int i = 0; i < catalog.AllClassSkills.Length; i++)
            if (catalog.AllClassSkills[i].DetonatesPoison) { poisonDetSkill = catalog.AllClassSkills[i]; break; }
        if (poisonDetSkill != null)
        {
            UnitHandle detCaster = SpawnEquippedActor(world, catalog, 405f, 400f, team: 0, (ClassId)poisonDetSkill.ClassId, level: 80, hp: 5000f);
            world.Store.SnapshotPositions();
            world.SpatialGrid.Build(world.Store);
            world.SkillCombat.TryCastSkill(world, detCaster.Index, poisonDetSkill.SkillId, b.Index, false, 10);
            for (int t = 0; t < 60; t++) world.Step(TickDt);
            if (world.SkillCombat.Buffs.HasBuff(b.Index, BuffKind.Poison))
            {
                Console.Error.WriteLine("[FAIL] Realm-07: DetonatesPoison did not consume Poison buff");
                return 7033;
            }
            world.DespawnUnit(detCaster);
        }

        // 3. Electrified + ConsumesElectrified (execute non-boss)
        SkillDefinition? elecConsumeSkill = null;
        for (int i = 0; i < catalog.AllClassSkills.Length; i++)
            if (catalog.AllClassSkills[i].ConsumesElectrified) { elecConsumeSkill = catalog.AllClassSkills[i]; break; }
        if (elecConsumeSkill != null)
        {
            UnitHandle execTarget = SpawnEquippedActor(world, catalog, 430f, 400f, team: 1, ClassId.ChienBinh, level: 10, hp: 1200f);
            UnitHandle execCaster = SpawnEquippedActor(world, catalog, 400f, 400f, team: 0, (ClassId)elecConsumeSkill.ClassId, level: 80, hp: 5000f);
            world.Store.SnapshotPositions();
            world.SpatialGrid.Build(world.Store);
            world.SkillCombat.Buffs.ApplyBuff(execTarget.Index, catalog.GetBuff(12)!, 5, execCaster.Index);
            world.SkillCombat.TryCastSkill(world, execCaster.Index, elecConsumeSkill.SkillId, execTarget.Index, false, 10);
            for (int t = 0; t < 60; t++) world.Step(TickDt);
            if ((world.Store.Flags[execTarget.Index] & UnitFlags.Active) != 0)
            {
                Console.Error.WriteLine("[FAIL] Realm-07: ConsumesElectrified failed to execute non-boss electrified target");
                return 7034;
            }
            world.DespawnUnit(execCaster);
        }

        // 4. ThornsReflect + MpShield + Lifesteal
        UnitHandle tank = SpawnEquippedActor(world, catalog, 424f, 400f, team: 1, ClassId.PhapSu, level: 70, hp: 200000f);
        UnitHandle striker = SpawnEquippedActor(world, catalog, 400f, 400f, team: 0, ClassId.CungThu, level: 70, hp: 5000f);
        world.Store.Hp[striker.Index] = 2500f; // lowered to observe lifesteal
        world.Store.SnapshotPositions();
        world.SpatialGrid.Build(world.Store);

        // Apply ThornsReflect (24) & MpShield (23) to tank
        world.SkillCombat.Buffs.ApplyBuff(tank.Index, catalog.GetBuff(24)!, 10, tank.Index);
        world.SkillCombat.Buffs.ApplyBuff(tank.Index, catalog.GetBuff(23)!, 10, tank.Index);
        int tankMpBefore = world.Actors.UnitProfiles[tank.Index].CurrentMp;

        // Cast Lifesteal skill (CungThu c4_s8 Van Tien Quy Tam has LifestealPercentByLevel)
        float strikerHpBefore = world.Store.Hp[striker.Index];
        bool reflectedOrHealed = false;
        for (int attempt = 0; attempt < 4; attempt++)
        {
            world.SkillCombat.Buffs.SetCooldown(striker.Index, 8, false, 0f);
            world.SkillCombat.Buffs.ClearActor(striker.Index);
            world.SkillCombat.TryCastSkill(world, striker.Index, 8, tank.Index, false, 10);
            for (int t = 0; t < 50; t++) world.Step(TickDt);
            if (world.Store.Hp[striker.Index] != strikerHpBefore) reflectedOrHealed = true;
        }
        int tankMpAfter = world.Actors.UnitProfiles[tank.Index].CurrentMp;
        if (tankMpAfter >= tankMpBefore || !reflectedOrHealed)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: MpShield/Lifesteal/Thorns check failed (tankMp {tankMpBefore}->{tankMpAfter}, strikerHp {strikerHpBefore}->{world.Store.Hp[striker.Index]})");
            return 7035;
        }

        // Verify ThornsReflect deterministic reflection directly with KiemKhach melee hits
        world.Store.Hp[a.Index] = 5000f;
        float aHpBefore = world.Store.Hp[a.Index];
        for (int attempt = 0; attempt < 6; attempt++)
        {
            world.SkillCombat.Buffs.ClearActor(a.Index);
            world.SkillCombat.TryCastSkill(world, a.Index, 0, tank.Index, false, 10);
            for (int t = 0; t < 15; t++) world.Step(TickDt);
        }
        if (world.Store.Hp[a.Index] >= aHpBefore)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: ThornsReflect did not reflect damage to melee attacker (hp {aHpBefore}->{world.Store.Hp[a.Index]})");
            return 7036;
        }

        // 5. Verify MpShield MpToHpHeal on cast
        world.Store.Hp[tank.Index] = 5000f;
        world.Actors.UnitProfiles[tank.Index].CurrentMp = 4000;
        float tankHpPreCast = world.Store.Hp[tank.Index];
        world.SkillCombat.TryCastSkill(world, tank.Index, 1, a.Index, false, 10);
        if (world.Store.Hp[tank.Index] <= tankHpPreCast)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: MpShield MpToHpHeal did not heal caster on MP spend");
            return 7037;
        }

        Console.WriteLine("  [OK] Buffs & Synergies: Stun/Freeze lock, Poison DoT + DetonatesPoison, Electrified execute, ThornsReflect, MpShield absorb+heal, Lifesteal OK");
        return 0;
    }

    private static int VerifyAutoCastKillExpAndLevelUp(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(100, 100, 24);
        using var world = new SimWorld { MatchSeed = 70704 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = true;

        // Team 0 (Lv 2 squad) vs Team 1 (12 weaker Lv 2 mobs -> ~84 XP/kill + assist vs ExpToNext=192)
        int[] team0Slots = new int[6];
        for (int i = 0; i < 6; i++)
        {
            ClassId cls = (ClassId)(i % 5);
            UnitHandle h = world.Store.Spawn(500f + (i % 3) * 26f, 500f + (i / 3) * 26f, 0, MovementType.Land, maxHp: 6000f, maxSpeed: 80f);
            ActorProgressionSystem.InitUnit(world.Actors, world.Store, h.Index, null, world.MatchSeed, 10 + i, overrideStartLevel: 2);
            GenderGearResolver.ApplyClassDefaults(catalog, ref world.Actors.UnitProfiles[h.Index], cls, world.Actors.UnitProfiles[h.Index].GenderEnum);
            world.Actors.UnitProfiles[h.Index].Attack = 120;
            world.Store.MaxHp[h.Index] = 6000f;
            world.Store.Hp[h.Index] = 6000f;
            team0Slots[i] = h.Index;
        }

        for (int i = 0; i < 12; i++)
        {
            UnitHandle h = world.Store.Spawn(580f + (i % 4) * 24f, 480f + (i / 4) * 24f, 1, MovementType.Land, maxHp: 220f, maxSpeed: 80f);
            ActorProgressionSystem.InitUnit(world.Actors, world.Store, h.Index, null, world.MatchSeed, 100 + i, overrideStartLevel: 2);
            world.Actors.UnitProfiles[h.Index].Attack = 18;
            world.Store.MaxHp[h.Index] = 220f;
            world.Store.Hp[h.Index] = 220f;
        }

        bool sawLevelUpPopup = false;
        for (int t = 0; t < 450; t++)
        {
            world.Step(TickDt);
            for (int p = 0; p < world.SkillCombat.Vfx.PopupCount; p++)
            {
                if ((RealmPopupLabelKind)world.SkillCombat.Vfx.Popups[p].LabelKind == RealmPopupLabelKind.LevelUp)
                    sawLevelUpPopup = true;
            }
            if (world.Combat.KillCount >= 12) break;
        }

        int leveledUp = 0;
        for (int i = 0; i < team0Slots.Length; i++)
        {
            if (world.Actors.UnitProfiles[team0Slots[i]].Level > 2)
                leveledUp++;
        }

        if (world.SkillCombat.TotalSkillsCast < 10 || world.Combat.KillCount < 6 || leveledUp == 0 || !sawLevelUpPopup)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: AutoCast/Kill/LevelUp failed (casts={world.SkillCombat.TotalSkillsCast}, kills={world.Combat.KillCount}, leveled={leveledUp}, popup={sawLevelUpPopup})");
            for (int i = 0; i < team0Slots.Length; i++)
            {
                int sl = team0Slots[i];
                Console.Error.WriteLine($"  t0[{i}] slot={sl} active={(world.Store.Flags[sl] & UnitFlags.Active) != 0} hp={world.Store.Hp[sl]:F0} lv={world.Actors.UnitProfiles[sl].Level} exp={world.Actors.UnitProfiles[sl].Exp}/{world.Actors.UnitProfiles[sl].ExpToNext}");
            }
            return 7040;
        }

        Console.WriteLine($"  [OK] Auto-Cast & Progression: casts={world.SkillCombat.TotalSkillsCast}, kills={world.Combat.KillCount}, {leveledUp}/6 leveled up with 'LEN CAP!' popup");
        return 0;
    }

    private static int VerifyZeroAllocDeterminismAnd400ActorPerf(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(160, 160, 24);

        using var worldA = new SimWorld { MatchSeed = 707777 };
        worldA.BindRealmCatalog(catalog);
        worldA.Initialize(map, null, fogEnabled: false);
        Populate400BattleWorld(worldA, catalog);

        using var worldB = new SimWorld { MatchSeed = 707777 };
        worldB.BindRealmCatalog(catalog);
        worldB.Initialize(map, null, fogEnabled: false);
        Populate400BattleWorld(worldB, catalog);

        // Warmup 10 ticks to stabilize JIT & caches (pure 0-alloc combat + motion loop)
        for (int t = 0; t < 10; t++)
        {
            worldA.Store.SnapshotPositions();
            worldA.SpatialGrid.Build(worldA.Store);
            worldA.SkillCombat.Step(worldA, TickDt);
            ActorMotionSystem.StepUnitsPostSnapshot(worldA, TickDt, useFlowCache: false);
            worldA.SetTickNumber(worldA.TickNumber + 1);

            worldB.Store.SnapshotPositions();
            worldB.SpatialGrid.Build(worldB.Store);
            worldB.SkillCombat.Step(worldB, TickDt);
            ActorMotionSystem.StepUnitsPostSnapshot(worldB, TickDt, useFlowCache: false);
            worldB.SetTickNumber(worldB.TickNumber + 1);
        }

        const int simTicks = 600;
        double combatMsSum = 0.0;
        long skillCombatAllocTotal = 0;

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int t = 0; t < simTicks; t++)
        {
            worldA.Store.SnapshotPositions();
            worldA.SpatialGrid.Build(worldA.Store);
            long scA0 = GC.GetAllocatedBytesForCurrentThread();
            worldA.SkillCombat.Step(worldA, TickDt);
            skillCombatAllocTotal += GC.GetAllocatedBytesForCurrentThread() - scA0;
            combatMsSum += worldA.SkillCombat.LastStepMs;
            ActorMotionSystem.StepUnitsPostSnapshot(worldA, TickDt, useFlowCache: false);
            worldA.SetTickNumber(worldA.TickNumber + 1);
        }
        long allocHotPath = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        for (int t = 0; t < simTicks; t++)
        {
            worldB.Store.SnapshotPositions();
            worldB.SpatialGrid.Build(worldB.Store);
            worldB.SkillCombat.Step(worldB, TickDt);
            ActorMotionSystem.StepUnitsPostSnapshot(worldB, TickDt, useFlowCache: false);
            worldB.SetTickNumber(worldB.TickNumber + 1);
        }

        ulong hashA = ComputeCombatChecksum(worldA);
        ulong hashB = ComputeCombatChecksum(worldB);
        double avgCombatMs = combatMsSum / simTicks;

        if (allocHotPath != 0 || skillCombatAllocTotal != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Hot-path allocation violation: total={allocHotPath}B, skillCombat={skillCombatAllocTotal}B over {simTicks} ticks");
            return 7050;
        }
        if (hashA != hashB || worldA.SkillCombat.TotalSkillsCast == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Determinism mismatch (hashA=0x{hashA:X16}, hashB=0x{hashB:X16}, castsA={worldA.SkillCombat.TotalSkillsCast}, castsB={worldB.SkillCombat.TotalSkillsCast})");
            return 7051;
        }

        Console.WriteLine($"  [OK] 400 Actors x {simTicks} ticks: CombatStep={avgCombatMs:F3}ms/tick, HeapAlloc={allocHotPath}B, Casts={worldA.SkillCombat.TotalSkillsCast}, Hits={worldA.SkillCombat.TotalHitsApplied}, Checksum=0x{hashA:X16} (100% deterministic)");
        return 0;
    }

    private static void Populate400BattleWorld(SimWorld world, RealmMasterCatalog catalog)
    {
        for (int i = 0; i < 400; i++)
        {
            int team = i < 200 ? 0 : 1;
            int local = i % 200;
            int row = local / 20;
            int col = local % 20;
            float x = team == 0 ? (900f + col * 24f) : (1440f + col * 24f);
            float y = 900f + row * 24f;
            ClassId cls = (ClassId)(i % 5);
            UnitHandle h = world.Store.Spawn(x, y, team, MovementType.Land, maxHp: 4500f, maxSpeed: 80f);
            ActorProgressionSystem.InitUnit(world.Actors, world.Store, h.Index, null, world.MatchSeed, i + 1, overrideStartLevel: 35);
            GenderGearResolver.ApplyClassDefaults(catalog, ref world.Actors.UnitProfiles[h.Index], cls, world.Actors.UnitProfiles[h.Index].GenderEnum);
            world.Store.MaxHp[h.Index] = 4500f;
            world.Store.Hp[h.Index] = 4500f;
            world.Store.Order[h.Index] = OrderType.AttackMove;
            world.Store.TargetX[h.Index] = team == 0 ? 1500f : 1000f;
            world.Store.TargetY[h.Index] = y;
        }
    }

    private static ulong ComputeCombatChecksum(SimWorld world)
    {
        ulong h = 14695981039346656037ul;
        static void Mix(ref ulong acc, ulong v) { acc ^= v; acc *= 1099511628211ul; }

        Mix(ref h, (ulong)world.SkillCombat.TotalSkillsCast);
        Mix(ref h, (ulong)world.SkillCombat.TotalHitsApplied);
        Mix(ref h, (ulong)world.Combat.KillCount);
        Mix(ref h, (ulong)world.SkillCombat.Projectiles.ActiveProjectileCount);
        Mix(ref h, (ulong)world.SkillCombat.Vfx.LowEffectCount);
        Mix(ref h, (ulong)world.SkillCombat.Vfx.HighEffectCount);
        Mix(ref h, (ulong)world.SkillCombat.Vfx.PopupCount);

        UnitStore st = world.Store;
        for (int i = 0; i < 400; i++)
        {
            Mix(ref h, (ulong)st.Flags[i]);
            Mix(ref h, (ulong)BitConverter.SingleToInt32Bits(st.Hp[i]));
            Mix(ref h, (ulong)BitConverter.SingleToInt32Bits(st.PosX[i]));
            Mix(ref h, (ulong)BitConverter.SingleToInt32Bits(st.PosY[i]));
            Mix(ref h, (ulong)world.Actors.UnitProfiles[i].Level);
            Mix(ref h, (ulong)world.Actors.UnitProfiles[i].Exp);
            Mix(ref h, (ulong)world.Actors.UnitProfiles[i].CurrentMp);
            Mix(ref h, (ulong)world.SkillCombat.Buffs.ActiveBuffCount[i]);
        }
        return h;
    }

    private static int VerifyKpahBalanceRangeGatingAndChase(RealmMasterCatalog catalog)
    {
        // 1. Verify exact KPAH ranges across all 5 classes
        int[] expRanges01 = { 30, 50, 60, 70, 80, 80, 80, 80, 80 };
        int[] expRanges2 = { 80, 90, 100, 110, 112, 112, 112, 112, 112, 112, 112 };
        int[] expRanges3 = { 20, 50, 60, 70, 80, 80, 80, 80, 80 };
        int[] expRanges4 = { 90, 100, 110, 120, 128, 128, 128, 128, 128, 128 };
        for (int i = 0; i < expRanges01.Length; i++)
        {
            if (catalog.GetClassSkill(0, i)?.Range != expRanges01[i] || catalog.GetClassSkill(1, i)?.Range != expRanges01[i])
            { Console.Error.WriteLine($"[FAIL] Realm-07: Class 0/1 s{i} range mismatch"); return 7060; }
            if (catalog.GetClassSkill(3, i)?.Range != expRanges3[i])
            { Console.Error.WriteLine($"[FAIL] Realm-07: Class 3 s{i} range mismatch"); return 7061; }
        }
        for (int i = 0; i < expRanges2.Length; i++)
            if (catalog.GetClassSkill(2, i)?.Range != expRanges2[i])
            { Console.Error.WriteLine($"[FAIL] Realm-07: PhapSu s{i} range mismatch (got {catalog.GetClassSkill(2, i)?.Range})"); return 7062; }
        for (int i = 0; i < expRanges4.Length; i++)
            if (catalog.GetClassSkill(4, i)?.Range != expRanges4[i])
            { Console.Error.WriteLine($"[FAIL] Realm-07: CungThu s{i} range mismatch (got {catalog.GetClassSkill(4, i)?.Range})"); return 7063; }

        // 2. Lv 10 PhapSu (~310 ATK): AoE 1/2/3 (Lv 25/30/45) must stay locked and TryCastSkill rejects without override
        RwTmxMap map = CreateFlatMap(96, 96, 24);
        using var world = new SimWorld { MatchSeed = 70764 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = false;

        UnitHandle mageH = world.Store.Spawn(500f, 500f, 0, MovementType.Land, maxHp: 640f, maxSpeed: 80f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, mageH.Index, null, world.MatchSeed, 11L, overrideStartLevel: 10);
        ref ActorProfileData mp = ref world.Actors.UnitProfiles[mageH.Index];
        GenderGearResolver.ApplyClassDefaults(catalog, ref mp, ClassId.PhapSu, CharacterGender.Female);
        mp.Level = 10;
        mp.EnhanceLevel = 3;
        mp.MountKind = (byte)MountCategory.NormalMount;
        mp.MountIndex = 0;
        mp.UnspentSkillPts = 10;
        mp.SkillLv0 = mp.SkillLv1 = mp.SkillLv2 = mp.SkillLv3 = mp.SkillLv4 = mp.SkillLv5 = mp.SkillLv6 = mp.SkillLv7 = mp.SkillLv8 = mp.SkillLv9 = mp.SkillLv10 = 0;
        ActorProgressionSystem.SyncAttributesToCurrentLevel(ref mp);
        ActorProgressionSystem.AutoAllocateSkills(catalog, ref mp, 11);
        ActorProgressionSystem.RecomputeStats(ref mp, out _);

        if (mp.GetSkillLevel(8) != 0 || mp.GetSkillLevel(9) != 0 || mp.GetSkillLevel(10) != 0 || mp.GetSkillLevel(2) != 0 || mp.GetSkillLevel(3) != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Lv10 PhapSu unlocked high-level skills: s2={mp.SkillLv2} s8={mp.SkillLv8} s9={mp.SkillLv9} s10={mp.SkillLv10}");
            return 7064;
        }

        MonsterTemplate maTpl = catalog.GetMonster(24) ?? catalog.GetMonster(4) ?? catalog.AllMonsters[1];
        int mobSlot = world.WorldEcology.Monsters.Spawn(maTpl, 540f, 500f, 0, 0, useOriginalBossStats: false);
        int mobActorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(mobSlot);

        if (world.SkillCombat.TryCastSkill(world, mageH.Index, 9, mobActorIdx).Accepted ||
            world.SkillCombat.TryCastSkill(world, mageH.Index, 10, mobActorIdx).Accepted)
        {
            Console.Error.WriteLine("[FAIL] Realm-07: Locked Lv30/45 PhapSu skills were accepted on Lv10 actor");
            return 7065;
        }

        // 3. Damage formula at ~310 ATK obeys +1..+10 curve and stays balanced (~250-700 normal, never > 3000 non-crit)
        SkillDefinition s0 = catalog.GetClassSkill(2, 0)!;
        SkillDefinition s1 = catalog.GetClassSkill(2, 1)!;
        var atkStats = new CombatantStats(310, 76, 80, 640, 640, 4564, 4564, 0f, 0f, 0f, 0f, false);
        var defStats = new CombatantStats(390, 46, 43, 1900, 1900, 0, 0, 0f, 0f, 0f, 0f, false);
        uint rng = 12345u;
        int d0Lv1 = ActorSkillCombatSystem.CalculateDamage(in atkStats, in defStats, s0, 1, default, default, true, ref rng).FinalDamage;
        rng = 12345u;
        int d0Lv5 = ActorSkillCombatSystem.CalculateDamage(in atkStats, in defStats, s0, 5, default, default, true, ref rng).FinalDamage;
        rng = 12345u;
        int d0Lv10 = ActorSkillCombatSystem.CalculateDamage(in atkStats, in defStats, s0, 10, default, default, true, ref rng).FinalDamage;
        rng = 12345u;
        int d1Lv10 = ActorSkillCombatSystem.CalculateDamage(in atkStats, in defStats, s1, 10, default, default, true, ref rng).FinalDamage;

        if (!(d0Lv1 < d0Lv5 && d0Lv5 < d0Lv10 && d0Lv10 < d1Lv10) || d0Lv1 > 400 || d1Lv10 > 1200)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: KPAH damage scaling out of balance (ATK=310 -> s0[+1]={d0Lv1}, [+5]={d0Lv5}, [+10]={d0Lv10}, s1[+10]={d1Lv10})");
            return 7066;
        }

        // 4. Anti-stutter chase test: fleeing WorldMonster chased smoothly by unmounted PhapSu & Unit PendingApproach
        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 400f, 500f, 16, 16);
        int citIdx = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, ageYears: 20, 600f, 600f, seedSalt: 55);
        ref VisualCitizenSlot cit = ref world.Colony.Citizens[citIdx];
        cit.JobId = CitizenJobKind.HealerMage;
        ActorProgressionSystem.InitNewbornOrNovice(world.Actors, ref cit, citIdx, 70764, 55L);
        GenderGearResolver.ApplyClassDefaults(catalog, ref cit.Profile, ClassId.PhapSu, CharacterGender.Female);
        cit.Profile.MountIndex = -1;
        cit.Profile.MountKind = 0;
        ActorProgressionSystem.RecomputeStats(ref cit.Profile, out int citMaxHp);
        cit.MaxHp = 5000f;
        cit.Hp = 5000f;

        MonsterTemplate snailTpl = catalog.GetMonster(1) ?? catalog.AllMonsters[1];
        int fleeMob = world.WorldEcology.Monsters.Spawn(snailTpl, 715f, 600f, 0, 0, useOriginalBossStats: false);
        world.WorldEcology.Monsters.Hp[fleeMob] = 4000.0;
        world.WorldEcology.Monsters.MaxHp[fleeMob] = 4000.0;
        world.WorldEcology.Monsters.CanMove[fleeMob] = 0; // we drive deterministic retreat below

        world.Colony.TryCommandCitizenHuntWorldMonster(world, citIdx, fleeMob);
        int killsAndHitsBefore = world.SkillCombat.TotalHitsApplied;
        for (int t = 0; t < 180 && world.WorldEcology.Monsters.IsAliveSlot(fleeMob); t++)
        {
            world.WorldEcology.Monsters.PosX[fleeMob] += 48f * TickDt; // retreats slower than 80px/s walk
            world.Step(TickDt);
        }
        int citHits = world.SkillCombat.TotalHitsApplied - killsAndHitsBefore;
        if (citHits < 4 || world.WorldEcology.Monsters.Hp[fleeMob] > 3500.0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Citizen anti-stutter chase stalled on fleeing mob (hits={citHits}, mobHp={world.WorldEcology.Monsters.Hp[fleeMob]:F0})");
            return 7067;
        }

        // UnitStore actor PendingApproach against fleeing WorldMonster (verifies WorldMonster approach doesn't drop on tick 2)
        UnitHandle chaser = SpawnEquippedActor(world, catalog, 500f, 800f, team: 0, ClassId.PhapSu, level: 10, hp: 5000f);
        world.Store.PosX[chaser.Index] = 500f;
        world.Store.PosY[chaser.Index] = 800f;
        int fleeMob2 = world.WorldEcology.Monsters.Spawn(snailTpl, 640f, 800f, 0, 0, useOriginalBossStats: false);
        world.WorldEcology.Monsters.Hp[fleeMob2] = 4000.0;
        world.WorldEcology.Monsters.MaxHp[fleeMob2] = 4000.0;
        world.WorldEcology.Monsters.CanMove[fleeMob2] = 0;
        int mob2Actor = ActorBuffCooldownStore.WorldMonsterToActorIndex(fleeMob2);

        SkillCastOutcome appOut = world.SkillCombat.TryCastSkill(world, chaser.Index, 0, mob2Actor, allowApproach: true);
        if (appOut.Status != SkillCastStatus.QueuedApproach || world.SkillCombat.PendingApproachCount == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Expected QueuedApproach for out-of-range fleeing mob, got {appOut.Status}");
            return 7068;
        }
        int unitHitsBefore = world.SkillCombat.TotalHitsApplied;
        for (int t = 0; t < 150; t++)
        {
            if (world.WorldEcology.Monsters.IsAliveSlot(fleeMob2))
                world.WorldEcology.Monsters.PosX[fleeMob2] += 42f * TickDt;
            world.Step(TickDt);
        }
        if (world.SkillCombat.TotalHitsApplied <= unitHitsBefore || world.Store.PosX[chaser.Index] < 590f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Unit PendingApproach failed to chase fleeing WorldMonster (hits={world.SkillCombat.TotalHitsApplied - unitHitsBefore}, chaserX={world.Store.PosX[chaser.Index]:F1})");
            return 7069;
        }

        Console.WriteLine($"  [OK] KPAH Parity: Ranges verified, Lv10 gating blocks Lv30/45, 310 ATK s0={d0Lv1}..{d0Lv10} (<3k), fleeing chase hits={citHits} OK");
        return 0;
    }
}
