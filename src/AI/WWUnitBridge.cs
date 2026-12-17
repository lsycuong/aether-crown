using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;
using AetherCrown.Units;

namespace AetherCrown.AI;

public enum SpecialActionKind : byte
{
    None = 0,
    Upgrade = 1,
    BuildNukeAmmo = 2,
    LaunchNuke = 3,
    BuildAntiNukeAmmo = 4,
    ModeTransform = 5,
    Unload = 6,
    Toggle = 7,
    RefundOrDowngrade = 8
}

public sealed class WWActionMeta
{
    public required ActionDef Action { get; init; }
    public SpecialActionKind SpecialKind { get; init; }
    public string TargetName { get; init; } = "";
    public RwUnitDef? TargetDef { get; init; }
    public string Combined { get; init; } = "";
    public bool IsToggle { get; init; }
    public bool IsRefundOrDowngrade { get; init; }
    public bool HasNextTier { get; init; }
    public int Price { get; init; }
}

public sealed class WWUpgradeCandidate
{
    public required ActionDef Action { get; init; }
    public RwUnitDef? TargetDef { get; init; }
    public int Price { get; init; }
    public float Score { get; set; }
    public bool HasNextTier { get; init; }
}

public sealed class WWBuildableBuildingsSet
{
    public List<WWUnitProfile> All { get; } = new();
    public List<WWUnitProfile> Extractors { get; } = new();
    public List<WWUnitProfile> Fabricators { get; } = new();
    public List<WWUnitProfile> LandFactories { get; } = new();
    public List<WWUnitProfile> AirFactories { get; } = new();
    public List<WWUnitProfile> SeaFactories { get; } = new();
    public List<WWUnitProfile> MechFactories { get; } = new();
    public List<WWUnitProfile> ExpFactories { get; } = new();
    public List<WWUnitProfile> GroundTurrets { get; } = new();
    public List<WWUnitProfile> AaTurrets { get; } = new();
    public List<WWUnitProfile> LaserDefenses { get; } = new();
    public List<WWUnitProfile> RepairBays { get; } = new();
    public List<WWUnitProfile> NukeSilos { get; } = new();
    public List<WWUnitProfile> AntiNukes { get; } = new();
    public List<WWUnitProfile> Outposts { get; } = new();
    public List<WWUnitProfile> OtherBuildings { get; } = new();

    public IReadOnlyList<WWUnitProfile> GetByRole(WWRole role) => role switch
    {
        WWRole.ECON_EXTRACTOR => Extractors,
        WWRole.ECON_FABRICATOR => Fabricators,
        WWRole.FACTORY_LAND => LandFactories,
        WWRole.FACTORY_AIR => AirFactories,
        WWRole.FACTORY_SEA => SeaFactories,
        WWRole.FACTORY_MECH => MechFactories,
        WWRole.FACTORY_EXP => ExpFactories,
        WWRole.TURRET_GROUND => GroundTurrets,
        WWRole.TURRET_AA => AaTurrets,
        WWRole.DEFENSE_LASER => LaserDefenses,
        WWRole.DEFENSE_REPAIR => RepairBays,
        WWRole.SUPER_NUKE => NukeSilos,
        WWRole.SUPER_ANTINUKE => AntiNukes,
        WWRole.OUTPOST => Outposts,
        _ => OtherBuildings
    };

    public RwUnitDef? PickBest(WWRole role, double maxBudget = double.MaxValue, bool preferCheapest = true)
    {
        IReadOnlyList<WWUnitProfile> list = GetByRole(role);
        WWUnitProfile? best = null;
        for (int i = 0; i < list.Count; i++)
        {
            WWUnitProfile p = list[i];
            if (p.Price > maxBudget) continue;
            if (best == null) { best = p; continue; }
            if (preferCheapest ? (p.Price < best.Price) : (p.PowerScore > best.PowerScore))
                best = p;
        }
        return best?.Def;
    }
}

/// <summary>
/// 1:1 C# port of WWUnitBridge.java: dynamic capability discovery &amp; caching from RwUnitRegistry
/// (zero hardcoded unit name assumptions), upgrade branch parsing/scoring, and special action detection.
/// </summary>
public static partial class WWUnitBridge
{
    private static RwUnitRegistry? _cachedRegistry;
    private static int _cachedUnitCount = -1;
    private static readonly Dictionary<ushort, List<WWUpgradeCandidate>> _upgradeCache = new();
    private static readonly Dictionary<ushort, WWBuildableBuildingsSet> _buildableCache = new();
    private static readonly Dictionary<(ushort UnitTypeId, string ActionName), WWActionMeta> _actionMetaCache = new();
    private static readonly Dictionary<ushort, bool> _followUpCache = new();

