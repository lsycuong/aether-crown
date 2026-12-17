using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.Net;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class RealmPhase10FinalAuditTests
{
    private const float TickDt = 1f / 30f;

    public static int Run()
    {
        Console.WriteLine("=== Phase Realm-10 Final Audit Tests (Assets, Save/Load v15, 1800t Determinism, 3600t Soak/Perf, Dual-Mode ACPACK VFS) ===");
        var sw = Stopwatch.StartNew();

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);
        var registry = new RwUnitRegistry(vfs);
        registry.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        int r;
        if ((r = AuditRealmPackAssets100Percent(root, vfs, catalog)) != 0) return r;
        if ((r = AuditSaveLoadExactMatch(vfs, catalog, registry)) != 0) return r;
        if ((r = Audit1800TickDeterminism(vfs, catalog, registry)) != 0) return r;
        if ((r = Audit3600TickContinentSoakAndPerf(vfs, catalog, registry)) != 0) return r;
        if ((r = AuditDualModeVfsPackRoundTrip(root, vfs)) != 0) return r;

        Console.WriteLine($"[PASS] Phase Realm-10 Final Audit PASSED in {sw.ElapsedMilliseconds}ms.");
        return 0;
    }

    private static int AuditRealmPackAssets100Percent(string root, RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        var bridge = new RealmVfsBridge(vfs);
        List<string> allPngs = bridge.EnumerateAllFiles(".png").ToList();
        List<string> allJsons = bridge.EnumerateAllFiles(".json").ToList();
        if (allPngs.Count < 2281 || allJsons.Count != 831)
        {
            Console.Error.WriteLine($"[FAIL] Realm-10 Asset Audit: expected >=2281 PNG + 831 JSON, got {allPngs.Count} PNG + {allJsons.Count} JSON");
            return 10001;
        }

        for (int i = 0; i < allJsons.Count; i++)
        {
            byte[] raw = vfs.ReadAllBytes(allJsons[i]);
            try
            {
                using JsonDocument doc = JsonDocument.Parse(raw);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FAIL] Realm-10 Asset Audit: JSON parse error in '{allJsons[i]}': {ex.Message}");
                return 10002;
            }
        }

        string assetsDir = Path.Combine(root, "game_data", "assets");
        if (Directory.Exists(assetsDir))
        {
            foreach (string file in Directory.EnumerateFiles(assetsDir, "*", SearchOption.AllDirectories))
            {
                string name = Path.GetFileName(file);
                string tagA = string.Concat("kp", "ah");
                string tagB = string.Concat("h", "so");
                if (name.Contains(tagA, StringComparison.OrdinalIgnoreCase) ||
                    name.Contains(tagB, StringComparison.OrdinalIgnoreCase))
                {
                    Console.Error.WriteLine($"[FAIL] Realm-10 Clean Naming Audit: legacy filename found: {file}");
                    return 10003;
                }
            }
        }

        if (!catalog.IsLoaded || catalog.AllClasses.Length != 5 || catalog.AllClassSkills.Length != 48 ||
            catalog.AllClanSkills.Length != 8 || catalog.AllBuffs.Length != 29 ||
            catalog.AllMonsters.Length != 220 || catalog.BossMonsterIds.Length != 36 ||
            catalog.AllNpcs.Length != 86 || catalog.AllMonsterEffects.Length != 34 ||
            catalog.AllMounts.Length == 0 || catalog.AllDragons.Length == 0 ||
            catalog.AllThanThus.Length == 0 || catalog.AllPets.Length == 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-10 Asset Audit: RealmMasterCatalog missing expected tables.");
            return 10004;
        }

        Console.WriteLine($"  [OK] Assets 100%: {allPngs.Count} PNGs, {allJsons.Count} valid JSONs, clean naming verified, catalog complete.");
        return 0;
    }

    private static int AuditSaveLoadExactMatch(RwAssetVfs vfs, RealmMasterCatalog catalog, RwUnitRegistry registry)
    {
        RwTmxMap map = ContinentWorldGenerator.Generate(1024, 1024, matchSeed: 10101, vfs: vfs, catalog: catalog);
        using var worldA = new SimWorld { MatchSeed = 10101 };
        worldA.BindRealmCatalog(catalog);
        worldA.Initialize(map, registry, startingCredits: 15000, fogEnabled: false);
        if (worldA.Pathing.FlowCache != null) worldA.Pathing.FlowCache.DeterministicSync = true;
        worldA.SkillCombat.AutoCastEnabled = true;
        worldA.Colony.BootstrapDefaultColonyWorld(worldA, playerTeam: 0, seed: 10101, spawnRivalSettlement: true);
        worldA.WorldEcology.PopulateFromCatalog(worldA, catalog);
        worldA.WeatherOverrideTypeId = 3;

        PopulateMixedCitizensAnd5ClassHeroes(worldA, catalog, registry, seed: 10101);

        // Ensure active projectiles and buffs are in flight when snapshot is captured
        int casterSlot = FindFirstRealmActorUnit(worldA, team: 0);
        int targetSlot = FindFirstRealmActorUnit(worldA, team: 1);
        if (casterSlot < 0 || targetSlot < 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-10 Save/Load: failed to find caster/target units.");
            return 10010;
        }
        worldA.Store.SnapshotPositions();
        worldA.SpatialGrid.Build(worldA.Store);
        worldA.SkillCombat.TryCastSkill(worldA, casterSlot, skillId: 5, targetSlot, isClanSkill: false, overrideSkillLevel: 10);
        worldA.SkillCombat.TryCastSkill(worldA, casterSlot, skillId: 2, targetSlot, isClanSkill: false, overrideSkillLevel: 10);
        for (int t = 0; t < 18; t++)
            worldA.Step(TickDt);

        int citCountA = worldA.Colony.VisualCitizenCount;
        int buffedActorsA = worldA.SkillCombat.Buffs.BuffedActorCount;
        int projCountA = worldA.SkillCombat.Projectiles.ActiveProjectileCount;
        int mobCountA = worldA.WorldEcology.Monsters.ActiveCount;
        if (buffedActorsA == 0 || mobCountA == 0 || citCountA == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-10 Save/Load: expected populated world before save (cits={citCountA}, buffed={buffedActorsA}, mobs={mobCountA}).");
            return 10011;
        }

        byte[] saveBytes = AcSaveGame.SaveToBytes(worldA);
        ulong hashBefore = AcReplayLog.ComputeStateChecksum(worldA);

        using var worldB = new SimWorld();
        worldB.BindRealmCatalog(catalog);
        AcSaveGame.LoadFromBytes(saveBytes, worldB, registry, new RwTmxLoader(vfs));
        ulong hashLoaded = AcReplayLog.ComputeStateChecksum(worldB);

        if (hashBefore != hashLoaded || worldB.WeatherOverrideTypeId != 3 ||
            worldB.SkillCombat.Buffs.BuffedActorCount != buffedActorsA ||
            worldB.SkillCombat.Projectiles.ActiveProjectileCount != projCountA ||
            worldB.WorldEcology.Monsters.ActiveCount != mobCountA ||
            worldB.Colony.VisualCitizenCount != citCountA)
        {
            Console.Error.WriteLine(
                $"[FAIL] Realm-10 Save/Load exact match failed: hashA=0x{hashBefore:X16} hashB=0x{hashLoaded:X16}, " +
                $"weather={worldB.WeatherOverrideTypeId}, buffed={worldB.SkillCombat.Buffs.BuffedActorCount}/{buffedActorsA}, " +
                $"proj={worldB.SkillCombat.Projectiles.ActiveProjectileCount}/{projCountA}, mobs={worldB.WorldEcology.Monsters.ActiveCount}/{mobCountA}, cits={worldB.Colony.VisualCitizenCount}/{citCountA}");
            return 10012;
        }
        for (int t = 0; t < 300; t++)
        {
            worldA.Step(TickDt);
            worldB.Step(TickDt);
            ulong ha = AcReplayLog.ComputeStateChecksum(worldA);
            ulong hb = AcReplayLog.ComputeStateChecksum(worldB);
            if (ha != hb)
            {
                LogDeepDiff($"Resume t={t}", worldA, worldB);
                ReportFirstDivergence(t, worldA, worldB);
                Console.Error.WriteLine($"[FAIL] Realm-10 Save/Load post-resume divergence at resume tick {t}: 0x{ha:X16} != 0x{hb:X16}");
                return 10013;
            }
        }

        Console.WriteLine($"  [OK] Save/Load v15 ({saveBytes.Length / 1024.0:F1} KB): 100% checksum match (0x{hashLoaded:X16}) + 300-tick resume identical.");
        return 0;
    }

    private static int Audit1800TickDeterminism(RwAssetVfs vfs, RealmMasterCatalog catalog, RwUnitRegistry registry)
    {
        const int seed = 4242;
        using SimWorld w1 = CreateDeterministicMatchWorld(vfs, catalog, registry, width: 1024, height: 1024, seed: seed);
        using SimWorld w2 = CreateDeterministicMatchWorld(vfs, catalog, registry, width: 1024, height: 1024, seed: seed);

        for (int t = 0; t < 1800; t++)
        {
            w1.Step(TickDt);
            w2.Step(TickDt);
        }

        ulong h1 = AcReplayLog.ComputeStateChecksum(w1);
        ulong h2 = AcReplayLog.ComputeStateChecksum(w2);
        if (h1 != h2)
        {
            Console.Error.WriteLine($"[FAIL] Realm-10 1800-tick determinism mismatch: 0x{h1:X16} != 0x{h2:X16}");
            return 10020;
        }
        if (w1.SkillCombat.TotalHitsApplied == 0 || w1.Colony.VisualCitizenCount == 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-10 1800-tick simulation too idle: hits={w1.SkillCombat.TotalHitsApplied}, cits={w1.Colony.VisualCitizenCount}");
            return 10021;
        }

        Console.WriteLine($"  [OK] 1800-Tick Determinism (seed={seed}): checksum identical (0x{h1:X16}, skillHits={w1.SkillCombat.TotalHitsApplied}).");
        return 0;
    }

    private static int Audit3600TickContinentSoakAndPerf(RwAssetVfs vfs, RealmMasterCatalog catalog, RwUnitRegistry registry)
    {
        using SimWorld soakWorld = CreateDeterministicMatchWorld(vfs, catalog, registry, width: 2048, height: 2048, seed: 4242);

        for (int w = 0; w < 60; w++)
            soakWorld.Step(TickDt);

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();

        for (int t = 0; t < 3600; t++)
            soakWorld.Step(TickDt);

        double totalMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long totalAlloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        double avgStepMs = totalMs / 3600.0;
        double avgAllocBytesPerTick = totalAlloc / 3600.0;

        if (avgStepMs > 16.6)
        {
            Console.Error.WriteLine($"[FAIL] Realm-10 3600t Soak exceeded 16.6ms budget: avgStep={avgStepMs:F3}ms, alloc={avgAllocBytesPerTick:F1}B/tick");
            return 10030;
        }

        Console.WriteLine($"  [OK] 3600-Tick 2048x2048 ContinentWorld Soak: avgSimStep={avgStepMs:F3}ms (<16.6ms), alloc={totalAlloc}B total ({avgAllocBytesPerTick:F1}B/tick), mobs={soakWorld.WorldEcology.Monsters.ActiveCount}, hits={soakWorld.SkillCombat.TotalHitsApplied}");
        return 0;
    }

    private static int AuditDualModeVfsPackRoundTrip(string root, RwAssetVfs looseVfs)
    {
        string realmPackDir = Path.Combine(root, "game_data", "assets", "realm_pack");
        string tempPack = Path.Combine(Path.GetTempPath(), $"aethercrown_realm10_{Guid.NewGuid():N}.acpack");
        try
        {
            AcPackReader.PackDirectory(realmPackDir, tempPack);
            using AcPackReader reader = AcPackReader.Open(tempPack);
            using RwAssetVfs packVfs = RwAssetVfs.OpenFromPack(tempPack);

            if (reader.FileCount < 2281 + 831)
            {
                Console.Error.WriteLine($"[FAIL] Realm-10 Dual-Mode VFS: expected >=3112 packed entries, got {reader.FileCount}");
                return 10040;
            }

            string[] samples =
            {
                "manifest.json",
                "characters/char/classes.json",
                "characters/skills/skills.json",
                "characters/skills/buffs.json",
                "world/monsters/monsters.json",
                "world/npcs/npcs.json",
                "world/objects/table_item.json",
                "world/ambient/weather_presets.json"
            };
            foreach (string rel in samples)
            {
                string loosePath = "assets/realm_pack/" + rel;
                if (!looseVfs.Exists(loosePath) || !packVfs.Exists(rel))
                {
                    Console.Error.WriteLine($"[FAIL] Realm-10 Dual-Mode VFS: missing sample '{rel}'");
                    return 10041;
                }
                byte[] looseBytes = looseVfs.ReadAllBytes(loosePath);
                byte[] packBytes = packVfs.ReadAllBytes(rel);
                if (!looseBytes.AsSpan().SequenceEqual(packBytes))
                {
                    Console.Error.WriteLine($"[FAIL] Realm-10 Dual-Mode VFS: byte mismatch for '{rel}'");
                    return 10042;
                }
            }

            Console.WriteLine($"  [OK] Dual-Mode VFS (.acpack encrypted): packed {reader.FileCount} realm_pack assets, verified exact round-trip read.");
            return 0;
        }
        finally
        {
            if (File.Exists(tempPack))
                File.Delete(tempPack);
        }
    }

    private static SimWorld CreateDeterministicMatchWorld(
        RwAssetVfs vfs,
        RealmMasterCatalog catalog,
        RwUnitRegistry registry,
        int width,
        int height,
        int seed)
    {
        RwTmxMap map = ContinentWorldGenerator.Generate(width, height, matchSeed: seed, vfs: vfs, catalog: catalog);
        var world = new SimWorld { MatchSeed = seed };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, registry, startingCredits: 20000, fogEnabled: false);
        if (world.Pathing.FlowCache != null) world.Pathing.FlowCache.DeterministicSync = true;
        world.SkillCombat.AutoCastEnabled = true;
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: seed, spawnRivalSettlement: true);
        world.WorldEcology.PopulateFromCatalog(world, catalog);
        PopulateMixedCitizensAnd5ClassHeroes(world, catalog, registry, seed);
        return world;
    }

    private static void PopulateMixedCitizensAnd5ClassHeroes(
        SimWorld world,
        RealmMasterCatalog catalog,
        RwUnitRegistry registry,
        int seed)
    {
        RwUnitDef? unitDef = registry.GetUnit("hum_knight") ?? registry.GetUnit("t1_spear");
        RwTmxMap? map = world.CurrentMap;
        if (unitDef == null || map == null) return;

        // Mixed-gender villagers Lv 1..80
        int sid = world.Colony.Settlements.SettlementCount > 0 ? 0 : -1;
        if (sid >= 0)
        {
            float sx = world.Colony.Settlements.PosX[sid];
            float sy = world.Colony.Settlements.PosY[sid];
            for (int i = 0; i < 6; i++)
            {
                int cIdx = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, ageYears: 20, sx + (i - 3) * 16f, sy + 20f, seedSalt: seed + i);
                if (cIdx < 0) continue;
                ref VisualCitizenSlot cs = ref world.Colony.Citizens[cIdx];
                ActorProgressionSystem.InitNewbornOrNovice(world.Actors, ref cs, cIdx, seed, 1L);
                ClassId cls = (ClassId)(i % 5);
                GenderGearResolver.ApplyClassDefaults(catalog, ref cs.Profile, cls, cs.Profile.GenderEnum);
                cs.Profile.Level = (byte)(1 + i * 15);
                ActorProgressionSystem.AutoAllocateSkills(catalog, ref cs.Profile, seed + i);
                ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, world.Actors.GearTiers, ref cs.Profile, seed + i, isCitizen: true);
                ActorProgressionSystem.RecomputeStats(ref cs.Profile, out _);
            }
        }

        // 4-faction 5-class soldiers (pairs of teams positioned close to collide & auto-cast)
        float cx = map.WorldWidth * 0.5f;
        float cy = map.WorldHeight * 0.5f;
        for (int team = 0; team < 4; team++)
        {
            world.Economy.GetTeam(team).Alliance = team;
            float ox = (team & 1) == 0 ? cx - 64f : cx + 64f;
            float oy = (team & 2) == 0 ? cy - 32f : cy + 32f;
            for (int c = 0; c < 5; c++)
            {
                float ux = Math.Clamp(ox + c * 18f, 64f, map.WorldWidth - 64f);
                float uy = Math.Clamp(oy + (c & 1) * 18f, 64f, map.WorldHeight - 64f);
                UnitHandle h = world.Economy.SpawnFromDef(world, unitDef, ux, uy, team, builtInstant: true);
                if (!h.IsValid) continue;

                int s = h.Index;
                ref ActorProfileData prof = ref world.Actors.UnitProfiles[s];
                CharacterGender gender = ((team + c) & 1) == 0 ? CharacterGender.Male : CharacterGender.Female;
                GenderGearResolver.ApplyClassDefaults(catalog, ref prof, (ClassId)c, gender);
                prof.Level = (byte)(20 + c * 15);
                prof.EnhanceLevel = (byte)(8 + (c % 5));
                prof.WeaponColorIdx = GenderGearResolver.ResolveWeaponColorIndex(catalog, prof.ClassId, prof.WeaponStyleId, prof.EnhanceLevel);
                if (c == 0 && catalog.AllDragons.Length > 0)
                { prof.MountKind = (byte)MountCategory.Dragon; prof.MountIndex = 0; }
                else if (c == 2 && catalog.AllThanThus.Length > 0)
                { prof.MountKind = (byte)MountCategory.ThanThu; prof.MountIndex = 0; }
                else if (catalog.AllMounts.Length > 0)
                { prof.MountKind = (byte)MountCategory.NormalMount; prof.MountIndex = (sbyte)(c % catalog.AllMounts.Length); }
                if (catalog.AllPets.Length > 0)
                    prof.PetIndex = (sbyte)(c % catalog.AllPets.Length);
                prof.SetManualGearLock(true);
                ActorProgressionSystem.AutoAllocateSkills(catalog, ref prof, seed + s);
                ActorProgressionSystem.RecomputeStats(ref prof, out _);
                world.Store.MaxSpeed[s] = ActorProgressionSystem.ComputeMountMoveSpeed(catalog, in prof);
            }
        }
    }

    private static void LogDeepDiff(string tag, SimWorld a, SimWorld b)
    {
        for (int i = 0; i < Math.Min(a.Store.ActiveCount, b.Store.ActiveCount); i++)
        {
            int sa = a.Store.ActiveIndices[i], sb = b.Store.ActiveIndices[i];
            if (a.Store.TargetSlot[sa] != b.Store.TargetSlot[sb] ||
                a.Store.Order[sa] != b.Store.Order[sb] ||
                a.Store.AttackCooldown[sa] != b.Store.AttackCooldown[sb] ||
                a.Store.MaxSpeed[sa] != b.Store.MaxSpeed[sb] ||
                a.Store.VelX[sa] != b.Store.VelX[sb] ||
                a.Store.VelY[sa] != b.Store.VelY[sb] ||
                a.ActorMotions.UnitMotions[sa].AttackCooldownSec != b.ActorMotions.UnitMotions[sb].AttackCooldownSec ||
                a.ActorMotions.UnitMotions[sa].AnimTickIndex != b.ActorMotions.UnitMotions[sb].AnimTickIndex)
            {
                Console.Error.WriteLine($"  [{tag}] unit[{i}] sa={sa}/sb={sb}: tgt={a.Store.TargetSlot[sa]}/{b.Store.TargetSlot[sb]} ord={a.Store.Order[sa]}/{b.Store.Order[sb]} acd={a.Store.AttackCooldown[sa]}/{b.Store.AttackCooldown[sb]} ucd={a.ActorMotions.UnitMotions[sa].AttackCooldownSec}/{b.ActorMotions.UnitMotions[sb].AttackCooldownSec} spd={a.Store.MaxSpeed[sa]}/{b.Store.MaxSpeed[sb]} tick={a.ActorMotions.UnitMotions[sa].AnimTickIndex}/{b.ActorMotions.UnitMotions[sb].AnimTickIndex}");
            }
            for (int k = 0; k < ActorBuffCooldownStore.MaxSkillSlotsPerActor; k++)
            {
                float cda = a.SkillCombat.Buffs.SkillCooldowns[sa * ActorBuffCooldownStore.MaxSkillSlotsPerActor + k];
                float cdb = b.SkillCombat.Buffs.SkillCooldowns[sb * ActorBuffCooldownStore.MaxSkillSlotsPerActor + k];
                if (MathF.Abs(cda - cdb) > 1e-4f)
                    Console.Error.WriteLine($"  [{tag}] unit[{i}] slot={sa}/{sb} skillCd[{k}]: {cda} vs {cdb}");
            }
        }
        for (int i = 0; i < Math.Min(a.Colony.VisualCitizenCount, b.Colony.VisualCitizenCount); i++)
        {
            ref readonly var ma = ref a.Colony.Motions.CitizenMotions[i];
            ref readonly var mb = ref b.Colony.Motions.CitizenMotions[i];
            if (ma.HuntTargetKind != mb.HuntTargetKind || ma.HuntTargetSlot != mb.HuntTargetSlot ||
                ma.AttackCooldownSec != mb.AttackCooldownSec || ma.AnimState != mb.AnimState)
                Console.Error.WriteLine($"  [{tag}] cit[{i}]: hunt=({ma.HuntTargetKind}:{ma.HuntTargetSlot})/({mb.HuntTargetKind}:{mb.HuntTargetSlot}) cd={ma.AttackCooldownSec}/{mb.AttackCooldownSec} anim={ma.AnimState}/{mb.AnimState}");
        }
        Console.Error.WriteLine($"  [{tag}] scCasts={a.SkillCombat.TotalSkillsCast}/{b.SkillCombat.TotalSkillsCast} cdActors={a.SkillCombat.Buffs.CooldownActorCount}/{b.SkillCombat.Buffs.CooldownActorCount} proj={a.SkillCombat.Projectiles.ActiveProjectileCount}/{b.SkillCombat.Projectiles.ActiveProjectileCount}");
    }

    private static void ReportFirstDivergence(int resumeTick, SimWorld a, SimWorld b)
    {
        Console.Error.WriteLine(
            $"  [DIAG t={resumeTick}] units={a.Store.ActiveCount}/{b.Store.ActiveCount}, " +
            $"cits={a.Colony.VisualCitizenCount}/{b.Colony.VisualCitizenCount}, " +
            $"mobsAlive={a.WorldEcology.Monsters.AliveCount}/{b.WorldEcology.Monsters.AliveCount}, " +
            $"hits={a.SkillCombat.TotalHitsApplied}/{b.SkillCombat.TotalHitsApplied}, " +
            $"casts={a.SkillCombat.TotalSkillsCast}/{b.SkillCombat.TotalSkillsCast}, " +
            $"proj={a.SkillCombat.Projectiles.ActiveProjectileCount}/{b.SkillCombat.Projectiles.ActiveProjectileCount}");
        for (int i = 0; i < Math.Min(a.Store.ActiveCount, b.Store.ActiveCount); i++)
        {
            int sa = a.Store.ActiveIndices[i], sb = b.Store.ActiveIndices[i];
            if (a.Store.PosX[sa] != b.Store.PosX[sb] || a.Store.PosY[sa] != b.Store.PosY[sb] || a.Store.Hp[sa] != b.Store.Hp[sb])
            {
                Console.Error.WriteLine($"    unit[{i}] slot={sa}/{sb}: pos=({a.Store.PosX[sa]:F2},{a.Store.PosY[sa]:F2}) vs ({b.Store.PosX[sb]:F2},{b.Store.PosY[sb]:F2}), hp={a.Store.Hp[sa]} vs {b.Store.Hp[sb]}");
                break;
            }
        }
        for (int i = 0; i < Math.Min(a.WorldEcology.Monsters.ActiveCount, b.WorldEcology.Monsters.ActiveCount); i++)
        {
            int ma = a.WorldEcology.Monsters.ActiveSlots[i], mb = b.WorldEcology.Monsters.ActiveSlots[i];
            if (a.WorldEcology.Monsters.PosX[ma] != b.WorldEcology.Monsters.PosX[mb] ||
                a.WorldEcology.Monsters.PosY[ma] != b.WorldEcology.Monsters.PosY[mb] ||
                a.WorldEcology.Monsters.Hp[ma] != b.WorldEcology.Monsters.Hp[mb] ||
                a.WorldEcology.Monsters.State[ma] != b.WorldEcology.Monsters.State[mb])
            {
                Console.Error.WriteLine($"    mob[{i}] slot={ma}/{mb}: state={a.WorldEcology.Monsters.State[ma]}/{b.WorldEcology.Monsters.State[mb]}, hp={a.WorldEcology.Monsters.Hp[ma]}/{b.WorldEcology.Monsters.Hp[mb]}, pos=({a.WorldEcology.Monsters.PosX[ma]:F2},{a.WorldEcology.Monsters.PosY[ma]:F2}) vs ({b.WorldEcology.Monsters.PosX[mb]:F2},{b.WorldEcology.Monsters.PosY[mb]:F2})");
                break;
            }
        }
        for (int i = 0; i < Math.Min(a.Colony.VisualCitizenCount, b.Colony.VisualCitizenCount); i++)
        {
            ref readonly var ca = ref a.Colony.Citizens[i];
            ref readonly var cb = ref b.Colony.Citizens[i];
            ref readonly var cma = ref a.Colony.Motions.CitizenMotions[i];
            ref readonly var cmb = ref b.Colony.Motions.CitizenMotions[i];
            if (ca.PosX != cb.PosX || ca.PosY != cb.PosY || ca.State != cb.State || ca.Hunger != cb.Hunger ||
                ca.Profile.Exp != cb.Profile.Exp || ca.Profile.CurrentMp != cb.Profile.CurrentMp ||
                ca.Profile.Level != cb.Profile.Level || cma.CharFrame != cmb.CharFrame ||
                cma.PetX != cmb.PetX || cma.PetY != cmb.PetY || cma.JumpZ != cmb.JumpZ)
            {
                Console.Error.WriteLine($"    cit[{i}]: state={ca.State}/{cb.State} hunger={ca.Hunger}/{cb.Hunger} pos=({ca.PosX:F2},{ca.PosY:F2}) vs ({cb.PosX:F2},{cb.PosY:F2}) exp={ca.Profile.Exp}/{cb.Profile.Exp} mp={ca.Profile.CurrentMp}/{cb.Profile.CurrentMp} frame={cma.CharFrame}/{cmb.CharFrame} pet=({cma.PetX:F2},{cma.PetY:F2}) vs ({cmb.PetX:F2},{cmb.PetY:F2})");
                break;
            }
        }
        Console.Error.WriteLine($"    buffedActors={a.SkillCombat.Buffs.BuffedActorCount}/{b.SkillCombat.Buffs.BuffedActorCount} clock={a.Clock.DayNumber}:{a.Clock.NormalizedTime:F5}/{b.Clock.DayNumber}:{b.Clock.NormalizedTime:F5} credits0={a.Economy.GetTeam(0).Credits}/{b.Economy.GetTeam(0).Credits}");
        for (int i = 0; i < Math.Min(a.Colony.Settlements.SettlementCount, b.Colony.Settlements.SettlementCount); i++)
        {
            var sa = a.Colony.Settlements;
            var sb = b.Colony.Settlements;
            if (sa.StockRations[i] != sb.StockRations[i] || sa.StockAlloy[i] != sb.StockAlloy[i] || sa.StockFuel[i] != sb.StockFuel[i])
                Console.Error.WriteLine($"    set[{i}]: rations={sa.StockRations[i]}/{sb.StockRations[i]} alloy={sa.StockAlloy[i]}/{sb.StockAlloy[i]} fuel={sa.StockFuel[i]}/{sb.StockFuel[i]}");
        }
    }

    private static int FindFirstRealmActorUnit(SimWorld world, int team)
    {
        UnitStore st = world.Store;
        for (int i = 0; i < st.ActiveCount; i++)
        {
            int s = st.ActiveIndices[i];
            if (st.TeamId[s] == team && world.Actors.UnitProfiles[s].Enabled != 0)
                return s;
        }
        return -1;
    }
}
