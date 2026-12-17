using System;
using System.Collections.Generic;

namespace AetherCrown.Units;

public sealed partial class AttackDef
{
    public bool CanAttack { get; set; }
    public bool CanAttackFlyingUnits { get; set; }
    public bool CanAttackLandUnits { get; set; } = true;
    public bool CanAttackUnderwaterUnits { get; set; }
    public bool CanAttackNotTouchingWaterUnits { get; set; } = true;
    public bool IsFixedFiring { get; set; }
    public float TurretSize { get; set; } = 12f;
    public float TurretTurnSpeed { get; set; } = 4f;
    public float TurretTurnSpeedAcceleration { get; set; }
    public float MaxAttackRange { get; set; } = 150f;
    public float ShootDelaySeconds { get; set; } = 1.0f;
    public bool TurretMultiTargeting { get; set; }
    public bool TurretRotateWithBody { get; set; } = true;
    public UnitCombatCacheFlags CachedFlags { get; set; }
    public bool CachesBuilt { get; set; }

    public void LoadFrom(Dictionary<string, string> d)
    {
        CanAttack = RwUnitDef.ParseBool(d, "canAttack", false);
        CanAttackFlyingUnits = RwUnitDef.ParseBool(d, "canAttackFlyingUnits", false);
        CanAttackLandUnits = RwUnitDef.ParseBool(d, "canAttackLandUnits", true);
        CanAttackUnderwaterUnits = RwUnitDef.ParseBool(d, "canAttackUnderwaterUnits", false);
        CanAttackNotTouchingWaterUnits = RwUnitDef.ParseBool(d, "canAttackNotTouchingWaterUnits", true);
        IsFixedFiring = RwUnitDef.ParseBool(d, "isFixedFiring", false);
        TurretSize = RwUnitDef.ParseFloat(d, "turretSize", 12f);
        TurretTurnSpeed = RwUnitDef.ParseFloat(d, "turretTurnSpeed", 4f);
        TurretTurnSpeedAcceleration = RwUnitDef.ParseFloat(d, "turretTurnSpeedAcceleration", 0f);
        MaxAttackRange = RwUnitDef.ParseFloat(d, "maxAttackRange", 150f);
        ShootDelaySeconds = RwUnitDef.ParseTimeSeconds(d, "shootDelay", 1.0f);
        TurretMultiTargeting = RwUnitDef.ParseBool(d, "turretMultiTargeting", false);
        TurretRotateWithBody = RwUnitDef.ParseBool(d, "turretRotateWithBody", true);
    }
}

public sealed class AiDef
{
    public bool UseAsBuilder { get; set; }
    public bool NotPassivelyTargetedByOtherUnits { get; set; }
    public bool DisableLeadTargeting { get; set; }
    public List<string> AiTags { get; } = new();

    public void LoadFrom(Dictionary<string, string> d)
    {
        UseAsBuilder = RwUnitDef.ParseBool(d, "useAsBuilder", false);
        NotPassivelyTargetedByOtherUnits = RwUnitDef.ParseBool(d, "notPassivelyTargetedByOtherUnits", false);
        DisableLeadTargeting = RwUnitDef.ParseBool(d, "disableLeadTargeting", false);
        if (d.TryGetValue("aiTags", out var at)) AiTags.AddRange(RwIniDocument.SplitCommaList(at));
    }
}

