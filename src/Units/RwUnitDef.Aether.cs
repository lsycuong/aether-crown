using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.SimCore;

namespace AetherCrown.Units;

public sealed partial class CoreDef
{
    public ArmorClass ArmorClass { get; set; } = ArmorClass.Light;
    public DamageType DamageType { get; set; } = DamageType.Kinetic;
    public byte EraTier { get; set; } = 1;
    public byte FactionOwnerId { get; set; } // 0=Human/Solarian, 1=Elf, 2=Dwarf, 3=Orc, 4=Abyssal
    public byte SupplyCost { get; set; } = 1;
    public ushort TacticalTagMask { get; set; }
    public ushort ValueScore { get; set; }
    public bool IsSmartGate { get; set; }
    public bool HasLoadSharingShield { get; set; }
    public bool IsOilTrench { get; set; }
    public bool IsPalisade { get; set; }
    public bool HasShieldWall { get; set; }
    public bool IsWallPylon { get; set; }
    public bool IsStealth { get; set; }
    public bool IsDetector { get; set; }
    public bool IsSiegeRam { get; set; }
    public byte WarForgeChassisId { get; set; }
    public byte WarForgeCoreId { get; set; }
    public byte WarForgeWeapon0 { get; set; }
    public byte WarForgeWeapon1 { get; set; }
    public byte WarForgeWeapon2 { get; set; }
    public byte WarForgeAugmentId { get; set; }

    public void LoadAetherFields(Dictionary<string, string>? d)
    {
        if (d == null) return;
        EraTier = (byte)Math.Clamp(RwUnitDef.ParseInt(d, "eraTier", Math.Max(1, TechLevel)), 1, 4);
        SupplyCost = (byte)Math.Clamp(RwUnitDef.ParseInt(d, "supplyCost", 1), 0, 32);
        IsSmartGate = RwUnitDef.ParseBool(d, "isSmartGate", false);
        HasLoadSharingShield = RwUnitDef.ParseBool(d, "aegisLoadSharing", false);
        IsOilTrench = RwUnitDef.ParseBool(d, "isOilTrench", false);
        IsPalisade = RwUnitDef.ParseBool(d, "isPalisade", false);
        HasShieldWall = RwUnitDef.ParseBool(d, "shieldWall", false);
        IsWallPylon = RwUnitDef.ParseBool(d, "isWallPylon", false);
        IsStealth = RwUnitDef.ParseBool(d, "isStealth", false);
        IsDetector = RwUnitDef.ParseBool(d, "isDetector", false);
        IsSiegeRam = RwUnitDef.ParseBool(d, "isSiegeRam", false);

        if (d.TryGetValue("faction", out var fac))
        {
            FactionOwnerId = fac.Trim().ToLowerInvariant() switch
            {
                "solarian" or "human" or "0" => 0,
                "sylvan" or "elf" or "1" => 1,
                "ironhold" or "dwarf" or "2" => 2,
                "ashfang" or "orc" or "3" => 3,
                "abyssal" or "4" => 4,
                _ => 0
            };
        }

        if (d.TryGetValue("armorClass", out var ac))
        {
            ArmorClass = ac.Trim().ToLowerInvariant() switch
            {
                "medium" => ArmorClass.Medium,
                "heavy" => ArmorClass.Heavy,
                "fortified" => ArmorClass.Fortified,
                "aegis" => ArmorClass.Aegis,
                _ => ArmorClass.Light
            };
        }
        else if (IsBuilding)
        {
            ArmorClass = ArmorClass.Fortified;
        }
        else if (MaxShield > 0f && MaxShield >= MaxHp * 0.45f)
        {
            ArmorClass = ArmorClass.Aegis;
        }

        if (d.TryGetValue("damageType", out var dt))
        {
            DamageType = dt.Trim().ToLowerInvariant() switch
            {
                "pierce" => DamageType.Pierce,
                "siege" => DamageType.Siege,
                "arcane" => DamageType.Arcane,
                "skypiercer" => DamageType.SkyPiercer,
                _ => DamageType.Kinetic
            };
        }

        int alloy = RwUnitDef.ParseInt(d, "costAlloy", (int)Price);
        int crowns = RwUnitDef.ParseInt(d, "costCrowns", 0);
        int fuel = RwUnitDef.ParseInt(d, "costFuel", 0);
        int rations = RwUnitDef.ParseInt(d, "costRations", 0);
        int val = alloy + (int)(crowns * 0.8f) + fuel * 2 + (int)(rations * 0.5f);
        ValueScore = (ushort)Math.Clamp(val > 0 ? val : (int)Price, 1, 65000);
    }
}