    private static void EnsureCacheValid(RwUnitRegistry registry)
    {
        if (ReferenceEquals(_cachedRegistry, registry) && _cachedUnitCount == registry.AllUnits.Count)
            return;

        _cachedRegistry = registry;
        _cachedUnitCount = registry.AllUnits.Count;
        _upgradeCache.Clear();
        _buildableCache.Clear();
        _actionMetaCache.Clear();
        _followUpCache.Clear();
    }

    public static void ClearCache()
    {
        _cachedRegistry = null;
        _cachedUnitCount = -1;
        _upgradeCache.Clear();
        _buildableCache.Clear();
        _actionMetaCache.Clear();
        _followUpCache.Clear();
    }

    public static bool IsCommandCenter(WWUnitProfile? prof) => prof != null && prof.IsCommandCenter;
    public static bool IsFactory(WWUnitProfile? prof) => prof != null && prof.Role is WWRole.FACTORY_LAND or WWRole.FACTORY_AIR or WWRole.FACTORY_SEA or WWRole.FACTORY_MECH or WWRole.FACTORY_EXP;

    public static bool IsFactoryIdleOrLowQueue(SimWorld world, UnitHandle fac, int maxQueue)
        => world.Store.IsAlive(fac) && world.Economy.GetQueueCount(fac.Index) < maxQueue;

    public static WWActionMeta GetActionMeta(RwUnitDef ownerDef, ActionDef act, RwUnitRegistry registry)
    {
        EnsureCacheValid(registry);
        var key = (ownerDef.RuntimeTypeId, act.Name);
        if (_actionMetaCache.TryGetValue(key, out var cached))
            return cached;

        RwUnitDef? targetDef = !string.IsNullOrEmpty(act.ConvertTo) && !RwIniDocument.IsSentinelNone(act.ConvertTo)
            ? registry.GetUnit(act.ConvertTo)
            : (!string.IsNullOrEmpty(act.UnitShownInUI) ? registry.GetUnit(act.UnitShownInUI) : null);

        string targetName = targetDef != null ? targetDef.Core.Name.ToLowerInvariant() : "";
        string combined = $"{targetName} {act.Text} {act.Description} {act.Name}".ToLowerInvariant();

        bool isToggle = combined.Contains("turnon") || combined.Contains("turnoff")
                        || combined.Contains("turn on") || combined.Contains("turn off");
        bool isRefund = (act.AiIsDisabled != null && IsLiteralTrue(act.AiIsDisabled))
                        || combined.Contains("refund") || combined.Contains("downgrade")
                        || (act.Price <= 0f && act.AddResources.Credits > 0f && targetDef != null);

        SpecialActionKind special = SpecialActionKind.None;
        if (isToggle)
            special = SpecialActionKind.Toggle;
        else if (isRefund)
            special = SpecialActionKind.RefundOrDowngrade;
        else if (IsLaunchNukeAction(ownerDef, act))
            special = SpecialActionKind.LaunchNuke;
        else if (IsBuildNukeAmmoAction(ownerDef, act))
            special = SpecialActionKind.BuildNukeAmmo;
        else if (IsBuildAntiNukeAmmoAction(ownerDef, act))
            special = SpecialActionKind.BuildAntiNukeAmmo;
        else if (act.AddWaypointType.Equals("unload", StringComparison.OrdinalIgnoreCase))
            special = SpecialActionKind.Unload;
        else if (targetDef != null)
        {
            bool isTransform = !ownerDef.Core.IsBuilding &&
                               !act.DisplayType.Equals("upgrade", StringComparison.OrdinalIgnoreCase) &&
                               (targetDef.Movement.MovementType != ownerDef.Movement.MovementType ||
                                MathF.Abs(targetDef.Movement.TargetHeight - ownerDef.Movement.TargetHeight) > 0.5f ||
                                targetName.Contains("underwater") || targetName.Contains("surface") ||
                                targetName.Contains("landed") || targetName.Contains("takeoff") ||
                                targetName.Contains("deployed") || combined.Contains("dive") ||
                                combined.Contains("surface") || combined.Contains("fly") || combined.Contains("deploy"));
            special = isTransform ? SpecialActionKind.ModeTransform : SpecialActionKind.Upgrade;
        }

        int price = act.Price > 0f ? (int)act.Price :
            (targetDef != null && special == SpecialActionKind.Upgrade
                ? Math.Max(0, (int)(targetDef.Core.Price - ownerDef.Core.Price))
                : 0);

        bool nextTier = targetDef != null && special == SpecialActionKind.Upgrade && HasFollowUpUpgrade(targetDef, registry);
        var meta = new WWActionMeta
        {
            Action = act,
            SpecialKind = special,
            TargetName = targetName,
            TargetDef = targetDef,
            Combined = combined,
            IsToggle = isToggle,
            IsRefundOrDowngrade = isRefund,
            HasNextTier = nextTier,
            Price = price
        };
        if (_actionMetaCache.Count < 4096)
            _actionMetaCache[key] = meta;
        return meta;
    }

