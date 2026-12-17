using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AetherCrown.IO;
using AetherCrown.RealmData;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Colony;
using AetherCrown.SimCore.Command;
using AetherCrown.SimCore.Actors;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static partial class RealmPhase04ActorProgressionTests
{
    public static int Run()
    {
        Console.WriteLine("=== Phase Realm-04 Tests (SoA Actor Profile, Random Gender Lock, Lv1->100+ Auto-Skill/Gear/Mount/Pet, 0-Alloc) ===");
        var sw = Stopwatch.StartNew();

        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        using RwAssetVfs vfs = RwAssetVfs.AutoDetect(root, Directory.GetCurrentDirectory());
        RealmMasterCatalog catalog = RealmMasterCatalog.Load(vfs);

        // 1. Struct layout & unmanaged 0-alloc guarantee
        int actorBytes = Marshal.SizeOf<ActorProfileData>();
        if (RuntimeHelpers.IsReferenceOrContainsReferences<ActorProfileData>() || actorBytes > 96)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: ActorProfileData must be blittable value type <= 96B, got {actorBytes}B");
            return 4001;
        }
        int maxVis = ColonySimulationSystem.MaxVisualCitizens;
        if (maxVis < 512)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: MaxVisualCitizens expected >= 512, got {maxVis}");
            return 4002;
        }

        // 2. Random Gender Determinism (200 citizens, 40-60% balance, 100% identical replay on same seed)
        int rGender = VerifyRandomGenderDeterminism(catalog);
        if (rGender != 0) return rGender;

        // 3. 100% Gender-Locked Gear across all 5 classes x 2 genders x Lv 1..100 + Counterpart Switch + ManualGearLock
        int rGear = VerifyGenderLockedGearAllLevels(catalog);
        if (rGear != 0) return rGear;

        // 4. Auto-Level & Auto-Skill from Lv 1 -> 10, 25, 50, 80, 100 + Citizen->Officer 100% preservation + Unit/Commander mapping
        int rProg = VerifyAutoLevelSkillAndIntegration(vfs, catalog);
        if (rProg != 0) return rProg;

        // 5. Zero-Allocation Hot Path (500 actors GrantExp + AutoAllocateSkills + ApplyEquipmentProgressionForLevel)
        int rAlloc = VerifyZeroAllocHotPath(catalog);
        if (rAlloc != 0) return rAlloc;

        // 6. Primary Attributes (+5 potential/lv), Citizen==Soldier Stat Parity, Task-First Careers & Citizen<->Soldier Roundtrip
        int rUni = VerifyPotentialAttributesParityAndConversions(vfs, catalog);
        if (rUni != 0) return rUni;

        Console.WriteLine($"[PASS] Phase Realm-04 verified in {sw.ElapsedMilliseconds}ms: ActorProfileData={actorBytes}B (0-ref), MaxVisualCitizens={ColonySimulationSystem.MaxVisualCitizens}, 200-citizen gender determinism OK, 5x2x100 gender-lock OK, auto-skill/mount/pet/officer preservation OK, +5pt/Citizen=Soldier/TaskCareer OK, 500-actor 0B alloc OK.");
        return 0;
    }

    private static int VerifyRandomGenderDeterminism(RealmMasterCatalog catalog)
    {
        const int count = 200;
        const int seed = 202604;
        RwTmxMap map = CreateFlatTestMap(96, 96, 24);

        byte[] seqA = new byte[count];
        byte[] seqB = new byte[count];
        int males = 0, females = 0;

        for (int run = 0; run < 2; run++)
        {
            using var world = new SimWorld { MatchSeed = seed };
            world.BindRealmCatalog(catalog);
            world.Initialize(map, null, fogEnabled: false);
            int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.CitadelT3, SettlementProfession.GranaryStead, 600f, 600f, 25, 25);

            for (int i = 0; i < count; i++)
            {
                int idx = world.Colony.SpawnVisualCitizenRandomGender(0, (ushort)sid, ageYears: 20, 600f + (i % 10) * 14f, 600f + (i / 10) * 14f, seedSalt: i * 7L);
                if (idx < 0)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-04: Failed to spawn citizen #{i} (cap={ColonySimulationSystem.MaxVisualCitizens})");
                    return 4010;
                }
                ref readonly var c = ref world.Colony.Citizens[idx];
                byte expectedActorGender = c.Gender == CitizenGender.Female ? (byte)CharacterGender.Female : (byte)CharacterGender.Male;
                if (c.Profile.Enabled == 0 || c.Profile.Gender != expectedActorGender || c.Profile.Level != 1)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-04: Citizen #{i} gender/level sync mismatch (citG={c.Gender}, actorG={c.Profile.Gender}, lv={c.Profile.Level})");
                    return 4011;
                }
                if (run == 0)
                {
                    seqA[i] = c.Profile.Gender;
                    if (c.Profile.Gender == (byte)CharacterGender.Male) males++;
                    else females++;
                }
                else
                {
                    seqB[i] = c.Profile.Gender;
                }
            }
        }

        if (males < 80 || males > 120 || females < 80 || females > 120)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: Gender balance outside 40-60% for 200 citizens: males={males}, females={females}");
            return 4012;
        }
        for (int i = 0; i < count; i++)
        {
            if (seqA[i] != seqB[i])
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Gender sequence non-deterministic at index {i} ({seqA[i]} vs {seqB[i]})");
                return 4013;
            }
        }
        Console.WriteLine($"  [OK] Random Gender Determinism: 200 citizens -> Male={males}, Female={females} (100% identical across runs)");
        return 0;
    }

    private static int VerifyGenderLockedGearAllLevels(RealmMasterCatalog catalog)
    {
        var store = new ActorProfileStore();
        store.BindCatalog(catalog);
        ActorGearTierTable tiers = store.GearTiers!;

        for (int cls = 0; cls < 5; cls++)
        {
            for (int gVal = 1; gVal <= 2; gVal++)
            {
                var gender = (CharacterGender)gVal;
                ActorProfileData actor = default;
                actor.Enabled = 1;
                actor.Level = 1;
                actor.ExpToNext = ActorProgressionSystem.ComputeExpToNext(1);
                actor.ClanSkillId = ActorProfileData.NoClanSkill;
                GenderGearResolver.ApplyClassDefaults(catalog, ref actor, (ClassId)cls, gender);

                int variantSeed = cls * 1009 + gVal * 97 + 13;
                for (int lv = 1; lv <= 100; lv++)
                {
                    actor.Level = (byte)lv;
                    ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, tiers, ref actor, variantSeed, isCitizen: false);

                    if (!catalog.IsPartAllowedForGender(CharacterPartSlot.Head, actor.HeadId, gender) || catalog.GetPart(CharacterPartSlot.Head, actor.HeadId) == null ||
                        !catalog.IsPartAllowedForGender(CharacterPartSlot.Body, actor.BodyId, gender) || catalog.GetPart(CharacterPartSlot.Body, actor.BodyId) == null ||
                        !catalog.IsPartAllowedForGender(CharacterPartSlot.Leg, actor.LegId, gender) || catalog.GetPart(CharacterPartSlot.Leg, actor.LegId) == null ||
                        !catalog.IsPartAllowedForGender(CharacterPartSlot.Hat, actor.HatId, gender) || (actor.HatId >= 0 && catalog.GetPart(CharacterPartSlot.Hat, actor.HatId) == null) ||
                        !catalog.IsSkinAllowedForGender(actor.SkinIndex, gender) || (actor.SkinIndex >= 0 && catalog.GetSkin(actor.SkinIndex) == null) ||
                        catalog.GetWeapon(actor.ClassId, actor.WeaponStyleId) == null)
                    {
                        Console.Error.WriteLine($"[FAIL] Realm-04: Invalid/gender-violating gear at class={cls}, gender={gender}, lv={lv} (H={actor.HeadId}, B={actor.BodyId}, L={actor.LegId}, Hat={actor.HatId}, Skin={actor.SkinIndex}, Wp={actor.WeaponStyleId})");
                        return 4020;
                    }
                }

                // Verify TrySetPart rejects strictly opposite-gender part
                int[] oppIds = gender == CharacterGender.Male
                    ? catalog.PartFemaleIdsBySlot[(int)CharacterPartSlot.Body]
                    : catalog.PartMaleIdsBySlot[(int)CharacterPartSlot.Body];
                if (oppIds.Length > 0)
                {
                    short beforeBody = actor.BodyId;
                    if (GenderGearResolver.TrySetPart(catalog, ref actor, CharacterPartSlot.Body, (short)oppIds[0]) || actor.BodyId != beforeBody)
                    {
                        Console.Error.WriteLine($"[FAIL] Realm-04: TrySetPart allowed opposite-gender body {oppIds[0]} for {gender}");
                        return 4021;
                    }
                }

                // Verify SetGender counterpart conversion keeps 100% valid parts for the switched gender
                CharacterGender switched = gender == CharacterGender.Male ? CharacterGender.Female : CharacterGender.Male;
                GenderGearResolver.SetGender(catalog, ref actor, switched);
                if (!catalog.IsPartAllowedForGender(CharacterPartSlot.Head, actor.HeadId, switched) ||
                    !catalog.IsPartAllowedForGender(CharacterPartSlot.Body, actor.BodyId, switched) ||
                    !catalog.IsPartAllowedForGender(CharacterPartSlot.Leg, actor.LegId, switched) ||
                    !catalog.IsPartAllowedForGender(CharacterPartSlot.Hat, actor.HatId, switched) ||
                    !catalog.IsSkinAllowedForGender(actor.SkinIndex, switched))
                {
                    Console.Error.WriteLine($"[FAIL] Realm-04: SetGender counterpart conversion produced invalid part for {switched}");
                    return 4022;
                }

                // Verify ManualGearLock prevents auto-progression overwrite
                short lockedHead = actor.HeadId;
                byte lockedEnh = actor.EnhanceLevel;
                actor.SetManualGearLock(true);
                actor.Level = 1;
                ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, tiers, ref actor, variantSeed, isCitizen: false);
                if (actor.HeadId != lockedHead || actor.EnhanceLevel != lockedEnh)
                {
                    Console.Error.WriteLine("[FAIL] Realm-04: ManualGearLock was overwritten by ApplyEquipmentProgressionForLevel");
                    return 4023;
                }
            }
        }
        Console.WriteLine("  [OK] 100% Gender-Locked Gear: 5 classes x 2 genders x Lv 1..100 + counterpart switch + ManualGearLock verified");
        return 0;
    }

    private static int VerifyAutoLevelSkillAndIntegration(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        RwTmxMap map = CreateFlatTestMap(96, 96, 24);
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);

        using var world = new SimWorld { MatchSeed = 5150 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, reg, fogEnabled: false);

        int sid = world.Colony.Settlements.CreateSettlement(0, SettlementTier.CitadelT3, SettlementProfession.GranaryStead, 600f, 600f, 25, 25);
        int citIdx = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Female, ageYears: 20, 620f, 620f, seedSalt: 42);
        if (citIdx < 0) return 4030;

        ref VisualCitizenSlot cit = ref world.Colony.Citizens[citIdx];
        if (cit.Profile.Level != 1 || cit.Profile.SkillLv0 < 1 || cit.Profile.EnhanceLevel != 0 || cit.Profile.MountIndex != -1 || cit.Profile.PetIndex != -1)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: Lv1 citizen initial state invalid (lv={cit.Profile.Level}, s0={cit.Profile.SkillLv0}, enh={cit.Profile.EnhanceLevel}, mnt={cit.Profile.MountIndex}, pet={cit.Profile.PetIndex})");
            return 4031;
        }

        byte[] checkpoints = { 10, 25, 50, 80, 100 };
        int prevTotalSkills = cit.Profile.GetTotalSkillLevels();
        for (int c = 0; c < checkpoints.Length; c++)
        {
            byte targetLv = checkpoints[c];
            while (cit.Profile.Level < targetLv)
            {
                uint need = cit.Profile.ExpToNext - cit.Profile.Exp;
                ActorProgressionSystem.GrantCitizenExp(world, citIdx, need);
            }

            if (cit.Profile.Level != targetLv)
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Expected Lv {targetLv}, got {cit.Profile.Level}");
                return 4032;
            }

            // Validate every skill obeys RequiredLevelsByLevel
            SkillDefinition[] classSkills = catalog.GetClassSkills(cit.Profile.ClassId);
            for (int i = 0; i < classSkills.Length; i++)
            {
                SkillDefinition sk = classSkills[i];
                byte slv = cit.Profile.GetSkillLevel(sk.SkillId);
                int unlockReq = ActorProgressionSystem.RequiredLevelForNext(sk, 0);
                if (unlockReq <= targetLv && slv < 1)
                {
                    Console.Error.WriteLine($"[FAIL] Realm-04: Skill {sk.Key} (unlockReq={unlockReq}) failed to auto-unlock at Lv {targetLv}");
                    return 4033;
                }
                if (slv > 0)
                {
                    int reqForCur = ActorProgressionSystem.RequiredLevelForNext(sk, slv - 1);
                    if (reqForCur > targetLv)
                    {
                        Console.Error.WriteLine($"[FAIL] Realm-04: Skill {sk.Key} Lv {slv} requires actor Lv {reqForCur} > {targetLv}");
                        return 4034;
                    }
                }
            }

            int totalSkills = cit.Profile.GetTotalSkillLevels();
            if (totalSkills <= prevTotalSkills)
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Total skill levels did not increase at Lv {targetLv} ({prevTotalSkills} -> {totalSkills})");
                return 4035;
            }
            prevTotalSkills = totalSkills;

            // Validate gear, enhance, mount, pet, clan skill milestones
            if (targetLv >= 20 && (cit.Profile.MountKind == (byte)MountCategory.None || cit.Profile.MountIndex < 0))
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Expected mount at Lv {targetLv}");
                return 4036;
            }
            if (targetLv >= 30 && (cit.Profile.EnhanceLevel < 9 || !cit.Profile.HasAuraPlus9 || cit.Profile.PetIndex < 0))
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Expected Enhance>=9 and Pet at Lv {targetLv} (enh={cit.Profile.EnhanceLevel}, pet={cit.Profile.PetIndex})");
                return 4037;
            }
            if (targetLv >= 45 && (cit.Profile.EnhanceLevel < 12 || cit.Profile.SkinIndex < 0 || cit.Profile.ClanSkillId == ActorProfileData.NoClanSkill || cit.Profile.ClanSkillLv < 1))
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Expected Enhance>=12, Skin and ClanSkill at Lv {targetLv}");
                return 4038;
            }
            if (targetLv >= 80 && cit.Profile.EnhanceLevel != 15)
            {
                Console.Error.WriteLine($"[FAIL] Realm-04: Expected Enhance==15 at Lv {targetLv}, got {cit.Profile.EnhanceLevel}");
                return 4039;
            }
        }

        // Drain LevelUp events
        Span<ActorLevelUpEvent> evBuf = stackalloc ActorLevelUpEvent[256];
        int drained = world.Actors.DrainLevelUpEvents(evBuf);
        if (drained < 99)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: Expected >= 99 LevelUp events from Lv1->100, got {drained}");
            return 4040;
        }

        // Citizen -> Officer promotion preserves 100% of ActorProfileData
        int promoCit = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 24, 650f, 650f, seedSalt: 99);
        while (world.Colony.Citizens[promoCit].Profile.Level < 25)
            ActorProgressionSystem.GrantCitizenExp(world, promoCit, world.Colony.Citizens[promoCit].Profile.ExpToNext);
        ActorProfileData beforePromo = world.Colony.Citizens[promoCit].Profile;
        int offCmdId = world.Commanders.CommissionOfficerFromCitizen(world, promoCit);
        if (offCmdId < 0)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: CommissionOfficerFromCitizen returned -1");
            return 4041;
        }
        int offUnitSlot = world.Commanders.Store.Commanders[offCmdId].UnitSlot;
        ref readonly var afterPromo = ref world.Actors.UnitProfiles[offUnitSlot];
        if (afterPromo.Gender != beforePromo.Gender || afterPromo.ClassId != beforePromo.ClassId ||
            afterPromo.Level != beforePromo.Level || afterPromo.HeadId != beforePromo.HeadId ||
            afterPromo.BodyId != beforePromo.BodyId || afterPromo.LegId != beforePromo.LegId ||
            afterPromo.WeaponStyleId != beforePromo.WeaponStyleId || afterPromo.EnhanceLevel != beforePromo.EnhanceLevel ||
            afterPromo.MountIndex != beforePromo.MountIndex || afterPromo.PetIndex != beforePromo.PetIndex ||
            afterPromo.GetTotalSkillLevels() != beforePromo.GetTotalSkillLevels())
        {
            Console.Error.WriteLine("[FAIL] Realm-04: CommissionOfficerFromCitizen did not preserve 100% of ActorProfileData");
            return 4042;
        }

        // Hero Commanders & RTS Units class mapping
        world.Commanders.BootstrapDefaultCommanders(world, 0);
        int vaelenSlot = world.Commanders.Store.Commanders[offCmdId + 1].UnitSlot;
        int lyraSlot = world.Commanders.Store.Commanders[offCmdId + 2].UnitSlot;
        int miraSlot = world.Commanders.Store.Commanders[offCmdId + 3].UnitSlot;
        if (world.Actors.UnitProfiles[vaelenSlot].ClassEnum != ClassId.KiemKhach ||
            world.Actors.UnitProfiles[lyraSlot].ClassEnum != ClassId.PhapSu ||
            world.Actors.UnitProfiles[miraSlot].ClassEnum != ClassId.CungThu)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Hero commander class mapping mismatch (Vaelen/Lyra/Mira)");
            return 4043;
        }

        UnitHandle hCleric = world.SpawnUnitByDef(reg.GetUnit("hum_cleric")!, 700f, 700f, 0, builtInstant: true);
        UnitHandle hArb = world.SpawnUnitByDef(reg.GetUnit("hum_arbalest")!, 730f, 700f, 0, builtInstant: true);
        UnitHandle hKnight = world.SpawnUnitByDef(reg.GetUnit("hum_knight")!, 760f, 700f, 0, builtInstant: true);
        if (world.Actors.UnitProfiles[hCleric.Index].ClassEnum != ClassId.PhapSu ||
            world.Actors.UnitProfiles[hArb.Index].ClassEnum != ClassId.CungThu ||
            world.Actors.UnitProfiles[hKnight.Index].ClassEnum != ClassId.ChienBinh)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: RTS unit -> actor class mapping mismatch");
            return 4044;
        }

        Console.WriteLine($"  [OK] Auto-Level/Skill/Mount/Pet + Officer Preservation + Commander/Unit mapping verified (Lv100 totalSkills={prevTotalSkills})");
        return 0;
    }

    private static int VerifyZeroAllocHotPath(RealmMasterCatalog catalog)
    {
        const int actorCount = 500;
        var store = new ActorProfileStore();
        store.BindCatalog(catalog);
        var actors = new ActorProfileData[actorCount];

        for (int i = 0; i < actorCount; i++)
        {
            actors[i].Enabled = 1;
            actors[i].Level = 1;
            actors[i].ExpToNext = ActorProgressionSystem.ComputeExpToNext(1);
            actors[i].ClanSkillId = ActorProfileData.NoClanSkill;
            actors[i].UnspentSkillPts = 1;
            var g = GenderGearResolver.RollDeterministicGender(999, 1, i);
            GenderGearResolver.ApplyClassDefaults(catalog, ref actors[i], (ClassId)(i % 5), g);
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref actors[i], i);
        }

        // Warmup JIT
        for (int i = 0; i < 16; i++)
        {
            ActorProgressionSystem.GrantExp(store, ref actors[i], 250u, i, isCitizen: false, i, 0, 0f, 0f, out _);
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref actors[i], i);
            ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, store.GearTiers, ref actors[i], i, isCitizen: false);
        }
        Span<ActorLevelUpEvent> evScratch = stackalloc ActorLevelUpEvent[256];
        store.DrainLevelUpEvents(evScratch);

        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        long t0 = Stopwatch.GetTimestamp();
        for (int i = 0; i < actorCount; i++)
        {
            ActorProgressionSystem.GrantExp(store, ref actors[i], 4500u, i * 17, isCitizen: (i & 1) == 0, i, 0, i * 2f, i * 2f, out _);
            ActorProgressionSystem.AutoAllocateSkills(catalog, ref actors[i], i * 17);
            ActorProgressionSystem.ApplyEquipmentProgressionForLevel(catalog, store.GearTiers, ref actors[i], i * 17, isCitizen: (i & 1) == 0);
            if (store.LevelUpEventCount >= 200)
                store.DrainLevelUpEvents(evScratch);
        }
        double elapsedMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        long allocDelta = allocAfter - allocBefore;

        if (allocDelta != 0)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: 500-actor progression hot path allocated {allocDelta} bytes (expected 0B)!");
            return 4050;
        }
        Console.WriteLine($"  [OK] 0-Alloc Hot Path: 500 actors GrantExp + AutoAllocateSkills + ApplyEquipmentProgressionForLevel -> {allocDelta}B in {elapsedMs:F3}ms");
        return 0;
    }

    private static RwTmxMap CreateFlatTestMap(int w, int h, int tilePx)
    {
        var map = new RwTmxMap
        {
            CustomDisplayName = "realm04_flat_test",
            Width = w,
            Height = h,
            TileWidth = tilePx,
            TileHeight = tilePx,
            TerrainGrid = new TileTerrainFlags[w * h],
            PassabilityGrid = new byte[w * h]
        };
        byte landMask = (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air) | (1 << (int)MovementType.Building));
        Array.Fill(map.PassabilityGrid, landMask);
        return map;
    }
}
