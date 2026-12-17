using System;
using System.Collections.Generic;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public static partial class WWUnitBridge
{
    public static IReadOnlyList<WWUpgradeCandidate> GetUpgradeCandidates(RwUnitDef def, RwUnitRegistry registry)
    {
        EnsureCacheValid(registry);
        if (_upgradeCache.TryGetValue(def.RuntimeTypeId, out var cached))
            return cached;

        var list = new List<WWUpgradeCandidate>(4);
        for (int i = 0; i < def.Actions.Count; i++)
        {
            ActionDef act = def.Actions[i];
            if (act.IsHidden) continue;
            if (act.DisplayType.StartsWith("infoOnly", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.IsNullOrEmpty(act.ConvertTo) || RwIniDocument.IsSentinelNone(act.ConvertTo)) continue;

            WWActionMeta meta = GetActionMeta(def, act, registry);
            if (meta.SpecialKind != SpecialActionKind.Upgrade || meta.TargetDef == null) continue;

            list.Add(new WWUpgradeCandidate
            {
                Action = act,
                TargetDef = meta.TargetDef,
                Price = meta.Price,
                HasNextTier = meta.HasNextTier,
                Score = 25f
            });
        }

        _upgradeCache[def.RuntimeTypeId] = list;
        return list;
    }

    public static bool HasUpgradeAction(RwUnitDef def, RwUnitRegistry registry)
        => GetUpgradeCandidates(def, registry).Count > 0;

    public static WWUpgradeCandidate? PickBestUpgradeAction(
        RwUnitDef bldDef,
        WWRole role,
        bool isFrontline,
        double maxBudget,
        float airRatio,
        float groundSwarmRatio,
        RwUnitRegistry registry,
        Random? rng = null)
        => PickBestUpgradeAction(null, UnitHandle.Invalid, bldDef, role, isFrontline, maxBudget, airRatio, groundSwarmRatio, registry, rng, null, requireAffordable: false);

    public static WWUpgradeCandidate? PickBestUpgradeAction(
        SimWorld? world,
        UnitHandle bld,
        RwUnitDef bldDef,
        WWRole role,
        bool isFrontline,
        double maxBudget,
        float airRatio,
        float groundSwarmRatio,
        RwUnitRegistry registry,
        Random? rng = null,
        AetherKingdomBrain.TeamState? state = null,
        bool requireAffordable = true)
    {
        if (world != null && bld.IsValid)
        {
            if (!world.Store.IsAlive(bld)) return null;
            int s = bld.Index;
            if ((world.Store.Flags[s] & UnitFlags.UnderConstruction) != 0) return null;
            if (world.Store.UpgradeTargetTypeId[s] != 0) return null;
            if (world.Economy.GetActionQueueCount(s) > 0) return null;
        }

        IReadOnlyList<WWUpgradeCandidate> cands = GetUpgradeCandidates(bldDef, registry);
        if (cands.Count == 0) return null;

        double teamCredits = (world != null && bld.IsValid)
            ? world.Economy.GetTeam(world.Store.TeamId[bld.Index]).Credits
            : double.MaxValue;

        string roleName = role.ToString();
        WWUpgradeCandidate? best = null;

        for (int i = 0; i < cands.Count; i++)
        {
            WWUpgradeCandidate c = cands[i];
            if (c.Price > maxBudget || c.TargetDef == null) continue;
            if (requireAffordable && c.Price > teamCredits) continue;
            if (world != null && bld.IsValid && !CanRunActionStructurally(world, bld.Index, bldDef, c.Action, registry))
                continue;

            WWActionMeta meta = GetActionMeta(bldDef, c.Action, registry);
            string targetName = meta.TargetName;
            string combined = meta.Combined;
            bool hasNextTier = meta.HasNextTier;
            float sc = 25.0f;

            if (role == WWRole.ECON_EXTRACTOR)
            {
                sc = 56.0f;
                if (combined.Contains("overclock")) sc = isFrontline ? 22.0f : 72.0f;
                else if (combined.Contains("shield") || combined.Contains("reinforc")) sc = isFrontline ? 74.0f : 36.0f;
                else if (combined.Contains("t3") || combined.Contains("level 3") || c.TargetDef.Core.TechLevel >= 3) sc = 66.0f;
            }
            else if (role == WWRole.TURRET_GROUND)
            {
                bool isLightning = targetName.Contains("lightning") || combined.Contains("lightning");
                bool isFlame = targetName.Contains("flame") || combined.Contains("flame");
                bool isArtillery = targetName.Contains("artillery") || combined.Contains("artillery");
                if (isLightning)
                {
                    bool isT2 = targetName.Contains("t2") || combined.Contains("t2") || c.TargetDef.Core.TechLevel >= 2;
                    sc = isT2 ? 62.0f : 4.0f;
                }
                else if (isFlame)
                {
                    sc = groundSwarmRatio > 0.60f ? 32.0f : 14.0f;
                }
                else if (targetName.Contains("t3") || targetName.Contains("gunt3")
                         || combined.Contains("t3") || combined.Contains("level 3") || combined.Contains("gunt3"))
                {
                    sc = 94.0f;
                }
                else if (targetName.Contains("gun") || combined.Contains("gun") || combined.Contains("gunt2"))
                {
                    sc = 86.0f + (hasNextTier ? 12.0f : 0.0f);
                }
                else if (isArtillery)
                {
                    sc = 54.0f + (hasNextTier ? 6.0f : 0.0f);
                }
                else
                {
                    sc = 46.0f + (hasNextTier ? 10.0f : 0.0f);
                }
            }
            else if (role == WWRole.TURRET_AA)
            {
                bool isFlak = targetName.Contains("flak") || combined.Contains("flak");
                if (isFlak)
                    sc = 22.0f;
                else if (targetName.Contains("t3") || combined.Contains("t3") || combined.Contains("level 3"))
                    sc = 96.0f;
                else if (targetName.Contains("t2") || combined.Contains("t2") || combined.Contains("sam") || hasNextTier)
                    sc = 82.0f + (hasNextTier ? 12.0f : 0.0f);
                else
                    sc = 46.0f;
            }
            else if (roleName.StartsWith("FACTORY_", StringComparison.Ordinal))
            {
                sc = 64.0f;
            }
            else if (role == WWRole.ECON_FABRICATOR)
            {
                if (combined.Contains("t3") || combined.Contains("level 3") || c.TargetDef.Core.TechLevel >= 3) sc = 72.0f;
                else if (combined.Contains("t2") || combined.Contains("level 2") || c.TargetDef.Core.TechLevel >= 2) sc = 66.0f;
                else sc = 58.0f;
            }
            else if (role == WWRole.DEFENSE_LASER || role == WWRole.OUTPOST)
            {
                sc = 48.0f;
            }
            else if (bldDef.Core.Name.Contains("modular", StringComparison.OrdinalIgnoreCase))
            {
                if (combined.Contains("shield") || combined.Contains("laser") ||
                    combined.Contains("artillery") || combined.Contains("antiair") || combined.Contains("gun"))
                    sc = 62.0f;
                else
                    sc = 36.0f;
            }

            if (state != null)
                sc *= state.NextFloat(0.90f, 1.10f);
            else if (rng != null)
                sc *= 0.90f + (float)rng.NextDouble() * 0.20f;

            if (best == null || sc > best.Score)
            {
                best = new WWUpgradeCandidate
                {
                    Action = c.Action,
                    TargetDef = c.TargetDef,
                    Price = c.Price,
                    HasNextTier = c.HasNextTier,
                    Score = sc
                };
            }
        }

        return best;
    }

    public static bool CanAffordUpgradeNow(SimWorld world, RwUnitRegistry registry, UnitHandle bld, WWUpgradeCandidate uc)
    {
        if (!world.Store.IsAlive(bld)) return false;
        int s = bld.Index;
        if ((world.Store.Flags[s] & UnitFlags.UnderConstruction) != 0) return false;
        if (world.Store.UpgradeTargetTypeId[s] != 0 || world.Economy.GetActionQueueCount(s) > 0) return false;
        RwUnitDef? def = registry.GetUnitById(world.Store.TypeId[s]);
        if (def == null) return false;
        if (world.Economy.GetTeam(world.Store.TeamId[s]).Credits < uc.Price) return false;
        return CanRunActionStructurally(world, s, def, uc.Action, registry);
    }

    public static bool RunUpgradeAction(SimWorld world, RwUnitRegistry registry, UnitHandle bld, WWUpgradeCandidate uc)
    {
        if (!CanAffordUpgradeNow(world, registry, bld, uc)) return false;
        ActionDef act = uc.Action;
        if (act.PriceResources.IsEmpty && uc.Price > 0 && uc.TargetDef != null &&
            act.AddResources.IsEmpty && string.IsNullOrEmpty(act.WhenBuildingTemporarilyConvertTo))
        {
            return world.Economy.TryStartUpgrade(world, bld, uc.TargetDef, uc.Price);
        }
        return world.Economy.TryExecuteAction(world, registry, bld, act);
    }

    private static bool CanRunActionStructurally(SimWorld world, int slot, RwUnitDef def, ActionDef act, RwUnitRegistry registry)
    {
        if (act.IsActive == null && act.IsLocked == null && act.RequireConditional == null)
            return true;
        LogicEvalContext ctx = EconomyAndBuildSystem.BuildEvalContext(world, slot, def, world.Economy.GetQueueCount(slot), registry);
        if (act.IsActive != null && !act.IsActive.Evaluate(in ctx)) return false;
        if (act.IsLocked != null && act.IsLocked.Evaluate(in ctx)) return false;
        if (act.RequireConditional != null && !act.RequireConditional.Evaluate(in ctx)) return false;
        return true;
    }

    private static bool HasFollowUpUpgrade(RwUnitDef targetDef, RwUnitRegistry registry, int depth = 0)
    {
        if (depth > 4) return false;
        if (_followUpCache.TryGetValue(targetDef.RuntimeTypeId, out bool cached))
            return cached;

        bool result = false;
        for (int i = 0; i < targetDef.Actions.Count; i++)
        {
            ActionDef a = targetDef.Actions[i];
            if (a.IsHidden || string.IsNullOrEmpty(a.ConvertTo) || RwIniDocument.IsSentinelNone(a.ConvertTo))
                continue;
            if (a.AiIsDisabled != null && IsLiteralTrue(a.AiIsDisabled))
                continue;
            if (a.Price <= 0f && a.AddResources.Credits > 0f)
                continue;
            if (registry.GetUnit(a.ConvertTo) != null)
            {
                result = true;
                break;
            }
        }
        _followUpCache[targetDef.RuntimeTypeId] = result;
        return result;
    }
}