public sealed class TurretDef
{
    public string Name { get; set; } = "";
    public int TurretIndex { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Height { get; set; }
    public float IdleDir { get; set; }
    public float IdleDirReversing { get; set; }
    public float IdleSpin { get; set; }
    public bool ShouldResetTurret { get; set; } = true;

    public bool CanShoot { get; set; } = true;
    public bool Invisible { get; set; }
    public string Image { get; set; } = "";
    public bool? ImageApplyTeamColors { get; set; }
    public float ImageDrawOffsetX { get; set; }
    public float ImageDrawOffsetY { get; set; }
    public string ChargeEffectImage { get; set; } = "";

    public string ProjectileName { get; set; } = "";
    public float DelaySeconds { get; set; } = -1f; // <0 => use [attack] shootDelay
    public float WarmupSeconds { get; set; }
    public float WarmupCallDownRate { get; set; } = 4f;
    public bool WarmupNoReset { get; set; }
    public float WarmupShootDelayTransfer { get; set; }

    public string LinkDelayWithTurret { get; set; } = "";
    public int LinkDelayTurretIndex { get; set; } = -1;
    public string AttachedTo { get; set; } = "";
    public int AttachedToTurretIndex { get; set; } = -1;
    public bool Slave { get; set; }

    public float BarrelX { get; set; }
    public float BarrelY { get; set; }
    public float BarrelOffsetXOnOddShots { get; set; }

    public float RecoilOffset { get; set; }
    public float RecoilOutTimeSeconds { get; set; } = 4f / 60f;
    public float RecoilReturnTimeSeconds { get; set; } = 6f / 60f;

    public float LimitingRange { get; set; }
    public float LimitingMinRange { get; set; }
    public float LimitingAngle { get; set; }
    public float CanAttackMaxAngle { get; set; } = 5f;
    public float AimOffsetSpread { get; set; } = 0.6f;

    public float TurnSpeed { get; set; } = -1f; // <0 => use [attack] turretTurnSpeed
    public float TurnSpeedAcceleration { get; set; }
    public float TurnSpeedDeceleration { get; set; } = -1f; // <0 => equal to TurnSpeedAcceleration

    public bool? CanAttackFlyingUnits { get; set; }
    public bool? CanAttackLandUnits { get; set; }
    public bool? CanAttackUnderwaterUnits { get; set; }
    public bool? CanAttackNotTouchingWaterUnits { get; set; }
    public List<string> OnlyAttackUnitsWithTags { get; } = new();
    public List<string> OnlyAttackUnitsWithoutTags { get; } = new();

    public string ShootSound { get; set; } = "";
    public float ShootSoundVolume { get; set; } = 1f;
    public string ShootFlame { get; set; } = "";
    public string ShootLight { get; set; } = "";
    public float EnergyUsage { get; set; }
    public string InterceptProjectilesWithTags { get; set; } = "";
    public float InterceptProjectilesRange { get; set; }

    public string? ResolvedImagePath { get; set; }
    public string? ResolvedChargeEffectPath { get; set; }
    public ProjectileDef? CachedProjectile { get; set; }
    public string CachedShootSfx { get; set; } = "";
    public bool IsArcName { get; set; }
    public bool HasCustomShootFlame { get; set; }

    public static TurretDef Parse(string name, Dictionary<string, string> d)
    {
        bool canShoot = d.ContainsKey("canShoot")
            ? RwUnitDef.ParseBool(d, "canShoot", true)
            : RwUnitDef.ParseBool(d, "canAttack", true);

        float barrelY = 0f;
        if (d.TryGetValue("barrelY", out _)) barrelY = RwUnitDef.ParseFloat(d, "barrelY");
        else if (d.TryGetValue("size", out _)) barrelY = RwUnitDef.ParseFloat(d, "size");

        float idleDir = RwUnitDef.ParseFloat(d, "idleDir", 0f);
        float idleRev = d.ContainsKey("idleDirReversing") ? RwUnitDef.ParseFloat(d, "idleDirReversing", idleDir) : idleDir;

        var t = new TurretDef
        {
            Name = name,
            X = RwUnitDef.ParseFloat(d, "x"),
            Y = RwUnitDef.ParseFloat(d, "y"),
            Height = RwUnitDef.ParseFloat(d, "height"),
            IdleDir = idleDir,
            IdleDirReversing = idleRev,
            IdleSpin = RwUnitDef.ParseFloat(d, "idleSpin", 0f),
            ShouldResetTurret = RwUnitDef.ParseBool(d, "shouldResetTurret", true),
            CanShoot = canShoot,
            Invisible = ParseBoolLogic(d, "invisible", false),
            Image = d.TryGetValue("image", out var im) ? im : "",
            ImageApplyTeamColors = d.ContainsKey("image_applyTeamColors") ? RwUnitDef.ParseBool(d, "image_applyTeamColors", false) : null,
            ImageDrawOffsetX = RwUnitDef.ParseFloat(d, "image_drawOffsetX", 0f),
            ImageDrawOffsetY = RwUnitDef.ParseFloat(d, "image_drawOffsetY", 0f),
            ChargeEffectImage = d.TryGetValue("chargeEffectImage", out var ce) ? ce : "",
            ProjectileName = d.TryGetValue("projectile", out var pr) ? pr : "",
            DelaySeconds = d.ContainsKey("delay") ? RwUnitDef.ParseTimeSeconds(d, "delay", 1.0f) : -1f,
            WarmupSeconds = RwUnitDef.ParseTimeSeconds(d, "warmup", 0f),
            WarmupCallDownRate = RwUnitDef.ParseFloat(d, "warmupCallDownRate", 4f),
            WarmupNoReset = RwUnitDef.ParseBool(d, "warmupNoReset", false),
            WarmupShootDelayTransfer = RwUnitDef.ParseFloat(d, "warmupShootDelayTransfer", 0f),
            LinkDelayWithTurret = d.TryGetValue("linkDelayWithTurret", out var ldt) ? ldt.Trim() : "",
            AttachedTo = d.TryGetValue("attachedTo", out var att) ? att.Trim() : "",
            Slave = RwUnitDef.ParseBool(d, "slave", false),
            BarrelX = RwUnitDef.ParseFloat(d, "barrelX", 0f),
            BarrelY = barrelY,
            BarrelOffsetXOnOddShots = RwUnitDef.ParseFloat(d, "barrelOffsetX_onOddShots", 0f),
            RecoilOffset = RwUnitDef.ParseFloat(d, "recoilOffset", 0f),
            RecoilOutTimeSeconds = RwUnitDef.ParseTimeSeconds(d, "recoilOutTime", 4f / 60f),
            RecoilReturnTimeSeconds = RwUnitDef.ParseTimeSeconds(d, "recoilReturnTime", 6f / 60f),
            LimitingRange = RwUnitDef.ParseFloat(d, "limitingRange", 0f),
            LimitingMinRange = RwUnitDef.ParseFloat(d, "limitingMinRange", 0f),
            LimitingAngle = RwUnitDef.ParseFloat(d, "limitingAngle", 0f),
            CanAttackMaxAngle = RwUnitDef.ParseFloat(d, "canAttackMaxAngle", 5f),
            AimOffsetSpread = RwUnitDef.ParseFloat(d, "aimOffsetSpread", 0.6f),
            TurnSpeed = d.ContainsKey("turnSpeed") ? RwUnitDef.ParseFloat(d, "turnSpeed", 4f) : -1f,
            TurnSpeedAcceleration = RwUnitDef.ParseFloat(d, "turnSpeedAcceleration", 0f),
            TurnSpeedDeceleration = d.ContainsKey("turnSpeedDeceleration") ? RwUnitDef.ParseFloat(d, "turnSpeedDeceleration", 0f) : -1f,
            CanAttackFlyingUnits = ParseOptionalBool(d, "canAttackFlyingUnits"),
            CanAttackLandUnits = ParseOptionalBool(d, "canAttackLandUnits"),
            CanAttackUnderwaterUnits = ParseOptionalBool(d, "canAttackUnderwaterUnits"),
            CanAttackNotTouchingWaterUnits = ParseOptionalBool(d, "canAttackNotTouchingWaterUnits"),
            ShootSound = d.TryGetValue("shoot_sound", out var ss) ? ss.Trim() : "",
            ShootSoundVolume = RwUnitDef.ParseFloat(d, "shoot_sound_vol", 1f),
            ShootFlame = d.TryGetValue("shoot_flame", out var sf) ? sf.Trim() : "",
            ShootLight = d.TryGetValue("shoot_light", out var sl) ? sl.Trim() : "",
            EnergyUsage = RwUnitDef.ParseFloat(d, "energyUsage", 0f),
            InterceptProjectilesWithTags = d.TryGetValue("interceptProjectiles_withTags", out var ipt) ? ipt.Trim() : "",
            InterceptProjectilesRange = RwUnitDef.ParseFloat(d, "interceptProjectiles_andTargetingGroundUnderDistance", 0f)
        };
        if (d.TryGetValue("canOnlyAttackUnitsWithTags", out var wt)) t.OnlyAttackUnitsWithTags.AddRange(RwIniDocument.SplitCommaList(wt));
        if (d.TryGetValue("canOnlyAttackUnitsWithoutTags", out var wot)) t.OnlyAttackUnitsWithoutTags.AddRange(RwIniDocument.SplitCommaList(wot));
        return t;
    }

    private static bool ParseBoolLogic(Dictionary<string, string> d, string k, bool fallback)
        => RwUnitDef.ParseBool(d, k, fallback);

    private static bool? ParseOptionalBool(Dictionary<string, string> d, string k)
    {
        if (!d.TryGetValue(k, out string? v)) return null;
        string t = v.Trim();
        if (t.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        return null;
    }
}

public sealed partial class ProjectileDef
{
    public string Name { get; set; } = "";
    public float DirectDamage { get; set; }
    public float AreaDamage { get; set; }
    public float AreaRadius { get; set; }
    public bool AreaHitUnderwaterAlways { get; set; }
    public bool AreaHitAirAndLandAtSameTime { get; set; }
    public float LifeSeconds { get; set; } = 2.0f;
    public float Speed { get; set; } = 5.0f;
    public float TargetSpeed { get; set; } = -1f;
    public float TargetSpeedAcceleration { get; set; } = 0.1f;
    public float TurnSpeed { get; set; }
    public float TurnSpeedWhenNear { get; set; }
    public float DrawSize { get; set; } = 1.0f;
    public int Frame { get; set; } = -1;
    public bool Invisible { get; set; }
    public string Image { get; set; } = "";
    public string BeamImage { get; set; } = "";
    public string BeamImageStart { get; set; } = "";
    public string BeamImageEnd { get; set; } = "";
    public float BeamImageOffsetRate { get; set; } = 1f;
    public bool LaserEffect { get; set; }
    public bool LightingEffect { get; set; }
    public bool Instant { get; set; }
    public bool MoveWithParent { get; set; }
    public bool InstantReuseLast { get; set; }
    public bool TeleportSource { get; set; }
    public bool TargetGround { get; set; }
    public float TargetGroundSpread { get; set; }
    public bool Ballistic { get; set; }
    public float BallisticDelayMoveHeight { get; set; }
    public float BallisticHeight { get; set; }
    public float Gravity { get; set; }
    public float InitialUnguidedSpeedHeight { get; set; }
    public float WobbleAmplitude { get; set; }
    public float WobbleFrequencySeconds { get; set; } = 1.0f;
    public bool DisableLeadTargeting { get; set; }
    public float LeadTargetingSpeedCalculation { get; set; } = -1f;
    public bool LargeHitEffect { get; set; }
    public bool TrailEffect { get; set; }
    public float TrailEffectRate { get; set; } = 1f;
    public bool ExplodeOnEndOfLife { get; set; }
    public string ExplodeEffect { get; set; } = "";
    public string ExplodeEffectOnShield { get; set; } = "";
    public bool HitSound { get; set; } = true;
    public float DeflectionPower { get; set; } = 1f;
    public bool NukeWeapon { get; set; }
    public float BuildingDamageMultiplier { get; set; } = 1f;
    public float ShieldDamageMultiplier { get; set; } = 1f;
    public float ShieldDeflectionMultiplier { get; set; } = 1f;
    public string SpawnProjectilesOnEndOfLife { get; set; } = "";
    public string SpawnProjectilesOnExplode { get; set; } = "";
    public List<string> Tags { get; } = new();
    public string Color { get; set; } = "";
    public string LightColor { get; set; } = "";
    public float LightSize { get; set; }
    public string SpawnUnit { get; set; } = "";

    public string? ResolvedImagePath { get; set; }
    public string? ResolvedBeamImagePath { get; set; }
    public string? ResolvedBeamStartPath { get; set; }
    public string? ResolvedBeamEndPath { get; set; }
    public uint CachedColorRgba { get; set; }
    public bool HasCachedColorRgba { get; set; }
    public bool IsTorpedoName { get; set; }
    public bool HasCustomExplodeEffect { get; set; }
    public int CachedVfxAtlasCell { get; set; } = -1;
    public float CachedVfxQuadPx { get; set; }
    public bool HasCachedVfxAtlasCell { get; set; }

    public static ProjectileDef Parse(string name, Dictionary<string, string> d)
    {
        bool lightning = RwUnitDef.ParseBool(d, "lightingEffect", false) || RwUnitDef.ParseBool(d, "lightningEffect", false);
        var p = new ProjectileDef
        {
            Name = name,
            DirectDamage = RwUnitDef.ParseFloat(d, "directDamage"),
            AreaDamage = RwUnitDef.ParseFloat(d, "areaDamage"),
            AreaRadius = RwUnitDef.ParseFloat(d, "areaRadius"),
            AreaHitUnderwaterAlways = RwUnitDef.ParseBool(d, "areaHitUnderwaterAlways", false),
            AreaHitAirAndLandAtSameTime = RwUnitDef.ParseBool(d, "areaHitAirAndLandAtSameTime", false),
            LifeSeconds = RwUnitDef.ParseTimeSeconds(d, "life", 2.0f),
            Speed = RwUnitDef.ParseFloat(d, "speed", 5.0f),
            TargetSpeed = RwUnitDef.ParseFloat(d, "targetSpeed", -1f),
            TargetSpeedAcceleration = RwUnitDef.ParseFloat(d, "targetSpeedAcceleration", 0.1f),
            TurnSpeed = RwUnitDef.ParseFloat(d, "turnSpeed", 0f),
            TurnSpeedWhenNear = RwUnitDef.ParseFloat(d, "turnSpeedWhenNear", 0f),
            DrawSize = RwUnitDef.ParseFloat(d, "drawSize", 1.0f),
            Frame = RwUnitDef.ParseInt(d, "frame", -1),
            Invisible = RwUnitDef.ParseBool(d, "invisible", false),
            Image = d.TryGetValue("image", out var im) ? im : "",
            BeamImage = d.TryGetValue("beamImage", out var bi) ? bi : "",
            BeamImageStart = d.TryGetValue("beamImageStart", out var bis) ? bis : "",
            BeamImageEnd = d.TryGetValue("beamImageEnd", out var bie) ? bie : "",
            BeamImageOffsetRate = RwUnitDef.ParseFloat(d, "beamImageOffsetRate", 1f),
            LaserEffect = RwUnitDef.ParseBool(d, "laserEffect", false),
            LightingEffect = lightning,
            Instant = RwUnitDef.ParseBool(d, "instant", false),
            MoveWithParent = RwUnitDef.ParseBool(d, "moveWithParent", false),
            InstantReuseLast = RwUnitDef.ParseBool(d, "instantReuseLast", false),
            TeleportSource = RwUnitDef.ParseBool(d, "teleportSource", false),
            TargetGround = RwUnitDef.ParseBool(d, "targetGround", false),
            TargetGroundSpread = RwUnitDef.ParseFloat(d, "targetGroundSpread", 0f),
            Ballistic = RwUnitDef.ParseBool(d, "ballistic", false),
            BallisticDelayMoveHeight = RwUnitDef.ParseFloat(d, "ballistic_delaymove_height", 0f),
            BallisticHeight = RwUnitDef.ParseFloat(d, "ballistic_height", 0f),
            Gravity = RwUnitDef.ParseFloat(d, "gravity", 0f),
            InitialUnguidedSpeedHeight = RwUnitDef.ParseFloat(d, "initialUnguidedSpeedHeight", 0f),
            WobbleAmplitude = RwUnitDef.ParseFloat(d, "wobbleAmplitude", 0f),
            WobbleFrequencySeconds = RwUnitDef.ParseTimeSeconds(d, "wobbleFrequency", 1.0f),
            DisableLeadTargeting = RwUnitDef.ParseBool(d, "disableLeadTargeting", false),
            LeadTargetingSpeedCalculation = RwUnitDef.ParseFloat(d, "leadTargetingSpeedCalculation", -1f),
            LargeHitEffect = RwUnitDef.ParseBool(d, "largeHitEffect", false),
            TrailEffect = d.TryGetValue("trailEffect", out var te) && te.Trim().Equals("true", StringComparison.OrdinalIgnoreCase),
            TrailEffectRate = RwUnitDef.ParseFloat(d, "trailEffectRate", 1f),
            ExplodeOnEndOfLife = RwUnitDef.ParseBool(d, "explodeOnEndOfLife", false),
            ExplodeEffect = d.TryGetValue("explodeEffect", out var ee) ? ee.Trim() : "",
            ExplodeEffectOnShield = d.TryGetValue("explodeEffectOnShield", out var ees) ? ees.Trim() : "",
            HitSound = RwUnitDef.ParseBool(d, "hitSound", true),
            DeflectionPower = RwUnitDef.ParseFloat(d, "deflectionPower", 1f),
            NukeWeapon = RwUnitDef.ParseBool(d, "nukeWeapon", false),
            BuildingDamageMultiplier = RwUnitDef.ParseFloat(d, "buildingDamageMultiplier", 1f),
            ShieldDamageMultiplier = RwUnitDef.ParseFloat(d, "shieldDamageMultiplier", 1f),
            ShieldDeflectionMultiplier = RwUnitDef.ParseFloat(d, "shieldDefectionMultiplier", 1f),
            SpawnProjectilesOnEndOfLife = d.TryGetValue("spawnProjectilesOnEndOfLife", out var spEol) ? spEol.Trim() : "",
            SpawnProjectilesOnExplode = d.TryGetValue("spawnProjectilesOnExplode", out var spExp) ? spExp.Trim() : "",
            Color = d.TryGetValue("color", out var col) ? col : "",
            LightColor = d.TryGetValue("lightColor", out var lcol) ? lcol : "",
            LightSize = RwUnitDef.ParseFloat(d, "lightSize", 0f),
            SpawnUnit = d.TryGetValue("spawnUnit", out var su) ? su : ""
        };
        if (d.TryGetValue("tags", out var tg)) p.Tags.AddRange(RwIniDocument.SplitCommaList(tg));
        p.LoadAetherFields(d);
        return p;
    }
}

[Flags]
public enum UnitCombatCacheFlags : ushort
{
    None = 0,
    LaserDefense = 1 << 0,
    AntiNuke = 1 << 1,
    NukeSilo = 1 << 2,
    SubName = 1 << 3,
    LightningUnit = 1 << 4,
    CanAttackLand = 1 << 5,
    CanAttackAir = 1 << 6,
    CanAttackUnderwater = 1 << 7,
    HasAnyInstantOrBeam = 1 << 8,
    IsMelee = 1 << 9,
    HasCleave = 1 << 10,
    ShieldWall = 1 << 11,
    SmartGate = 1 << 12,
    AegisLoadSharing = 1 << 13,
    OilTrench = 1 << 14,
    SkySpear = 1 << 15
}

public static partial class RwUnitDefCacheBuilder
{
    public static void BuildDerivedCombatCaches(RwUnitDef def)
    {
        UnitCombatCacheFlags cf = UnitCombatCacheFlags.None;
        string name = def.Core.Name;
        string ovr = def.Core.OverrideAndReplace;

        if (name.StartsWith("laserDefence", StringComparison.OrdinalIgnoreCase) ||
            ovr.StartsWith("laserDefence", StringComparison.OrdinalIgnoreCase))
            cf |= UnitCombatCacheFlags.LaserDefense;

        if (name.Equals("AntiNukeLaucher", StringComparison.OrdinalIgnoreCase) ||
            ovr.Equals("AntiNukeLaucher", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("antiNukeLauncherC", StringComparison.OrdinalIgnoreCase))
            cf |= UnitCombatCacheFlags.AntiNuke;

        if (name.Equals("NukeLaucher", StringComparison.OrdinalIgnoreCase) ||
            ovr.Equals("NukeLaucher", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("nukeLauncherC", StringComparison.OrdinalIgnoreCase))
            cf |= UnitCombatCacheFlags.NukeSilo;

        if (name.Contains("sub", StringComparison.OrdinalIgnoreCase))
            cf |= UnitCombatCacheFlags.SubName;

        if (name.Contains("lightning", StringComparison.OrdinalIgnoreCase))
            cf |= UnitCombatCacheFlags.LightningUnit;

        for (int i = 0; i < def.Projectiles.Count; i++)
        {
            ProjectileDef pd = def.Projectiles[i];
            pd.IsTorpedoName = pd.Name.Contains("torpedo", StringComparison.OrdinalIgnoreCase);
            pd.HasCustomExplodeEffect = !string.IsNullOrEmpty(pd.ExplodeEffect) &&
                                        pd.ExplodeEffect.Contains("CUSTOM:", StringComparison.OrdinalIgnoreCase);
            pd.HasCachedColorRgba = TryParseHexColorRgba(pd.Color, out uint parsedRgba);
            pd.CachedColorRgba = parsedRgba;
        }

        if (def.Attack.CanAttack)
        {
            for (int t = 0; t < def.Turrets.Count; t++)
            {
                TurretDef td = def.Turrets[t];
                td.IsArcName = td.Name.Contains("arc", StringComparison.OrdinalIgnoreCase);
                td.HasCustomShootFlame = !string.IsNullOrEmpty(td.ShootFlame) &&
                                           td.ShootFlame.StartsWith("CUSTOM:", StringComparison.OrdinalIgnoreCase);
                td.CachedShootSfx = !string.IsNullOrEmpty(td.ShootSound)
                    ? System.IO.Path.GetFileNameWithoutExtension(td.ShootSound)
                    : "";

                ProjectileDef? pd = !string.IsNullOrEmpty(td.ProjectileName) && def.ProjectilesByName.TryGetValue(td.ProjectileName, out var f)
                    ? f
                    : (def.Projectiles.Count > 0 ? def.Projectiles[0] : null);
                td.CachedProjectile = pd;

                if (td.CanShoot)
                {
                    if (td.CanAttackLandUnits ?? def.Attack.CanAttackLandUnits) cf |= UnitCombatCacheFlags.CanAttackLand;
                    if (td.CanAttackFlyingUnits ?? def.Attack.CanAttackFlyingUnits) cf |= UnitCombatCacheFlags.CanAttackAir;
                    if (td.CanAttackUnderwaterUnits ?? def.Attack.CanAttackUnderwaterUnits) cf |= UnitCombatCacheFlags.CanAttackUnderwater;
                    if (pd != null && (pd.Instant || pd.LaserEffect || pd.LightingEffect)) cf |= UnitCombatCacheFlags.HasAnyInstantOrBeam;
                }
            }
        }

        def.Attack.CachedFlags = cf;
        def.Attack.CachesBuilt = true;
        BuildAetherCombatCaches(def);
    }

    private static bool TryParseHexColorRgba(string? hex, out uint rgba)
    {
        rgba = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        ReadOnlySpan<char> s = hex.AsSpan().Trim();
        if (s.StartsWith("#")) s = s[1..];
        if (s.Length == 6 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
        {
            rgba = (rgb << 8) | 0xFFu;
            return true;
        }
        if (s.Length == 8 && uint.TryParse(s, System.Globalization.NumberStyles.HexNumber, null, out uint argb))
        {
            rgba = (argb << 8) | (argb >> 24);
            return true;
        }
        return false;
    }
}
