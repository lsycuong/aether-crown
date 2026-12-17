using System;
using AetherCrown.Map;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Actors;
using AetherCrown.Units;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    /// <summary>
    /// Converts an Adult/Elder Citizen into a full <see cref="UnitStore"/> Soldier while preserving 100%
    /// of <see cref="ActorProfileData"/> (Class, Gender, Level, Exp, Attributes, All 6 Career Levels,
    /// Skills, Gear, Enhance, Mount, Pet) and Citizen identity metadata for lossless roundtrip return.
    /// </summary>
    public bool TryConvertCitizenToSoldierUnit(SimWorld world, int citizenIdx, out UnitHandle spawnedUnit)
    {
        spawnedUnit = UnitHandle.Invalid;
        if ((uint)citizenIdx >= (uint)VisualCitizenCount) return false;
        ref var cit = ref Citizens[citizenIdx];
        if (cit.Alive == 0 || cit.AgeGroup == CitizenAgeGroup.Child || cit.State == CitizenState.Strike)
            return false;

        _boundWorld = world;
        CancelCitizenCurrentTask(citizenIdx, lockManualIdle: false);

        // Sync active career level into PackedCareerLevels before transfer
        if (cit.JobId >= CitizenJobKind.FarmerGatherer && cit.JobId <= CitizenJobKind.MilitiaSoldier)
            cit.Profile.SetCareerLevel((int)cit.JobId - 1, Math.Max((byte)1, cit.JobLevel));

        ActorProfileData preservedProfile = cit.Profile;
        if (preservedProfile.Enabled == 0)
            return false;

        ActorProgressionSystem.RecomputeStats(ref preservedProfile, out int derivedMaxHp);
        float hpRatio = cit.MaxHp > 0.01f ? Math.Clamp(cit.Hp / cit.MaxHp, 0.05f, 1f) : 1f;
        float moveSpeed = preservedProfile.MountKind != (byte)MountCategory.None && preservedProfile.MountIndex >= 0
            ? MathF.Max(56f, ActorProgressionSystem.ComputeMountMoveSpeed(world.Actors.Catalog, in preservedProfile))
            : MathF.Max(56f, cit.MoveSpeed);

        RwUnitDef? unitDef = ResolveSoldierDefForClass(world.Registry, preservedProfile.ClassEnum);
        if (unitDef != null)
        {
            spawnedUnit = world.Economy.SpawnFromDef(world, unitDef, cit.PosX, cit.PosY, cit.TeamId, builtInstant: true);
        }
        else
        {
            spawnedUnit = world.Store.Spawn(cit.PosX, cit.PosY, cit.TeamId, MovementType.Land, moveSpeed, 10f, MathF.Max(derivedMaxHp, cit.MaxHp));
        }
        if (!spawnedUnit.IsValid) return false;

        int uSlot = spawnedUnit.Index;
        preservedProfile.Flags = (byte)((preservedProfile.Flags & ~(byte)ActorProfileFlags.IsCitizen) | (byte)ActorProfileFlags.FromColonyCitizen);
        world.Actors.UnitProfiles[uSlot] = preservedProfile;
        world.Actors.UnitCivilianMetas[uSlot] = new SoldierCivilianMeta
        {
            HomeSettlementId = cit.HomeSettlementId,
            AgeYears = cit.AgeYears,
            DeathAgeThreshold = cit.DeathAgeThreshold,
            RaceId = cit.RaceId,
            Gender = (byte)cit.Gender,
            Pot0 = cit.Pot0,
            Pot1 = cit.Pot1,
            Pot2 = cit.Pot2,
            Pot3 = cit.Pot3,
            Pot4 = cit.Pot4,
            Pot5 = cit.Pot5,
            Valid = 1
        };

        float targetMaxHp = MathF.Max(200f, derivedMaxHp);
        world.Store.MaxHp[uSlot] = targetMaxHp;
        world.Store.Hp[uSlot] = targetMaxHp * hpRatio;
        world.Store.MaxSpeed[uSlot] = MathF.Max(world.Store.MaxSpeed[uSlot], moveSpeed);
        world.Store.Heading[uSlot] = cit.Dir5 * (MathF.PI / 4f);

        int sid = cit.HomeSettlementId;
        cit.Alive = 0;
        Motions.ClearCitizenSlot(citizenIdx);
        ClearCareerXpForSlot(citizenIdx);
        SyncCohortStatsForSettlement(sid);
        world.SpatialGrid.Build(world.Store);
        return true;
    }

    /// <summary>
    /// Returns a humanoid <see cref="UnitStore"/> Soldier back to Settlement Citizen life while
    /// preserving 100% of <see cref="ActorProfileData"/>, all 5 attributes, all 6 career levels,
    /// skills, gear, mount, pet, and HP ratio.
    /// </summary>
    public bool TryConvertSoldierUnitToCitizen(SimWorld world, int unitSlot, out int citizenIdx, int preferredSettlementId = -1)
    {
        citizenIdx = -1;
        UnitStore store = world.Store;
        if ((uint)unitSlot >= UnitStore.Capacity || (store.Flags[unitSlot] & (UnitFlags.Active | UnitFlags.Dead | UnitFlags.Building)) != UnitFlags.Active)
            return false;
        if ((store.CustomFlags[unitSlot] & UnitStore.CustomFlagCommander) != 0)
            return false;

        RwUnitDef? unitDef = world.Registry?.GetUnitById(store.TypeId[unitSlot]);
        ref ActorProfileData uProf = ref world.Actors.UnitProfiles[unitSlot];
        bool isHumanoid = uProf.Enabled != 0 &&
                          ((uProf.Flags & (byte)ActorProfileFlags.FromColonyCitizen) != 0 ||
                           unitDef == null ||
                           ActorProgressionSystem.IsHumanoidSoldierDef(unitDef));
        if (!isHumanoid) return false;

        byte teamId = (byte)Math.Clamp(store.TeamId[unitSlot], 0, 255);
        int sid = ResolveTargetSettlementForUnit(preferredSettlementId, in world.Actors.UnitCivilianMetas[unitSlot], teamId, store.PosX[unitSlot], store.PosY[unitSlot]);
        if (sid < 0) return false;

        int cap = Math.Clamp(EffectiveVisualCitizenCap, 1, MaxVisualCitizens);
        for (int k = 0; k < cap; k++)
        {
            if (Citizens[k].Alive == 0) { citizenIdx = k; break; }
        }
        if (citizenIdx < 0) return false;

        _boundWorld = world;
        SoldierCivilianMeta meta = world.Actors.UnitCivilianMetas[unitSlot];
        ActorProfileData preservedProfile = uProf;
        preservedProfile.Flags = (byte)((preservedProfile.Flags & ~(byte)ActorProfileFlags.FromColonyCitizen) | (byte)ActorProfileFlags.IsCitizen);
        if (preservedProfile.Level < 1) preservedProfile.Level = 1;
        ActorProgressionSystem.RecomputeStats(ref preservedProfile, out int derivedMaxHp);

        byte age = meta.Valid != 0 && meta.AgeYears >= 12 ? meta.AgeYears : (byte)22;
        byte deathAge = meta.Valid != 0 && meta.DeathAgeThreshold > age ? meta.DeathAgeThreshold : (byte)95;
        CitizenAgeGroup grp = age >= 70 ? CitizenAgeGroup.Elder : CitizenAgeGroup.Adult;
        CitizenGender cGender = meta.Valid != 0
            ? (CitizenGender)meta.Gender
            : GenderGearResolver.ToCitizenGender(preservedProfile.Gender);

        float hpRatio = store.MaxHp[unitSlot] > 0.01f ? Math.Clamp(store.Hp[unitSlot] / store.MaxHp[unitSlot], 0.05f, 1f) : 1f;
        float unifiedMaxHp = ActorProgressionSystem.ComputeCitizenTargetMaxHp(new VisualCitizenSlot { AgeGroup = grp }, derivedMaxHp);
        float baseSpd = grp == CitizenAgeGroup.Elder ? 44f : 56f;
        if (preservedProfile.MountKind != (byte)MountCategory.None && preservedProfile.MountIndex >= 0)
            baseSpd = MathF.Max(baseSpd, ActorProgressionSystem.ComputeMountMoveSpeed(world.Actors.Catalog, in preservedProfile));

        int soldierCareerIdx = (int)CitizenJobKind.MilitiaSoldier - 1;
        byte soldierCareerLv = (byte)Math.Clamp(preservedProfile.GetCareerLevel(soldierCareerIdx), 1, MaxJobLevel);

        Citizens[citizenIdx] = new VisualCitizenSlot
        {
            Alive = 1,
            TeamId = teamId,
            RaceId = meta.Valid != 0 ? meta.RaceId : (byte)0,
            Gender = cGender,
            AgeYears = age,
            DeathAgeThreshold = deathAge,
            AgeGroup = grp,
            DiseaseId = CitizenDisease.None,
            State = CitizenState.Work,
            PrevTaskState = CitizenState.Work,
            BubbleIcon = grp == CitizenAgeGroup.Elder ? CitizenBubble.Elder : CitizenBubble.None,
            Dir5 = world.ActorMotions.UnitMotions[unitSlot].Direction,
            FlipX = 0,
            AnimFrame = 0,
            ManualLocked = 0,
            JobId = CitizenJobKind.MilitiaSoldier,
            JobLevel = soldierCareerLv,
            JobManualLock = 0,
            HomeSettlementId = (ushort)sid,
            TargetBuildingIdx = -1,
            PartnerCitizenIdx = -1,
            PosX = store.PosX[unitSlot],
            PosY = store.PosY[unitSlot],
            PrevPosX = store.PosX[unitSlot],
            PrevPosY = store.PosY[unitSlot],
            TargetX = store.PosX[unitSlot],
            TargetY = store.PosY[unitSlot],
            Hunger = 18f,
            Mood = 78f,
            Fatigue = 12f,
            Hp = unifiedMaxHp * hpRatio,
            MaxHp = unifiedMaxHp,
            JobXp = 0f,
            MoveSpeed = baseSpd,
            Profile = preservedProfile
        };

        if (meta.Valid != 0)
        {
            Citizens[citizenIdx].Pot0 = meta.Pot0; Citizens[citizenIdx].Pot1 = meta.Pot1;
            Citizens[citizenIdx].Pot2 = meta.Pot2; Citizens[citizenIdx].Pot3 = meta.Pot3;
            Citizens[citizenIdx].Pot4 = meta.Pot4; Citizens[citizenIdx].Pot5 = meta.Pot5;
        }
        else
        {
            RollCitizenPotentials(ref Citizens[citizenIdx], sid, unitSlot * 17L + world.MatchSeed);
        }

        ClearCareerXpForSlot(citizenIdx);
        Motions.ClearCitizenSlot(citizenIdx);
        _citizenCarcassGen[citizenIdx] = 0;
        if (citizenIdx >= VisualCitizenCount) VisualCitizenCount = citizenIdx + 1;

        var uh = new UnitHandle(unitSlot, store.Gen[unitSlot]);
        world.Economy.OnUnitRemoved(world, uh, unitDef);
        world.Actors.ClearUnitSlot(unitSlot);
        store.Despawn(uh);

        SyncCohortStatsForSettlement(sid);
        world.SpatialGrid.Build(store);
        return true;
    }

    /// <summary>Orders a Citizen to directly engage an enemy <see cref="UnitStore"/> unit and switches career to combat.</summary>
    public bool TryCommandCitizenAttackEnemyUnit(SimWorld world, int citizenIdx, UnitHandle enemy)
    {
        if ((uint)citizenIdx >= (uint)VisualCitizenCount || !world.Store.IsAlive(enemy)) return false;
        ref var u = ref Citizens[citizenIdx];
        if (u.Alive == 0 || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike) return false;

        _boundWorld = world;
        CancelCitizenCurrentTask(citizenIdx, lockManualIdle: false);
        SwitchCitizenCareerForTask(citizenIdx, CitizenJobKind.MilitiaSoldier, unlockManual: true);
        ref ActorMotionState m = ref Motions.CitizenMotions[citizenIdx];
        m.HuntTargetKind = 1;
        m.HuntTargetSlot = (short)enemy.Index;
        m.FarmTargetPropSlot = -1;
        m.HuntSearchCooldown = 0;
        m.MotionFlags = ActorMotionState.MotionFlagManualCombatTarget;
        u.State = CitizenState.AutoHuntMonster;
        u.PrevTaskState = CitizenState.AutoHuntMonster;
        u.StateTimerSec = 28f;
        u.ManualLocked = 1;
        u.TargetX = world.Store.PosX[enemy.Index];
        u.TargetY = world.Store.PosY[enemy.Index];
        return true;
    }

    private int ResolveTargetSettlementForUnit(int preferredSid, in SoldierCivilianMeta meta, byte teamId, float wx, float wy)
    {
        if ((uint)preferredSid < SettlementStore.MaxSettlements && Settlements.Active[preferredSid] && Settlements.OwnerTeam[preferredSid] == teamId)
            return preferredSid;
        if (meta.Valid != 0 && (uint)meta.HomeSettlementId < SettlementStore.MaxSettlements &&
            Settlements.Active[meta.HomeSettlementId] && Settlements.OwnerTeam[meta.HomeSettlementId] == teamId)
            return meta.HomeSettlementId;

        int best = -1;
        float bestD2 = float.MaxValue;
        for (int s = 0; s < Settlements.SettlementCount; s++)
        {
            if (!Settlements.Active[s] || Settlements.OwnerTeam[s] != teamId) continue;
            float dx = Settlements.PosX[s] - wx;
            float dy = Settlements.PosY[s] - wy;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2) { bestD2 = d2; best = s; }
        }
        return best;
    }

    private static RwUnitDef? ResolveSoldierDefForClass(RwUnitRegistry? reg, ClassId cls)
    {
        if (reg == null) return null;
        string preferred = cls switch
        {
            ClassId.PhapSu => "hum_cleric",
            ClassId.CungThu => "hum_arbalest",
            ClassId.ChienBinh or ClassId.DauSi => "hum_knight",
            _ => "hum_militia"
        };
        return reg.GetUnit(preferred) ?? reg.GetUnit("hum_knight") ?? reg.GetUnit("hum_militia");
    }
}
