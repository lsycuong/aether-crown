using System;
using System.Collections.Generic;
using System.Globalization;
using AetherCrown.Map;

namespace AetherCrown.Units;

public sealed class GraphicsAnimationDef
{
    public int MovingStart { get; set; } = -1;
    public int MovingEnd { get; set; } = -1;
    public float MovingSpeed { get; set; } = 40f;
    public bool MovingPingPong { get; set; }

    public int IdleStart { get; set; } = -1;
    public int IdleEnd { get; set; } = -1;
    public float IdleSpeed { get; set; } = 40f;
    public bool IdlePingPong { get; set; }
    public float IdleScaleStart { get; set; } = 1f;
    public float IdleScaleEnd { get; set; } = 1f;
    public float IdleBlendInSeconds { get; set; }
    public float IdleBlendOutSeconds { get; set; }

    public int AttackStart { get; set; } = -1;
    public int AttackEnd { get; set; } = -1;
    public float AttackSpeed { get; set; } = 40f;
    public bool AttackPingPong { get; set; }
    public float AttackScaleStart { get; set; } = 1f;
    public float AttackScaleEnd { get; set; } = 1f;

    public bool ImageBackAlwaysUseFullImage { get; set; }
    public bool LockLegRotationWithMainTurret { get; set; }

    public bool HasMoving => MovingStart >= 0 && MovingEnd >= MovingStart;
    public bool HasIdle => IdleStart >= 0 && IdleEnd >= IdleStart;
    public bool HasAttack => AttackStart >= 0 && AttackEnd >= AttackStart;

    public void LoadFrom(Dictionary<string, string> d)
    {
        MovingStart = RwUnitDef.ParseInt(d, "animation_moving_start", -1);
        MovingEnd = RwUnitDef.ParseInt(d, "animation_moving_end", -1);
        MovingSpeed = MathF.Max(0.01f, RwUnitDef.ParseFloat(d, "animation_moving_speed", 40f));
        MovingPingPong = RwUnitDef.ParseBool(d, "animation_moving_pingPong", false);

        IdleStart = RwUnitDef.ParseInt(d, "animation_idle_start", -1);
        IdleEnd = RwUnitDef.ParseInt(d, "animation_idle_end", -1);
        IdleSpeed = MathF.Max(0.01f, RwUnitDef.ParseFloat(d, "animation_idle_speed", 40f));
        IdlePingPong = RwUnitDef.ParseBool(d, "animation_idle_pingPong", false);
        IdleScaleStart = RwUnitDef.ParseFloat(d, "animation_idle_scale_start", 1f);
        IdleScaleEnd = RwUnitDef.ParseFloat(d, "animation_idle_scale_end", 1f);
        IdleBlendInSeconds = RwUnitDef.ParseTimeSeconds(d, "animation_idle_blendIn", 0f);
        IdleBlendOutSeconds = RwUnitDef.ParseTimeSeconds(d, "animation_idle_blendOut", 0f);

        AttackStart = RwUnitDef.ParseInt(d, "animation_attack_start", -1);
        AttackEnd = RwUnitDef.ParseInt(d, "animation_attack_end", -1);
        AttackSpeed = MathF.Max(0.01f, RwUnitDef.ParseFloat(d, "animation_attack_speed", 40f));
        AttackPingPong = RwUnitDef.ParseBool(d, "animation_attack_pingPong", false);
        AttackScaleStart = RwUnitDef.ParseFloat(d, "animation_attack_scale_start", 1f);
        AttackScaleEnd = RwUnitDef.ParseFloat(d, "animation_attack_scale_end", 1f);

        ImageBackAlwaysUseFullImage = RwUnitDef.ParseBool(d, "image_back_always_use_full_image", false);
        LockLegRotationWithMainTurret = RwUnitDef.ParseBool(d, "lock_leg_rotation_with_main_turret", false);
    }
}

