using System;
using System.Diagnostics;
using System.IO;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.Rendering.Realm2D;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Combat;

namespace AetherCrown.Tests;

internal static partial class RealmPhase07SkillCombatTests
{
    private const float TickDt = 1f / 30f;

    public static int Run()
    {
        Console.WriteLine("--- Realm Phase 07: Skill Combat, 8 Archetypes, 29 Buffs, Projectiles, VFX & 0-Alloc ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        if (catalog.AllClassSkills.Length != 48 || catalog.AllClanSkills.Length != 8 || catalog.AllBuffs.Length != 29)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Unexpected catalog counts (classSkills={catalog.AllClassSkills.Length}, clanSkills={catalog.AllClanSkills.Length}, buffs={catalog.AllBuffs.Length})");
            return 7001;
        }

        int r;
        if ((r = VerifyCombatAtlasCache(catalog)) != 0) return r;
        if ((r = VerifyAll8ArchetypesAnd5Classes(catalog)) != 0) return r;
        if ((r = VerifyAerialVolleyLiftCung5(catalog)) != 0) return r;
        if ((r = VerifyBuffMechanicsAndSynergies(catalog)) != 0) return r;
        if ((r = VerifyAutoCastKillExpAndLevelUp(catalog)) != 0) return r;
        if ((r = VerifyKpahBalanceRangeGatingAndChase(catalog)) != 0) return r;
        if ((r = VerifyZeroAllocDeterminismAnd400ActorPerf(catalog)) != 0) return r;

