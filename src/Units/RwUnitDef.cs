using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;

namespace AetherCrown.Units;

public sealed class RwUnitDef
{
    public string SourcePath { get; init; } = "";
    public string ModName { get; init; } = "vanilla";
    public ushort RuntimeTypeId { get; set; }

    public CoreDef Core { get; } = new();
    public GraphicsDef Graphics { get; } = new();
    public MovementDef Movement { get; } = new();
    public AttackDef Attack { get; } = new();
    public AiDef Ai { get; } = new();

    public List<TurretDef> Turrets { get; } = new();
    public Dictionary<string, TurretDef> TurretsByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ProjectileDef> Projectiles { get; } = new();
    public Dictionary<string, ProjectileDef> ProjectilesByName { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, EffectDef> Effects { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<LegDef> Legs { get; } = new();
    public List<ArmDef> Arms { get; } = new();
    public List<AttachmentDef> Attachments { get; } = new();
    public List<ActionDef> Actions { get; } = new();
    public List<CanBuildDef> CanBuild { get; } = new();
    public Dictionary<string, ResourceDef> CustomResources { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<DecalDef> Decals { get; } = new();
    public Dictionary<string, AnimationDef> Animations { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> ReferencedImagePaths { get; } = new();
    public string? ResolvedBodyImagePath { get; set; }
    public string? ResolvedBackImagePath { get; set; }
    public string? ResolvedWreakImagePath { get; set; }
    public string? ResolvedTurretImagePath { get; set; }
    public string? ResolvedShieldImagePath { get; set; }
    public string? ResolvedIconPath { get; set; }

    public static RwUnitDef FromIniDocument(RwIniDocument doc, string modName)
    {
        var def = new RwUnitDef
        {
            SourcePath = doc.VfsPath,
            ModName = modName
        };

        if (doc.Sections.TryGetValue("core", out var core)) def.Core.LoadFrom(core);
        if (doc.Sections.TryGetValue("graphics", out var gfx)) def.Graphics.LoadFrom(gfx);
        if (doc.Sections.TryGetValue("movement", out var mov)) def.Movement.LoadFrom(mov);
        if (doc.Sections.TryGetValue("attack", out var atk)) def.Attack.LoadFrom(atk);
        if (doc.Sections.TryGetValue("ai", out var ai)) def.Ai.LoadFrom(ai);

        foreach (var kv in doc.Sections)
        {
            string secName = kv.Key;
            var dict = kv.Value;

            if (secName.StartsWith("turret_", StringComparison.OrdinalIgnoreCase))
            {
                var t = TurretDef.Parse(secName[7..], dict);
                def.Turrets.Add(t);
                def.TurretsByName[t.Name] = t;
            }
            else if (secName.StartsWith("projectile_", StringComparison.OrdinalIgnoreCase))
            {
                var p = ProjectileDef.Parse(secName[11..], dict);
                def.Projectiles.Add(p);
                def.ProjectilesByName[p.Name] = p;
            }
            else if (secName.StartsWith("effect_", StringComparison.OrdinalIgnoreCase))
            {
                var e = EffectDef.Parse(secName[7..], dict);
                def.Effects[e.Name] = e;
            }
            else if (secName.StartsWith("leg_", StringComparison.OrdinalIgnoreCase))
            {
                def.Legs.Add(LegDef.Parse(secName[4..], dict, def.Legs));
            }
            else if (secName.StartsWith("arm_", StringComparison.OrdinalIgnoreCase))
            {
                def.Arms.Add(ArmDef.Parse(secName[4..], dict, def.Arms));
            }
            else if (secName.StartsWith("attachment_", StringComparison.OrdinalIgnoreCase))
            {
                def.Attachments.Add(AttachmentDef.Parse(secName[11..], dict));
            }
            else if (secName.StartsWith("action_", StringComparison.OrdinalIgnoreCase) ||
                     secName.StartsWith("hiddenAction_", StringComparison.OrdinalIgnoreCase))
            {
                bool hidden = secName.StartsWith("hiddenAction_", StringComparison.OrdinalIgnoreCase);
                string actName = hidden ? secName[13..] : secName[7..];
                def.Actions.Add(ActionDef.Parse(actName, hidden, dict));
            }
            else if (secName.StartsWith("canBuild_", StringComparison.OrdinalIgnoreCase))
            {
                def.CanBuild.Add(CanBuildDef.Parse(secName[9..], dict));
            }
            else if (secName.StartsWith("resource_", StringComparison.OrdinalIgnoreCase))
            {
                var r = ResourceDef.Parse(secName[9..], isGlobal: false, dict);
                def.CustomResources[r.Name] = r;
            }
            else if (secName.StartsWith("global_resource_", StringComparison.OrdinalIgnoreCase))
            {
                var r = ResourceDef.Parse(secName[16..], isGlobal: true, dict);
                def.CustomResources[r.Name] = r;
            }
            else if (secName.StartsWith("decal_", StringComparison.OrdinalIgnoreCase))
            {
                def.Decals.Add(DecalDef.Parse(secName[6..], dict));
            }
            else if (secName.StartsWith("animation_", StringComparison.OrdinalIgnoreCase))
            {
                var a = AnimationDef.Parse(secName[10..], dict);
                def.Animations[a.Name] = a;
            }
        }

        // Legacy [core] action_<n>_* definitions (used by e.g. mech_flying, turret_antiair_t2)
        if (core != null)
        {
            for (int aIdx = 0; aIdx <= 50; aIdx++)
            {
                string prefix = $"action_{aIdx}_";
                Dictionary<string, string>? sub = null;
                foreach (var kv in core)
                {
                    if (kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        sub ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                        sub[kv.Key[prefix.Length..]] = kv.Value;
                    }
                }
                if (sub != null)
                {
                    def.Actions.Add(ActionDef.Parse(aIdx.ToString(CultureInfo.InvariantCulture), hidden: false, sub));
                }
            }
        }

        def.Core.LoadAetherFields(core);
        def.Graphics.LoadAetherFields(gfx);
        def.Attack.LoadAetherFields(atk);

        return def;
    }

    internal static float ParseFloat(Dictionary<string, string> d, string k, float fallback = 0f)
        => d.TryGetValue(k, out string? v) && float.TryParse(v.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float r) ? r : fallback;

    internal static int ParseInt(Dictionary<string, string> d, string k, int fallback = 0)
        => d.TryGetValue(k, out string? v) && int.TryParse(v.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) ? r : fallback;

    internal static bool ParseBool(Dictionary<string, string> d, string k, bool fallback = false)
    {
        if (!d.TryGetValue(k, out string? v)) return fallback;
        string t = v.Trim();
        if (t.Equals("true", StringComparison.OrdinalIgnoreCase)) return true;
        if (t.Equals("false", StringComparison.OrdinalIgnoreCase)) return false;
        return fallback;
    }

    internal static float ParseTimeSeconds(Dictionary<string, string> d, string k, float fallback = 0f)
    {
        if (!d.TryGetValue(k, out string? v)) return fallback;
        string t = v.Trim().ToLowerInvariant();
        if (t.EndsWith('s'))
        {
            return float.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out float sec) ? sec : fallback;
        }
        // Raw frames in RW run at 60 FPS base timing
        return float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out float frames) ? frames / 60f : fallback;
    }

    /// <summary>
    /// Parses RW's ab.d(section, key, isRate=true) time-or-rate string:
    /// "Xs" => per-frame rate 1 / (X * 60); raw float Y => per-frame rate Y.
    /// </summary>
    internal static (float RatePerFrame, float Seconds) ParseBuildSpeed(Dictionary<string, string> d, string k, float defaultRatePerFrame)
    {
        if (!d.TryGetValue(k, out string? raw) || string.IsNullOrWhiteSpace(raw))
        {
            float defSec = defaultRatePerFrame > 0f && defaultRatePerFrame < 49f ? 1f / (defaultRatePerFrame * 60f) : 0f;
            return (defaultRatePerFrame, defSec);
        }
        string t = raw.Trim().ToLowerInvariant();
        if (t.EndsWith('s'))
        {
            if (float.TryParse(t[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out float sec))
            {
                if (sec <= 0f) return (50f, 0f);
                return (1f / (sec * 60f), sec);
            }
        }
        else if (float.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out float rate))
        {
            if (rate <= 0f) return (50f, 0f);
            float secs = rate >= 49f ? 0f : 1f / (rate * 60f);
            return (rate, secs);
        }
        float fbSec = defaultRatePerFrame > 0f && defaultRatePerFrame < 49f ? 1f / (defaultRatePerFrame * 60f) : 0f;
        return (defaultRatePerFrame, fbSec);
    }
}

public sealed partial class CoreDef
{
    public string Name { get; set; } = "";
    public string DisplayLocaleKey { get; set; } = "";
    public string DisplayText { get; set; } = "";
    public string DisplayDescription { get; set; } = "";
    public List<string> AltNames { get; } = new();
    public List<string> Tags { get; } = new();

    public float Price { get; set; }
    public float MaxHp { get; set; } = 100f;
    public float MaxShield { get; set; }
    public float ShieldRegen { get; set; }
    public float SelfRegenRate { get; set; }
    public float EnergyMax { get; set; }
    public float EnergyRegen { get; set; }
    public float Mass { get; set; } = 1000f;
    public float Radius { get; set; } = 12f;
    public float DisplayRadius { get; set; } = 12f;
    public float BuildSpeed { get; set; } = 0.001f;
    public int TechLevel { get; set; } = 1;
    public int FogOfWarSightRange { get; set; } = 14;

    public bool IsBio { get; set; }
    public bool IsBug { get; set; }
    public bool IsBuilder { get; set; }
    public bool CanRepairBuildings { get; set; } = true;
    public bool CanRepairUnits { get; set; } = true;
    public bool IsBuilding { get; set; }
    public bool IsExperimental { get; set; }
    public bool ShowInEditor { get; set; } = true;
    public bool Disabled { get; set; }
    public int FootprintMinX { get; set; }
    public int FootprintMinY { get; set; }
    public int FootprintMaxX { get; set; }
    public int FootprintMaxY { get; set; }
    public int ConstructionFootprintMinX { get; set; }
    public int ConstructionFootprintMinY { get; set; }
    public int ConstructionFootprintMaxX { get; set; }
    public int ConstructionFootprintMaxY { get; set; }
    public float ResourceRate { get; set; }
    public int GenerationCredits { get; set; }
    public float GenerationDelay { get; set; } = 40f / 60f;
    public float NanoRange { get; set; }
    public float NanoBuildSpeed { get; set; } = 1f;
    public float NanoRepairSpeed { get; set; } = 1f;
    public float NanoFactorySpeed { get; set; } = 1f;
    public int MaxTransportingUnits { get; set; }
    public int TransportSlotsNeeded { get; set; } = 1;
    public bool NukeOnDeath { get; set; }
    public float NukeOnDeathRange { get; set; }
    public float NukeOnDeathDamage { get; set; }
    public bool NukeOnDeathDisableWhenNoNuke { get; set; }
    public bool DisableDeathOnZeroHp { get; set; }
    public bool EnergyNeedsToRechargeToFull { get; set; }
    public bool IsLockedIfGameModeNoNuke { get; set; }
    public string FireTurretXAtSelfOnDeath { get; set; } = "";
    public float SoftCollisionOnAll { get; set; }

    public string OverrideAndReplace { get; set; } = "";
    public string DefineUnitMemory { get; set; } = "";
    public List<(string FactoryName, float Pos)> BuiltFrom { get; } = new();
    public List<string> CanBuildUnits { get; } = new();

    public void LoadFrom(Dictionary<string, string> d)
    {
        if (d.TryGetValue("name", out var n)) Name = n;
        if (d.TryGetValue("displayLocaleKey", out var dlk)) DisplayLocaleKey = dlk.Trim();
        DisplayText = d.TryGetValue("displayText", out var dt) ? dt : Name;
        if (d.TryGetValue("displayDescription", out var dd)) DisplayDescription = dd;
        if (d.TryGetValue("altNames", out var an)) AltNames.AddRange(RwIniDocument.SplitCommaList(an));
        if (d.TryGetValue("tags", out var tg)) Tags.AddRange(RwIniDocument.SplitCommaList(tg));

        Price = RwUnitDef.ParseFloat(d, "price", 0f);
        MaxHp = RwUnitDef.ParseFloat(d, "maxHp", 100f);
        MaxShield = RwUnitDef.ParseFloat(d, "maxShield", 0f);
        ShieldRegen = RwUnitDef.ParseFloat(d, "shieldRegen", 0f);
        SelfRegenRate = RwUnitDef.ParseFloat(d, "selfRegenRate", 0f);
        EnergyMax = RwUnitDef.ParseFloat(d, "energyMax", 0f);
        EnergyRegen = RwUnitDef.ParseFloat(d, "energyRegen", 0f);
        Mass = RwUnitDef.ParseFloat(d, "mass", 1000f);
        Radius = RwUnitDef.ParseFloat(d, "radius", 12f);
        DisplayRadius = RwUnitDef.ParseFloat(d, "displayRadius", Radius);
        BuildSpeed = RwUnitDef.ParseBuildSpeed(d, "buildSpeed", 0.001f).RatePerFrame;
        TechLevel = RwUnitDef.ParseInt(d, "techLevel", 1);
        FogOfWarSightRange = RwUnitDef.ParseInt(d, "fogOfWarSightRange", 14);

        IsBio = RwUnitDef.ParseBool(d, "isBio", false);
        IsBug = RwUnitDef.ParseBool(d, "isBug", false);
        IsBuilder = RwUnitDef.ParseBool(d, "isBuilder", false);
        CanRepairBuildings = RwUnitDef.ParseBool(d, "canRepairBuildings", true);
        CanRepairUnits = RwUnitDef.ParseBool(d, "canRepairUnits", true);
        IsBuilding = RwUnitDef.ParseBool(d, "isBuilding", false);
        if (IsBuilding)
        {
            FootprintMinX = -1; FootprintMinY = -1; FootprintMaxX = 1; FootprintMaxY = 1;
            ConstructionFootprintMinX = -1; ConstructionFootprintMinY = -1; ConstructionFootprintMaxX = 1; ConstructionFootprintMaxY = 1;
        }
        if (d.TryGetValue("footprint", out var fpRaw) && TryParseFootprint(fpRaw, out int fx0, out int fy0, out int fx1, out int fy1))
        {
            FootprintMinX = fx0; FootprintMinY = fy0; FootprintMaxX = fx1; FootprintMaxY = fy1;
            ConstructionFootprintMinX = fx0; ConstructionFootprintMinY = fy0; ConstructionFootprintMaxX = fx1; ConstructionFootprintMaxY = fy1;
        }
        if (d.TryGetValue("constructionFootprint", out var cfpRaw) && TryParseFootprint(cfpRaw, out int cx0, out int cy0, out int cx1, out int cy1))
        {
            ConstructionFootprintMinX = cx0; ConstructionFootprintMinY = cy0; ConstructionFootprintMaxX = cx1; ConstructionFootprintMaxY = cy1;
        }
        IsExperimental = RwUnitDef.ParseBool(d, "experimental", false);
        ShowInEditor = RwUnitDef.ParseBool(d, "showInEditor", true);
        Disabled = RwUnitDef.ParseBool(d, "disabled", false);
        ResourceRate = RwUnitDef.ParseFloat(d, "resourceRate", 0f);
        if (ResourceRate <= 0f && RwUnitDef.ParseBool(d, "placeOnlyOnResPool", false))
            ResourceRate = 1f;
        GenerationCredits = RwUnitDef.ParseInt(d, "generation_credits", 0);
        if (GenerationCredits == 0 && d.TryGetValue("generation_resources", out var genRes))
        {
            foreach (string part in RwIniDocument.SplitCommaList(genRes))
            {
                int eq = part.IndexOf('=');
                if (eq > 0 && part[..eq].Trim().Equals("credits", StringComparison.OrdinalIgnoreCase) &&
                    int.TryParse(part[(eq + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int cVal))
                {
                    GenerationCredits = cVal;
                }
            }
        }
        GenerationDelay = RwUnitDef.ParseTimeSeconds(d, "generation_delay", 40f / 60f);
        NanoRange = RwUnitDef.ParseFloat(d, "nanoRange", 0f);
        NanoBuildSpeed = RwUnitDef.ParseFloat(d, "nanoBuildSpeed", 1f);
        NanoRepairSpeed = RwUnitDef.ParseFloat(d, "nanoRepairSpeed", 1f);
        NanoFactorySpeed = RwUnitDef.ParseFloat(d, "nanoFactorySpeed", 1f);
        MaxTransportingUnits = RwUnitDef.ParseInt(d, "maxTransportingUnits", 0);
        TransportSlotsNeeded = RwUnitDef.ParseInt(d, "transportSlotsNeeded", 1);
        NukeOnDeath = RwUnitDef.ParseBool(d, "nukeOnDeath", false);
        NukeOnDeathRange = RwUnitDef.ParseFloat(d, "nukeOnDeathRange", 0f);
        NukeOnDeathDamage = RwUnitDef.ParseFloat(d, "nukeOnDeathDamage", 0f);
        NukeOnDeathDisableWhenNoNuke = RwUnitDef.ParseBool(d, "nukeOnDeathDisableWhenNoNuke", false);
        DisableDeathOnZeroHp = RwUnitDef.ParseBool(d, "disableDeathOnZeroHp", false);
        EnergyNeedsToRechargeToFull = RwUnitDef.ParseBool(d, "energyNeedsToRechargeToFull", false);
        IsLockedIfGameModeNoNuke = RwUnitDef.ParseBool(d, "isLockedIfGameModeNoNuke", false);
        if (d.TryGetValue("fireTurretXAtSelfOnDeath", out var fts)) FireTurretXAtSelfOnDeath = fts;
        SoftCollisionOnAll = RwUnitDef.ParseFloat(d, "softCollisionOnAll", 0f);
        if (d.TryGetValue("overrideAndReplace", out var ovr)) OverrideAndReplace = ovr;
        if (d.TryGetValue("defineUnitMemory", out var dum)) DefineUnitMemory = dum;
        if (d.TryGetValue("canBuild", out var cb)) CanBuildUnits.AddRange(RwIniDocument.SplitCommaList(cb));

        for (int idx = 1; idx <= 16; idx++)
        {
            if (d.TryGetValue($"builtFrom_{idx}_name", out var fn) && !string.IsNullOrWhiteSpace(fn))
            {
                float pos = RwUnitDef.ParseFloat(d, $"builtFrom_{idx}_pos", idx);
                foreach (string singleName in RwIniDocument.SplitCommaList(fn))
                    BuiltFrom.Add((singleName, pos));
            }
            if (d.TryGetValue($"canBuild_{idx}_name", out var cbn) && !string.IsNullOrWhiteSpace(cbn))
            {
                foreach (string singleName in RwIniDocument.SplitCommaList(cbn))
                {
                    if (!CanBuildUnits.Contains(singleName, StringComparer.OrdinalIgnoreCase))
                        CanBuildUnits.Add(singleName);
                }
            }
        }
    }

    private static bool TryParseFootprint(string raw, out int minX, out int minY, out int maxX, out int maxY)
    {
        minX = minY = maxX = maxY = 0;
        string[] parts = RwIniDocument.SplitCommaList(raw);
        if (parts.Length < 4) return false;
        return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out minX) &&
               int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out minY) &&
               int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out maxX) &&
               int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out maxY);
    }
}