public abstract class LimbDef
{
    public string Name { get; set; } = "";
    public int CopyFrom { get; set; } // 1-based index into existing list, matching RW ba
    public bool Hidden { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float AttachX { get; set; }
    public float AttachY { get; set; }
    public bool LockMovement { get; set; }
    public float RotateSpeed { get; set; } = 3f;
    public float EndDirOffset { get; set; }
    public float ResetAngle { get; set; } = 25f;
    public float MoveSpeed { get; set; } = 1f;
    public float MoveWarmUpTicks { get; set; }
    public float HeightSpeed { get; set; } = 0.3f;
    public float LiftingHeightOffset { get; set; } = 2f;
    public float TargetHeight { get; set; }
    public bool TargetHeightRelative { get; set; } = true;
    public float EstimatingPositionMultiplier { get; set; } = 1f;
    public float HoldDisMin { get; set; } = 7f;
    public float HoldDisMax { get; set; } = 16f;
    public float HardLimit { get; set; } = 50f;
    public int HoldDisMinMaxMovingLegs { get; set; } = 3;
    public bool HoldDisMinCheckNeighbours { get; set; } = true;
    public bool FavourOppositeSideNeighbours { get; set; }
    public bool HoldMoveOnlyIfFurthest { get; set; } = true;
    public float Alpha { get; set; } = 1f;
    public float SpinRate { get; set; }
    public float DrawDirOffset { get; set; }
    public bool DrawOverBody { get; set; }
    public bool DrawUnderAllUnits { get; set; }
    public bool DrawFootOnTop { get; set; }
    public bool? DrawLegWhenZoomedOut { get; set; }
    public bool? DrawFootWhenZoomedOut { get; set; }
    public bool DustEffect { get; set; } = true;
    public bool ExplodeOnDeath { get; set; } = true;
    public string ImageLeg { get; set; } = "";
    public string? ResolvedImageLegPath { get; set; }

    protected void CopySharedFrom(LimbDef src)
    {
        Hidden = src.Hidden;
        X = src.X; Y = src.Y;
        AttachX = src.AttachX; AttachY = src.AttachY;
        LockMovement = src.LockMovement;
        RotateSpeed = src.RotateSpeed;
        EndDirOffset = src.EndDirOffset;
        ResetAngle = src.ResetAngle;
        MoveSpeed = src.MoveSpeed;
        MoveWarmUpTicks = src.MoveWarmUpTicks;
        HeightSpeed = src.HeightSpeed;
        LiftingHeightOffset = src.LiftingHeightOffset;
        TargetHeight = src.TargetHeight;
        TargetHeightRelative = src.TargetHeightRelative;
        EstimatingPositionMultiplier = src.EstimatingPositionMultiplier;
        HoldDisMin = src.HoldDisMin;
        HoldDisMax = src.HoldDisMax;
        HardLimit = src.HardLimit;
        HoldDisMinMaxMovingLegs = src.HoldDisMinMaxMovingLegs;
        HoldDisMinCheckNeighbours = src.HoldDisMinCheckNeighbours;
        FavourOppositeSideNeighbours = src.FavourOppositeSideNeighbours;
        HoldMoveOnlyIfFurthest = src.HoldMoveOnlyIfFurthest;
        Alpha = src.Alpha;
        SpinRate = src.SpinRate;
        DrawDirOffset = src.DrawDirOffset;
        DrawOverBody = src.DrawOverBody;
        DrawUnderAllUnits = src.DrawUnderAllUnits;
        DrawFootOnTop = src.DrawFootOnTop;
        DrawLegWhenZoomedOut = src.DrawLegWhenZoomedOut;
        DrawFootWhenZoomedOut = src.DrawFootWhenZoomedOut;
        DustEffect = src.DustEffect;
        ExplodeOnDeath = src.ExplodeOnDeath;
        ImageLeg = src.ImageLeg;
    }

    protected void ParseShared(Dictionary<string, string> d, bool isLeg)
    {
        if (!isLeg)
        {
            LockMovement = true;
            ExplodeOnDeath = false;
        }
        Hidden = RwUnitDef.ParseBool(d, "hidden", Hidden);
        X = RwUnitDef.ParseFloat(d, "x", X);
        Y = RwUnitDef.ParseFloat(d, "y", Y);
        AttachX = RwUnitDef.ParseFloat(d, "attach_x", AttachX);
        AttachY = RwUnitDef.ParseFloat(d, "attach_y", AttachY);
        LockMovement = RwUnitDef.ParseBool(d, "lockMovement", LockMovement);
        RotateSpeed = RwUnitDef.ParseFloat(d, "rotateSpeed", RotateSpeed);
        EndDirOffset = RwUnitDef.ParseFloat(d, "endDirOffset", EndDirOffset);
        ResetAngle = RwUnitDef.ParseFloat(d, "resetAngle", ResetAngle);
        MoveSpeed = RwUnitDef.ParseFloat(d, "moveSpeed", MoveSpeed);
        if (d.ContainsKey("moveWarmUp"))
            MoveWarmUpTicks = RwUnitDef.ParseTimeSeconds(d, "moveWarmUp", 0f) * 60f;
        HeightSpeed = RwUnitDef.ParseFloat(d, "heightSpeed", HeightSpeed);
        LiftingHeightOffset = RwUnitDef.ParseFloat(d, "liftingHeightOffset", LiftingHeightOffset);
        TargetHeight = RwUnitDef.ParseFloat(d, "targetHeight", TargetHeight);
        TargetHeightRelative = RwUnitDef.ParseBool(d, "targetHeightRelative", TargetHeightRelative);
        EstimatingPositionMultiplier = RwUnitDef.ParseFloat(d, "estimatingPositionMultiplier", EstimatingPositionMultiplier);
        HoldDisMin = RwUnitDef.ParseFloat(d, "holdDisMin", HoldDisMin);
        HoldDisMax = RwUnitDef.ParseFloat(d, "holdDisMax", HoldDisMax);
        HardLimit = RwUnitDef.ParseFloat(d, "hardLimit", HardLimit);
        HoldDisMinMaxMovingLegs = RwUnitDef.ParseInt(d, "holdDisMin_maxMovingLegs", HoldDisMinMaxMovingLegs);
        HoldDisMinCheckNeighbours = RwUnitDef.ParseBool(d, "holdDisMin_checkNeighbours", HoldDisMinCheckNeighbours);
        FavourOppositeSideNeighbours = RwUnitDef.ParseBool(d, "favourOppositeSideNeighbours", FavourOppositeSideNeighbours);
        HoldMoveOnlyIfFurthest = RwUnitDef.ParseBool(d, "hold_moveOnlyIfFurthest", HoldMoveOnlyIfFurthest);
        Alpha = RwUnitDef.ParseFloat(d, "alpha", Alpha);
        SpinRate = RwUnitDef.ParseFloat(d, "spinRate", SpinRate);
        DrawDirOffset = RwUnitDef.ParseFloat(d, "drawDirOffset", DrawDirOffset);
        DrawOverBody = RwUnitDef.ParseBool(d, "drawOverBody", DrawOverBody);
        DrawUnderAllUnits = RwUnitDef.ParseBool(d, "drawUnderAllUnits", DrawUnderAllUnits);
        DrawFootOnTop = RwUnitDef.ParseBool(d, "draw_foot_on_top", DrawFootOnTop);
        if (d.ContainsKey("drawLegWhenZoomedOut"))
            DrawLegWhenZoomedOut = RwUnitDef.ParseBool(d, "drawLegWhenZoomedOut", true);
        if (d.ContainsKey("drawFootWhenZoomedOut"))
            DrawFootWhenZoomedOut = RwUnitDef.ParseBool(d, "drawFootWhenZoomedOut", true);
        DustEffect = RwUnitDef.ParseBool(d, "dust_effect", DustEffect);
        ExplodeOnDeath = RwUnitDef.ParseBool(d, "explodeOnDeath", ExplodeOnDeath);
        if (d.TryGetValue("image_leg", out var iml)) ImageLeg = iml;
    }
}

public sealed class LegDef : LimbDef
{
    public string ImageFoot { get; set; } = "";
    public string ImageFootShadow { get; set; } = "";
    public string? ResolvedImageFootPath { get; set; }
    public string? ResolvedImageFootShadowPath { get; set; }

