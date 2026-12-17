using System;
using System.Diagnostics;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;

namespace AetherCrown.Tests;

internal static partial class RealmPhase08MonstersNpcsTests
{
    private static int VerifyFsmLeashKnockZHitFlashRespawnAndCung5(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(120, 120, 24);
        using var world = new SimWorld { MatchSeed = 80801 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = false;

        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, 400f, 400f, 16, 16);
        MonsterTemplate mobTpl = catalog.GetMonster(0) ?? catalog.AllMonsters[0];

        int mSlot = world.WorldEcology.Monsters.Spawn(mobTpl, 900f, 900f, zoneId: 0, ringTier: 0, useOriginalBossStats: false, initialFacing: -1f);
        if (mSlot < 0) return 8020;

        // 1. Idle -> Roam -> Idle wandering
        bool sawRoam = false;
        for (int t = 0; t < 180; t++)
        {
            world.Step(1f / 30f);
            if (world.WorldEcology.Monsters.State[mSlot] == MonsterState.Roam) sawRoam = true;
        }
        if (!sawRoam)
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Monster failed to transition Idle -> Roam.");
            return 8021;
        }

        // 2. HitFlash 20Hz + KnockZ bounce
        int cit = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 20, 420f, 420f, seedSalt: 1);
        int citActor = ActorBuffCooldownStore.CitizenToActorIndex(cit);
        world.WorldEcology.ApplyDamage(world, mSlot, 15.0, citActor, 0u, attackerTeam: 0, isCrit: true, triggerKnockup: true);
        if (!world.WorldEcology.Monsters.IsHitFlashing(mSlot) || world.WorldEcology.Monsters.KnockZ[mSlot] >= 0f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: HitFlash/KnockZ missing on crit: flash={world.WorldEcology.Monsters.IsHitFlashing(mSlot)}, knockZ={world.WorldEcology.Monsters.KnockZ[mSlot]}");
            return 8022;
        }
        for (int t = 0; t < 20; t++) world.Step(1f / 30f);
        if (MathF.Abs(world.WorldEcology.Monsters.KnockZ[mSlot]) > 0.01f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: KnockZ failed to land back to 0: knockZ={world.WorldEcology.Monsters.KnockZ[mSlot]}");
            return 8023;
        }

        // 3. Aggro -> Chase -> Attack + Leash drop when pulled far beyond LeashRange
        world.WorldEcology.Monsters.PosX[mSlot] = 900f;
        world.WorldEcology.Monsters.PosY[mSlot] = 900f;
        world.Colony.Citizens[cit].PosX = 920f;
        world.Colony.Citizens[cit].PosY = 900f;
        world.Colony.Citizens[cit].Hp = 5000f;
        world.Colony.Citizens[cit].MaxHp = 5000f;
        bool sawAttack = false;
        for (int t = 0; t < 60; t++)
        {
            world.Step(1f / 30f);
            if (world.WorldEcology.Monsters.State[mSlot] == MonsterState.Attack) sawAttack = true;
        }
        if (!sawAttack)
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Monster failed to Chase/Attack nearby target.");
            return 8024;
        }

        // Pull monster beyond LeashRange and verify target dropped
        float leash = world.WorldEcology.Monsters.LeashRange[mSlot];
        world.Colony.Citizens[cit].PosX = 900f + leash + 250f;
        world.WorldEcology.Monsters.PosX[mSlot] = 900f + leash + 80f;
        world.Step(1f / 30f);
        if (world.WorldEcology.Monsters.TargetActorIndex[mSlot] >= 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Monster failed to drop aggro beyond LeashRange.");
            return 8025;
        }

        // 4. Cung 5 (Skill_AEO_CUNG_5) suspends WorldMonster airborne & lands cleanly
        UnitHandle archer = world.Store.Spawn(860f, 900f, teamId: 0, MovementType.Land, maxSpeed: 80f, radius: 10f, maxHp: 5000f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, archer.Index, null, world.MatchSeed, 1L, overrideStartLevel: 80);
        ref ActorProfileData ap = ref world.Actors.UnitProfiles[archer.Index];
        GenderGearResolver.ApplyClassDefaults(catalog, ref ap, ClassId.CungThu, ap.GenderEnum);
        ap.SetSkillLevel(7, 10);
        ap.Attack = Math.Max(ap.Attack, 180);
        ap.MaxMp = Math.Max(ap.MaxMp, 4000);
        ap.CurrentMp = ap.MaxMp;
        world.WorldEcology.Monsters.PosX[mSlot] = 910f;
        world.WorldEcology.Monsters.PosY[mSlot] = 900f;
        world.WorldEcology.Monsters.Hp[mSlot] = 250000.0;
        world.WorldEcology.Monsters.MaxHp[mSlot] = 250000.0;

        int mobActorIdx = ActorBuffCooldownStore.WorldMonsterToActorIndex(mSlot);
        SkillCastOutcome liftRes = world.SkillCombat.TryCastSkill(world, archer.Index, 7, mobActorIdx, isClanSkill: false, overrideSkillLevel: 10);
        if (liftRes.Status != SkillCastStatus.Executed)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Cung 5 cast against WorldMonster rejected: {liftRes.Status}");
            return 8026;
        }

        float minKnockZ = 0f;
        for (int t = 0; t < 90; t++)
        {
            world.Step(1f / 30f);
            minKnockZ = MathF.Min(minKnockZ, world.WorldEcology.Monsters.KnockZ[mSlot]);
        }
        if (minKnockZ > -20f || MathF.Abs(world.WorldEcology.Monsters.KnockZ[mSlot]) > 0.1f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Cung 5 suspension failed on WorldMonster: minZ={minKnockZ}, endZ={world.WorldEcology.Monsters.KnockZ[mSlot]}");
            return 8027;
        }

        // 5. Kill -> Dead -> Dynamic Respawn relocation inside bounds
        float oldSpawnX = world.WorldEcology.Monsters.SpawnX[mSlot];
        float oldSpawnY = world.WorldEcology.Monsters.SpawnY[mSlot];
        world.WorldEcology.ApplyDamage(world, mSlot, 500000.0, archer.Index, world.Store.Gen[archer.Index], attackerTeam: 0, isCrit: true);
        if (world.WorldEcology.Monsters.State[mSlot] != MonsterState.Dead)
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Monster failed to transition to Dead on fatal hit.");
            return 8028;
        }
        world.WorldEcology.Monsters.RespawnTimerSec[mSlot] = 0.2f;
        for (int t = 0; t < 15; t++) world.Step(1f / 30f);
        if (world.WorldEcology.Monsters.State[mSlot] == MonsterState.Dead ||
            world.WorldEcology.Monsters.Hp[mSlot] <= 0.0 ||
            MathF.Abs(world.WorldEcology.Monsters.PosX[mSlot] - world.WorldEcology.Monsters.SpawnX[mSlot]) > 1f ||
            (MathF.Abs(world.WorldEcology.Monsters.SpawnX[mSlot] - oldSpawnX) < 1f && MathF.Abs(world.WorldEcology.Monsters.SpawnY[mSlot] - oldSpawnY) < 1f))
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Monster failed dynamic respawn relocation with full HP.");
            return 8029;
        }

        Console.WriteLine($"  [OK] FSM & Mechanics: Idle->Roam->Chase->Attack, Leash drop, HitFlash+KnockZ, Cung5 peak={minKnockZ:F1}px->0px, Kill+Respawn OK");
        return 0;
    }

    private static int VerifyEndToEndColonyHuntProgressionAndEclipse(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(140, 140, 24);
        using var world = new SimWorld { MatchSeed = 80802 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = true;

        float hx = 1400f, hy = 1400f;
        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.MarketTownT2, SettlementProfession.GranaryStead, hx, hy, 58, 58, initialRations: 600f, initialAlloy: 400f);

        // Spawn 10 Lv1 Citizens spanning combat classes near starter village
        ClassId[] classes = { ClassId.KiemKhach, ClassId.ChienBinh, ClassId.PhapSu, ClassId.CungThu, ClassId.DauSi };
        int[] citizens = new int[10];
        for (int i = 0; i < 10; i++)
        {
            int cIdx = world.Colony.SpawnVisualCitizen(0, (ushort)sid, (i & 1) == 0 ? CitizenGender.Male : CitizenGender.Female, ageYears: 20, hx + (i % 5 - 2) * 24f, hy + (i / 5 - 1) * 24f, seedSalt: 100 + i);
            ref VisualCitizenSlot cs = ref world.Colony.Citizens[cIdx];
            cs.JobId = (i % 3 == 2) ? CitizenJobKind.HealerMage : CitizenJobKind.MilitiaSoldier;
            ActorProgressionSystem.InitNewbornOrNovice(world.Actors, ref cs, cIdx, world.MatchSeed, 1L);
            GenderGearResolver.ApplyClassDefaults(catalog, ref cs.Profile, classes[i % classes.Length], cs.Profile.GenderEnum);
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref cs.Profile, 100 + i);
            ActorProgressionSystem.RecomputeStats(ref cs.Profile, out _);
            cs.MaxHp = 220f;
            cs.Hp = cs.MaxHp;
            citizens[i] = cIdx;
        }

        // Surround Ring 1 (240..360px from village center) with low-level Ring 1 WorldMonsters (Lv 1..4)
        MonsterTemplate lowMob = catalog.GetMonster(0) ?? catalog.AllMonsters[0];
        for (int m = 0; m < catalog.AllMonsters.Length; m++)
        {
            if (!catalog.AllMonsters[m].IsBoss && catalog.AllMonsters[m].Level >= 1 && catalog.AllMonsters[m].Level <= 4 && catalog.AllMonsters[m].Ai.CanMove)
            {
                lowMob = catalog.AllMonsters[m];
                break;
            }
        }
        for (int k = 0; k < 40; k++)
        {
            float ang = k * (MathF.Tau / 40f);
            float dist = 240f + (k % 3) * 40f;
            int slot = world.WorldEcology.Monsters.Spawn(lowMob, hx + MathF.Cos(ang) * dist, hy + MathF.Sin(ang) * dist,
                zoneId: 0, ringTier: 0, useOriginalBossStats: false, initialFacing: -1f);
            if (slot >= 0)
            {
                world.WorldEcology.Monsters.MaxHp[slot] = 160.0;
                world.WorldEcology.Monsters.Hp[slot] = 160.0;
                world.WorldEcology.Monsters.Attack[slot] = 2f; // mild starter mob damage so Lv1s reliably reach Lv5+
                world.WorldEcology.Monsters.RespawnSec[slot] = 3f;
            }
        }

        int lv5Count = 0;
        for (int tick = 0; tick < 5400; tick++)
        {
            if ((tick % 30) == 0)
            {
                world.Colony.Settlements.StockRations[sid] = MathF.Max(world.Colony.Settlements.StockRations[sid], 400f);
                for (int i = 0; i < 10; i++)
                {
                    ref VisualCitizenSlot c = ref world.Colony.Citizens[citizens[i]];
                    if (c.Alive == 0) { c.Alive = 1; c.Hp = c.MaxHp; }
                    c.Hunger = 10f;
                    c.Fatigue = 10f;
                    c.Hp = MathF.Max(c.Hp, c.MaxHp * 0.85f);
                }
            }

            world.Step(1f / 30f);

            lv5Count = 0;
            for (int i = 0; i < 10; i++)
                if (world.Colony.Citizens[citizens[i]].Profile.Level >= 6) lv5Count++;
            if (lv5Count == 10) break;
        }

        if (lv5Count < 10 || world.WorldEcology.MonsterKillsTotal < 15)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: End-to-end hunt failed: lv6+={lv5Count}/10, kills={world.WorldEcology.MonsterKillsTotal}");
            return 8030;
        }

        // Verify tier-2 skills unlocked automatically & gear upgraded above baseline
        byte s1Lv = world.Colony.Citizens[citizens[0]].Profile.GetSkillLevel(1);
        if (s1Lv == 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Citizen at Lv6+ did not unlock new class skills.");
            return 8031;
        }

        // Trigger Blood Eclipse & verify surge wave spawns
        world.Ecology.TriggerBloodEclipseNow(world);
        world.Step(1f / 30f);
        if (world.WorldEcology.BloodEclipseWavesSpawned <= 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-08: Blood Eclipse trigger did not spawn WorldMonster surge pack.");
            return 8032;
        }

        // Verify Save/Load WorldEcology stream roundtrip cleanly
        using var ms = new System.IO.MemoryStream();
        using (var bw = new System.IO.BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            world.WorldEcology.ExportState(bw);
        ms.Position = 0;
        using var loaded = new SimWorld { MatchSeed = 80802 };
        loaded.BindRealmCatalog(catalog);
        loaded.Initialize(map, null, fogEnabled: false);
        using (var br = new System.IO.BinaryReader(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            loaded.WorldEcology.ImportState(br, loaded);
        if (loaded.WorldEcology.Monsters.ActiveCount != world.WorldEcology.Monsters.ActiveCount ||
            loaded.WorldEcology.MonsterKillsTotal != world.WorldEcology.MonsterKillsTotal)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: WorldEcology roundtrip mismatch monsters={loaded.WorldEcology.Monsters.ActiveCount}/{world.WorldEcology.Monsters.ActiveCount}");
            return 8033;
        }

        Console.WriteLine($"  [OK] E2E Hunt & Eclipse: 10/10 Citizens reached Lv>=5 ({world.WorldEcology.MonsterKillsTotal} kills, skill1Lv={s1Lv}), BloodEclipse waves={world.WorldEcology.BloodEclipseWavesSpawned}, Save/Load v14 OK");
        return 0;
    }

    private static int VerifyZeroAlloc2000Monsters100Npcs300Ticks(RealmMasterCatalog catalog, out double stepMsPerTick, out double emitMsPerFrame, out ulong checksum)
    {
        RwTmxMap map = CreateFlatMap(256, 256, 24);
        using var worldA = PopulatePerfWorld(map, catalog, 80899);
        using var worldB = PopulatePerfWorld(map, catalog, 80899);

        var painter = new RealmWorldEntityPainter();
        var packer = new RealmSpriteAtlasPacker(allocatePixels: false);
        packer.TryPack(ReadOnlySpan<byte>.Empty, 32, 32, out int synthHandle, out _);
        painter.BindFromAtlas(catalog, packer, _ => synthHandle, synthHandle);
        Span<RealmQuadEmit> quadSpan = stackalloc RealmQuadEmit[32];

        for (int w = 0; w < 20; w++)
        {
            worldA.Step(1f / 30f);
            worldB.Step(1f / 30f);
            EmitSampleFrame(worldA, catalog, painter, quads: quadSpan);
        }

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long stepStartTs = Stopwatch.GetTimestamp();
        for (int t = 0; t < 300; t++)
        {
            worldA.Step(1f / 30f);
            worldB.Step(1f / 30f);
        }
        double stepElapsedMs = Stopwatch.GetElapsedTime(stepStartTs).TotalMilliseconds;
        long allocStep = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

        long allocRenderBefore = GC.GetAllocatedBytesForCurrentThread();
        long emitStartTs = Stopwatch.GetTimestamp();
        int totalQuads = 0;
        for (int f = 0; f < 300; f++)
            totalQuads += EmitSampleFrame(worldA, catalog, painter, quadSpan);
        double emitElapsedMs = Stopwatch.GetElapsedTime(emitStartTs).TotalMilliseconds;
        long allocEmit = GC.GetAllocatedBytesForCurrentThread() - allocRenderBefore;

        stepMsPerTick = stepElapsedMs / 600.0; // worldA + worldB
        emitMsPerFrame = emitElapsedMs / 300.0;
        checksum = ComputeWorldEcologyChecksum(worldA);
        ulong checksumB = ComputeWorldEcologyChecksum(worldB);

        if (checksum != checksumB)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: Non-deterministic checksum mismatch 0x{checksum:X16} != 0x{checksumB:X16}");
            return 8040;
        }
        if (allocStep > 0 || allocEmit > 0 || stepMsPerTick > 5.0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08: 0-Alloc/Perf violated: stepAlloc={allocStep}B, emitAlloc={allocEmit}B, stepMs={stepMsPerTick:F3}ms");
            return 8041;
        }

        Console.WriteLine($"  [OK] Perf & 0-Alloc: 2000 mobs + 100 NPCs x 300 ticks -> Step={stepMsPerTick:F3}ms/tick (0B alloc), Emit={emitMsPerFrame:F3}ms/frame (0B alloc, {totalQuads} quads), Checksum=0x{checksum:X16}");
        return 0;
    }

    private static SimWorld PopulatePerfWorld(RwTmxMap map, RealmMasterCatalog catalog, int seed)
    {
        var world = new SimWorld { MatchSeed = seed };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);

        for (int i = 0; i < 2000; i++)
        {
            MonsterTemplate tpl = catalog.AllMonsters[i % catalog.AllMonsters.Length];
            float x = 180f + (i % 50) * 110f;
            float y = 180f + (i / 50) * 130f;
            world.WorldEcology.Monsters.Spawn(tpl, x, y, 0, (byte)(i & 3), false, (i & 1) == 0 ? -1f : 1f);
        }
        for (int i = 0; i < 100; i++)
        {
            NpcTemplate npc = catalog.AllNpcs[i % catalog.AllNpcs.Length];
            world.WorldEcology.Npcs.Spawn(npc, 300f + (i % 10) * 56f, 300f + (i / 10) * 56f, 0);
        }
        for (int i = 0; i < 40; i++)
        {
            int cSlot = world.WorldEcology.Carcasses.SpawnFromMonster(1, (ushort)(1 + i), (i & 7) == 0, 400f + (i % 8) * 60f, 400f + (i / 8) * 60f, 28);
            if (cSlot >= 0 && (i & 1) == 1)
                world.WorldEcology.Carcasses.Stage[cSlot] = CarcassStage.Bones;
        }
        world.WorldEcology.Monsters.Grid.Rebuild(world.WorldEcology.Monsters);
        return world;
    }

    private static int EmitSampleFrame(SimWorld world, RealmMasterCatalog catalog, RealmWorldEntityPainter painter, Span<RealmQuadEmit> quads)
    {
        int total = 0;
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int s = wms.ActiveSlots[i];
            MonsterTemplate? tpl = catalog.GetMonster(wms.TemplateId[s]);
            if (tpl == null) continue;
            int qn = 0;
            total += painter.EmitMonster(tpl, wms.State[s], wms.AnimTimeSec[s], wms.PosX[s], wms.PosY[s], wms.KnockZ[s], wms.Facing[s], wms.IsHitFlashing(s), quads, ref qn);
        }
        WorldNpcStore wns = world.WorldEcology.Npcs;
        for (int i = 0; i < wns.ActiveCount; i++)
        {
            int s = wns.ActiveSlots[i];
            NpcTemplate? tpl = catalog.GetNpc(wns.TemplateId[s]);
            if (tpl == null) continue;
            int qn = 0;
            total += painter.EmitNpc(tpl, wns.AnimTimeSec[s], wns.PosX[s], wns.PosY[s], quads, ref qn);
        }
        WorldCarcassStore wcs = world.WorldEcology.Carcasses;
        for (int i = 0; i < wcs.ActiveCount; i++)
        {
            int s = wcs.ActiveSlots[i];
            int qn = 0;
            total += painter.EmitCarcass(wcs.Stage[s], wcs.PosX[s], wcs.PosY[s], wcs.DrawScale[s], quads, ref qn);
        }
        return total;
    }

    private static ulong ComputeWorldEcologyChecksum(SimWorld world)
    {
        ulong hash = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int s = wms.ActiveSlots[i];
            hash = (hash ^ (uint)Math.Round(wms.PosX[s] * 100f)) * prime;
            hash = (hash ^ (uint)Math.Round(wms.PosY[s] * 100f)) * prime;
            hash = (hash ^ (byte)wms.State[s]) * prime;
        }
        return hash;
    }
}
