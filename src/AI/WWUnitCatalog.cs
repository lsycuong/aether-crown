using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.AI;

public enum WWRole : byte
{
    FRONTLINE_ARMOR,
    SIEGE_ARTILLERY,
    ANTI_AIR_GROUND,
    AIR_INTERCEPTOR,
    AIR_GUNSHIP,
    AIR_BOMBER,
    NAVAL_SURFACE,
    NAVAL_AA,
    NAVAL_SUB,
    NAVAL_SIEGE,
    TITAN_EXP,
    BUILDER_BASIC,
    COMBAT_ENGINEER,
    TRANSPORT,
    FACTORY_LAND,
    FACTORY_AIR,
    FACTORY_SEA,
    FACTORY_MECH,
    FACTORY_EXP,
    TURRET_GROUND,
    TURRET_AA,
    DEFENSE_LASER,
    DEFENSE_REPAIR,
    ECON_EXTRACTOR,
    ECON_FABRICATOR,
    SUPER_NUKE,
    SUPER_ANTINUKE,
    OUTPOST,
    OTHER
}

public sealed class WWUnitProfile
{
    public RwUnitDef Def { get; init; } = null!;
    public ushort TypeId { get; init; }
    public string Name { get; init; } = "";
    public string LowerName { get; init; } = "";
    public WWRole Role { get; init; }
    public int Price { get; init; }
    public float Hp { get; init; }
    public float Shield { get; init; }
    public float EffectiveHp { get; init; }
    public float Range { get; init; }
    public float Speed { get; init; }
    public MovementType MoveType { get; init; }
    public bool CanAttack { get; init; }
    public bool CanHitAir { get; init; }
    public bool CanHitLand { get; init; }
    public bool CanHitSub { get; init; }
    public bool IsFlying { get; init; }
    public bool IsNaval { get; init; }
    public bool IsHover { get; init; }
    public bool IsBuilding { get; init; }
    public bool IsBuilder { get; init; }
    public bool IsCombatEngineer { get; init; }
    public bool IsTransport { get; init; }
    public bool IsExtractor { get; init; }
    public bool IsFabricator { get; init; }
    public bool IsExperimental { get; init; }
    public bool IsNukeSilo { get; init; }
    public bool IsAntiNuke { get; init; }
    public bool IsLaserDef { get; init; }
    public bool IsRepairBay { get; init; }
    public bool IsOutpost { get; init; }
    public bool IsModularSpider { get; init; }
    public bool IsCommandCenter { get; init; }
    public bool IsSupplyDepot { get; init; }
    public bool IsBug { get; init; }
    public bool IsModUnit { get; init; }
    public bool IsSkirmishExcluded { get; init; }
    public int TechTier { get; init; }
    public float PowerScore { get; init; }
}

/// <summary>
/// Dynamic capability-driven classifier for all vanilla + .ini + Bug + Void Leviathans + mod units,
/// Capability-driven Aether Crown unit classifier. Strictly separates builders from combat rosters (except TITAN_EXP).
/// </summary>
public sealed class WWUnitCatalog
{
    private readonly Dictionary<ushort, WWUnitProfile> _byTypeId = new();
    private readonly Dictionary<string, WWUnitProfile> _byName = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<WWUnitProfile> AllProfiles => _byTypeId.Values;

    public void Build(RwUnitRegistry registry)
    {
        _byTypeId.Clear();
        _byName.Clear();

        foreach (RwUnitDef def in registry.AllUnits)
        {
            var prof = Classify(def, registry);
            _byTypeId[def.RuntimeTypeId] = prof;
            _byName[def.Core.Name] = prof;
            foreach (string alt in def.Core.AltNames)
            {
                if (!string.IsNullOrWhiteSpace(alt) && !_byName.ContainsKey(alt))
                    _byName[alt] = prof;
            }
        }
    }

    public WWUnitProfile? Get(ushort typeId) => _byTypeId.TryGetValue(typeId, out var p) ? p : null;
    public WWUnitProfile? Get(string name) => _byName.TryGetValue(name, out var p) ? p : null;