    public static LegDef Parse(string name, Dictionary<string, string> d, IReadOnlyList<LegDef>? existing = null)
    {
        var leg = new LegDef { Name = name, CopyFrom = RwUnitDef.ParseInt(d, "copyFrom", 0) };
        if (leg.CopyFrom > 0 && existing != null && leg.CopyFrom <= existing.Count)
        {
            LegDef src = existing[leg.CopyFrom - 1];
            leg.CopySharedFrom(src);
            leg.ImageFoot = src.ImageFoot;
            leg.ImageFootShadow = src.ImageFootShadow;
        }
        leg.ParseShared(d, isLeg: true);
        if (d.TryGetValue("image_foot", out var imf)) leg.ImageFoot = imf;
        if (d.TryGetValue("image_foot_shadow", out var ifs)) leg.ImageFootShadow = ifs;
        return leg;
    }
}

public sealed class ArmDef : LimbDef
{
    public string ImageEnd { get; set; } = "";
    public string ImageEndShadow { get; set; } = "";
    public bool ImageEndTeamColors { get; set; }
    public string? ResolvedImageEndPath { get; set; }
    public string? ResolvedImageEndShadowPath { get; set; }

    public static ArmDef Parse(string name, Dictionary<string, string> d, IReadOnlyList<ArmDef>? existing = null)
    {
        var arm = new ArmDef { Name = name, CopyFrom = RwUnitDef.ParseInt(d, "copyFrom", 0) };
        if (arm.CopyFrom > 0 && existing != null && arm.CopyFrom <= existing.Count)
        {
            ArmDef src = existing[arm.CopyFrom - 1];
            arm.CopySharedFrom(src);
            arm.ImageEnd = src.ImageEnd;
            arm.ImageEndShadow = src.ImageEndShadow;
            arm.ImageEndTeamColors = src.ImageEndTeamColors;
        }
        arm.ParseShared(d, isLeg: false);
        if (d.TryGetValue("image_end", out var ime)) arm.ImageEnd = ime;
        if (d.TryGetValue("image_end_shadow", out var imes)) arm.ImageEndShadow = imes;
        arm.ImageEndTeamColors = RwUnitDef.ParseBool(d, "image_end_teamColors", arm.ImageEndTeamColors);
        return arm;
    }
}

public enum DecalLayer : byte
{
    Shadow = 0,
    BeforeBody = 1,
    AfterBody = 2,
    OnTop = 3,
    BeforeUI = 4,
    Inactive = 5
}

public sealed class DecalDef
{
    public string Name { get; set; } = "";
    public DecalLayer Layer { get; set; } = DecalLayer.AfterBody;
    public float Order { get; set; }
    public string Image { get; set; } = "";
    public string ImageShadow { get; set; } = "";
    public List<string> ImageStack { get; } = new();
    public bool TeamColors { get; set; }
    public int Frame { get; set; }
    public int FrameWidth { get; set; }
    public int FrameHeight { get; set; }
    public int TotalFrames { get; set; } = 1;
    public float ImageScale { get; set; } = 1f;
    public float ImageScaleX { get; set; } = 1f;
    public float ImageScaleY { get; set; } = 1f;
    public float DirOffset { get; set; }
    public float PivotOffset { get; set; }
    public bool AlwaysStartDirAtZero { get; set; }
    public bool AlwaysStartHeightAtZero { get; set; }
    public float HOffset { get; set; }
    public float XOffsetRelative { get; set; }
    public float YOffsetRelative { get; set; }
    public float XOffsetAbsolute { get; set; }
    public float YOffsetAbsolute { get; set; }
    public float Alpha { get; set; } = 1f;
    public string AlphaRaw { get; set; } = "";
    public uint ColorArgb { get; set; } = 0xFFFFFFFF;
    public string IsVisibleRaw { get; set; } = "";
    public bool OnlyWhileAlive { get; set; } = true;
    public bool OnlyWhileActive { get; set; }
    public bool OnlyInPreview { get; set; }
    public bool OnlyOnNonPreview { get; set; }
    public bool OnlyWhenSelectedByOwnPlayer { get; set; }
    public bool OnlyWhenSelectedByEnemyPlayer { get; set; }
    public bool OnlyWhenSelectedByAllyNotOwnPlayer { get; set; }
    public bool OnlyWhenSelectedByAnyPlayer { get; set; }
    public bool IncludeParentsSelection { get; set; }
    public bool OnlyPlayersWithUnitControl { get; set; }
    public float OnlyWithZoomLevelOrMore { get; set; }
    public int BasePositionFromLegEnd { get; set; } = -1;
    public int BasePositionFromTurret { get; set; } = -1;
    public string? ResolvedImagePath { get; set; }
    public string? ResolvedImageShadowPath { get; set; }
    public List<string> ResolvedImageStackPaths { get; } = new();