    public static IReadOnlyList<WWActionMeta> GetSpecialActions(RwUnitDef ownerDef, RwUnitRegistry registry)
    {
        EnsureCacheValid(registry);
        var list = new List<WWActionMeta>(ownerDef.Actions.Count);
        for (int i = 0; i < ownerDef.Actions.Count; i++)
        {
            WWActionMeta meta = GetActionMeta(ownerDef, ownerDef.Actions[i], registry);
            if (meta.SpecialKind != SpecialActionKind.None)
                list.Add(meta);
        }
        return list;
    }

    public static WWBuildableBuildingsSet GetBuildableBuildings(RwUnitDef builderDef, RwUnitRegistry registry, WWUnitCatalog catalog)
    {
        EnsureCacheValid(registry);
        if (_buildableCache.TryGetValue(builderDef.RuntimeTypeId, out var cached))
            return cached;

        var set = new WWBuildableBuildingsSet();
        var seen = new HashSet<ushort>();

        foreach (string childName in WWUnitCatalog.EnumerateBuildableNames(builderDef))
        {
            if (childName.Equals("reclaim", StringComparison.OrdinalIgnoreCase) ||
                childName.Equals("setRally", StringComparison.OrdinalIgnoreCase) ||
                RwIniDocument.IsSentinelNone(childName))
                continue;

            RwUnitDef? child = registry.GetUnit(childName);
            if (child == null || child.Core.Disabled || !child.Core.IsBuilding) continue;
            if (!seen.Add(child.RuntimeTypeId)) continue;

            WWUnitProfile? prof = catalog.Get(child.RuntimeTypeId);
            if (prof == null) continue;

            set.All.Add(prof);
            switch (prof.Role)
            {
                case WWRole.ECON_EXTRACTOR: set.Extractors.Add(prof); break;
                case WWRole.ECON_FABRICATOR: set.Fabricators.Add(prof); break;
                case WWRole.FACTORY_LAND: set.LandFactories.Add(prof); break;
                case WWRole.FACTORY_AIR: set.AirFactories.Add(prof); break;
                case WWRole.FACTORY_SEA: set.SeaFactories.Add(prof); break;
                case WWRole.FACTORY_MECH: set.MechFactories.Add(prof); break;
                case WWRole.FACTORY_EXP: set.ExpFactories.Add(prof); break;
                case WWRole.TURRET_GROUND: set.GroundTurrets.Add(prof); break;
                case WWRole.TURRET_AA: set.AaTurrets.Add(prof); break;
                case WWRole.DEFENSE_LASER: set.LaserDefenses.Add(prof); break;
                case WWRole.DEFENSE_REPAIR: set.RepairBays.Add(prof); break;
                case WWRole.SUPER_NUKE: set.NukeSilos.Add(prof); break;
                case WWRole.SUPER_ANTINUKE: set.AntiNukes.Add(prof); break;
                case WWRole.OUTPOST: set.Outposts.Add(prof); break;
                default: set.OtherBuildings.Add(prof); break;
            }
        }

        _buildableCache[builderDef.RuntimeTypeId] = set;
        return set;
    }

    public static bool CanBuilderBuild(RwUnitDef builderDef, RwUnitDef candidateBuilding, RwUnitRegistry registry, WWUnitCatalog catalog)
    {
        if (!candidateBuilding.Core.IsBuilding || candidateBuilding.Core.Disabled) return false;
        WWBuildableBuildingsSet set = GetBuildableBuildings(builderDef, registry, catalog);
        for (int i = 0; i < set.All.Count; i++)
        {
            if (set.All[i].TypeId == candidateBuilding.RuntimeTypeId)
                return true;
        }
        return false;
    }

    public static bool CanBaseBuild(SimWorld world, AetherKingdomBrain.BaseZone baseZone, RwUnitDef candidateBuilding, RwUnitRegistry registry, WWUnitCatalog catalog)
    {
        for (int i = 0; i < baseZone.BuildersInBase.Count; i++)
        {
            UnitHandle bh = baseZone.BuildersInBase[i];
            if (!world.Store.IsAlive(bh)) continue;
            RwUnitDef? bDef = registry.GetUnitById(world.Store.TypeId[bh.Index]);
            if (bDef != null && CanBuilderBuild(bDef, candidateBuilding, registry, catalog))
                return true;
        }
        return false;
    }

