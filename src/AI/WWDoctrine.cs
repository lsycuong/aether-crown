using System;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public struct EnemyThreatProfile
{
    public float AirRatio;
    public float TurretDensity;
    public float ExpRatio;
    public float SubRatio;
    public float GroundSwarmRatio;
    public int NukeThreat;
    public int EnemyTotalCombat;
}

/// <summary>
/// Aether Crown AI subsystem: threat analysis, target composition ratios per phase &amp; terrain,
/// mix weighting (d.java), island/sub/air/titan counters, Void Leviathan/mod adoption, and deterministic selection.
/// </summary>
public static partial class WWDoctrine
{
    public static EnemyThreatProfile AnalyzeThreats(SimWorld world, int myTeam, WWIntel intel)
    {
        var p = new EnemyThreatProfile();
        int totalCombat = 0, air = 0, turrets = 0, buildings = 0, exp = 0, sub = 0, ground = 0, nukes = 0;

        for (int i = 0; i < WWIntel.MaxTeams; i++)
        {
            WWIntel.TeamSnapshot ts = intel.Teams[i];
            if (!ts.Alive || !world.AreTeamsHostile(myTeam, i)) continue;

            totalCombat += ts.TotalCombatUnits;
            air += ts.AirTotal;
            turrets += ts.TurretsGround + ts.TurretsAA;
            buildings += ts.TotalBuildings;
            exp += ts.Experimentals;
            sub += ts.NavalSub;
            ground += ts.GroundArmor + ts.Artillery;
            nukes += ts.NukeSilos;
        }

        p.EnemyTotalCombat = totalCombat;
        float denom = MathF.Max(1f, totalCombat);
        p.AirRatio = air / denom;
        p.TurretDensity = turrets / MathF.Max(1f, buildings);
        p.ExpRatio = exp / denom;
        p.SubRatio = sub / denom;
        p.GroundSwarmRatio = ground / denom;
        p.NukeThreat = nukes;
        return p;
    }

    public static float GetTargetRatio(WWRole role, GamePhase phase, EnemyThreatProfile threat, bool hasWater, bool landConnected)
    {
        float r;
        switch (role)
        {
            case WWRole.FRONTLINE_ARMOR:
                r = phase == GamePhase.Early ? 0.54f : (phase == GamePhase.Mid ? 0.35f : 0.27f);
                if (!landConnected) r *= 0.28f;
                if (threat.GroundSwarmRatio > 0.5f) r += 0.06f;
                return r;
            case WWRole.SIEGE_ARTILLERY:
                r = phase == GamePhase.Early ? 0.14f : (phase == GamePhase.Mid ? 0.18f : 0.17f);
                if (threat.TurretDensity > 0.22f) r += 0.08f;
                if (!landConnected) r *= 0.15f;
                return r;
            case WWRole.ANTI_AIR_GROUND:
                r = phase == GamePhase.Early ? 0.06f : 0.12f;
                if (threat.AirRatio > 0.20f) r += 0.12f;
                if (threat.AirRatio > 0.50f) r += 0.10f;
                return landConnected ? r : r * 0.45f;
            case WWRole.AIR_INTERCEPTOR:
                r = phase == GamePhase.Early ? 0.04f : 0.09f;
                if (threat.AirRatio > 0.18f) r += 0.12f;
                if (threat.AirRatio > 0.50f) r += 0.10f;
                if (!landConnected) r += 0.10f;
                return r;
            case WWRole.AIR_GUNSHIP:
                return (phase == GamePhase.Early ? 0.08f : 0.11f) + (landConnected ? 0f : 0.18f);
            case WWRole.AIR_BOMBER:
                return (phase == GamePhase.Early ? 0f : 0.07f)
                       + (threat.TurretDensity > 0.22f ? 0.05f : 0f)
                       + (landConnected ? 0f : 0.12f);
            case WWRole.TITAN_EXP:
                r = phase == GamePhase.Early ? 0f : (phase == GamePhase.Mid ? 0.07f : (phase == GamePhase.Late ? 0.14f : 0.19f));
                if (threat.ExpRatio > 0.08f) r += 0.06f;
                return r;
            case WWRole.NAVAL_SURFACE:
                return hasWater ? (landConnected ? 0.08f : 0.20f) : 0f;
            case WWRole.NAVAL_AA:
                return hasWater ? ((landConnected ? 0.03f : 0.09f) + (threat.AirRatio > 0.22f ? 0.05f : 0f)) : 0f;
            case WWRole.NAVAL_SUB:
                return hasWater ? ((landConnected ? 0.04f : 0.12f) + (threat.SubRatio > 0.10f ? 0.05f : 0f)) : 0f;
            case WWRole.NAVAL_SIEGE:
                return (hasWater && phase != GamePhase.Early) ? (landConnected ? 0.05f : 0.15f) : 0f;
            default:
                return 0.02f;
        }
    }

