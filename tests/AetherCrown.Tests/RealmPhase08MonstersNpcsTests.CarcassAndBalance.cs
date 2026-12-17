using System;
using System.Collections.Generic;
using System.IO;
using AetherCrown.IO;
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
    private static int VerifyRadialProgressionScatterAndBalance(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        // 1. Inspect natural distribution on both 160x160 Showcase & 256x256 maps
        RwTmxMap map = OpenWorldGenerator.Generate(220, 220, matchSeed: 202608, vfs: vfs, catalog: catalog);
        using var world = new SimWorld { MatchSeed = 202608 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.Colony.BootstrapDefaultColonyWorld(world, playerTeam: 0, seed: 202608, spawnRivalSettlement: false);
        world.WorldEcology.PopulateFromCatalog(world, catalog, useOriginalBossStats: false);

        WorldMonsterStore wms = world.WorldEcology.Monsters;
        float hx = world.Colony.Settlements.PosX[0];
        float hy = world.Colony.Settlements.PosY[0];

        var samples = new List<(float Dist, int Lv, byte IsBoss, byte Ring, float X, float Y)>(wms.ActiveCount);
        float minDist = float.MaxValue;
        float maxDist = 0f;
        int minBossLvNear = int.MaxValue;
        int maxBossLvFar = 0;

        for (int i = 0; i < wms.ActiveCount; i++)
        {
            int s = wms.ActiveSlots[i];
            float d = MathF.Sqrt((wms.PosX[s] - hx) * (wms.PosX[s] - hx) + (wms.PosY[s] - hy) * (wms.PosY[s] - hy));
            minDist = MathF.Min(minDist, d);
            maxDist = MathF.Max(maxDist, d);
            samples.Add((d, wms.Level[s], wms.IsBoss[s], wms.RingTier[s], wms.PosX[s], wms.PosY[s]));

            if (wms.IsBoss[s] != 0)
            {
                if (wms.RingTier[s] == 0) minBossLvNear = Math.Min(minBossLvNear, wms.Level[s]);
                if (wms.RingTier[s] >= 2) maxBossLvFar = Math.Max(maxBossLvFar, wms.Level[s]);
            }

            // No Ring 2/3 guardian/high-level threat allowed within starter neighborhood (< 520px on 220x220 map)
            if (d < 460f && wms.Level[s] > 20)
            {
                Console.Error.WriteLine($"[FAIL] Realm-08 Balance: High-level monster tpl={wms.TemplateId[s]} Lv={wms.Level[s]} MaxHp={wms.MaxHp[s]} spawned too close ({d:F0}px) to village.");
                return 8050;
            }
        }

        // Sort by distance from village and compare inner vs outer quartiles
        samples.Sort((a, b) => a.Dist.CompareTo(b.Dist));
        int q = Math.Max(1, samples.Count / 4);
        double q1Lv = 0, q2Lv = 0, q3Lv = 0, q4Lv = 0;
        for (int i = 0; i < q; i++) q1Lv += samples[i].Lv;
        for (int i = q; i < q * 2; i++) q2Lv += samples[i].Lv;
        for (int i = q * 2; i < q * 3; i++) q3Lv += samples[i].Lv;
        for (int i = q * 3; i < samples.Count; i++) q4Lv += samples[i].Lv;
        q1Lv /= q;
        q2Lv /= q;
        q3Lv /= q;
        q4Lv /= Math.Max(1, samples.Count - q * 3);

        if (!(q1Lv <= 14.0 && q1Lv < q2Lv && q2Lv < q3Lv && q3Lv < q4Lv))
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Non-monotonic radial level progression Q1={q1Lv:F1}, Q2={q2Lv:F1}, Q3={q3Lv:F1}, Q4={q4Lv:F1}");
            return 8051;
        }
        if (minBossLvNear == int.MaxValue || maxBossLvFar < 70)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Missing mixed inner mini-bosses / outer bosses (nearBossMinLv={minBossLvNear}, farBossMaxLv={maxBossLvFar})");
            return 8052;
        }

        // Check scatter spacing (distinct anchors shouldn't all heap onto one point)
        int overlappedPairs = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            float nearestSq = float.MaxValue;
            for (int j = 0; j < samples.Count; j++)
            {
                if (i == j) continue;
                float dx = samples[i].X - samples[j].X;
                float dy = samples[i].Y - samples[j].Y;
                float d2 = dx * dx + dy * dy;
                if (d2 < nearestSq) nearestSq = d2;
            }
            if (nearestSq < 20f * 20f) overlappedPairs++;
        }
        if (overlappedPairs > samples.Count / 10)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Too many tightly stacked spawns: {overlappedPairs}/{samples.Count} within 20px.");
            return 8053;
        }

        // 2. Natural matched-level combat sanity (zero stat overrides):
        //    (a) Lv3 Citizen with skills vs natural Lv3 WorldMonster: real multi-second fight, takes threat damage yet wins
        //    (b) Lv50 Geared Hero vs natural Lv46..56 WorldMonster: survives opening Stun burst & deals >150 HP damage back!
        MonsterTemplate starterMob = catalog.GetMonster(1) ?? catalog.AllMonsters[1]; // Oc sen Lv 3
        RwTmxMap arena = CreateFlatMap(64, 64, 24);
        using var combatWorld = new SimWorld { MatchSeed = 80855 };
        combatWorld.BindRealmCatalog(catalog);
        combatWorld.Initialize(arena, null, fogEnabled: false);
        combatWorld.SkillCombat.AutoCastEnabled = true;
        int sid = combatWorld.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 500f, 500f, 20, 20, initialRations: 200f, initialAlloy: 100f);
        int citIdx = combatWorld.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 20, 740f, 500f, seedSalt: 7);
        ref VisualCitizenSlot cit = ref combatWorld.Colony.Citizens[citIdx];
        cit.JobId = CitizenJobKind.MilitiaSoldier;
        ActorProgressionSystem.InitNewbornOrNovice(combatWorld.Actors, ref cit, citIdx, 80855, 7L);
        GenderGearResolver.ApplyClassDefaults(catalog, ref cit.Profile, ClassId.KiemKhach, cit.Profile.GenderEnum);
        cit.Profile.Level = 3;
        ActorProgressionSystem.AutoAllocateSkills(catalog, ref cit.Profile, 7);
        ActorProgressionSystem.RecomputeStats(ref cit.Profile, out int citMaxHp);
        cit.MaxHp = citMaxHp;
        cit.Hp = citMaxHp;

        int mobSlot = combatWorld.WorldEcology.Monsters.Spawn(starterMob, 770f, 500f, 0, 0, useOriginalBossStats: false);
        double mobNaturalHp = combatWorld.WorldEcology.Monsters.MaxHp[mobSlot];
        float mobNaturalAtk = combatWorld.WorldEcology.Monsters.Attack[mobSlot];

        combatWorld.Colony.TryCommandCitizenHuntWorldMonster(combatWorld, citIdx, mobSlot);
        float citMinHp = cit.Hp;
        int citTicks = 0;
        for (int t = 0; t < 600 && combatWorld.WorldEcology.Monsters.IsAliveSlot(mobSlot); t++)
        {
            combatWorld.Step(1f / 30f);
            citTicks++;
            citMinHp = MathF.Min(citMinHp, cit.Hp);
        }

        float citDamageTaken = citMaxHp - citMinHp;
        if (combatWorld.WorldEcology.Monsters.IsAliveSlot(mobSlot) || cit.Alive == 0 || citDamageTaken < 20f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Natural Lv3 Citizen (Hp={cit.Hp:F0}/{citMaxHp}, minHp={citMinHp:F0}, Atk={cit.Profile.Attack}, ticks={citTicks}) failed balanced duel vs Lv3 mob (Hp={mobNaturalHp:F0}, Atk={mobNaturalAtk:F1}, dmgTaken={citDamageTaken:F0}).");
            return 8054;
        }

        // Check mid/high tier encounter parity (Lv50 geared hero vs Lv46..56 natural mob)
        MonsterTemplate midMob = catalog.AllMonsters[0];
        for (int m = 0; m < catalog.AllMonsters.Length; m++)
        {
            int eff = WorldMonsterStore.ResolveEffectiveLevel(catalog.AllMonsters[m]);
            if (!catalog.AllMonsters[m].IsBoss && eff >= 46 && eff <= 56 && catalog.AllMonsters[m].Ai.CanMove)
            {
                midMob = catalog.AllMonsters[m];
                break;
            }
        }
        int midMobSlot = combatWorld.WorldEcology.Monsters.Spawn(midMob, 790f, 650f, 0, 2, useOriginalBossStats: false);
        int heroIdx = combatWorld.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 24, 760f, 650f, seedSalt: 99);
        ref VisualCitizenSlot hero = ref combatWorld.Colony.Citizens[heroIdx];
        hero.JobId = CitizenJobKind.MilitiaSoldier;
        ActorProgressionSystem.InitNewbornOrNovice(combatWorld.Actors, ref hero, heroIdx, 80855, 99L);
        GenderGearResolver.ApplyClassDefaults(catalog, ref hero.Profile, ClassId.KiemKhach, hero.Profile.GenderEnum);
        hero.Profile.Level = 50;
        hero.Profile.UnspentSkillPts = 49;
        ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, combatWorld.Actors.GearTiers, ref hero.Profile, 99, isCitizen: true);
        ActorProgressionSystem.AutoAllocateSkills(catalog, ref hero.Profile, 99);
        ActorProgressionSystem.RecomputeStats(ref hero.Profile, out int heroMaxHp);
        hero.MaxHp = heroMaxHp;
        hero.Hp = heroMaxHp;

        combatWorld.Colony.TryCommandCitizenHuntWorldMonster(combatWorld, heroIdx, midMobSlot);
        float heroMinHp = hero.Hp;
        int heroTicks = 0;
        for (int t = 0; t < 900 && combatWorld.WorldEcology.Monsters.IsAliveSlot(midMobSlot) && hero.Alive != 0; t++)
        {
            combatWorld.Step(1f / 30f);
            heroTicks++;
            heroMinHp = MathF.Min(heroMinHp, hero.Hp);
        }

        float heroDamageTaken = heroMaxHp - heroMinHp;
        if (combatWorld.WorldEcology.Monsters.IsAliveSlot(midMobSlot) || hero.Alive == 0 || heroDamageTaken < 150f)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Lv50 Hero vs Lv{combatWorld.WorldEcology.Monsters.Level[midMobSlot]} mob mismatch (mobAlive={combatWorld.WorldEcology.Monsters.IsAliveSlot(midMobSlot)}, heroHp={hero.Hp:F0}/{heroMaxHp}, minHp={heroMinHp:F0}, ticks={heroTicks}, dmgTaken={heroDamageTaken:F0}).");
            return 8055;
        }

        // Verify distant/out-of-band manual monster attack order commits to target instead of reverting to village farm
        RwTmxMap farMap = CreateFlatMap(160, 160, 24);
        using var farWorld = new SimWorld { MatchSeed = 80857 };
        farWorld.BindRealmCatalog(catalog);
        farWorld.Initialize(farMap, null, fogEnabled: false);
        int farSid = farWorld.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 500f, 500f, 20, 20, initialRations: 200f, initialAlloy: 100f);
        int farCitIdx = farWorld.Colony.SpawnVisualCitizen(0, (ushort)farSid, CitizenGender.Female, ageYears: 23, 2300f, 2300f, seedSalt: 17);
        ref VisualCitizenSlot farCit = ref farWorld.Colony.Citizens[farCitIdx];
        farCit.JobId = CitizenJobKind.FarmerGatherer;
        ActorProgressionSystem.InitNewbornOrNovice(farWorld.Actors, ref farCit, farCitIdx, 80857, 17L);
        GenderGearResolver.ApplyClassDefaults(catalog, ref farCit.Profile, ClassId.KiemKhach, farCit.Profile.GenderEnum);
        farCit.Profile.Level = 4;
        ActorProgressionSystem.RecomputeStats(ref farCit.Profile, out int farCitMaxHp);
        farCit.MaxHp = farCitMaxHp;
        farCit.Hp = farCitMaxHp;

        int farMobSlot = farWorld.WorldEcology.Monsters.Spawn(midMob, 2500f, 2420f, 0, 2, useOriginalBossStats: false);
        float startDistToMob = MathF.Sqrt((farCit.PosX - 2500f) * (farCit.PosX - 2500f) + (farCit.PosY - 2420f) * (farCit.PosY - 2420f));
        if (!farWorld.Colony.TryCommandCitizenHuntWorldMonster(farWorld, farCitIdx, farMobSlot))
        {
            Console.Error.WriteLine("[FAIL] Realm-08 Balance: TryCommandCitizenHuntWorldMonster rejected valid far monster order.");
            return 8057;
        }
        for (int t = 0; t < 25; t++)
        {
            farWorld.Step(1f / 30f);
            if (farCit.State == CitizenState.FarmResource)
            {
                Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Manual far-hunt reverted to FarmResource on tick {t + 1} (tgt=({farCit.TargetX:F1},{farCit.TargetY:F1})).");
                return 8058;
            }
        }
        float endDistToMob = MathF.Sqrt(
            (farCit.PosX - farWorld.WorldEcology.Monsters.PosX[farMobSlot]) * (farCit.PosX - farWorld.WorldEcology.Monsters.PosX[farMobSlot]) +
            (farCit.PosY - farWorld.WorldEcology.Monsters.PosY[farMobSlot]) * (farCit.PosY - farWorld.WorldEcology.Monsters.PosY[farMobSlot]));
        if (endDistToMob >= startDistToMob - 20f || (farCit.State != CitizenState.AutoHuntMonster && farCit.State != CitizenState.Attack))
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Manual far-hunt failed to advance toward monster (st={farCit.State}, dist {startDistToMob:F1}->{endDistToMob:F1}, pos=({farCit.PosX:F1},{farCit.PosY:F1})).");
            return 8059;
        }

        // Verify dense map spawn scaling (>= 900 on 220x220)
        if (samples.Count < 900)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Balance: Monster density on 220x220 too low ({samples.Count} < 900).");
            return 8056;
        }

        Console.WriteLine($"  [OK] Radial & Combat Balance: count={samples.Count}, Q1..Q4 Lv=[{q1Lv:F1}, {q2Lv:F1}, {q3Lv:F1}, {q4Lv:F1}], Boss nearMin={minBossLvNear}/farMax={maxBossLvFar}, Overlap={overlappedPairs}/{samples.Count}, Lv3(-{citDamageTaken:F0}/{citMaxHp}, {citTicks}t) beat Lv3({mobNaturalHp:F0}HP/{mobNaturalAtk:F0}Atk), Lv50(-{heroDamageTaken:F0}/{heroMaxHp}, {heroTicks}t) beat Lv{combatWorld.WorldEcology.Monsters.Level[midMobSlot]}({combatWorld.WorldEcology.Monsters.MaxHp[midMobSlot]:F0}HP)");
        return 0;
    }

    private static int VerifyCarcassMeatThenBonesLifecycle(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        // 1. Validate PNG atlas packing & distinct Meat vs Bones sprite emission
        var packer = new RealmSpriteAtlasPacker(RealmSpriteAtlasPacker.DefaultPageSize, RealmSpriteAtlasPacker.DefaultPadding, allocatePixels: false);
        var handles = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        int shadowHandle = -1;
        string shadowPath = RealmVfsBridge.ResolveCharacterPath(catalog.ClassesConfig.ShadowFile);
        if (vfs.Exists(shadowPath))
        {
            byte[] sb = vfs.ReadAllBytes(shadowPath);
            if (RealmSpriteAtlasPacker.TryReadPngDimensions(sb, out int sw, out int sh) &&
                packer.TryPack(ReadOnlySpan<byte>.Empty, sw, sh, out int shId, out _))
                shadowHandle = shId;
        }

        int carcassPngCount = 0;
        TryPackWorldSprite(vfs, packer, handles, "objects/carcass_meat.png", ref carcassPngCount);
        TryPackWorldSprite(vfs, packer, handles, "objects/carcass_bones.png", ref carcassPngCount);
        if (carcassPngCount != 2 || shadowHandle < 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Carcass: Missing carcass pixel-art PNGs: count={carcassPngCount}, shadow={shadowHandle}");
            return 8060;
        }

        var painter = new RealmWorldEntityPainter();
        painter.BindFromAtlas(catalog, packer, rel =>
        {
            string full = RealmVfsBridge.ResolveWorldPath(rel);
            return handles.TryGetValue(full, out int h) ? h : -1;
        }, shadowHandle);

        Span<RealmQuadEmit> meatQuads = stackalloc RealmQuadEmit[4];
        Span<RealmQuadEmit> boneQuads = stackalloc RealmQuadEmit[4];
        int mq = 0, bq = 0;
        painter.EmitCarcass(CarcassStage.Meat, 200f, 200f, 1.0f, meatQuads, ref mq);
        painter.EmitCarcass(CarcassStage.Bones, 200f, 200f, 1.0f, boneQuads, ref bq);
        if (mq < 2 || bq < 2 ||
            !ValidateQuadBounds(in meatQuads[1], "CarcassMeat") ||
            !ValidateQuadBounds(in boneQuads[1], "CarcassBones") ||
            (meatQuads[1].U0 == boneQuads[1].U0 && meatQuads[1].V0 == boneQuads[1].V0))
        {
            Console.Error.WriteLine("[FAIL] Realm-08 Carcass: Meat and Bones emitted invalid or identical UV quads.");
            return 8061;
        }

        // 2. End-to-end Kill -> Meat -> Harvest -> Bones -> Harvest -> Removed + v15 Save/Load check
        RwTmxMap map = CreateFlatMap(80, 80, 24);
        using var world = new SimWorld { MatchSeed = 80866 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, null, fogEnabled: false);
        world.SkillCombat.AutoCastEnabled = false;

        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.HamletT1, SettlementProfession.GranaryStead, 600f, 600f, 25, 25, initialRations: 50f, initialAlloy: 20f);
        int gathererIdx = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, ageYears: 22, 740f, 600f, seedSalt: 11);
        ref VisualCitizenSlot gatherer = ref world.Colony.Citizens[gathererIdx];
        gatherer.JobId = CitizenJobKind.FarmerGatherer;
        InitNewbornOrNovice(80866, world.Actors, ref gatherer, gathererIdx);
        GenderGearResolver.ApplyClassDefaults(catalog, ref gatherer.Profile, ClassId.KiemKhach, gatherer.Profile.GenderEnum);
        ActorProgressionSystem.RecomputeStats(ref gatherer.Profile, out int gHp);
        gatherer.MaxHp = gHp;
        gatherer.Hp = gHp;
        gatherer.State = CitizenState.FarmResource;

        MonsterTemplate mobTpl = catalog.GetMonster(1) ?? catalog.AllMonsters[1];
        int mSlot = world.WorldEcology.Monsters.Spawn(mobTpl, 780f, 600f, 0, 0, useOriginalBossStats: false);
        world.WorldEcology.Monsters.RespawnSec[mSlot] = 999f;

        // Slay monster -> must drop active Meat carcass at monster position
        bool killed = world.WorldEcology.ApplyDamage(world, mSlot, 5000.0,
            ActorBuffCooldownStore.CitizenToActorIndex(gathererIdx), 0u, attackerTeam: 0, isCrit: false);
        if (!killed || world.WorldEcology.Carcasses.ActiveCount != 1)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Carcass: Monster death failed to drop Meat carcass (killed={killed}, count={world.WorldEcology.Carcasses.ActiveCount}).");
            return 8062;
        }

        int cSlot = world.WorldEcology.Carcasses.ActiveSlots[0];
        if (world.WorldEcology.Carcasses.Stage[cSlot] != CarcassStage.Meat)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Carcass: Dropped carcass did not start in Meat stage ({world.WorldEcology.Carcasses.Stage[cSlot]}).");
            return 8063;
        }

        float startRations = world.Colony.Settlements.StockRations[sid];
        float startAlloy = world.Colony.Settlements.StockAlloy[sid];
        double startCredits = world.Economy.GetTeam(0).Credits;

        bool sawMeatHarvested = false;
        bool sawBonesTransition = false;
        bool sawSaveRoundtripDuringBones = false;
        bool sawDepleted = false;

        for (int t = 0; t < 1800; t++)
        {
            if ((t % 60) == 0)
            {
                gatherer.Hunger = 10f;
                gatherer.Fatigue = 10f;
            }
            world.Step(1f / 30f);

            WorldCarcassStore cs = world.WorldEcology.Carcasses;
            if (cs.Active[cSlot] != 0)
            {
                if (cs.Stage[cSlot] == CarcassStage.Meat && cs.MeatRemaining[cSlot] < cs.MeatMax[cSlot])
                    sawMeatHarvested = true;
                if (cs.Stage[cSlot] == CarcassStage.Bones)
                {
                    if (!sawSaveRoundtripDuringBones)
                    {
                        using var sms = new MemoryStream();
                        using (var bw = new BinaryWriter(sms, System.Text.Encoding.UTF8, leaveOpen: true))
                            world.WorldEcology.ExportCarcasses(bw);
                        sms.Position = 0;
                        using var loaded = new SimWorld { MatchSeed = 80866 };
                        loaded.BindRealmCatalog(catalog);
                        loaded.Initialize(map, null, fogEnabled: false);
                        using (var br = new BinaryReader(sms, System.Text.Encoding.UTF8, leaveOpen: true))
                            loaded.WorldEcology.ImportCarcasses(br);
                        if (loaded.WorldEcology.Carcasses.ActiveCount != 1 ||
                            loaded.WorldEcology.Carcasses.Stage[loaded.WorldEcology.Carcasses.ActiveSlots[0]] != CarcassStage.Bones)
                        {
                            Console.Error.WriteLine("[FAIL] Realm-08 Carcass: Save/Load lost carcass Bones stage!");
                            return 8064;
                        }
                        sawSaveRoundtripDuringBones = true;
                    }
                    sawBonesTransition = true;
                }
            }
            else if (sawBonesTransition)
            {
                sawDepleted = true;
                break;
            }
        }

        float gainRations = world.Colony.Settlements.StockRations[sid] - startRations;
        float gainAlloy = world.Colony.Settlements.StockAlloy[sid] - startAlloy;
        double gainCredits = world.Economy.GetTeam(0).Credits - startCredits;

        if (!sawMeatHarvested || !sawBonesTransition || !sawDepleted || gainRations <= 5f || gainAlloy <= 3f || gainCredits <= 2.0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-08 Carcass: Lifecycle incomplete meat={sawMeatHarvested}, bones={sawBonesTransition}, depleted={sawDepleted}, +rations={gainRations:F1}, +alloy={gainAlloy:F1}, +credits={gainCredits:F1}");
            return 8065;
        }

        Console.WriteLine($"  [OK] Carcass Lifecycle & Visuals: 24x24 Meat->Bones PNGs + v15 Save/Load + Villager Harvest (+{gainRations:F1} Rations -> Bones -> +{gainAlloy:F1} Alloy, +{gainCredits:F1} Cr, clean removal)");
        return 0;
    }

    private static void InitNewbornOrNovice(int combatWorldSeed, ActorProfileStore actors, ref VisualCitizenSlot u, int idx)
        => ActorProgressionSystem.InitNewbornOrNovice(actors, ref u, idx, combatWorldSeed, idx + 1L);
}