    public static WWBuildableBuildingsSet GetTeamBuildableBuildings(
        SimWorld world,
        WWIntel.TeamSnapshot own,
        RwUnitRegistry registry,
        WWUnitCatalog catalog)
    {
        var merged = new WWBuildableBuildingsSet();
        var seen = new HashSet<ushort>();
        for (int i = 0; i < own.BuildersList.Count; i++)
        {
            UnitHandle bh = own.BuildersList[i];
            if (!world.Store.IsAlive(bh)) continue;
            RwUnitDef? bDef = registry.GetUnitById(world.Store.TypeId[bh.Index]);
            if (bDef == null) continue;
            WWBuildableBuildingsSet bSet = GetBuildableBuildings(bDef, registry, catalog);
            for (int k = 0; k < bSet.All.Count; k++)
            {
                WWUnitProfile p = bSet.All[k];
                if (!seen.Add(p.TypeId)) continue;
                merged.All.Add(p);
                ((List<WWUnitProfile>)merged.GetByRole(p.Role)).Add(p);
            }
        }
        return merged;
    }

    public static List<RwUnitDef> GetTrainableUnits(
        RwUnitDef factoryDef,
        RwUnitRegistry registry,
        WWUnitCatalog catalog,
        double maxBudget = double.MaxValue)
    {
        var outList = new List<RwUnitDef>();
        var seen = new HashSet<ushort>();
        int facTech = Math.Max(1, factoryDef.Core.TechLevel);
        WWUnitProfile? facProf = catalog.Get(factoryDef.RuntimeTypeId);
        bool allowExcludedChildren = facProf != null && facProf.IsSkirmishExcluded;

        foreach (string childName in WWUnitCatalog.EnumerateBuildableNames(factoryDef))
        {
            if (childName.Equals("reclaim", StringComparison.OrdinalIgnoreCase) ||
                childName.Equals("setRally", StringComparison.OrdinalIgnoreCase))
                continue;

            RwUnitDef? cand = registry.GetUnit(childName);
            if (cand == null || cand.Core.Disabled || cand.Core.IsBuilding) continue;
            if (cand.Core.Price > maxBudget || cand.Core.TechLevel > facTech) continue;
            if (!seen.Add(cand.RuntimeTypeId)) continue;

            WWUnitProfile? prof = catalog.Get(cand.RuntimeTypeId);
            if (prof == null) continue;
            if (prof.IsSkirmishExcluded && !allowExcludedChildren) continue;

            outList.Add(cand);
        }
        return outList;
    }

    public static RwUnitDef? FindProducibleBuilder(RwUnitDef factoryDef, RwUnitRegistry registry, WWUnitCatalog catalog)
    {
        foreach (string childName in WWUnitCatalog.EnumerateBuildableNames(factoryDef))
        {
            RwUnitDef? cand = registry.GetUnit(childName);
            if (cand == null || cand.Core.Disabled || cand.Core.IsBuilding) continue;
            WWUnitProfile? prof = catalog.Get(cand.RuntimeTypeId);
            if (prof != null && prof.IsBuilder && !prof.IsExperimental)
                return cand;
        }
        return null;
    }

    private static bool IsLaunchNukeAction(RwUnitDef ownerDef, ActionDef act)
    {
        if (act.AiUse.Equals("launch", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.IsNullOrEmpty(act.FireTurretXAtGround)) return false;
        if (ownerDef.TurretsByName.TryGetValue(act.FireTurretXAtGround, out var td) &&
            ownerDef.ProjectilesByName.TryGetValue(td.ProjectileName, out var pd))
        {
            return pd.NukeWeapon || pd.Tags.Exists(t => t.Equals("nuke", StringComparison.OrdinalIgnoreCase));
        }
        return false;
    }

    private static bool IsBuildNukeAmmoAction(RwUnitDef ownerDef, ActionDef act)
    {
        if (act.AiUse.Equals("launchAmmo", StringComparison.OrdinalIgnoreCase)) return true;
        if (act.AddResources.Ammo <= 0) return false;
        for (int i = 0; i < ownerDef.Actions.Count; i++)
        {
            if (IsLaunchNukeAction(ownerDef, ownerDef.Actions[i]))
                return true;
        }
        return false;
    }

    private static bool IsBuildAntiNukeAmmoAction(RwUnitDef ownerDef, ActionDef act)
    {
        if (act.AddResources.Ammo <= 0) return false;
        if (act.DisplayType.StartsWith("infoOnly", StringComparison.OrdinalIgnoreCase)) return false;
        for (int i = 0; i < ownerDef.Turrets.Count; i++)
        {
            if (ownerDef.Turrets[i].InterceptProjectilesWithTags.Contains("nuke", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return ownerDef.Core.Name.Contains("antinuke", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLiteralTrue(LogicBoolean lb)
        => lb.Source.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
}