    public static float GetCurrentRatio(WWRole role, WWIntel.TeamSnapshot own)
    {
        if (own.TotalCombatUnits <= 0) return 0f;
        float tot = own.TotalCombatUnits;
        return role switch
        {
            WWRole.FRONTLINE_ARMOR => own.GroundArmor / tot,
            WWRole.SIEGE_ARTILLERY => own.Artillery / tot,
            WWRole.ANTI_AIR_GROUND => own.GroundAA / tot,
            WWRole.AIR_INTERCEPTOR => own.AirInterceptor / tot,
            WWRole.AIR_GUNSHIP => own.AirGunship / tot,
            WWRole.AIR_BOMBER => own.AirBomber / tot,
            WWRole.TITAN_EXP => own.Experimentals / tot,
            WWRole.NAVAL_SURFACE => own.NavalSurface / tot,
            WWRole.NAVAL_AA => own.NavalAA / tot,
            WWRole.NAVAL_SUB => own.NavalSub / tot,
            WWRole.NAVAL_SIEGE => own.NavalSiege / tot,
            _ => 0f
        };
    }

    public static float ComputeMixWeight(
        SimWorld world,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        AetherKingdomBrain.TeamState? state,
        int teamId,
        string? mixName,
        RwUnitDef unitType,
        float baseWeight)
    {
        WWUnitProfile? prof = catalog.Get(unitType.RuntimeTypeId);
        if (prof == null || prof.IsSkirmishExcluded) return 0.001f;

        WWIntel.TeamSnapshot own = intel.GetTeam(teamId);
        TeamState team = world.Economy.GetTeam(teamId);
        GamePhase phase = cfg.GetPhase(team, own, world.TickNumber);
        EnemyThreatProfile threat = state != null && state.CachedThreat.EnemyTotalCombat > 0
            ? state.CachedThreat
            : AnalyzeThreats(world, teamId, intel);

        float w = MathF.Max(0.5f, baseWeight);
        double credits = team.Credits;
        bool hasWater = state?.HasWaterAccess ?? false;
        bool landConnected = state?.LandConnectedToEnemy ?? true;

        if (mixName != null && mixName.StartsWith("attackingUnits", StringComparison.Ordinal))
        {
            if (phase == GamePhase.WorldWar || credits >= 25000.0)
            {
                if (prof.Price >= 12000) w *= 6.5f;
                else if (prof.Price >= 3500) w *= 4.5f;
                else if (prof.Price >= 1200) w *= 2.5f;
                else if (prof.Price < 500) w *= 0.18f;
            }
            else if (phase == GamePhase.Late || credits >= 7000.0)
            {
                if (prof.Price >= 3500) w *= 3.8f;
                else if (prof.Price >= 1000) w *= 2.4f;
                else if (prof.Price < 500) w *= 0.30f;
            }
            else if (phase == GamePhase.Mid)
            {
                if (prof.Price >= 700 && prof.Price <= 4000) w *= 1.8f;
            }
            else
            {
                if (prof.Price > 2500) w *= 0.2f;
                else if (prof.Price <= 1000) w *= 1.6f;
            }

            float target = GetTargetRatio(prof.Role, phase, threat, hasWater, landConnected);
            float current = GetCurrentRatio(prof.Role, own);
            if (target <= 0.001f) w *= 0.1f;
            else if (current < target * 0.65f) w *= 4.0f;
            else if (current > target * 1.45f) w *= 0.16f;

            if (phase != GamePhase.Early && prof.Shield > 0f) w *= 1.35f;
        }
        else if (string.Equals(mixName, "builderUnits", StringComparison.Ordinal))
        {
            if (credits >= 6000.0 && prof.IsCombatEngineer) w *= 7.5f;
            else if (credits < 2500.0 && !prof.IsCombatEngineer) w *= 3.0f;
        }
        else if (string.Equals(mixName, "buildingFactories", StringComparison.Ordinal))
        {
            if (credits >= 15000.0 && prof.Price >= 2500) w *= 4.0f;
        }
        return MathF.Max(0.01f, w);
    }

    public static bool IsFactoryIdleOrLowQueue(SimWorld world, UnitHandle factory, int maxQueue)
        => WWUnitBridge.IsFactoryIdleOrLowQueue(world, factory, maxQueue);
}
