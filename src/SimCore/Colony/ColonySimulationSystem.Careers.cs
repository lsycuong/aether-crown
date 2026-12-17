using System;
using AetherCrown.SimCore.Actors;

namespace AetherCrown.SimCore.Colony;

public sealed partial class ColonySimulationSystem
{
    public const float MaxJobSpeedBonusCap = 0.35f; // +35% hard cap (PHASE_24 §2.3)
    public const float MaxJobYieldBonusCap = 0.20f; // +20% hard cap (PHASE_24 §2.3)
    public const byte MaxJobLevel = 10;

    private readonly float[] _careerXp = new float[MaxVisualCitizens * VisualCitizenSlot.CareerCount];

    public static string GetJobDisplayName(CitizenJobKind job) => job switch
    {
        CitizenJobKind.FarmerGatherer => "Farmer",
        CitizenJobKind.BlacksmithCrafter => "Smith",
        CitizenJobKind.BuilderForester => "Builder",
        CitizenJobKind.HealerMage => "Healer",
        CitizenJobKind.MerchantCaravan => "Trader",
        CitizenJobKind.MilitiaSoldier => "Soldier",
        _ => "Youth"
    };

    public static string GetJobShortCode(CitizenJobKind job) => job switch
    {
        CitizenJobKind.FarmerGatherer => "F",
        CitizenJobKind.BlacksmithCrafter => "S",
        CitizenJobKind.BuilderForester => "B",
        CitizenJobKind.HealerMage => "H",
        CitizenJobKind.MerchantCaravan => "T",
        CitizenJobKind.MilitiaSoldier => "M",
        _ => "-"
    };

    /// <summary>
    /// XP rate multiplier by innate Potential stars (1..5★): 0.8x .. 2.0x.
    /// </summary>
    public static float GetJobXpRateMultiplier(byte potentialStars) => Math.Clamp((int)potentialStars, 1, 5) switch
    {
        1 => 0.80f,
        2 => 1.00f,
        3 => 1.25f,
        4 => 1.60f,
        _ => 2.00f
    };

    /// <summary>
    /// Balanced capped work speed bonus by Job + JobLevel (never exceeds +35%).
    /// </summary>
    public static float GetJobSpeedBonus(CitizenJobKind job, byte jobLevel)
    {
        if (job == CitizenJobKind.None || jobLevel <= 1) return 0f;
        float t = Math.Clamp((jobLevel - 1) / (float)(MaxJobLevel - 1), 0f, 1f);
        float maxForJob = job switch
        {
            CitizenJobKind.FarmerGatherer => 0.35f,
            CitizenJobKind.BuilderForester => 0.35f,
            CitizenJobKind.BlacksmithCrafter => 0.30f,
            CitizenJobKind.HealerMage => 0.30f,
            CitizenJobKind.MerchantCaravan => 0.30f,
            CitizenJobKind.MilitiaSoldier => 0.20f,
            _ => 0f
        };
        return MathF.Min(MaxJobSpeedBonusCap, maxForJob * t);
    }

    /// <summary>
    /// Balanced capped output/yield bonus by Job + JobLevel (never exceeds +20%).
    /// </summary>
    public static float GetJobYieldBonus(CitizenJobKind job, byte jobLevel)
    {
        if (job == CitizenJobKind.None || jobLevel <= 1) return 0f;
        float t = Math.Clamp((jobLevel - 1) / (float)(MaxJobLevel - 1), 0f, 1f);
        float maxForJob = job switch
        {
            CitizenJobKind.FarmerGatherer => 0.20f,
            CitizenJobKind.BuilderForester => 0.15f,
            CitizenJobKind.MerchantCaravan => 0.15f,
            CitizenJobKind.BlacksmithCrafter => 0.12f,
            CitizenJobKind.HealerMage => 0.10f,
            CitizenJobKind.MilitiaSoldier => 0.10f,
            _ => 0f
        };
        return MathF.Min(MaxJobYieldBonusCap, maxForJob * t);
    }

    public static float GetJobXpRequiredForNextLevel(byte level)
        => 30f + Math.Max(1, (int)level) * 20f;