    public static DecalDef Parse(string name, Dictionary<string, string> d)
    {
        var dec = new DecalDef
        {
            Name = name,
            Order = RwUnitDef.ParseFloat(d, "order", 0f),
            Image = d.TryGetValue("image", out var im) ? im.Trim() : "",
            ImageShadow = d.TryGetValue("image_shadow", out var ims) ? ims.Trim() : "",
            TeamColors = RwUnitDef.ParseBool(d, "teamColors", false),
            Frame = Math.Max(0, RwUnitDef.ParseInt(d, "frame", 0)),
            FrameWidth = Math.Max(0, RwUnitDef.ParseInt(d, "frame_width", 0)),
            FrameHeight = Math.Max(0, RwUnitDef.ParseInt(d, "frame_height", 0)),
            TotalFrames = Math.Max(1, RwUnitDef.ParseInt(d, "total_frames", 1)),
            ImageScale = RwUnitDef.ParseFloat(d, "imageScale", 1f),
            ImageScaleX = RwUnitDef.ParseFloat(d, "imageScaleX", 1f),
            ImageScaleY = RwUnitDef.ParseFloat(d, "imageScaleY", 1f),
            DirOffset = RwUnitDef.ParseFloat(d, "dirOffset", 0f),
            PivotOffset = RwUnitDef.ParseFloat(d, "pivotOffset", 0f),
            AlwaysStartDirAtZero = RwUnitDef.ParseBool(d, "alwaysStartDirAtZero", false),
            AlwaysStartHeightAtZero = RwUnitDef.ParseBool(d, "alwaysStartHeightAtZero", false),
            HOffset = RwUnitDef.ParseFloat(d, "hOffset", 0f),
            XOffsetRelative = RwUnitDef.ParseFloat(d, "xOffsetRelative", 0f),
            YOffsetRelative = RwUnitDef.ParseFloat(d, "yOffsetRelative", 0f),
            XOffsetAbsolute = RwUnitDef.ParseFloat(d, "xOffsetAbsolute", 0f),
            YOffsetAbsolute = RwUnitDef.ParseFloat(d, "yOffsetAbsolute", 0f),
            AlphaRaw = d.TryGetValue("alpha", out var ar) ? ar.Trim() : "",
            Alpha = RwUnitDef.ParseFloat(d, "alpha", 1f),
            ColorArgb = ParseColorArgb(d, "color", 0xFFFFFFFF),
            IsVisibleRaw = d.TryGetValue("isVisible", out var iv) ? iv.Trim() : "",
            OnlyWhileAlive = RwUnitDef.ParseBool(d, "onlyWhileAlive", true),
            OnlyWhileActive = RwUnitDef.ParseBool(d, "onlyWhileActive", false),
            OnlyInPreview = RwUnitDef.ParseBool(d, "onlyInPreview", false),
            OnlyOnNonPreview = RwUnitDef.ParseBool(d, "onlyOnNonPreview", false),
            OnlyWhenSelectedByOwnPlayer = RwUnitDef.ParseBool(d, "onlyWhenSelectedByOwnPlayer", false),
            OnlyWhenSelectedByEnemyPlayer = RwUnitDef.ParseBool(d, "onlyWhenSelectedByEnemyPlayer", false),
            OnlyWhenSelectedByAllyNotOwnPlayer = RwUnitDef.ParseBool(d, "onlyWhenSelectedByAllyNotOwnPlayer", false),
            OnlyWhenSelectedByAnyPlayer = RwUnitDef.ParseBool(d, "onlyWhenSelectedByAnyPlayer", false),
            IncludeParentsSelection = RwUnitDef.ParseBool(d, "includeParentsSelection", false),
            OnlyPlayersWithUnitControl = RwUnitDef.ParseBool(d, "onlyPlayersWithUnitControl", false),
            OnlyWithZoomLevelOrMore = RwUnitDef.ParseFloat(d, "onlyWithZoomLevelOrMore", 0f),
            BasePositionFromLegEnd = RwUnitDef.ParseInt(d, "basePositionFromLegEnd", -1),
            BasePositionFromTurret = RwUnitDef.ParseInt(d, "basePositionFromTurret", -1)
        };
        if (d.TryGetValue("layer", out var lyr))
        {
            dec.Layer = lyr.Trim().ToLowerInvariant() switch
            {
                "shadow" => DecalLayer.Shadow,
                "beforebody" => DecalLayer.BeforeBody,
                "afterbody" => DecalLayer.AfterBody,
                "ontop" => DecalLayer.OnTop,
                "beforeui" => DecalLayer.BeforeUI,
                "inactive" => DecalLayer.Inactive,
                _ => DecalLayer.AfterBody
            };
        }
        if (d.TryGetValue("imageStack", out var stk))
            dec.ImageStack.AddRange(RwIniDocument.SplitCommaList(stk));
        return dec;
    }

    private static uint ParseColorArgb(Dictionary<string, string> d, string key, uint fallback)
    {
        if (!d.TryGetValue(key, out var raw) || string.IsNullOrWhiteSpace(raw)) return fallback;
        string s = raw.Trim();
        if (s.StartsWith('#'))
        {
            string hex = s[1..];
            if (hex.Length == 6 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
                return 0xFF000000 | rgb;
            if (hex.Length == 8 && uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
                return argb;
        }
        return s.ToLowerInvariant() switch
        {
            "white" => 0xFFFFFFFF,
            "black" => 0xFF000000,
            "red" => 0xFFFF0000,
            "green" => 0xFF00FF00,
            "blue" => 0xFF0000FF,
            "yellow" => 0xFFFFFF00,
            "gray" or "grey" => 0xFF808080,
            _ => fallback
        };
    }
}
