using System;
using System.Numerics;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Governance;

public sealed partial class GovernanceSystem
{
    public void RecomputeMultipliers(int teamId)
    {
        ref var law = ref TeamLaws[teamId];
        uint f = law.ActiveLawFlags;
        float ramp = Math.Clamp(law.RampUpTicks / (float)RampUpDurationTicks, 0.05f, 1f);

        var m = new CachedLawMultipliers
        {
            FoodTaxMult = 1.0f,
            BuildSpeedMult = 1.0f,
            TrainSpeedMult = 1.0f,
            FaithRateMult = 1.0f,
            TradeProfitMult = 1.0f,
            MilitaryUpkeepMult = 1.0f,
            SpyDefenseBonus = 0f,
            EcoHeatMult = 1.0f,
            RaceHarmonyPerMin = 0f,
            HatchSpeedMult = 1.0f,
            MiracleCostMult = 1.0f,
            MoodBias = 0,
            LoyaltyBias = 0,
            SuppressRevolt = 0,
            MilitiaOnSiegeCount = 0
        };

        if ((f & (1u << 0)) != 0) { m.MilitiaOnSiegeCount = 6; m.MoodBias -= 4; }
        if ((f & (1u << 1)) != 0) { m.TrainSpeedMult += 0.20f; m.MilitaryUpkeepMult += 0.10f; m.FoodTaxMult -= 0.15f; m.MoodBias -= 12; }
        if ((f & (1u << 2)) != 0) { m.SpyDefenseBonus += 0.35f; m.SuppressRevolt = 1; m.MoodBias -= 15; }
        if ((f & (1u << 3)) != 0) { m.BuildSpeedMult += 0.25f * ramp; m.EcoHeatMult += 0.35f; m.MoodBias -= 6; }
        if ((f & (1u << 4)) != 0) { m.LoyaltyBias -= 10; }

        if ((f & (1u << 5)) != 0) { m.FoodTaxMult += 0.30f * ramp; m.MoodBias -= 10; }
        if ((f & (1u << 6)) != 0) { m.MoodBias += 5; }
        if ((f & (1u << 7)) != 0) { m.FaithRateMult += 0.30f; m.MoodBias += 18; }
        if ((f & (1u << 8)) != 0) { m.TradeProfitMult += 0.35f * ramp; }
        if ((f & (1u << 9)) != 0) { m.MoodBias += 6; }

        if ((f & (1u << 10)) != 0) { m.FaithRateMult += 0.35f; m.MoodBias += 6; }
        if ((f & (1u << 12)) != 0) { m.FaithRateMult += 0.50f; }
        if ((f & (1u << 13)) != 0) { m.HatchSpeedMult += 0.25f; }

        if ((f & (1u << 15)) != 0) { m.TrainSpeedMult += 0.15f; m.MoodBias -= 8; }
        if ((f & (1u << 16)) != 0) { m.SpyDefenseBonus += 0.50f; m.MoodBias -= 8; }
        if ((f & (1u << 17)) != 0) { m.RaceHarmonyPerMin += 1.5f; m.MoodBias += 8; }

        // Archetype light horizontal power bonuses (Watchlist #9)
        switch (law.Archetype)
        {
            case RealmArchetype.SanctumTheocracy:
                m.MiracleCostMult = 0.85f;
                break;
        }

        // CNC_07 Heavy Arms Quota: +25% Military Upkeep
        if (Council.IsActive != 0 && (Council.ActiveResolutionMask & (1 << 6)) != 0)
            m.MilitaryUpkeepMult += 0.25f;
        // CNC_08 Crisis Mobilization: -20% Military Upkeep
        if (Council.IsActive != 0 && (Council.ActiveResolutionMask & (1 << 7)) != 0)
            m.MilitaryUpkeepMult = MathF.Max(0.55f, m.MilitaryUpkeepMult - 0.20f);

        law.Multipliers = m;
    }

    public void UpdateTeamArchetype(SimWorld world, int teamId)
    {
        ref var law = ref TeamLaws[teamId];
        uint f = law.ActiveLawFlags;
        if (law.RogueTicksLeft > 0 || (f & ((1u << 13) | (1u << 14) | (1u << 19))) != 0)
        {
            law.Archetype = RealmArchetype.RogueSovereign;
            return;
        }

        int faithCount = BitOperations.PopCount(f & ((1u << 10) | (1u << 11) | (1u << 12)));
        if (faithCount >= 2 && world.Empire.ErasAndFaith[teamId].Faith >= 100)
        {
            law.Archetype = RealmArchetype.SanctumTheocracy;
            return;
        }

        int martialCount = BitOperations.PopCount(f & 0b11111u);
        int totalVerdicts = law.TribunalVerdictsA + law.TribunalVerdictsB + law.TribunalVerdictsC;
        bool hardVerdicts = totalVerdicts == 0 || (law.TribunalVerdictsA * 100 >= totalVerdicts * 60);
        if (martialCount >= 2 && hardVerdicts)
        {
            law.Archetype = RealmArchetype.IronMarshalcy;
            return;
        }

        if ((f & ((1u << 7) | (1u << 8) | (1u << 17))) != 0 && law.HighHappinessTicks >= 900)
        {
            law.Archetype = RealmArchetype.FestiveCommonwealth;
            return;
        }

        law.Archetype = martialCount >= 2 ? RealmArchetype.IronMarshalcy : RealmArchetype.FestiveCommonwealth;
    }

    public int DrainPendingDispatches(Span<PendingGovernanceDispatch> dest)
    {
        int n = Math.Min(PendingDispatchCount, dest.Length);
        for (int i = 0; i < n; i++) dest[i] = PendingDispatches[i];
        if (n < PendingDispatchCount)
        {
            for (int i = n; i < PendingDispatchCount; i++) PendingDispatches[i - n] = PendingDispatches[i];
            PendingDispatchCount -= n;
        }
        else PendingDispatchCount = 0;
        return n;
    }

    private void PushDispatch(PendingGovernanceDispatchKind kind, byte teamId, short targetId, byte extraArg, float wx, float wy)
    {
        for (int i = 0; i < PendingDispatchCount; i++)
        {
            if (PendingDispatches[i].Kind == kind && PendingDispatches[i].TeamId == teamId && PendingDispatches[i].TargetId == targetId)
                return;
        }
        if (PendingDispatchCount >= MaxPendingDispatches)
        {
            for (int i = 1; i < MaxPendingDispatches; i++) PendingDispatches[i - 1] = PendingDispatches[i];
            PendingDispatchCount = MaxPendingDispatches - 1;
        }
        PendingDispatches[PendingDispatchCount++] = new PendingGovernanceDispatch
        {
            Kind = kind,
            TeamId = teamId,
            TargetId = targetId,
            ExtraArg = extraArg,
            WorldX = wx,
            WorldY = wy
        };
    }

    private static ulong SplitMix64(ulong x)
    {
        x += 0x9E3779B97F4A7C15UL;
        x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
        x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
        return x ^ (x >> 31);
    }

    private float NextFloat01()
    {
        RngState = SplitMix64(RngState);
        return ((RngState >> 11) * (1.0f / (1UL << 53)));
    }
}