public sealed partial class GraphicsDef
{
    public string Image { get; set; } = "";
    public string ImageWreak { get; set; } = "";
    public string ImageTurret { get; set; } = "";
    public string ImageShadow { get; set; } = "AUTO";
    public string ImageBack { get; set; } = "";
    public string ImageShield { get; set; } = "";
    public string IconBuild { get; set; } = "";
    public int TotalFrames { get; set; } = 1;
    public int TeamColoringMode { get; set; } // 0=pureGreen, 1=hueShift, 2=hueAdd
    public string DrawLayer { get; set; } = "";
    public bool ShowHealthBar { get; set; } = true;
    public float ShadowOffsetX { get; set; } = 2f;
    public float ShadowOffsetY { get; set; } = 2f;
    public float ImageScale { get; set; } = 1.0f;
    public float TurretImageScale { get; set; } = 1.0f;
    public bool LockBodyRotationWithMainTurret { get; set; }
    public bool TeamColorsOnTurret { get; set; }
    public bool SplastEffect { get; set; }
    public GraphicsAnimationDef Animation { get; } = new();

    public void LoadFrom(Dictionary<string, string> d)
    {
        if (d.TryGetValue("image", out var im)) Image = im;
        if (d.TryGetValue("image_wreak", out var iw)) ImageWreak = iw;
        if (d.TryGetValue("image_turret", out var it)) ImageTurret = it;
        if (d.TryGetValue("image_shadow", out var ish)) ImageShadow = ish;
        if (d.TryGetValue("image_back", out var ib)) ImageBack = ib;
        if (d.TryGetValue("image_shield", out var ishd)) ImageShield = ishd;
        if (d.TryGetValue("icon_build", out var ibld)) IconBuild = ibld;

        TotalFrames = Math.Max(1, RwUnitDef.ParseInt(d, "total_frames", 1));
        DrawLayer = d.TryGetValue("drawLayer", out var dl) ? dl : "";
        ShowHealthBar = RwUnitDef.ParseBool(d, "showHealthBar", true);
        ShadowOffsetX = RwUnitDef.ParseFloat(d, "shadowOffsetX", 2f);
        ShadowOffsetY = RwUnitDef.ParseFloat(d, "shadowOffsetY", 2f);
        ImageScale = MathF.Max(0.2f, RwUnitDef.ParseFloat(d, "imageScale", 1.0f));
        TurretImageScale = MathF.Max(0.2f, RwUnitDef.ParseFloat(d, "turretImageScale", ImageScale));
        LockBodyRotationWithMainTurret = RwUnitDef.ParseBool(d, "lock_body_rotation_with_main_turret", false);
        TeamColorsOnTurret = RwUnitDef.ParseBool(d, "teamColorsOnTurret", false);
        SplastEffect = RwUnitDef.ParseBool(d, "splastEffect", false);

        if (d.TryGetValue("teamColoringMode", out var tcm))
        {
            TeamColoringMode = tcm.Trim().ToLowerInvariant() switch
            {
                "hueshift" => 1,
                "hueadd" => 2,
                "factionlut" => 5,
                _ => 0
            };
        }
        Animation.LoadFrom(d);
    }
}