    public void RollCitizenPotentials(ref VisualCitizenSlot u, int settlementId, long seedSalt)
    {
        uint h = DeterministicHash(MatchSeed, seedSalt + 17, settlementId + 1);
        int standoutA = (int)(h % VisualCitizenSlot.CareerCount);
        int standoutB = (int)((standoutA + 1 + ((h >> 4) % 5)) % VisualCitizenSlot.CareerCount);

        for (int j = 0; j < VisualCitizenSlot.CareerCount; j++)
        {
            uint r = DeterministicHash(MatchSeed, seedSalt + j * 13 + 3, settlementId);
            byte stars = (byte)(1 + (r % 3)); // Base 1..3
            if (j == standoutA) stars = (byte)(4 + ((r >> 3) & 1)); // 4..5
            else if (j == standoutB) stars = (byte)(3 + ((r >> 3) % 2)); // 3..4
            u.SetPotentialAt(j, stars);
        }

        // Nursery / Sanctum care grants +1 starter star on secondary aptitude (capped at 5)
        if ((uint)settlementId < SettlementStore.MaxSettlements &&
            Settlements.CountBuildings(settlementId, ColonyBuildingKind.HospitalSanctum) > 0)
        {
            byte boosted = (byte)Math.Min(5, u.GetPotentialAt(standoutB) + 1);
            u.SetPotentialAt(standoutB, boosted);
        }
    }

    public CitizenJobKind SelectBestJobByPotentialAndNeed(in VisualCitizenSlot u, int sid)
    {
        float bestScore = -1f;
        CitizenJobKind bestJob = CitizenJobKind.FarmerGatherer;

        for (int j = 0; j < VisualCitizenSlot.CareerCount; j++)
        {
            var job = (CitizenJobKind)(j + 1);
            float pot = u.GetPotentialAt(j);
            float need = ComputeVillageCareerNeedWeight(sid, job);
            float score = pot * need;
            if (score > bestScore)
            {
                bestScore = score;
                bestJob = job;
            }
        }
        return bestJob;
    }

    public float ComputeVillageCareerNeedWeight(int sid, CitizenJobKind job)
    {
        if ((uint)sid >= SettlementStore.MaxSettlements || !Settlements.Active[sid])
            return 1.0f;

        ref readonly var c = ref Settlements.Cohorts[sid];
        float rations = Settlements.StockRations[sid];
        float alloy = Settlements.StockAlloy[sid];
        bool underSiege = (Settlements.StatusFlags[sid] & SettlementStatusFlags.UnderSiege) != 0;
        bool famine = (Settlements.StatusFlags[sid] & SettlementStatusFlags.Famine) != 0 || rations < 140f;

        return job switch
        {
            CitizenJobKind.FarmerGatherer => (famine ? 1.85f : 1.15f) + (Settlements.Profession[sid] == SettlementProfession.GranaryStead ? 0.20f : 0f),
            CitizenJobKind.BlacksmithCrafter => (alloy < 220f ? 1.55f : 1.05f) + (Settlements.Profession[sid] == SettlementProfession.FoundryHamlet ? 0.25f : 0f),
            CitizenJobKind.BuilderForester => 1.00f + (c.PopCap - c.TotalPopulation < 4 ? 0.25f : 0f),
            CitizenJobKind.HealerMage => 0.90f + (c.SickCount > 0 ? 0.80f : 0f) + (c.MedSlots > 0 ? 0.15f : 0f),
            CitizenJobKind.MerchantCaravan => 0.95f + (Settlements.Profession[sid] == SettlementProfession.CaravanBazaar ? 0.35f : 0f),
            CitizenJobKind.MilitiaSoldier => (underSiege || Settlements.Stance[sid] == CharterStance.WarRequisition ? 1.75f : 0.85f)
                                             + (Settlements.Profession[sid] == SettlementProfession.VanguardCanton ? 0.30f : 0f),
            _ => 1.0f
        };
    }

    private void AdvanceCitizenJobXp(int citizenIdx, ref VisualCitizenSlot u, int sid, float dt)
    {
        if (u.JobId < CitizenJobKind.FarmerGatherer || u.JobId > CitizenJobKind.MilitiaSoldier)
            return;

        int cIdx = (int)u.JobId - 1;
        if (u.JobLevel >= MaxJobLevel)
        {
            u.Profile.SetCareerLevel(cIdx, MaxJobLevel);
            return;
        }

        byte pot = u.GetPotential(u.JobId);
        float xpMult = GetJobXpRateMultiplier(pot);
        if ((uint)sid < SettlementStore.MaxSettlements && Settlements.Cohorts[sid].EldersCount > 0)
            xpMult *= 1.15f; // Elder mentor bonus

        u.JobXp += 2.5f * xpMult * dt;
        while (u.JobLevel < MaxJobLevel)
        {
            float req = GetJobXpRequiredForNextLevel(u.JobLevel);
            if (u.JobXp < req) break;
            u.JobXp -= req;
            u.JobLevel++;
        }

        if ((uint)citizenIdx < MaxVisualCitizens)
            _careerXp[citizenIdx * VisualCitizenSlot.CareerCount + cIdx] = u.JobXp;
        u.Profile.SetCareerLevel(cIdx, u.JobLevel);
    }

