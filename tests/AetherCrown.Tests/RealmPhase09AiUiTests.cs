using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using AetherCrown.AI;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Combat;
using AetherCrown.SimCore.Ecology;
using AetherCrown.UI;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static class RealmPhase09AiUiTests
{
    private const float TickDt = 1f / 30f;

    public static int Run()
    {
        Console.WriteLine("--- Realm Phase 09: 20-Faction AI Progression, Boss Raids, Zero-Alloc Inspector & Localization ---");

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);
        var registry = new RwUnitRegistry(vfs);
        registry.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        int r;
        if ((r = VerifyAiSettlementCitizensClassBalanceAndBossRaids(vfs, catalog, registry)) != 0) return r;
        if ((r = VerifyZeroAllocInspectorSnapshots(vfs, catalog, registry)) != 0) return r;
        if ((r = VerifyLocalizationAndWeatherParity(root, catalog)) != 0) return r;

        Console.WriteLine("[PASS] Realm Phase 09 verified (AI citizens/5-class balance/Boss raids, 0-alloc inspector, vi/en localization parity).");
        return 0;
    }

    private static int VerifyAiSettlementCitizensClassBalanceAndBossRaids(
        RwAssetVfs vfs,
        RealmMasterCatalog catalog,
        RwUnitRegistry registry)
    {
        WWBrainActorProgression.ResetTestCounters();
        RwTmxMap map = ContinentWorldGenerator.Generate(1024, 1024, matchSeed: 9091, vfs: vfs, catalog: catalog);

        using var world = new SimWorld { MatchSeed = 9091 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, registry, startingCredits: 12000, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 9091, spawnRivalSettlement: true);
        world.Commanders.BootstrapDefaultCommanders(world, playerTeam: 0);
        world.WorldEcology.PopulateFromCatalog(world, catalog);

        var aiConfig = new AetherAiConfig();
        var brain = new AetherKingdomBrain();
        brain.Initialize(aiConfig, registry, 9091);

        RwUnitDef? unitDef = registry.GetUnit("hum_knight") ?? registry.GetUnit("t1_spear");
        RwUnitDef? ccDef = registry.GetUnit("bld_command_citadel");

        for (int t = 1; t <= 4; t++)
        {
            var team = world.Economy.GetTeam(t);
            team.IsAi = true;
            team.Alliance = t;
            brain.ConfigureKingdom(t, (byte)(t - 1), isAi: true, difficulty: 1);
            brain.SetTeamLodOverride(t, SimLodTier.TierA_ActiveTactical);

            var (ax, ay) = world.FindMapSpawnAnchor(t);
            if (ccDef != null)
                world.Economy.SpawnFromDef(world, ccDef, ax, ay, t, builtInstant: true);
            if (unitDef != null)
            {
                for (int k = 0; k < 6; k++)
                    world.Economy.SpawnFromDef(world, unitDef, ax + 36f + k * 14f, ay + 24f, t, builtInstant: true);
            }
        }

        // Prepare team 1 Lv 42 elite squad near an alive World Boss to verify Lv40+ boss raid dispatch
        int bossSlot = -1;
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int ms = wms.ActiveSlots[i];
            if (wms.IsBoss[ms] != 0 && wms.IsAliveSlot(ms)) { bossSlot = ms; break; }
        }
        if (bossSlot >= 0 && unitDef != null)
        {
            float bx = wms.PosX[bossSlot];
            float by = wms.PosY[bossSlot];
            var st1 = brain.States[1];
            st1.Strategic.SettlementCount = 1;
            for (int k = 0; k < 5; k++)
            {
                float sx = Math.Clamp(bx - 120f + k * 24f, 40f, map.WorldWidth - 40f);
                float sy = Math.Clamp(by + 40f, 40f, map.WorldHeight - 40f);
                UnitHandle h = world.Economy.SpawnFromDef(world, unitDef, sx, sy, 1, builtInstant: true);
                if (h.IsValid)
                {
                    ref ActorProfileData p = ref world.Actors.UnitProfiles[h.Index];
                    p.Level = 45;
                    ActorProgressionSystem.AutoAllocateSkills(catalog, ref p, h.Index + 11);
                    ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, world.Actors.GearTiers, ref p, h.Index + 11, false);
                    ActorProgressionSystem.RecomputeStats(ref p, out _);
                }
            }
        }

        for (int tick = 0; tick < 420; tick++)
        {
            world.Step(TickDt);
            brain.Tick(world, registry, TickDt);
        }

        int aiCitizens = 0;
        bool hasMale = false, hasFemale = false;
        for (int i = 0; i < world.Colony.VisualCitizenCount; i++)
        {
            ref readonly var c = ref world.Colony.Citizens[i];
            if (c.Alive == 0 || c.TeamId == 0) continue;
            aiCitizens++;
            if (c.Gender == CitizenGender.Male) hasMale = true;
            else hasFemale = true;
        }

        Span<int> classPresence = stackalloc int[5];
        for (int i = 0; i < world.Store.ActiveCount; i++)
        {
            int s = world.Store.ActiveIndices[i];
            if (world.Store.TeamId[s] == 1 && (world.Store.Flags[s] & UnitFlags.Building) == 0 && world.Actors.UnitProfiles[s].Enabled != 0)
                classPresence[Math.Clamp((int)world.Actors.UnitProfiles[s].ClassId, 0, 4)]++;
        }
        int distinctClasses = 0;
        for (int c = 0; c < 5; c++)
            if (classPresence[c] > 0) distinctClasses++;

        if (aiCitizens < 4 || !hasMale || !hasFemale)
        {
            Console.Error.WriteLine($"[FAIL] Realm-09: AI settlement citizen check failed (count={aiCitizens}, male={hasMale}, female={hasFemale})");
            return 9001;
        }
        if (distinctClasses < 3 || WWBrainActorProgression.LastClassesRebalanced <= 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-09: AI 5-class army balance failed (distinct={distinctClasses}, rebalanced={WWBrainActorProgression.LastClassesRebalanced})");
            return 9002;
        }
        if (WWBrainActorProgression.LastBossRaidsIssued <= 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-09: AI Lv40+ boss raid was not dispatched");
            return 9003;
        }

        Console.WriteLine($"  [OK] AI Kingdoms: citizens={aiCitizens} (M/F={hasMale}/{hasFemale}), distinctClasses={distinctClasses}, rebalanced={WWBrainActorProgression.LastClassesRebalanced}, bossRaids={WWBrainActorProgression.LastBossRaidsIssued}");
        return 0;
    }

    private static int VerifyZeroAllocInspectorSnapshots(
        RwAssetVfs vfs,
        RealmMasterCatalog catalog,
        RwUnitRegistry registry)
    {
        RwTmxMap map = ContinentWorldGenerator.Generate(1024, 1024, matchSeed: 9092, vfs: vfs, catalog: catalog);
        using var world = new SimWorld { MatchSeed = 9092 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, registry, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 9092, spawnRivalSettlement: false);
        world.WorldEcology.PopulateFromCatalog(world, catalog);

        RwUnitDef? unitDef = registry.GetUnit("hum_knight") ?? registry.GetUnit("t1_spear");
        UnitHandle hero = unitDef != null ? world.Economy.SpawnFromDef(world, unitDef, 256f, 256f, 0, builtInstant: true) : UnitHandle.Invalid;
        if (hero.IsValid)
        {
            world.Store.Flags[hero.Index] |= UnitFlags.Selected;
            ref var p = ref world.Actors.UnitProfiles[hero.Index];
            p.Level = 35;
            p.EnhanceLevel = 9;
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref p, 7);
            ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, world.Actors.GearTiers, ref p, 7, false);
            ActorProgressionSystem.RecomputeStats(ref p, out _);
            world.SkillCombat.Buffs.ApplyBuff(ActorBuffCooldownStore.UnitToActorIndex(hero.Index), catalog.AllBuffs[0], 3, hero.Index);
        }

        int bossSlot = -1;
        WorldMonsterStore wms = world.WorldEcology.Monsters;
        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int ms = wms.ActiveSlots[i];
            if (wms.IsBoss[ms] != 0 && wms.IsAliveSlot(ms)) { bossSlot = ms; break; }
        }
        int npcSlot = world.WorldEcology.Npcs.ActiveCount > 0 ? 0 : -1;

        var snap = new UiViewStateSnapshot();
        InGameHudLogic.SyncSelectedActorAndWorldInspector(world, catalog, snap, bossSlot, npcSlot);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 64; i++)
            InGameHudLogic.SyncSelectedActorAndWorldInspector(world, catalog, snap, bossSlot, npcSlot);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        if (allocated != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-09: Inspector snapshot allocated {allocated} bytes across 64 calls (expected 0)");
            return 9004;
        }
        if (snap.SelectedActorProfile.Level != 35 || snap.SelectedActorSkillCount == 0 || snap.SelectedActorBuffCount == 0 ||
            snap.SelectedMonsterSlot != bossSlot || snap.SelectedMonsterIsBoss != 1 || snap.SelectedNpcSlot != npcSlot)
        {
            Console.Error.WriteLine("[FAIL] Realm-09: Inspector snapshot missing expected Actor/Boss/NPC fields");
            return 9005;
        }

        // Verify Lv 50 PhapSu exposes ALL 11 class skills (0..10) + 1 Clan skill = 12 slots (no 8-slot truncation)
        if (hero.IsValid)
        {
            ref var p = ref world.Actors.UnitProfiles[hero.Index];
            GenderGearResolver.ApplyClassDefaults(catalog, ref p, ClassId.PhapSu, CharacterGender.Female);
            p.Level = 50;
            p.UnspentSkillPts = 49;
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref p, 7);
            InGameHudLogic.SyncSelectedActorAndWorldInspector(world, catalog, snap, bossSlot, npcSlot);
            if (snap.SelectedActorSkillCount != 12 || snap.SelectedActorClanSkillActive != 1 ||
                snap.SelectedActorSkillIds[8] != 8 || snap.SelectedActorSkillIds[9] != 9 || snap.SelectedActorSkillIds[10] != 10)
            {
                Console.Error.WriteLine($"[FAIL] Realm-09: PhapSu Lv50 expected 12 HUD skills (incl. 8,9,10 + Clan), got count={snap.SelectedActorSkillCount} ids=[{snap.SelectedActorSkillIds[8]},{snap.SelectedActorSkillIds[9]},{snap.SelectedActorSkillIds[10]},clan={snap.SelectedActorClanSkillActive}]");
                return 9008;
            }
        }

        Console.WriteLine($"  [OK] Zero-Alloc Inspector: allocated={allocated}B/64 frames, skills={snap.SelectedActorSkillCount}, bossLv={snap.SelectedMonsterLevel}, npcTpl={snap.SelectedNpcTemplateId}");
        return 0;
    }

    private static int VerifyLocalizationAndWeatherParity(string root, RealmMasterCatalog catalog)
    {
        string viPath = Path.Combine(root, "game_data", "assets", "localization", "ac_vi.json");
        string enPath = Path.Combine(root, "game_data", "assets", "localization", "ac_en.json");
        using JsonDocument viDoc = JsonDocument.Parse(File.ReadAllText(viPath));
        using JsonDocument enDoc = JsonDocument.Parse(File.ReadAllText(enPath));

        string[] requiredKeys =
        {
            "menu.conquest.ai_factions", "menu.conquest.weather", "menu.conquest.cmd_class",
            "menu.weather.auto", "menu.weather.0", "menu.weather.1", "menu.weather.2", "menu.weather.3", "menu.weather.4", "menu.weather.5",
            "realm.class.0", "realm.class.4", "realm.gender.male", "realm.gender.female", "realm.mob.boss_tag",
            "sel.actor.mount", "sel.actor.dismount", "sel.cit.cmd_farm", "sel.cit.cmd_hunt", "sel.cit.cmd_rest", "sel.cit.cmd_promote",
            "npc.act.tp_zone", "npc.act.enhance", "npc.act.buy_food", "npc.act.boss_hunt",
            "sb.realm_hdr", "sb.spawn_actor", "sb.boost_10", "sb.spawn_boss", "sb.boss_orig"
        };

        for (int i = 0; i < requiredKeys.Length; i++)
        {
            string k = requiredKeys[i];
            if (!viDoc.RootElement.TryGetProperty(k, out JsonElement vj) || string.IsNullOrWhiteSpace(vj.GetString()) ||
                !enDoc.RootElement.TryGetProperty(k, out JsonElement ej) || string.IsNullOrWhiteSpace(ej.GetString()))
            {
                Console.Error.WriteLine($"[FAIL] Realm-09: Missing or empty localization key '{k}'");
                return 9006;
            }
        }

        string[] expectedWeather = { "", "leaf", "snow", "flower", "rain", "storm" };
        for (int wid = 1; wid <= 5; wid++)
        {
            WeatherEffect? eff = catalog.GetWeatherPreset(wid);
            if (eff == null || !string.Equals(eff.Name, expectedWeather[wid], StringComparison.OrdinalIgnoreCase))
            {
                Console.Error.WriteLine($"[FAIL] Realm-09: Weather preset {wid} mismatch");
                return 9007;
            }
        }

        Console.WriteLine($"  [OK] Localization ({requiredKeys.Length} sampled Phase 09 keys valid in vi/en) & 5 Weather presets match weather_presets.json 1:1");
        return 0;
    }
}