public sealed class MovementDef
{
    public MovementType MovementType { get; set; } = MovementType.Land;
    public float MoveSpeed { get; set; } = 1.0f; // RW units/frame (~*60 px/s)
    public float MoveAccelerationSpeed { get; set; } = 0.05f;
    public float MoveDecelerationSpeed { get; set; } = 0.1f;
    public float MaxTurnSpeed { get; set; } = 3.0f;
    public float TurnAcceleration { get; set; } = 0.2f;
    public float TargetHeight { get; set; }
    public float TargetHeightDrift { get; set; }
    public bool SlowDeathFall { get; set; }
    public bool MoveSlidingMode { get; set; } = false;
    public bool MoveIgnoringBody { get; set; } = false;
    public float MoveSlidingDir { get; set; } = -1f; // degrees; < 0 uses dynamic y.java distance curve
    public float ReverseSpeedPercentage { get; set; } = 0.6f;

    public float WorldSpeedPxPerSec => MoveSpeed * 60f;
    public float WorldTurnRadPerSec => MaxTurnSpeed * (MathF.PI / 180f) * 60f;

    public void LoadFrom(Dictionary<string, string> d)
    {
        if (d.TryGetValue("movementType", out var mt))
        {
            MovementType = mt.Trim().ToUpperInvariant() switch
            {
                "NONE" => MovementType.None,
                "LAND" => MovementType.Land,
                "BUILDING" => MovementType.Building,
                "AIR" => MovementType.Air,
                "WATER" => MovementType.Water,
                "HOVER" => MovementType.Hover,
                "OVER_CLIFF" => MovementType.OverCliff,
                "OVER_CLIFF_WATER" => MovementType.OverCliffWater,
                _ => MovementType.Land
            };
        }

        MoveSpeed = RwUnitDef.ParseFloat(d, "moveSpeed", 1.0f);
        MoveAccelerationSpeed = RwUnitDef.ParseFloat(d, "moveAccelerationSpeed", 0.05f);
        MoveDecelerationSpeed = RwUnitDef.ParseFloat(d, "moveDecelerationSpeed", 0.1f);
        MaxTurnSpeed = RwUnitDef.ParseFloat(d, "maxTurnSpeed", 3.0f);
        TurnAcceleration = RwUnitDef.ParseFloat(d, "turnAcceleration", 0.2f);
        TargetHeight = RwUnitDef.ParseFloat(d, "targetHeight", 0f);
        TargetHeightDrift = RwUnitDef.ParseFloat(d, "targetHeightDrift", 0f);
        SlowDeathFall = RwUnitDef.ParseBool(d, "slowDeathFall", false);
        MoveSlidingMode = RwUnitDef.ParseBool(d, "moveSlidingMode", false);
        MoveIgnoringBody = RwUnitDef.ParseBool(d, "moveIgnoringBody", false);
        MoveSlidingDir = RwUnitDef.ParseFloat(d, "moveSlidingDir", -1f);
        ReverseSpeedPercentage = RwUnitDef.ParseFloat(d, "reverseSpeedPercentage", 0.6f);
    }
}