public sealed partial class GraphicsDef
{
    public bool Directional8 { get; set; }
    public int DirActionCols { get; set; } = 4;

    public void LoadAetherFields(Dictionary<string, string>? d)
    {
        if (d == null) return;
        Directional8 = RwUnitDef.ParseBool(d, "directional8", false) || RwUnitDef.ParseBool(d, "dir5Sheet", false);
        DirActionCols = Math.Clamp(RwUnitDef.ParseInt(d, "dirActionCols", 4), 1, 8);
    }
}

public sealed partial class AttackDef
{
    public bool IsMelee { get; set; }
    public float CleaveRadius { get; set; }
    public float CleaveAngleDeg { get; set; } = 120f;
    public float CleaveDamageRatio { get; set; } = 0.55f;
    public float ChargeBonusMult { get; set; }
    public float KnockbackPx { get; set; }
    public bool IsSkySpear { get; set; }
    public bool IsInfernoTower { get; set; }

    public void LoadAetherFields(Dictionary<string, string>? d)
    {
        if (d == null) return;
        IsMelee = RwUnitDef.ParseBool(d, "isMelee", CanAttack && MaxAttackRange <= 64f);
        CleaveRadius = RwUnitDef.ParseFloat(d, "cleaveRadius", 0f);
        CleaveAngleDeg = RwUnitDef.ParseFloat(d, "cleaveAngleDeg", 120f);
        CleaveDamageRatio = RwUnitDef.ParseFloat(d, "cleaveDamageRatio", 0.55f);
        ChargeBonusMult = RwUnitDef.ParseFloat(d, "chargeBonusMult", 0f);
        KnockbackPx = RwUnitDef.ParseFloat(d, "knockbackPx", 0f);
        IsSkySpear = RwUnitDef.ParseBool(d, "isSkySpear", false);
        IsInfernoTower = RwUnitDef.ParseBool(d, "isInfernoTower", false);
    }
}

public sealed partial class ProjectileDef
{
    public DamageType? DamageTypeOverride { get; set; }
    public UnitStatusFlags StatusApply { get; set; }
    public float StatusDurationSec { get; set; }
    public bool CreatesCrater { get; set; }
    public float CraterRadius { get; set; }
    public float HealAmount { get; set; }
    public bool SanctifiesAllies { get; set; }
    public bool GroundsFlying { get; set; }

