using System;
using AetherCrown.IO;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore;
using AetherCrown.SimCore.Actors;
using AetherCrown.SimCore.Colony;
using AetherCrown.Units;

namespace AetherCrown.Tests;

internal static partial class RealmPhase04ActorProgressionTests
{
    private static int VerifyPotentialAttributesParityAndConversions(RwAssetVfs vfs, RealmMasterCatalog catalog)
    {
        var reg = new RwUnitRegistry(vfs);
        reg.LoadAll(includeVoidLeviathans: false, includeHardcodedVanilla: false);
        RwTmxMap map = CreateFlatTestMap(64, 64, 24);
        using var world = new SimWorld { MatchSeed = 90944 };
        world.BindRealmCatalog(catalog);
        world.Initialize(map, reg, fogEnabled: false);

        int sid = world.Colony.Settlements.CreateSettlement(
            0, SettlementTier.HamletT1, SettlementProfession.GranaryStead,
            500f, 500f, 20, 20, initialRations: 300f, initialAlloy: 200f);
        int citIdx = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 24, 520f, 520f, seedSalt: 7);
        ref VisualCitizenSlot c = ref world.Colony.Citizens[citIdx];

        GenderGearResolver.ApplyClassDefaults(catalog, ref c.Profile, ClassId.KiemKhach, CharacterGender.Male);
        ActorProgressionSystem.InitDefaultAttributes(ref c.Profile);
        if (c.Profile.Strength != 25 || c.Profile.Agility != 20 || c.Profile.Spirit != 10 || c.Profile.Health != 25 || c.Profile.Luck != 10)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Lv1 KiemKhach base attributes mismatch.");
            return 4061;
        }
        while (c.Profile.Level < 10)
            ActorProgressionSystem.GrantCitizenExp(world, citIdx, c.Profile.ExpToNext);
        if (c.Profile.UnspentStatPts != 0 || c.Profile.Strength != 61 || c.Profile.Agility != 38 || c.Profile.Spirit != 19 || c.Profile.Health != 43 || c.Profile.Luck != 19)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: Lv10 KiemKhach auto-allocated attributes mismatch ({c.Profile.Strength}/{c.Profile.Agility}/{c.Profile.Spirit}/{c.Profile.Health}/{c.Profile.Luck}).");
            return 4062;
        }

        // Task-first career switching without manual job pre-assignment
        if (!world.Colony.TryCommandCitizenWorkState(world, citIdx, CitizenState.FarmResource, CitizenJobKind.FarmerGatherer) || c.JobId != CitizenJobKind.FarmerGatherer)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Task-first career switch to FarmerGatherer failed.");
            return 4063;
        }
        for (int s = 0; s < 180; s++) world.Step(1f / 10f);
        int farmLvBefore = world.Colony.GetCitizenCareerLevel(citIdx, CitizenJobKind.FarmerGatherer);
        float farmXpBefore = world.Colony.GetCitizenCareerXp(citIdx, CitizenJobKind.FarmerGatherer);
        if (farmLvBefore <= 1 && farmXpBefore <= 0f)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Farming task did not accumulate farming career XP.");
            return 4064;
        }
        if (!world.Colony.TryCommandCitizenWorkState(world, citIdx, CitizenState.AutoHuntMonster, CitizenJobKind.MilitiaSoldier) || c.JobId != CitizenJobKind.MilitiaSoldier)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Direct switch to Soldier/Combat task failed.");
            return 4065;
        }
        if (world.Colony.GetCitizenCareerLevel(citIdx, CitizenJobKind.FarmerGatherer) != farmLvBefore ||
            MathF.Abs(world.Colony.GetCitizenCareerXp(citIdx, CitizenJobKind.FarmerGatherer) - farmXpBefore) > 0.01f)
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Farming career progression was lost after task switch.");
            return 4066;
        }

        // Unified Citizen == Soldier stats check
        int parityCit = world.Colony.SpawnVisualCitizen(0, (ushort)sid, CitizenGender.Male, ageYears: 24, 560f, 520f, seedSalt: 19);
        ref var pc = ref world.Colony.Citizens[parityCit];
        UnitHandle hKnight = world.SpawnUnitByDef(reg.GetUnit("hum_knight")!, 600f, 520f, 0, builtInstant: true);
        pc.Profile = world.Actors.UnitProfiles[hKnight.Index];
        pc.Profile.Flags = (byte)ActorProfileFlags.IsCitizen;
        ActorProgressionSystem.RecomputeStats(ref pc.Profile, out int pHp);
        pc.MaxHp = ActorProgressionSystem.ComputeCitizenTargetMaxHp(in pc, pHp);
        if (MathF.Abs(pc.MaxHp - world.Store.MaxHp[hKnight.Index]) > 1f || pc.Profile.Attack != world.Actors.UnitProfiles[hKnight.Index].Attack)
        {
            Console.Error.WriteLine($"[FAIL] Realm-04: Citizen/Soldier stat parity mismatch (cit={pc.MaxHp}/{pc.Profile.Attack}, sol={world.Store.MaxHp[hKnight.Index]}/{world.Actors.UnitProfiles[hKnight.Index].Attack}).");
            return 4067;
        }

        // Lossless bidirectional Citizen <-> Soldier conversion
        ActorProfileData beforeMob = c.Profile;
        byte ageBefore = c.AgeYears;
        if (!world.Colony.TryConvertCitizenToSoldierUnit(world, citIdx, out UnitHandle mobH) || !world.Store.IsAlive(mobH))
        {
            Console.Error.WriteLine("[FAIL] Realm-04: TryConvertCitizenToSoldierUnit failed.");
            return 4068;
        }
        ref readonly var solProf = ref world.Actors.UnitProfiles[mobH.Index];
        if (solProf.Level != beforeMob.Level || solProf.Strength != beforeMob.Strength || solProf.Attack != beforeMob.Attack ||
            solProf.GetCareerLevel(0) != beforeMob.GetCareerLevel(0))
        {
            Console.Error.WriteLine("[FAIL] Realm-04: Citizen->Soldier conversion dropped profile stats or career mastery.");
            return 4069;
        }
        if (!world.Colony.TryConvertSoldierUnitToCitizen(world, mobH.Index, out int retCit) || world.Store.IsAlive(mobH) ||
            world.Colony.Citizens[retCit].AgeYears != ageBefore ||
            world.Colony.Citizens[retCit].Profile.Strength != beforeMob.Strength ||
            world.Colony.Citizens[retCit].Profile.GetCareerLevel(0) != beforeMob.GetCareerLevel(0))
        {
            Console.Error.WriteLine("[FAIL] Realm-04: TryConvertSoldierUnitToCitizen failed to restore citizen state.");
            return 4070;
        }

        Console.WriteLine("  [OK] +5 Potential/Lv, Citizen==Soldier Parity, Task-First Careers & Citizen<->Soldier Roundtrip verified");
        return 0;
    }
}