    private static WWUnitProfile Classify(RwUnitDef def, RwUnitRegistry registry)
    {
        string name = def.Core.Name;
        string lower = name.ToLowerInvariant();
        MovementType move = def.Movement.MovementType;
        int price = Math.Max(0, (int)def.Core.Price);
        float hp = MathF.Max(1.0f, def.Core.MaxHp);
        float shield = MathF.Max(0.0f, def.Core.MaxShield);
        float effHp = hp + shield * 1.4f;
        float range = def.Attack.MaxAttackRange;
        bool canAttack = def.Attack.CanAttack;
        bool hitAir = def.Attack.CanAttackFlyingUnits;
        bool hitLand = def.Attack.CanAttackLandUnits;
        bool hitSub = def.Attack.CanAttackUnderwaterUnits;
        bool isBuilding = def.Core.IsBuilding;
        bool buildsAnything = HasBuildableEntries(def);
        bool isBuilder = def.Core.IsBuilder || def.Ai.UseAsBuilder || (!isBuilding && buildsAnything);
        bool isExtractor = isBuilding && (def.Core.ResourceRate > 0f || lower.Contains("extractor"));
        bool isTransport = def.Core.MaxTransportingUnits > 0;
        bool isFlying = move == MovementType.Air;
        bool isNaval = move == MovementType.Water;
        bool isHover = move == MovementType.Hover || move == MovementType.OverCliffWater;

        bool isNuke = HasNukeLaunchCapability(def) ||
                      (def.Core.IsLockedIfGameModeNoNuke && !HasAntiNukeCapability(def) && !lower.Contains("anti")) ||
                      (lower.Contains("nuke") && !lower.Contains("anti"));
        bool isAntiNuke = HasAntiNukeCapability(def) || lower.Contains("antinuke");
        bool isLaserDef = (isBuilding && !canAttack && def.Core.EnergyMax > 0f && def.Core.EnergyRegen > 0f && def.Core.NanoRange > 0f)
                          || lower.StartsWith("laserdefence") || lower.Contains("laserdefense");
        bool isRepairBay = (isBuilding && isBuilder && !canAttack && def.Core.NanoRange > 0f && def.Core.CanBuildUnits.Count == 0 && def.CanBuild.Count == 0)
                           || lower.StartsWith("repairbay");
        bool isSupplyDepot = lower.Contains("supplydepot");
        bool isOutpost = (isBuilding && !canAttack && def.Core.FogOfWarSightRange >= 25 && !isExtractor && !isAntiNuke && !isNuke)
                         || def.Core.Tags.Exists(t => t.Equals("watchtower", StringComparison.OrdinalIgnoreCase))
                         || lower.Contains("outpost");

        bool isCommandCenter = isBuilding && !isExtractor && !isNuke && !isAntiNuke &&
                               (lower == "bld_command_citadel" || lower == "commandcenter" ||
                                ((def.Core.GenerationCredits > 0 || HasCreditGenTag(def)) && buildsAnything && BuildsAnyBuilder(def, registry)));
        bool isFab = isBuilding && !isExtractor && !isCommandCenter && !isOutpost && !isSupplyDepot && !isNuke && !isAntiNuke &&
                     !canAttack && !buildsAnything &&
                     (def.Core.GenerationCredits > 0 || lower.Contains("fabricator"));

        bool isModularSpider = lower == "modularspider" || lower.StartsWith("modularspider_");
        bool isExp = !isBuilding && (def.Core.IsExperimental || def.Core.EraTier >= 4 || price >= 12000
                     || lower == "hum_solaris"
                     || lower.Contains("experimental") || lower.Contains("experiemental"));

        // Experimental Spiders have isBuilder=true but MUST be classified as TITAN_EXP, never Combat Engineers.
        bool isCombatEng = !isExperimentalOrBuilding(isExp, isBuilding) && isBuilder &&
                           (price >= 2200 || lower.Contains("engineer") || (canAttack && hp >= 300f));

        int tier = Math.Clamp((int)def.Core.EraTier, 1, 4);
        if (def.Core.TechLevel > tier) tier = Math.Min(4, def.Core.TechLevel);
        if (tier <= 1 && (price >= 1400 || lower.Contains("t2") || lower.Contains("catapult"))) tier = 2;

        WWRole role = DetermineRole(
            def, registry, lower, move, price, range, canAttack, hitAir, hitLand, hitSub,
            isBuilding, isBuilder, isCombatEng, isTransport, isExtractor, isFab,
            isExp, isNuke, isAntiNuke, isLaserDef, isRepairBay, isOutpost, isCommandCenter,
            isFlying, isNaval, buildsAnything);

        bool isBug = def.Core.IsBug || lower.StartsWith("bug", StringComparison.Ordinal);
        bool isModUnit = !string.Equals(def.ModName, "vanilla", StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(def.ModName, "assets", StringComparison.OrdinalIgnoreCase);

        bool excluded = def.Core.Disabled || !def.Core.ShowInEditor
                        || lower.StartsWith("modularspider_") || lower.Contains("transition")
                        || IsSkirmishInvalidName(lower);

        float powerScore = MathF.Max(1.0f, price / 250.0f) + (effHp / 450.0f);
        if (canAttack) powerScore += range / 120.0f;
        if (isExp) powerScore *= 1.35f;

        return new WWUnitProfile
        {
            Def = def,
            TypeId = def.RuntimeTypeId,
            Name = name,
            LowerName = lower,
            Role = role,
            Price = price,
            Hp = hp,
            Shield = shield,
            EffectiveHp = effHp,
            Range = range,
            Speed = def.Movement.WorldSpeedPxPerSec,
            MoveType = move,
            CanAttack = canAttack,
            CanHitAir = hitAir,
            CanHitLand = hitLand,
            CanHitSub = hitSub,
            IsFlying = isFlying,
            IsNaval = isNaval,
            IsHover = isHover,
            IsBuilding = isBuilding,
            IsBuilder = isBuilder,
            IsCombatEngineer = isCombatEng,
            IsTransport = isTransport,
            IsExtractor = isExtractor,
            IsFabricator = isFab,
            IsExperimental = isExp,
            IsNukeSilo = isNuke,
            IsAntiNuke = isAntiNuke,
            IsLaserDef = isLaserDef,
            IsRepairBay = isRepairBay,
            IsOutpost = isOutpost,
            IsModularSpider = isModularSpider,
            IsCommandCenter = isCommandCenter,
            IsSupplyDepot = isSupplyDepot,
            IsBug = isBug,
            IsModUnit = isModUnit,
            IsSkirmishExcluded = excluded,
            TechTier = tier,
            PowerScore = powerScore
        };
    }

    private static bool isExperimentalOrBuilding(bool isExp, bool isBuilding) => isExp || isBuilding;

    private static bool IsSkirmishInvalidName(string ln)
    {
        return ln == "test_tank"
               || ln == "custom_tank"
               || ln == "flare_10s"
               || ln == "example_faction_picker"
               || ln == "creditscrates"
               || ln == "crystal_mid"
               || ln == "wall_v"
               || ln == "ladybug"
               || ln == "supplydepot"
               || ln == "fogrevealer"
               || ln == "missing"
               || ln == "dummynonunitwithteam"
               || ln == "zonemarker"
               || ln == "damagingborder"
               || ln == "editororbuilder"
               || ln == "spreadingfire";
    }

    private static bool HasNukeLaunchCapability(RwUnitDef def)
    {
        for (int i = 0; i < def.Actions.Count; i++)
        {
            ActionDef a = def.Actions[i];
            if (a.AiUse.Equals("launch", StringComparison.OrdinalIgnoreCase)) return true;
            if (!string.IsNullOrEmpty(a.FireTurretXAtGround))
            {
                if (def.TurretsByName.TryGetValue(a.FireTurretXAtGround, out var td) &&
                    def.ProjectilesByName.TryGetValue(td.ProjectileName, out var pd) &&
                    (pd.NukeWeapon || pd.Tags.Exists(t => t.Equals("nuke", StringComparison.OrdinalIgnoreCase))))
                    return true;
            }
        }
        return def.Ai.AiTags.Exists(t => t.Equals("nukeLauncher", StringComparison.OrdinalIgnoreCase));
    }

    private static bool HasAntiNukeCapability(RwUnitDef def)
    {
        for (int i = 0; i < def.Turrets.Count; i++)
        {
            if (def.Turrets[i].InterceptProjectilesWithTags.Contains("nuke", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        if (def.Core.IsBuilding && def.Core.IsLockedIfGameModeNoNuke)
        {
            for (int i = 0; i < def.Actions.Count; i++)
            {
                if (def.Actions[i].AddResources.Ammo > 0 &&
                    string.IsNullOrEmpty(def.Actions[i].FireTurretXAtGround) &&
                    !def.Actions[i].AiUse.Equals("launchAmmo", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static bool HasCreditGenTag(RwUnitDef def) => def.Core.GenerationCredits > 0;

    private static bool HasBuildableEntries(RwUnitDef def)
    {
        for (int i = 0; i < def.Core.CanBuildUnits.Count; i++)
        {
            string s = def.Core.CanBuildUnits[i];
            if (!string.IsNullOrWhiteSpace(s) &&
                !s.Equals("setRally", StringComparison.OrdinalIgnoreCase) &&
                !s.Equals("reclaim", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        for (int i = 0; i < def.CanBuild.Count; i++)
        {
            foreach (string s in RwIniDocument.SplitCommaList(def.CanBuild[i].TargetUnits))
            {
                if (!string.IsNullOrWhiteSpace(s) &&
                    !s.Equals("setRally", StringComparison.OrdinalIgnoreCase) &&
                    !s.Equals("reclaim", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
        }
        return false;
    }

    private static bool BuildsAnyBuilder(RwUnitDef def, RwUnitRegistry registry)
    {
        foreach (string name in EnumerateBuildableNames(def))
        {
            RwUnitDef? child = registry.GetUnit(name);
            if (child != null && !child.Core.IsBuilding && (child.Core.IsBuilder || child.Ai.UseAsBuilder))
                return true;
        }
        return false;
    }

    internal static IEnumerable<string> EnumerateBuildableNames(RwUnitDef def)
    {
        for (int i = 0; i < def.Core.CanBuildUnits.Count; i++)
        {
            string s = def.Core.CanBuildUnits[i].Trim();
            if (!string.IsNullOrEmpty(s)) yield return s;
        }
        for (int i = 0; i < def.CanBuild.Count; i++)
        {
            foreach (string s in RwIniDocument.SplitCommaList(def.CanBuild[i].TargetUnits))
            {
                if (!string.IsNullOrEmpty(s)) yield return s;
            }
        }
    }

    private static WWRole DetermineRole(
        RwUnitDef def, RwUnitRegistry registry, string ln, MovementType move, int price, float range,
        bool canAttack, bool hitAir, bool hitLand, bool hitSub,
        bool isBuilding, bool isBuilder, bool isCombatEng, bool isTransport,
        bool isExtractor, bool isFabricator, bool isExp,
        bool isNuke, bool isAntiNuke, bool isLaserDef, bool isRepairBay, bool isOutpost, bool isCommandCenter,
        bool isFlying, bool isNaval, bool buildsAnything)
    {
        if (isNuke) return WWRole.SUPER_NUKE;
        if (isAntiNuke) return WWRole.SUPER_ANTINUKE;
        if (isLaserDef) return WWRole.DEFENSE_LASER;
        if (isRepairBay) return WWRole.DEFENSE_REPAIR;
        if (isExtractor) return WWRole.ECON_EXTRACTOR;
        if (isFabricator) return WWRole.ECON_FABRICATOR;
        if (isOutpost) return WWRole.OUTPOST;

        if (isBuilding)
        {
            if (isCommandCenter) return WWRole.OTHER;
            if (buildsAnything)
                return ClassifyFactoryByCapabilities(def, registry, ln, move);
            if (ln.Contains("mechfactory")) return WWRole.FACTORY_MECH;
            if (canAttack && hitAir && !hitLand) return WWRole.TURRET_AA;
            if (canAttack) return WWRole.TURRET_GROUND;
            return WWRole.OTHER;
        }

        if (isExp && !isNaval) return WWRole.TITAN_EXP;
        if (isCombatEng) return WWRole.COMBAT_ENGINEER;
        if (isBuilder) return WWRole.BUILDER_BASIC;
        if (isTransport && !canAttack) return WWRole.TRANSPORT;
        if (ln == "dropship" || (ln.Contains("dropship") && !isExp)) return WWRole.TRANSPORT;

        if (isFlying)
        {
            if (!canAttack) return WWRole.OTHER;
            if (hitAir && !hitLand) return WWRole.AIR_INTERCEPTOR;
            if (ln.Contains("bomber") || (!hitAir && range <= 90.0f)) return WWRole.AIR_BOMBER;
            return WWRole.AIR_GUNSHIP;
        }

        if (isNaval)
        {
            if (!canAttack) return WWRole.OTHER;
            if (ln.Contains("sub") || (hitSub && !hitAir && range <= 245.0f)) return WWRole.NAVAL_SUB;
            if (hitAir && !hitLand) return WWRole.NAVAL_AA;
            if (range >= 285.0f || ln.Contains("missileship") || ln.Contains("carrier") || price >= 2200) return WWRole.NAVAL_SIEGE;
            return WWRole.NAVAL_SURFACE;
        }

        if (!canAttack) return WWRole.OTHER;
        if (hitAir && !hitLand) return WWRole.ANTI_AIR_GROUND;
        if (!hitAir && range >= 250.0f) return WWRole.SIEGE_ARTILLERY;
        if (ln.Contains("artillery")) return WWRole.SIEGE_ARTILLERY;
        return WWRole.FRONTLINE_ARMOR;
    }

    private static WWRole ClassifyFactoryByCapabilities(RwUnitDef def, RwUnitRegistry registry, string ln, MovementType move)
    {
        int airCount = 0, seaCount = 0, landCount = 0, mechCount = 0, expCount = 0, totalCombat = 0;
        foreach (string childName in EnumerateBuildableNames(def))
        {
            RwUnitDef? child = registry.GetUnit(childName);
            if (child == null || child.Core.IsBuilding || child.Core.Disabled) continue;
            if ((child.Core.IsBuilder || child.Ai.UseAsBuilder) && !child.Core.IsExperimental) continue;
            totalCombat++;
            if (child.Core.IsExperimental || child.Core.Price >= 12000) expCount++;
            if (child.Movement.MovementType == MovementType.Air) airCount++;
            else if (child.Movement.MovementType == MovementType.Water) seaCount++;
            else
            {
                landCount++;
                if (child.Legs.Count > 0 || child.Core.Name.Contains("mech", StringComparison.OrdinalIgnoreCase))
                    mechCount++;
            }
        }

        if (def.Core.IsExperimental || (totalCombat > 0 && expCount * 2 >= totalCombat) || ln.Contains("experimental"))
            return WWRole.FACTORY_EXP;
        if (move == MovementType.Water || (totalCombat > 0 && seaCount * 2 >= totalCombat && landCount == 0))
            return WWRole.FACTORY_SEA;
        if (totalCombat > 0 && airCount > 0 && (airCount >= landCount || ln.Contains("air") || ln.Contains("sanctum")))
            return WWRole.FACTORY_AIR;
        if (totalCombat > 0 && mechCount * 2 >= totalCombat)
            return WWRole.FACTORY_MECH;
        if (totalCombat > 0 && landCount > 0)
            return WWRole.FACTORY_LAND;
        if (ln.Contains("air") || ln.Contains("sanctum")) return WWRole.FACTORY_AIR;
        if (ln.Contains("sea") || ln.Contains("shipyard")) return WWRole.FACTORY_SEA;
        if (ln.Contains("mech") || ln.Contains("foundry")) return WWRole.FACTORY_MECH;
        return WWRole.FACTORY_LAND;
    }
}
