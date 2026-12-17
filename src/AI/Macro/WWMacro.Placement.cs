using System;
using System.Collections.Generic;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWMacro
{
    public static RwUnitDef? PickBuilding(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        AetherAiConfig cfg,
        WWIntel intel,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        TeamState team,
        AetherKingdomBrain.BaseZone baseZone,
        int teamId,
        HashSet<ushort>? skip = null)
    {
        if (state.IsDefeated) return null;

        GamePhase phase = cfg.GetPhase(team, own, world.TickNumber);
        EnemyThreatProfile threat = WWDoctrine.AnalyzeThreats(world, teamId, intel);
        double reserve = cfg.EnableTreasurySavings ? state.GetProtectedReserve(world.TickNumber, world) : 0.0;

        double credits = team.Credits;
        int income = own.EstimatedIncome;
        float nearestEnemyDist = intel.GetNearestEnemyDistance(world, teamId, baseZone.X, baseZone.Y);
        bool isFrontline = baseZone.Kind == AetherKingdomBrain.BaseZoneKind.ForwardOutpost || baseZone.UnderAttack || nearestEnemyDist < 2600f;
        bool hasFreePool = intel.HasFreePoolInBase(world, baseZone);
        bool poolsNearby = own.HasSafeNearbyPool;
        bool noNukes = !cfg.AllowNukesForDifficulty(state.AiDifficulty);
        bool allowExp = AetherAiConfig.AllowExperimentalForDifficulty(state.AiDifficulty);
        int maxTechTier = AetherAiConfig.GetMaxTechTierForDifficulty(state.AiDifficulty);

        int baseLandFac = 0, baseAirFac = 0, baseSeaFac = 0, baseMechFac = 0, baseExpFac = 0;
        int baseExtractors = 0, baseFabs = 0, baseTurret = 0, baseAA = 0, baseLaser = 0, baseRepair = 0;
        int baseAntiNuke = 0, baseNuke = 0, baseOutpost = 0, baseTotalBuildings = 0;

        for (int i = 0; i < baseZone.BuildingsInBase.Count; i++)
        {
            UnitHandle uh = baseZone.BuildingsInBase[i];
            if (!world.Store.IsAlive(uh)) continue;
            baseTotalBuildings++;
            WWUnitProfile? p = catalog.Get(world.Store.TypeId[uh.Index]);
            if (p == null) continue;
            switch (p.Role)
            {
                case WWRole.FACTORY_LAND: baseLandFac++; break;
                case WWRole.FACTORY_AIR: baseAirFac++; break;
                case WWRole.FACTORY_SEA: baseSeaFac++; break;
                case WWRole.FACTORY_MECH: baseMechFac++; break;
                case WWRole.FACTORY_EXP: baseExpFac++; break;
                case WWRole.ECON_EXTRACTOR: baseExtractors++; break;
                case WWRole.ECON_FABRICATOR: baseFabs++; break;
                case WWRole.TURRET_GROUND: baseTurret++; break;
                case WWRole.TURRET_AA: baseAA++; break;
                case WWRole.DEFENSE_LASER: baseLaser++; break;
                case WWRole.DEFENSE_REPAIR: baseRepair++; break;
                case WWRole.OUTPOST: baseOutpost++; break;
                case WWRole.SUPER_ANTINUKE: baseAntiNuke++; break;
                case WWRole.SUPER_NUKE: baseNuke++; break;
            }
        }

        int desiredFactoriesTotal = Math.Clamp(4 + income / 32 + (int)(credits / 14000.0), 4, 68);
        int ownFactoriesTotal = own.FactoriesLand + own.FactoriesAir + own.FactoriesSea + own.FactoriesMech + own.FactoriesExp;
        int maxBuildingsPerBase = baseZone.Kind == AetherKingdomBrain.BaseZoneKind.Main ? 64 : 48;
        bool overcrowded = baseTotalBuildings >= maxBuildingsPerBase;
        bool landConnected = state.LandConnectedToEnemy;
        bool hasWater = state.HasWaterAccess;

        int desiredLandFacGlobal = landConnected
            ? Math.Max(2, (int)(desiredFactoriesTotal * 0.40f))
            : Math.Clamp(1 + own.BaseCount / 3, 1, 4);
        int desiredAirFacGlobal = landConnected
            ? Math.Max(1, (int)(desiredFactoriesTotal * 0.24f))
            : Math.Max(2, (int)(desiredFactoriesTotal * (hasWater ? 0.44f : 0.62f)));
        int desiredMechFacGlobal = landConnected
            ? ((phase == GamePhase.Early && credits < 2800.0) ? 0 : Math.Max(1, (int)(desiredFactoriesTotal * 0.22f)))
            : ((credits >= 18000.0 && own.FactoriesLand >= 1) ? 1 : 0);
        int desiredExpFacGlobal = (allowExp && (credits >= 12000.0 || phase >= GamePhase.Late))
            ? Math.Clamp(1 + (int)(credits / 35000.0) + (income / 140), 1, landConnected ? 12 : 4)
            : 0;
        int desiredSeaFacGlobal = hasWater
            ? (landConnected ? Math.Max(1, (int)(desiredFactoriesTotal * 0.18f)) : Math.Max(2, (int)(desiredFactoriesTotal * 0.36f)))
            : 0;

        int mapAreaTiles = world.CurrentMap != null ? world.CurrentMap.Width * world.CurrentMap.Height : 40000;
        int maxFabsGlobal = cfg.ComputeDynamicFabCap(intel, mapAreaTiles);
        int desiredFabsGlobal = (own.Extractors >= 2 || income >= 25 || credits >= 1800.0 || phase != GamePhase.Early)
            ? Math.Clamp(10 + own.BaseCount * 8 + ownFactoriesTotal * 2 + income / 25, 10, maxFabsGlobal)
            : 0;

        int desiredAntiNukesGlobal = (!noNukes && (credits >= 10000.0 || threat.NukeThreat > 0 || phase >= GamePhase.Late))
            ? Math.Clamp(1 + own.BaseCount / 2 + (threat.NukeThreat > 0 ? 2 : 0), 1, 12)
            : 0;

        int desiredNukesGlobal = (!noNukes && credits >= cfg.NukeMinCredits && income >= cfg.NukeMinIncome && own.AntiNukes >= 1)
            ? Math.Clamp(1 + (int)(credits / 75000.0), 1, 8)
            : 0;

        int perBaseLandCap = landConnected ? (credits >= 50000.0 ? 6 : 4) : 1;
        int perBaseAirCap = landConnected ? (credits >= 50000.0 ? 5 : 3) : (credits >= 30000.0 ? 7 : 5);
        int perBaseMechCap = landConnected ? (credits >= 50000.0 ? 4 : 3) : 1;
        int perBaseExpCap = landConnected ? (credits >= 60000.0 ? 3 : 2) : 1;
        int perBaseSeaCap = landConnected ? (credits >= 50000.0 ? 4 : 3) : (credits >= 30000.0 ? 7 : 5);

        bool islandSafe = !landConnected && !baseZone.UnderAttack && nearestEnemyDist >= 1500f;
        bool rearShielded = baseZone.Kind != AetherKingdomBrain.BaseZoneKind.ForwardOutpost && !baseZone.UnderAttack &&
                            (nearestEnemyDist >= 2200f || islandSafe || HasOuterShieldBase(world, intel, state, baseZone, teamId));
        bool protectedMain = baseZone.Kind == AetherKingdomBrain.BaseZoneKind.Main && !baseZone.UnderAttack && (baseTurret >= 1 || nearestEnemyDist >= 1500f);
        bool fortifiedMid = baseZone.Kind != AetherKingdomBrain.BaseZoneKind.ForwardOutpost && !baseZone.UnderAttack &&
                            (baseTurret >= 2 || nearestEnemyDist >= 1700f) && (baseAA >= 1 || baseTurret >= 2);
        int perBaseFabCap = rearShielded
            ? ((baseZone.Kind == AetherKingdomBrain.BaseZoneKind.Main || credits >= 20000.0) ? 28 : 20)
            : (protectedMain ? 22 : (fortifiedMid ? 12 : 0));

        RwUnitDef? bestBuilding = null;
        float bestScore = -1f;

        foreach (WWUnitProfile p in catalog.AllProfiles)
        {
            if (skip != null && skip.Contains(p.TypeId)) continue;
            if (p.IsSkirmishExcluded || !p.IsBuilding || p.Role == WWRole.OTHER) continue;
            if (p.TechTier > maxTechTier) continue;
            if (!WWUnitBridge.CanBaseBuild(world, baseZone, p.Def, registry, catalog)) continue;

            if (reserve > 0.0 && p.Role != WWRole.ECON_EXTRACTOR && p.TypeId != state.GoalUnitTypeId)
            {
                bool isNonEssential =
                    (p.Role == WWRole.TURRET_GROUND && baseTurret >= 2 && !baseZone.UnderAttack) ||
                    p.Role == WWRole.OUTPOST ||
                    (p.Role == WWRole.ECON_FABRICATOR && own.Fabricators >= 6) ||
                    ((p.Role is WWRole.FACTORY_LAND or WWRole.FACTORY_AIR or WWRole.FACTORY_MECH or WWRole.FACTORY_SEA) && ownFactoriesTotal >= 4);
                if (isNonEssential && (credits - p.Price) < reserve)
                    continue;
            }

            float score = -1f;
            switch (p.Role)
            {
                case WWRole.ECON_EXTRACTOR:
                    if (hasFreePool)
                    {
                        score = baseExtractors == 0 ? 2.40f : MathF.Max(1.85f, 2.15f - baseExtractors * 0.03f);
                        if (credits < 3500.0) score += 0.30f;
                    }
                    break;

                case WWRole.TURRET_GROUND:
                    int targetBaseTurrets = isFrontline ? (phase == GamePhase.Early ? 2 : 5) : (phase == GamePhase.Early ? 1 : 3);
                    if (baseZone.UnderAttack) targetBaseTurrets += 2;
                    if (baseTurret < targetBaseTurrets)
                    {
                        score = isFrontline ? (0.98f / (1f + baseTurret * 0.32f)) : (0.48f / (1f + baseTurret * 0.55f));
                        if (baseZone.UnderAttack && baseTurret < 2) score += baseTurret == 0 ? 1.45f : 0.45f;
                        if (p.LowerName.Contains("lightning")) score *= 0.15f;
                        else if (credits >= 6000.0 && p.Price >= 1800) score += 0.22f;
                    }
                    break;

                case WWRole.TURRET_AA:
                    int targetBaseAA = (phase == GamePhase.Early && threat.AirRatio <= 0.05f) ? 1 : (isFrontline ? 6 : 3);
                    if (threat.AirRatio > 0.22f) targetBaseAA += 2;
                    if (baseAA < targetBaseAA)
                    {
                        score = isFrontline ? (0.88f / (1f + baseAA * 0.34f)) : (0.46f / (1f + baseAA * 0.50f));
                        if (threat.AirRatio > 0.25f) score += 0.38f;
                        if (p.LowerName.Contains("flak")) score *= 0.20f;
                        else if (credits >= 8000.0 && p.Price >= 1800) score += 0.18f;
                    }
                    break;

                case WWRole.DEFENSE_LASER:
                    if (phase != GamePhase.Early || credits >= 3500.0)
                    {
                        int targetLaser = isFrontline ? 3 : 1;
                        if (baseLaser < targetLaser && (baseTurret >= 1 || credits >= 6000.0))
                            score = isFrontline ? (0.85f / (1f + baseLaser * 0.55f)) : 0.40f;
                    }
                    break;

                case WWRole.DEFENSE_REPAIR:
                    int targetRepair = isFrontline ? 2 : 1;
                    if (baseRepair < targetRepair && (baseTotalBuildings >= 3 || isFrontline))
                        score = isFrontline ? (0.78f / (1f + baseRepair * 0.65f)) : 0.38f;
                    break;

                case WWRole.OUTPOST:
                    if (cfg.AllowOutposts && !overcrowded && phase != GamePhase.Early && baseOutpost == 0 &&
                        (isFrontline || baseZone.Kind == AetherKingdomBrain.BaseZoneKind.ResourceOutpost))
                        score = isFrontline ? 0.58f : 0.35f;
                    break;

                case WWRole.SUPER_ANTINUKE:
                    if (!noNukes && own.AntiNukes < desiredAntiNukesGlobal && baseAntiNuke == 0 &&
                        !IsAntiNukeCovered(intel, teamId, baseZone.X, baseZone.Y, 1650f))
                    {
                        score = (own.AntiNukes == 0 && credits >= 12000.0) ? 1.25f : 0.82f;
                        if (threat.NukeThreat > 0) score += 0.48f;
                    }
                    break;

                case WWRole.SUPER_NUKE:
                    if (!noNukes && !isFrontline && baseNuke == 0 && own.NukeSilos < desiredNukesGlobal &&
                        credits >= cfg.NukeMinCredits && income >= cfg.NukeMinIncome)
                        score = 0.78f + MathF.Min(0.48f, (float)(credits / 140000.0));
                    break;

                case WWRole.FACTORY_LAND:
                    if (!overcrowded && baseLandFac < perBaseLandCap && (own.FactoriesLand < desiredLandFacGlobal || ownFactoriesTotal < 3))
                    {
                        score = own.FactoriesLand == 0
                            ? ((own.Extractors >= 1 && credits >= 1400.0) ? 2.50f : 1.30f)
                            : (own.FactoriesLand == 1 && landConnected && credits >= 550.0 && own.TotalCombatUnits >= 2
                                ? 1.38f
                                : (0.88f / (1f + baseLandFac * 0.40f + own.FactoriesLand * 0.06f)));
                        if (isFrontline && baseTurret >= 2 && baseLandFac < 2) score += 0.25f;
                    }
                    break;

                case WWRole.FACTORY_AIR:
                    if (!overcrowded && baseAirFac < perBaseAirCap && own.FactoriesAir < desiredAirFacGlobal)
                    {
                        score = (own.FactoriesAir == 0 && (credits >= 1500.0 || !landConnected))
                            ? ((!landConnected && own.Extractors >= 1 && credits >= 1400.0) ? 2.45f : 0.98f)
                            : (0.75f / (1f + baseAirFac * 0.40f + own.FactoriesAir * 0.08f));
                        if (!landConnected) score += 0.35f;
                    }
                    break;

                case WWRole.FACTORY_MECH:
                    if (!overcrowded && baseMechFac < perBaseMechCap && own.FactoriesMech < desiredMechFacGlobal)
                    {
                        score = 0.78f / (1f + baseMechFac * 0.40f + own.FactoriesMech * 0.08f);
                        if (credits >= 5000.0 && baseMechFac == 0) score += 0.22f;
                    }
                    break;

                case WWRole.FACTORY_EXP:
                    if (!overcrowded && baseExpFac < perBaseExpCap && own.FactoriesExp < desiredExpFacGlobal && (!isFrontline || baseTurret >= 2))
                    {
                        score = 0.84f / (1f + own.FactoriesExp * 0.28f);
                        if (credits >= 30000.0 && baseExpFac == 0) score += 0.42f;
                    }
                    break;

                case WWRole.FACTORY_SEA:
                    if (!overcrowded && hasWater && baseSeaFac < perBaseSeaCap && own.FactoriesSea < desiredSeaFacGlobal && !hasFreePool)
                        score = 0.68f / (1f + baseSeaFac * 0.40f + own.FactoriesSea * 0.09f);
                    break;

                case WWRole.ECON_FABRICATOR:
                    bool fabSpaceOk = baseTotalBuildings < (maxBuildingsPerBase + 20);
                    if (!hasFreePool && fabSpaceOk && baseFabs < perBaseFabCap && own.Fabricators < desiredFabsGlobal &&
                        (own.Extractors >= 2 || income >= 25 || credits >= 1800.0))
                    {
                        if (rearShielded || protectedMain)
                        {
                            score = 1.28f / (1f + baseFabs * 0.05f);
                            if (own.Fabricators < desiredFabsGlobal / 2 || income < 500) score += 0.20f;
                            if (baseFabs < 6) score += 0.10f;
                        }
                        else if (fortifiedMid)
                        {
                            score = 0.84f / (1f + baseFabs * 0.09f);
                            if (credits >= 10000.0 && baseFabs < 5) score += 0.16f;
                        }
                        if (score > 0f && poolsNearby && credits < 2500.0 && own.Fabricators >= 10)
                            score *= 0.72f;
                    }
                    break;
            }

            if (score > 0f)
            {
                score *= state.NextFloat(0.92f, 1.08f);
                if (score > bestScore) { bestScore = score; bestBuilding = p.Def; }
            }
        }

        baseZone.BuildScore = MathF.Max(0f, bestScore);
        if (bestBuilding != null)
        {
            WWUnitProfile? bp = catalog.Get(bestBuilding.RuntimeTypeId);
            if (bp != null && bp.Role == WWRole.ECON_FABRICATOR)
            {
                state.LastFabWantedTick = world.TickNumber;
                state.LastFabPrice = Math.Max(300, bp.Price);
            }
        }
        return bestBuilding;
    }

    private static bool HasOuterShieldBase(SimWorld world, WWIntel intel, AetherKingdomBrain.TeamState state, AetherKingdomBrain.BaseZone baseZone, int teamId)
    {
        float ex = 0f, ey = 0f, dSelf = float.MaxValue;
        for (int tid = 0; tid < WWIntel.MaxTeams; tid++)
        {
            WWIntel.TeamSnapshot ts = intel.Teams[tid];
            if (!ts.Alive || !world.AreTeamsHostile(teamId, tid)) continue;
            float d = MathF.Sqrt(baseZone.DistSq(ts.CenterX, ts.CenterY));
            if (d < dSelf) { dSelf = d; ex = ts.CenterX; ey = ts.CenterY; }
        }
        if (dSelf == float.MaxValue || dSelf < 100f) return true;

        float vx = (ex - baseZone.X) / dSelf;
        float vy = (ey - baseZone.Y) / dSelf;
        for (int i = 0; i < state.BaseZones.Count; i++)
        {
            AetherKingdomBrain.BaseZone other = state.BaseZones[i];
            if (ReferenceEquals(other, baseZone) || other.Destroyed || other.BuildingCount < 2) continue;
            float dOtherToEnemy = MathF.Sqrt((other.X - ex) * (other.X - ex) + (other.Y - ey) * (other.Y - ey));
            if (dOtherToEnemy >= dSelf - 350f) continue;

            float dx = other.X - baseZone.X;
            float dy = other.Y - baseZone.Y;
            float dBetween = MathF.Sqrt(dx * dx + dy * dy);
            if (dBetween <= 250f || dBetween >= dSelf) continue;
            if ((dx * vx + dy * vy) / dBetween >= 0.40f) return true;
        }
        return false;
    }

    private static int CountTurretsInBase(SimWorld world, WWUnitCatalog catalog, AetherKingdomBrain.BaseZone baseZone)
    {
        int count = 0;
        for (int i = 0; i < baseZone.BuildingsInBase.Count; i++)
        {
            UnitHandle uh = baseZone.BuildingsInBase[i];
            if (!world.Store.IsAlive(uh)) continue;
            WWUnitProfile? p = catalog.Get(world.Store.TypeId[uh.Index]);
            if (p != null && p.Role is WWRole.TURRET_GROUND or WWRole.TURRET_AA or WWRole.DEFENSE_LASER)
                count++;
        }
        return count;
    }

    public static bool IsAntiNukeCovered(WWIntel intel, int teamId, float x, float y, float radius)
    {
        WWIntel.TeamSnapshot ts = intel.GetTeam(teamId);
        float r2 = radius * radius;
        for (int i = 0; i < ts.AntiNukeBubbles.Count; i++)
        {
            WWIntel.AntiNukeBubble b = ts.AntiNukeBubbles[i];
            float dx = b.X - x;
            float dy = b.Y - y;
            if (dx * dx + dy * dy <= r2) return true;
        }
        return false;
    }
}