    public void ClearCareerXpForSlot(int citizenIndex)
    {
        if ((uint)citizenIndex >= MaxVisualCitizens) return;
        Array.Clear(_careerXp, citizenIndex * VisualCitizenSlot.CareerCount, VisualCitizenSlot.CareerCount);
    }

    public void ClearAllCareerXp() => Array.Clear(_careerXp, 0, _careerXp.Length);

    public int GetCitizenCareerLevel(int citizenIndex, CitizenJobKind job)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount || job < CitizenJobKind.FarmerGatherer || job > CitizenJobKind.MilitiaSoldier)
            return 1;
        ref readonly var u = ref Citizens[citizenIndex];
        if (u.JobId == job && u.JobLevel > 0)
            return Math.Max(u.JobLevel, (byte)u.Profile.GetCareerLevel((int)job - 1));
        return u.Profile.GetCareerLevel((int)job - 1);
    }

    public float GetCitizenCareerXp(int citizenIndex, CitizenJobKind job)
    {
        if ((uint)citizenIndex >= MaxVisualCitizens || job < CitizenJobKind.FarmerGatherer || job > CitizenJobKind.MilitiaSoldier)
            return 0f;
        int cIdx = (int)job - 1;
        ref readonly var u = ref Citizens[citizenIndex];
        return u.JobId == job ? u.JobXp : _careerXp[citizenIndex * VisualCitizenSlot.CareerCount + cIdx];
    }

    /// <summary>
    /// Task-first career switch: ordering a Citizen to perform a task switches their active career
    /// seamlessly without requiring pre-assignment, preserving every career's XP &amp; Level independently.
    /// </summary>
    public bool SwitchCitizenCareerForTask(int citizenIndex, CitizenJobKind taskJob, bool unlockManual = true)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount) return false;
        if (taskJob < CitizenJobKind.FarmerGatherer || taskJob > CitizenJobKind.MilitiaSoldier) return false;
        ref var u = ref Citizens[citizenIndex];
        if (u.Alive == 0 || u.State == CitizenState.Strike) return false;

        int baseOff = citizenIndex * VisualCitizenSlot.CareerCount;
        int newIdx = (int)taskJob - 1;

        if (u.JobId == taskJob)
        {
            if (u.AgeGroup != CitizenAgeGroup.Child && u.JobLevel == 0) u.JobLevel = 1;
            u.Profile.SetCareerLevel(newIdx, Math.Max((byte)1, u.JobLevel));
            if (unlockManual) u.JobManualLock = 0;
            return true;
        }

        if (u.JobId >= CitizenJobKind.FarmerGatherer && u.JobId <= CitizenJobKind.MilitiaSoldier)
        {
            int oldIdx = (int)u.JobId - 1;
            u.Profile.SetCareerLevel(oldIdx, Math.Max((byte)1, u.JobLevel));
            if ((uint)citizenIndex < MaxVisualCitizens)
                _careerXp[baseOff + oldIdx] = u.JobXp;
        }

        u.JobId = taskJob;
        if (u.AgeGroup != CitizenAgeGroup.Child)
        {
            u.JobLevel = (byte)Math.Clamp(u.Profile.GetCareerLevel(newIdx), 1, MaxJobLevel);
            u.JobXp = (uint)citizenIndex < MaxVisualCitizens ? _careerXp[baseOff + newIdx] : 0f;
        }
        else
        {
            u.JobLevel = 0;
            u.JobXp = 0f;
        }

        if (unlockManual) u.JobManualLock = 0;
        return true;
    }

    public bool TryCommandCitizenWorkState(SimWorld world, int citizenIndex, CitizenState state, CitizenJobKind taskCareer)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIndex];
        if (u.Alive == 0 || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike) return false;

        _boundWorld = world;
        CancelCitizenCurrentTask(citizenIndex, lockManualIdle: false);
        SwitchCitizenCareerForTask(citizenIndex, taskCareer, unlockManual: true);
        u.State = state;
        u.PrevTaskState = state;
        u.StateTimerSec = 22f;
        if (state == CitizenState.AutoHuntMonster)
        {
            Motions.CitizenMotions[citizenIndex].MotionFlags |= ActorMotionState.MotionFlagManualHuntRoam;
            u.ManualLocked = 1;
        }
        else
        {
            u.ManualLocked = 0;
        }
        return true;
    }

    private void ComputeSettlementCareerBonuses(int sid, out float farmMult, out float alloyMult, out float tradeMult)
    {
        float farmSum = 0f, alloySum = 0f, tradeSum = 0f;
        int farmN = 0, alloyN = 0, tradeN = 0;

        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly var u = ref Citizens[i];
            if (u.Alive == 0 || u.HomeSettlementId != sid || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike)
                continue;

            float spd = GetJobSpeedBonus(u.JobId, u.JobLevel);
            float yld = GetJobYieldBonus(u.JobId, u.JobLevel);
            float combined = MathF.Min(MaxJobSpeedBonusCap + MaxJobYieldBonusCap, spd * 0.55f + yld);

            switch (u.JobId)
            {
                case CitizenJobKind.FarmerGatherer: farmSum += combined; farmN++; break;
                case CitizenJobKind.BlacksmithCrafter: alloySum += combined; alloyN++; break;
                case CitizenJobKind.MerchantCaravan: tradeSum += combined; tradeN++; break;
            }
        }

        // Settlement-wide average bonus, strictly capped to preserve game balance
        farmMult = 1.0f + MathF.Min(0.35f, farmN > 0 ? farmSum / farmN : 0f);
        alloyMult = 1.0f + MathF.Min(0.30f, alloyN > 0 ? alloySum / alloyN : 0f);
        tradeMult = 1.0f + MathF.Min(0.30f, tradeN > 0 ? tradeSum / tradeN : 0f);
    }

    /// <summary>
    /// Career Potential &amp; JobRank bonus for HealerMage in a settlement (strictly capped <= +30%, PHASE_24 §2.3).
    /// </summary>
    public float GetSettlementHealerSpeedBonus(int sid)
    {
        float best = 0f;
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly var u = ref Citizens[i];
            if (u.Alive == 0 || u.HomeSettlementId != sid || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike)
                continue;
            if (u.JobId == CitizenJobKind.HealerMage)
            {
                float spd = GetJobSpeedBonus(u.JobId, u.JobLevel);
                if (spd > best) best = spd;
            }
        }
        return MathF.Min(0.30f, best);
    }

    /// <summary>
    /// Career Potential &amp; JobRank bonus for BlacksmithCrafter in a settlement (strictly capped <= +30%, PHASE_24 §2.3).
    /// </summary>
    public float GetSettlementBlacksmithSpeedBonus(int sid)
    {
        float best = 0f;
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly var u = ref Citizens[i];
            if (u.Alive == 0 || u.HomeSettlementId != sid || u.AgeGroup == CitizenAgeGroup.Child || u.State == CitizenState.Strike)
                continue;
            if (u.JobId == CitizenJobKind.BlacksmithCrafter)
            {
                float spd = GetJobSpeedBonus(u.JobId, u.JobLevel);
                if (spd > best) best = spd;
            }
        }
        return MathF.Min(0.30f, best);
    }

    public bool TryAssignCitizenJob(int citizenIndex, CitizenJobKind job, bool lockManual = true)
    {
        if (!SwitchCitizenCareerForTask(citizenIndex, job, unlockManual: !lockManual))
            return false;
        Citizens[citizenIndex].JobManualLock = (byte)(lockManual ? 1 : 0);
        return true;
    }

    public bool ReleaseCitizenJobManualLock(int citizenIndex)
    {
        if ((uint)citizenIndex >= (uint)VisualCitizenCount) return false;
        ref var u = ref Citizens[citizenIndex];
        if (u.Alive == 0) return false;
        u.JobManualLock = 0;
        return true;
    }

    public int FindCitizenAtWorldPoint(float wx, float wy, float maxRadiusPx = 22f, int teamFilter = -1)
    {
        float bestD2 = maxRadiusPx * maxRadiusPx;
        int bestIdx = -1;
        for (int i = 0; i < VisualCitizenCount; i++)
        {
            ref readonly var u = ref Citizens[i];
            if (u.Alive == 0 || u.State == CitizenState.TentHeart) continue;
            if (teamFilter >= 0 && u.TeamId != teamFilter) continue;
            float dx = u.PosX - wx;
            float dy = (u.PosY - 10f) - wy; // Center of Chibi body
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                bestIdx = i;
            }
        }
        return bestIdx;
    }
}