    public void LoadAetherFields(Dictionary<string, string> d)
    {
        if (d.TryGetValue("damageType", out var dt))
        {
            DamageTypeOverride = dt.Trim().ToLowerInvariant() switch
            {
                "kinetic" => DamageType.Kinetic,
                "pierce" => DamageType.Pierce,
                "siege" => DamageType.Siege,
                "arcane" => DamageType.Arcane,
                "skypiercer" => DamageType.SkyPiercer,
                _ => null
            };
        }
        if (d.TryGetValue("statusApply", out var sa))
        {
            foreach (string tok in RwIniDocument.SplitCommaList(sa))
            {
                StatusApply |= tok.Trim().ToLowerInvariant() switch
                {
                    "burn" => UnitStatusFlags.Burn,
                    "chill" => UnitStatusFlags.Chill,
                    "shock" or "emp" => UnitStatusFlags.Shock,
                    "corrode" => UnitStatusFlags.Corrode,
                    "stagger" or "grounded" => UnitStatusFlags.Stagger,
                    "sanctified" => UnitStatusFlags.Sanctified,
                    _ => UnitStatusFlags.None
                };
            }
        }
        StatusDurationSec = RwUnitDef.ParseFloat(d, "statusDuration", 0f);
        CreatesCrater = RwUnitDef.ParseBool(d, "createsCrater", false);
        CraterRadius = RwUnitDef.ParseFloat(d, "craterRadius", 0f);
        HealAmount = RwUnitDef.ParseFloat(d, "healAmount", 0f);
        SanctifiesAllies = RwUnitDef.ParseBool(d, "sanctifiesAllies", false);
        GroundsFlying = RwUnitDef.ParseBool(d, "groundsFlying", false);
    }
}

