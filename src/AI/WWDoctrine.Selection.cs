using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWDoctrine
{
    public static RwUnitDef? PickBestUnitForFactory(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        WWIntel.TeamSnapshot own,
        RwUnitDef factoryDef,
        GamePhase phase,
        EnemyThreatProfile threat,
        bool hasWater,
        bool landConnected,
        bool needBuilder,
        double spendableCredits,
        long nowTick,
        long lastTransportQueuedTick,
        Random rng)
    {
        int totalBuilders = own.Builders + own.CombatEngineers;
        int maxBuilders = Math.Clamp(4 + Math.Max(1, own.BaseCount) * 2, 6, 44);
        return PickBestUnitForFactoryCore(
            world, registry, catalog, own, state: null, cfg: null,
            factory: UnitHandle.Invalid, factoryDef, phase, threat,
            hasWater, landConnected, hoverConnected: hasWater || !landConnected, poolsReachableByLand: landConnected,
            needBuilder, totalBuilders, maxBuilders, spendableCredits,
            isBaseUnderAttack: own.UnderMajorAttack, nowTick, lastTransportQueuedTick, rng);
    }

    public static RwUnitDef? PickBestUnitForFactory(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState state,
        AetherAiConfig cfg,
        UnitHandle factory,
        RwUnitDef factoryDef,
        GamePhase phase,
        EnemyThreatProfile threat,
        bool needBuilderUrgently,
        int totalBuildersLive,
        int maxGlobalBuilders,
        double spendableCredits,
        bool isBaseUnderAttack)
    {
        return PickBestUnitForFactoryCore(
            world, registry, catalog, own, state, cfg,
            factory, factoryDef, phase, threat,
            state.HasWaterAccess, state.LandConnectedToEnemy,
            state.HoverConnectedToEnemy, state.PoolsReachableByLand,
            needBuilderUrgently, totalBuildersLive, maxGlobalBuilders, spendableCredits,
            isBaseUnderAttack, world.TickNumber, state.LastTransportQueuedTick, rng: null);
    }

    private static RwUnitDef? PickBestUnitForFactoryCore(
        SimWorld world,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        WWIntel.TeamSnapshot own,
        AetherKingdomBrain.TeamState? state,
        AetherAiConfig? cfg,
        UnitHandle factory,
        RwUnitDef factoryDef,
        GamePhase phase,
        EnemyThreatProfile threat,
        bool hasWater,
        bool landConnected,
        bool hoverConnected,
        bool poolsReachableByLand,
        bool needBuilderUrgently,
        int totalBuildersLive,
        int maxGlobalBuilders,
        double spendableCredits,
        bool isBaseUnderAttack,
        long nowTick,
        long lastTransportQueuedTick,
        Random? rng)
    {
        TeamState team = world.Economy.GetTeam(own.TeamId);
        double credits = team.Credits;
        int income = own.EstimatedIncome;
        int aiDiff = state?.AiDifficulty ?? 0;

        List<RwUnitDef> candidates = WWUnitBridge.GetTrainableUnits(factoryDef, registry, catalog, credits);
        if (candidates.Count == 0) return null;

        WWUnitProfile? facProf = catalog.Get(factoryDef.RuntimeTypeId);
        bool isCommandCenter = facProf?.IsCommandCenter == true;
        bool isExpFactory = facProf?.Role == WWRole.FACTORY_EXP;
        bool isFrontline = isBaseUnderAttack || own.UnderMajorAttack;
        bool savingActive = (cfg?.EnableTreasurySavings ?? true) && state != null && state.IsSavingActive(credits, nowTick, world);
        int baseCount = Math.Max(1, own.BaseCount);
        int baseBuilders = ResolveBaseBuilderCount(world, state, factory, own.Builders);

        RwUnitDef? bestType = null;
        float bestScore = -1f;

        for (int idx = 0; idx < candidates.Count; idx++)
        {
            RwUnitDef candidate = candidates[idx];
            if (candidate.Core.IsBuilding) continue;

            WWUnitProfile? prof = catalog.Get(candidate.RuntimeTypeId);
            if (prof == null || prof.IsSkirmishExcluded) continue;
            if (cfg != null && !cfg.IsUnitAllowedForDifficulty(aiDiff, prof)) continue;

            if (prof.Price > credits + income * 14.0 && prof.Price > 3000) continue;
            if (prof.Price > credits && credits < prof.Price * 0.55) continue;
            if (prof.Price > spendableCredits && !(needBuilderUrgently && prof.IsBuilder && isCommandCenter))
            {
                if (savingActive && !prof.IsBuilder && !isBaseUnderAttack && own.TotalCombatUnits >= 10)
                    continue;
                if (prof.Price > credits)
                    continue;
            }

            bool isSession11Titan = prof.LowerName is "titan_strider" or "titan_rail" or "titan_sky";
            if (isSession11Titan &&
                ((!isExpFactory && phase < GamePhase.Late) ||
                 world.Titans.CountTeamTitans(own.TeamId) >= world.Titans.GetTitanCapForTeam(world, own.TeamId)))
                continue;

            float score;
            if (prof.IsBuilder)
            {
                if (totalBuildersLive >= maxGlobalBuilders) continue;
                if (!prof.IsCombatEngineer)
                {
                    bool canTrainBasicBuilderHere = isCommandCenter || own.CommandCenters.Count == 0 || own.Builders == 0;
                    if (needBuilderUrgently && canTrainBasicBuilderHere && baseBuilders < 2)
                        score = 185f;
                    else
                        continue;
                }
                else
                {
                    if (needBuilderUrgently)
                        score = (credits < 2500.0 && own.Builders == 0) ? 75f : 230f;
                    else if (phase != GamePhase.Early && credits >= 4000.0 && own.CombatEngineers < Math.Max(2, own.TotalCombatUnits / 16))
                        score = 52f;
                    else
                        continue;
                }
            }
            else if (prof.Role == WWRole.TRANSPORT)
            {
                if (landConnected && poolsReachableByLand) continue;
                if (savingActive || (nowTick - lastTransportQueuedTick) < 750) continue;

                int desiredTrans = !landConnected
                    ? 3
                    : (!poolsReachableByLand && phase != GamePhase.Early && own.TotalCombatUnits >= 15 && prof.IsFlying ? 1 : 0);

                if (own.Transports < desiredTrans)
                    score = (!landConnected && own.Transports == 0 && own.LandLockedCombat >= 3) ? 42f : 22f;
                else
                    continue;
            }
            else if (prof.LowerName == "nav_sonar_cutter" && (own.NavalSurface + own.NavalAA + own.NavalSub + own.NavalSiege) >= 3)
            {
                // Maintain >= 1 Sonar Ward Cutter per 3 warships (Watchlist #6)
                score = ScoreCombatCandidate(
                    world, factory, candidate, prof, own, phase, threat,
                    hasWater, landConnected, hoverConnected, isExpFactory, isFrontline, isBaseUnderAttack,
                    baseCount, credits, income, candidates.Count) * 1.45f;
            }
            else if (prof.CanAttack)
            {
                score = ScoreCombatCandidate(
                    world, factory, candidate, prof, own, phase, threat,
                    hasWater, landConnected, hoverConnected, isExpFactory, isFrontline, isBaseUnderAttack,
                    baseCount, credits, income, candidates.Count);
                if (score < 0f) continue;
                score *= ComputeTacticalTagCounterMultiplier(state, prof);
                score *= WWBrainActorProgression.ComputeUnitClassBalanceMultiplier(world, own.TeamId, candidate);
            }
            else
            {
                continue;
            }

            float jitter = state != null
                ? state.NextFloat(0.82f, 1.18f)
                : (rng != null ? 0.82f + (float)rng.NextDouble() * 0.36f : 1.0f);
            score *= jitter;

            if (score > bestScore)
            {
                bestScore = score;
                bestType = candidate;
            }
        }

        return bestType;
    }

    private static int ResolveBaseBuilderCount(SimWorld world, AetherKingdomBrain.TeamState? state, UnitHandle factory, int fallback)
    {
        if (state == null || !factory.IsValid) return fallback;
        float fx = world.Store.PosX[factory.Index];
        float fy = world.Store.PosY[factory.Index];
        for (int b = 0; b < state.BaseZones.Count; b++)
        {
            if (!state.BaseZones[b].Destroyed && state.BaseZones[b].Contains(fx, fy))
                return state.BaseZones[b].BuilderCount;
        }
        return fallback;
    }

    private static float ScoreCombatCandidate(
        SimWorld world,
        UnitHandle factory,
        RwUnitDef candidate,
        WWUnitProfile prof,
        WWIntel.TeamSnapshot own,
        GamePhase phase,
        EnemyThreatProfile threat,
        bool hasWater,
        bool landConnected,
        bool hoverConnected,
        bool isExpFactory,
        bool isFrontline,
        bool isBaseUnderAttack,
        int baseCount,
        double credits,
        int income,
        int candidateCount)
    {
        bool seaCapableGround = prof.IsHover
                                || prof.MoveType == MovementType.Hover
                                || prof.MoveType == MovementType.OverCliffWater
                                || prof.LowerName.Contains("amphibious", StringComparison.Ordinal);
        bool isLandLocked = !prof.IsFlying && !prof.IsNaval && !seaCapableGround;

        if (!landConnected && isLandLocked)
        {
            int maxIslandDefenseLand = Math.Clamp(baseCount * 4, 8, 36);
            if (!isBaseUnderAttack && own.LandLockedCombat >= maxIslandDefenseLand && own.TotalCombatUnits >= 14)
                return -1f;
            if (isExpFactory && credits < 65000.0)
                return -1f;
        }

        float targetRatio = GetTargetRatio(prof.Role, phase, threat, hasWater, landConnected);
        float currentRatio = GetCurrentRatio(prof.Role, own);

        float deficit = targetRatio - currentRatio;
        float ratioBoost = 1.0f + deficit * 9.5f;
        if (currentRatio < targetRatio * 0.5f) ratioBoost += 2.4f;
        else if (currentRatio > targetRatio * 1.45f && own.TotalCombatUnits >= 10) ratioBoost *= 0.14f;
        if (ratioBoost < 0.08f) ratioBoost = 0.08f;

        float tierScore = phase == GamePhase.Early
            ? (prof.Price <= 1100 ? (12f + prof.Price * 0.012f) : MathF.Max(2f, 25f - prof.Price * 0.002f))
            : phase switch
            {
                GamePhase.Mid => 12f + MathF.Min(28f, prof.Price * 0.006f),
                GamePhase.Late => 10f + MathF.Min(58f, prof.Price * 0.0045f),
                _ => 12f + MathF.Min(92f, prof.Price * 0.0040f)
            };

        float counterBoost = 1.0f;
        if (threat.AirRatio > 0.22f && prof.CanHitAir)
            counterBoost += 0.60f;
        if (threat.AirRatio > 0.50f)
        {
            if (prof.CanHitAir)
                counterBoost += prof.Role is WWRole.ANTI_AIR_GROUND or WWRole.AIR_INTERCEPTOR or WWRole.NAVAL_AA ? 1.15f : 0.75f;
            else
                counterBoost *= 0.35f;
        }
        if (threat.TurretDensity > 0.22f &&
            prof.Role is WWRole.SIEGE_ARTILLERY or WWRole.AIR_BOMBER or WWRole.NAVAL_SIEGE)
        {
            counterBoost += 0.55f;
        }
        if (threat.SubRatio > 0.10f)
        {
            if (prof.CanHitSub) counterBoost += 0.85f;
            if (prof.Role == WWRole.NAVAL_SUB || prof.LowerName.Contains("destroyer", StringComparison.Ordinal))
                counterBoost += 0.45f;
        }
        if (threat.ExpRatio > 0.08f &&
            (prof.Role is WWRole.TITAN_EXP or WWRole.SIEGE_ARTILLERY or WWRole.AIR_BOMBER or WWRole.NAVAL_SIEGE
             || prof.LowerName.Contains("tankdestroyer", StringComparison.Ordinal)
             || prof.LowerName.Contains("missileairship", StringComparison.Ordinal)
             || prof.Range >= 250f || prof.Price >= 2200))
        {
            counterBoost += 0.75f;
        }
        if (isFrontline && (prof.Role is WWRole.FRONTLINE_ARMOR or WWRole.TITAN_EXP))
            counterBoost += 0.25f;
        if (prof.Shield > 0f && phase != GamePhase.Early)
            counterBoost += 0.22f;

        if (!landConnected)
        {
            if (seaCapableGround) counterBoost *= hoverConnected ? 4.2f : 2.8f;
            else if (prof.IsFlying || prof.IsNaval) counterBoost *= 1.85f;
            else if (isLandLocked) counterBoost *= isBaseUnderAttack ? 0.65f : 0.14f;
        }
        else if (hasWater && seaCapableGround)
        {
            counterBoost += 0.35f;
        }

        if (isExpFactory)
        {
            if (prof.Role == WWRole.TITAN_EXP && credits >= 35000.0 &&
                (landConnected || prof.IsFlying || prof.IsNaval || seaCapableGround))
            {
                counterBoost += 0.85f;
            }
            else if (!prof.IsExperimental && prof.Price < 6000 && credits >= 14000.0)
            {
                counterBoost *= 0.20f;
            }
        }

        if (prof.IsModUnit && phase >= GamePhase.Mid)
            counterBoost += prof.IsExperimental ? 0.45f : 0.30f;

        if (income >= 120 && prof.Price <= 600 && own.TotalCombatUnits >= 14)
            counterBoost *= 0.15f;

        if (factory.IsValid && candidateCount > 1)
        {
            int alreadyQueued = world.Economy.GetQueuedCountForType(factory.Index, candidate.RuntimeTypeId);
            if (alreadyQueued >= 2) counterBoost *= 0.45f;
            else if (alreadyQueued == 1) counterBoost *= 0.72f;
        }

        return tierScore * ratioBoost * counterBoost;
    }
}