        Console.WriteLine("[PASS] Realm Phase 07 verified (48 class skills, 8 clan skills, 29 buffs, 8 archetypes, Cung5 lift, 0-alloc & determinism).");
        return 0;
    }

    private static int VerifyCombatAtlasCache(RealmMasterCatalog catalog)
    {
        var packer = new RealmSpriteAtlasPacker(allocatePixels: false);
        var cache = new RealmCombatAtlasCache();
        cache.BindFromCatalogOnly(catalog, packer);

        if (!cache.IsBound || cache.ShadowHandle < 0 || cache.ExplosionHandle < 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-07: RealmCombatAtlasCache core handles missing");
            return 7002;
        }
        int boundArrows = 0;
        for (int i = 0; i < catalog.AllArrows.Length; i++)
            if (cache.GetArrowHandle(catalog.AllArrows[i].Id) >= 0) boundArrows++;
        int boundEffects = 0;
        for (int i = 0; i < catalog.AllClassicEffects.Length; i++)
            if (cache.GetClassicEffectHandle(catalog.AllClassicEffects[i].Id) >= 0) boundEffects++;

        if (boundArrows != catalog.AllArrows.Length || boundEffects != catalog.AllClassicEffects.Length ||
            cache.DEffectHandles.Length != catalog.AllDEffects.Length || cache.HieuungHandles.Length != catalog.AllHieuungs.Length)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Atlas cache incomplete (arrows={boundArrows}/{catalog.AllArrows.Length}, fx={boundEffects}/{catalog.AllClassicEffects.Length})");
            return 7003;
        }
        Console.WriteLine($"  [OK] CombatAtlasCache: {boundArrows} arrows, {boundEffects} classic effects, {cache.DEffectHandles.Length} d_effects, {cache.HieuungHandles.Length} hieuungs bound");
        return 0;
    }

    private static int VerifyAll8ArchetypesAnd5Classes(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(120, 120, 24);
        using var world = new SimWorld { MatchSeed = 70701 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = false;

        // Verify exact skill representation across all 8 archetypes & all 5 classes
        (ClassId Cls, int SkillId, SkillArchetype ExpectedArch, string Tag)[] cases =
        {
            (ClassId.KiemKhach, 0, SkillArchetype.MeleeStrike, "KiemKhach MeleeStrike (c0_s0)"),
            (ClassId.KiemKhach, 2, SkillArchetype.HomingBolt, "KiemKhach HomingBolt (c0_s2)"),
            (ClassId.KiemKhach, 3, SkillArchetype.MultiDragonBurst, "KiemKhach MultiDragonBurst fan (c0_s3)"),
            (ClassId.KiemKhach, 5, SkillArchetype.SelfBuff, "KiemKhach SelfBuff Thorns (c0_s5)"),
            (ClassId.KiemKhach, 6, SkillArchetype.BeamRay, "KiemKhach BeamRay (c0_s6)"),
            (ClassId.KiemKhach, 8, SkillArchetype.SkyRainAoe, "KiemKhach SkyRainAoe SwordDrop+Rings (c0_s8)"),
            (ClassId.ChienBinh, 6, SkillArchetype.HelixWave, "ChienBinh HelixWave (c1_s6)"),
            (ClassId.ChienBinh, 7, SkillArchetype.GroundNova, "ChienBinh GroundNova Dao5+AscendingHelix (c1_s7)"),
            (ClassId.ChienBinh, 8, SkillArchetype.SkyRainAoe, "ChienBinh SkyRainAoe Meteor (c1_s8)"),
            (ClassId.PhapSu, 9, SkillArchetype.HelixWave, "PhapSu HelixWave SongLong (c2_s9)"),
            (ClassId.PhapSu, 10, SkillArchetype.SkyRainAoe, "PhapSu SkyRainAoe IceRain (c2_s10)"),
            (ClassId.DauSi, 3, SkillArchetype.MultiDragonBurst, "DauSi MultiDragonBurst Seismic (c3_s3)"),
            (ClassId.DauSi, 7, SkillArchetype.SkyRainAoe, "DauSi SkyRainAoe BoulderArc (c3_s7)"),
            (ClassId.DauSi, 8, SkillArchetype.GroundNova, "DauSi GroundNova Stalagmites (c3_s8)"),
            (ClassId.CungThu, 0, SkillArchetype.HomingBolt, "CungThu HomingBolt StraightArrow (c4_s0)"),
            (ClassId.CungThu, 8, SkillArchetype.SkyRainAoe, "CungThu SkyRainAoe VanTienQuyTam (c4_s8)")
        };

        int archetypeMask = 0;
        int classMask = 0;

        for (int i = 0; i < cases.Length; i++)
        {
            var c = cases[i];
            SkillDefinition? sk = catalog.GetClassSkill((int)c.Cls, c.SkillId);
            if (sk == null || sk.Archetype != c.ExpectedArch)
            {
                Console.Error.WriteLine($"[FAIL] Realm-07: Skill mismatch for {c.Tag}");
                return 7010;
            }

            UnitHandle caster = SpawnEquippedActor(world, catalog, 500f, 500f, team: 0, c.Cls, level: 80, hp: 5000f);
            UnitHandle target1 = SpawnEquippedActor(world, catalog, 524f, 500f, team: 1, ClassId.ChienBinh, level: 20, hp: 8000f);
            UnitHandle target2 = SpawnEquippedActor(world, catalog, 540f, 512f, team: 1, ClassId.ChienBinh, level: 20, hp: 8000f);
            world.Store.SnapshotPositions();
            world.SpatialGrid.Build(world.Store);

            float hp1Before = world.Store.Hp[target1.Index];
            int hitsBefore = world.SkillCombat.TotalHitsApplied;
            int ringsBefore = world.SkillCombat.Vfx.TotalExpandingRingWavesEmitted;
            int stalBefore = world.SkillCombat.Vfx.TotalStalagmiteWavesEmitted;
            int ascBefore = world.SkillCombat.Projectiles.TotalAscendingHelixSpawned;
            bool sawBeam = false;

            SkillCastOutcome outcome = world.SkillCombat.TryCastSkill(world, caster.Index, c.SkillId, target1.Index, isClanSkill: false, overrideSkillLevel: 10);
            if (outcome.Status != SkillCastStatus.Executed)
            {
                Console.Error.WriteLine($"[FAIL] Realm-07: Cast failed for {c.Tag} (status={outcome.Status})");
                return 7011;
            }

            for (int t = 0; t < 90; t++)
            {
                world.Step(TickDt);
                if (world.SkillCombat.Projectiles.ActiveBeamCount > 0) sawBeam = true;
            }

            if (c.ExpectedArch == SkillArchetype.SelfBuff)
            {
                if (world.SkillCombat.Buffs.ActiveBuffCount[caster.Index] == 0)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-07: SelfBuff applied no buff for {c.Tag}");
                    return 7012;
                }
            }
            else
            {
                bool dealtDmg = world.Store.Hp[target1.Index] < hp1Before || world.SkillCombat.TotalHitsApplied > hitsBefore;
                if (!dealtDmg)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-07: {c.Tag} dealt no damage after 90 ticks (hpBefore={hp1Before}, hpAfter={world.Store.Hp[target1.Index]})");
                    return 7013;
                }
                if (c.ExpectedArch == SkillArchetype.BeamRay && !sawBeam)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-07: {c.Tag} emitted no BeamRay");
                    return 7014;
                }
                if (c.Cls == ClassId.KiemKhach && c.SkillId == 8 && world.SkillCombat.Vfx.TotalExpandingRingWavesEmitted <= ringsBefore)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-07: {c.Tag} emitted no expanding flame rings");
                    return 7015;
                }
                if (c.Cls == ClassId.DauSi && c.SkillId == 8 && world.SkillCombat.Vfx.TotalStalagmiteWavesEmitted <= stalBefore)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-07: {c.Tag} emitted no stalagmite waves");
                    return 7016;
                }
                if (c.Cls == ClassId.ChienBinh && c.SkillId == 7 && world.SkillCombat.Projectiles.TotalAscendingHelixSpawned <= ascBefore)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-07: {c.Tag} emitted no ascending fire dragon helix");
                    return 7017;
                }
            }

            archetypeMask |= 1 << (int)c.ExpectedArch;
            classMask |= 1 << (int)c.Cls;

            world.DespawnUnit(caster);
            world.DespawnUnit(target1);
            world.DespawnUnit(target2);
            world.SkillCombat.ClearActor(caster.Index);
            world.SkillCombat.ClearActor(target1.Index);
            world.SkillCombat.ClearActor(target2.Index);
        }

        // Verify all 8 Clan skills execute cleanly
        UnitHandle clanCaster = SpawnEquippedActor(world, catalog, 400f, 400f, team: 0, ClassId.PhapSu, level: 80, hp: 5000f);
        for (int cid = 0; cid < 8; cid++)
        {
            world.SkillCombat.ClearActor(clanCaster.Index);
            SkillCastOutcome co = world.SkillCombat.TryCastSkill(world, clanCaster.Index, cid, clanCaster.Index, isClanSkill: true, overrideSkillLevel: 5);
            if (co.Status != SkillCastStatus.Executed)
            {
                Console.Error.WriteLine($"[FAIL] Realm-07: Clan skill {cid} failed to cast");
                return 7018;
            }
        }

        if (archetypeMask != 0xFF || classMask != 0x1F)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Coverage incomplete (archMask=0x{archetypeMask:X}, classMask=0x{classMask:X})");
            return 7019;
        }

        Console.WriteLine($"  [OK] All 8 SkillArchetypes + 5 Ngu Hanh classes + 8 Clan skills verified (Kiem3 fan, SwordDrop rings, Dao5 ascending helix, IceRain, BoulderArc, Stalagmites, BeamRay)");
        return 0;
    }

    private static int VerifyAerialVolleyLiftCung5(RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatMap(80, 80, 24);
        using var world = new SimWorld { MatchSeed = 70702 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = false;

        UnitHandle archer = SpawnEquippedActor(world, catalog, 400f, 400f, team: 0, ClassId.CungThu, level: 80, hp: 5000f);
        UnitHandle victim = SpawnEquippedActor(world, catalog, 480f, 400f, team: 1, ClassId.ChienBinh, level: 20, hp: 200000f);
        world.Store.SnapshotPositions();
        world.SpatialGrid.Build(world.Store);

        SkillCastOutcome res = world.SkillCombat.TryCastSkill(world, archer.Index, 7, victim.Index, isClanSkill: false, overrideSkillLevel: 10);
        if (res.Status != SkillCastStatus.Executed)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Cung 5 cast failed ({res.Status})");
            return 7020;
        }

        float minJumpZ = 0f;
        bool wasSuspended = false;
        float hpBefore = world.Store.Hp[victim.Index];

        for (int t = 0; t < 180; t++)
        {
            world.Step(TickDt);
            ref readonly ActorMotionState vm = ref world.ActorMotions.UnitMotions[victim.Index];
            if (vm.JumpZ < minJumpZ) minJumpZ = vm.JumpZ;
            if (vm.IsJumpingOrAir == 2) wasSuspended = true;
        }

        float finalJumpZ = world.ActorMotions.UnitMotions[victim.Index].JumpZ;
        byte finalAir = world.ActorMotions.UnitMotions[victim.Index].IsJumpingOrAir;
        int volleys = world.SkillCombat.TotalAerialVolleysFired;

        if (!wasSuspended || minJumpZ >= -20f || volleys < 4 || finalJumpZ != 0f || finalAir != 0 || world.Store.Hp[victim.Index] >= hpBefore)
        {
            Console.Error.WriteLine($"[FAIL] Realm-07: Cung 5 lift failed (suspended={wasSuspended}, minJumpZ={minJumpZ:F1}, volleys={volleys}, finalZ={finalJumpZ:F1}, finalAir={finalAir})");
            return 7021;
        }

        Console.WriteLine($"  [OK] Cung 5 (Skill_AEO_CUNG_5): target suspended to JumpZ={minJumpZ:F1}px, {volleys} aerial arrow volleys fired, clean landing Z={finalJumpZ:F1}");
        return 0;
    }

    private static UnitHandle SpawnEquippedActor(SimWorld world, RealmMasterCatalog catalog, float x, float y, int team, ClassId cls, byte level, float hp)
    {
        UnitHandle h = world.Store.Spawn(x, y, team, MovementType.Land, maxHp: hp, maxSpeed: 80f);
        ActorProgressionSystem.InitUnit(world.Actors, world.Store, h.Index, null, world.MatchSeed, h.Index + 1, overrideStartLevel: level);
        ref ActorProfileData p = ref world.Actors.UnitProfiles[h.Index];
        GenderGearResolver.ApplyClassDefaults(catalog, ref p, cls, p.GenderEnum);
        for (int s = 0; s < ActorProfileData.MaxClassSkillSlots; s++)
            if (catalog.GetClassSkill((int)cls, s) != null)
                p.SetSkillLevel(s, 10);
        p.Attack = Math.Max(p.Attack, 180);
        p.MaxMp = Math.Max(p.MaxMp, 4000);
        p.CurrentMp = p.MaxMp;
        world.Store.MaxHp[h.Index] = hp;
        world.Store.Hp[h.Index] = hp;
        return h;
    }

    private static RwTmxMap CreateFlatMap(int w, int h, int tilePx)
    {
        var map = new RwTmxMap
        {
            CustomDisplayName = "realm07_combat_test",
            Width = w,
            Height = h,
            TileWidth = tilePx,
            TileHeight = tilePx,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h],
            TerrainDynamicGrid = new byte[w * h]
        };
        byte mask = (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air) | (1 << (int)MovementType.Building));
        Array.Fill(map.PassabilityGrid, mask);
        return map;
    }
}