public static partial class RwUnitDefCacheBuilder
{
    /// <summary>
    /// Computes the 16-bit TacticalTagMask (CATALOG_UNITS §2 / Watchlist #4) once at load-time
    /// or after Arcane War-Forge blueprint assembly so AetherKingdomBrain counters both catalog and custom/mod units in O(1).
    /// </summary>
    public static ushort ComputeTacticalTags(RwUnitDef def)
    {
        TacticalTagMask mask = TacticalTagMask.None;
        CoreDef core = def.Core;
        AttackDef atk = def.Attack;
        MovementType move = def.Movement.MovementType;

        bool hasSplash = atk.CleaveRadius > 0f;
        bool hasAntiShield = core.DamageType == DamageType.Arcane;
        bool hasSiegeProj = core.DamageType == DamageType.Siege;
        bool hasAntiArmorProj = core.DamageType == DamageType.Pierce || core.DamageType == DamageType.Siege;
        bool hasSupportProj = false;

        for (int i = 0; i < def.Projectiles.Count; i++)
        {
            ProjectileDef p = def.Projectiles[i];
            if (p.AreaRadius >= 28f && p.AreaDamage >= 12f) hasSplash = true;
            if (p.ShieldDamageMultiplier > 1.15f || p.DamageTypeOverride == DamageType.Arcane || (p.StatusApply & UnitStatusFlags.Shock) != 0)
                hasAntiShield = true;
            if (p.BuildingDamageMultiplier >= 1.25f || p.DamageTypeOverride == DamageType.Siege || p.CreatesCrater)
                hasSiegeProj = true;
            if (p.DamageTypeOverride == DamageType.Pierce || p.DirectDamage >= 60f)
                hasAntiArmorProj = true;
            if (p.HealAmount > 0f || p.SanctifiesAllies || (p.StatusApply & UnitStatusFlags.Sanctified) != 0)
                hasSupportProj = true;
        }

        if (hasSplash || atk.CleaveRadius > 0f) mask |= TacticalTagMask.SwarmClear;
        if (hasAntiArmorProj || core.DamageType == DamageType.Pierce) mask |= TacticalTagMask.AntiArmor;
        if (atk.CanAttackFlyingUnits || core.DamageType == DamageType.SkyPiercer || atk.IsSkySpear) mask |= TacticalTagMask.AntiAir;
        if (hasSiegeProj || core.DamageType == DamageType.Siege || core.IsSiegeRam) mask |= TacticalTagMask.Siege;
        if (hasAntiShield) mask |= TacticalTagMask.AntiShield;
        if (!core.IsBuilding && (core.HasShieldWall || core.ArmorClass == ArmorClass.Heavy || (atk.IsMelee && core.MaxHp >= 340f)))
            mask |= TacticalTagMask.Frontline;
        if (!core.IsBuilding && move != MovementType.Building && def.Movement.WorldSpeedPxPerSec >= 82f && atk.CanAttack)
            mask |= TacticalTagMask.Raider;
        if (!core.IsBuilding && atk.CanAttack && !atk.IsMelee && atk.MaxAttackRange >= 150f)
            mask |= TacticalTagMask.RangedBack;
        if (core.IsStealth) mask |= TacticalTagMask.Stealth;
        if (core.IsDetector || atk.CanAttackUnderwaterUnits) mask |= TacticalTagMask.Detector;
        if (core.MaxTransportingUnits > 0) mask |= TacticalTagMask.Transport;
        if (core.IsBuilder || def.Ai.UseAsBuilder) mask |= TacticalTagMask.Builder;
        if (hasSupportProj || core.NanoRepairSpeed > 1.1f || core.Tags.Exists(t => t.Equals("support", StringComparison.OrdinalIgnoreCase)))
            mask |= TacticalTagMask.Support;
        if (move == MovementType.Hover || move == MovementType.OverCliffWater) mask |= TacticalTagMask.Amphibious;
        if (move == MovementType.OverCliff || move == MovementType.OverCliffWater) mask |= TacticalTagMask.OverCliff;
        if (core.EraTier >= 4 && (core.IsExperimental || core.SupplyCost >= 12 || core.Price >= 1500f))
            mask |= TacticalTagMask.MythicCap;

        // Explicit INI tag overrides (comma-separated in [core] tacticalTags or tags)
        for (int i = 0; i < core.Tags.Count; i++)
        {
            switch (core.Tags[i].Trim().ToLowerInvariant())
            {
                case "swarmclear": mask |= TacticalTagMask.SwarmClear; break;
                case "antiarmor": mask |= TacticalTagMask.AntiArmor; break;
                case "antiair": mask |= TacticalTagMask.AntiAir; break;
                case "siege": mask |= TacticalTagMask.Siege; break;
                case "antishield": mask |= TacticalTagMask.AntiShield; break;
                case "frontline": mask |= TacticalTagMask.Frontline; break;
                case "raider": mask |= TacticalTagMask.Raider; break;
                case "rangedback": mask |= TacticalTagMask.RangedBack; break;
                case "stealth": mask |= TacticalTagMask.Stealth; break;
                case "detector": mask |= TacticalTagMask.Detector; break;
                case "transport": mask |= TacticalTagMask.Transport; break;
                case "builder": mask |= TacticalTagMask.Builder; break;
                case "support": mask |= TacticalTagMask.Support; break;
                case "amphibious": mask |= TacticalTagMask.Amphibious; break;
                case "overcliff": mask |= TacticalTagMask.OverCliff; break;
                case "mythiccap": mask |= TacticalTagMask.MythicCap; break;
            }
        }

        core.TacticalTagMask = (ushort)mask;
        return (ushort)mask;
    }

    private static void BuildAetherCombatCaches(RwUnitDef def)
    {
        UnitCombatCacheFlags cf = def.Attack.CachedFlags;
        if (def.Attack.CanAttack && (def.Attack.IsMelee || def.Attack.MaxAttackRange <= 64f))
        {
            def.Attack.IsMelee = true;
            cf |= UnitCombatCacheFlags.IsMelee;
        }
        if (def.Attack.CleaveRadius > 0f) cf |= UnitCombatCacheFlags.HasCleave;
        if (def.Core.HasShieldWall) cf |= UnitCombatCacheFlags.ShieldWall;
        if (def.Core.IsSmartGate) cf |= UnitCombatCacheFlags.SmartGate;
        if (def.Core.HasLoadSharingShield) cf |= UnitCombatCacheFlags.AegisLoadSharing;
        if (def.Core.IsOilTrench) cf |= UnitCombatCacheFlags.OilTrench;
        if (def.Attack.IsSkySpear || def.Core.DamageType == DamageType.SkyPiercer) cf |= UnitCombatCacheFlags.SkySpear;
        def.Attack.CachedFlags = cf;

        ComputeTacticalTags(def);
    }
}
