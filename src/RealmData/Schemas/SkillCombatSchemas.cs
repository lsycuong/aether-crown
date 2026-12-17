using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AetherCrown.RealmData;

/// <summary>Sprite transform indices (<c>0..7</c>).</summary>
public enum SpriteTransform : byte
{
    None = 0,
    MirrorRot180 = 1,
    Mirror = 2,
    Rot180 = 3,
    MirrorRot270 = 4,
    Rot90 = 5,
    Rot270 = 6,
    MirrorRot90 = 7
}

/// <summary>Data-driven combat execution archetypes replacing hardcoded <c>Skill_*.cs</c> subclasses.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SkillArchetype
{
    MeleeStrike = 0,
    HomingBolt = 1,
    MultiDragonBurst = 2,
    HelixWave = 3,
    SkyRainAoe = 4,
    BeamRay = 5,
    GroundNova = 6,
    SelfBuff = 7
}

/// <summary>Buff and debuff categories matching <c>BuffConst</c> and class passive/active effects.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum BuffKind
{
    Stun = 0,
    Poison = 1,
    DefenseUp = 2,
    AttackUp = 3,
    DodgeUp = 4,
    Petrify = 5,
    Freeze = 6,
    ArmorBreak = 7,
    Blind = 8,
    DeepWound = 9,
    Electrified = 10,
    ThornsReflect = 11,
    MpShield = 12,
    HpMpBoost = 13,
    CurrentHpDamage = 14,
    PoisonArrow = 15,
    MaxHpRegenPassive = 16,
    ArmorPiercePassive = 17,
    MaxMpDamagePassive = 18,
    PoisonCritPassive = 19,
    ClanBuff = 20
}

/// <summary>VFX depth layer matching <c>EffectManager.lowEffects</c> vs <c>hiEffects</c>.</summary>
public enum CombatEffectLayer : byte
{
    Low = 0,
    High = 1
}

/// <summary>Floating combat text classification controlling color and styling.</summary>
public enum DamagePopupKind : byte
{
    Normal = 0,
    Crit = 1,
    Miss = 2,
    Heal = 3,
    TrueDamage = 4,
    Reflect = 5,
    Execute = 6,
    Status = 7
}

/// <summary>Strongly-typed DTO for an entry inside <c>skills/skills.json</c>.</summary>
public sealed record SkillDefinition(
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("classId")] int ClassId,
    [property: JsonPropertyName("skillId")] int SkillId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description,
    [property: JsonPropertyName("archetype")] SkillArchetype Archetype,
    [property: JsonPropertyName("isClanSkill")] bool IsClanSkill,
    [property: JsonPropertyName("isPassive")] bool IsPassive,
    [property: JsonPropertyName("isAoe")] bool IsAoe,
    [property: JsonPropertyName("canBuffAlly")] bool CanBuffAlly,
    [property: JsonPropertyName("range")] int Range,
    [property: JsonPropertyName("aoeRadius")] int AoeRadius,
    [property: JsonPropertyName("splashVariant")] int SplashVariant,
    [property: JsonPropertyName("arrowId")] int ArrowId,
    [property: JsonPropertyName("magicBeamType")] int MagicBeamType,
    [property: JsonPropertyName("trailEffectId")] int TrailEffectId,
    [property: JsonPropertyName("impactEffectId")] int ImpactEffectId,
    [property: JsonPropertyName("skyEffectId")] int SkyEffectId,
    [property: JsonPropertyName("skySpriteFile")] string SkySpriteFile,
    [property: JsonPropertyName("novaSpriteFile")] string NovaSpriteFile,
    [property: JsonPropertyName("beamChain")] bool BeamChain,
    [property: JsonPropertyName("beamColorHex")] string BeamColorHex,
    [property: JsonPropertyName("iconFile")] string IconFile,
    [property: JsonPropertyName("iconSrcX")] int IconSrcX,
    [property: JsonPropertyName("iconSrcY")] int IconSrcY,
    [property: JsonPropertyName("iconWidth")] int IconWidth,
    [property: JsonPropertyName("iconHeight")] int IconHeight,
    [property: JsonPropertyName("requiredLevelsByLevel")] int[] RequiredLevelsByLevel,
    [property: JsonPropertyName("damagePercentByLevel")] int[] DamagePercentByLevel,
    [property: JsonPropertyName("cooldownMsByLevel")] int[] CooldownMsByLevel,
    [property: JsonPropertyName("mpCostByLevel")] int[] MpCostByLevel,
    [property: JsonPropertyName("multiHitCountByLevel")] int[] MultiHitCountByLevel,
    [property: JsonPropertyName("applyBuffId")] int ApplyBuffId,
    [property: JsonPropertyName("applyBuffChancePercent")] int ApplyBuffChancePercent,
    [property: JsonPropertyName("selfBonusBuffId")] int SelfBonusBuffId,
    [property: JsonPropertyName("consumesElectrified")] bool ConsumesElectrified,
    [property: JsonPropertyName("detonatesPoison")] bool DetonatesPoison,
    [property: JsonPropertyName("lifestealPercentByLevel")] int[] LifestealPercentByLevel,
    [property: JsonPropertyName("attackTickCount")] int AttackTickCount = 0,
    [property: JsonPropertyName("releaseTick")] int ReleaseTick = 3
);

public sealed record SkillsCatalog(
    [property: JsonPropertyName("classSkills")] IReadOnlyList<SkillDefinition> ClassSkills,
    [property: JsonPropertyName("clanSkills")] IReadOnlyList<SkillDefinition> ClanSkills
);

/// <summary>Strongly-typed DTO for an entry inside <c>skills/buffs.json</c>.</summary>
public sealed record BuffDefinition(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("kind")] BuffKind Kind,
    [property: JsonPropertyName("effectId")] int EffectId,
    [property: JsonPropertyName("isDebuff")] bool IsDebuff,
    [property: JsonPropertyName("isPassive")] bool IsPassive,
    [property: JsonPropertyName("isCenter")] bool IsCenter,
    [property: JsonPropertyName("durationsByLevelSec")] int[] DurationsByLevelSec,
    [property: JsonPropertyName("valuesByLevel")] int[] ValuesByLevel,
    [property: JsonPropertyName("secondaryValuesByLevel")] int[] SecondaryValuesByLevel,
    [property: JsonPropertyName("iconFile")] string IconFile,
    [property: JsonPropertyName("floatingLabel")] string FloatingLabel,
    [property: JsonPropertyName("labelColorHex")] string LabelColorHex
);

public sealed record BuffCatalog(
    [property: JsonPropertyName("buffs")] IReadOnlyList<BuffDefinition> Buffs
);

/// <summary>DTO for projectile spritesheet metadata in <c>skills/arrows/arrows.json</c>.</summary>
public sealed record ArrowSpriteDef(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("frameWidth")] int FrameWidth,
    [property: JsonPropertyName("frameHeight")] int FrameHeight,
    [property: JsonPropertyName("frameCount")] int FrameCount,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("isAnimatedLoop")] bool IsAnimatedLoop
);

public sealed record ArrowsCatalog(
    [property: JsonPropertyName("arrows")] IReadOnlyList<ArrowSpriteDef> Arrows,
    [property: JsonPropertyName("arrowIndexAngles")] int[] ArrowIndexAngles,
    [property: JsonPropertyName("frameMap")] int[] FrameMap,
    [property: JsonPropertyName("transformMap")] int[] TransformMap,
    [property: JsonPropertyName("magicSpeeds")] int[] MagicSpeeds,
    [property: JsonPropertyName("magicHeadArrowIndex")] int[] MagicHeadArrowIndex
);

/// <summary>Classic effect spritesheet descriptor inside <c>skills/effects/effects.json</c>.</summary>
public sealed record VfxSpriteData(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("frameWidth")] int FrameWidth,
    [property: JsonPropertyName("frameHeight")] int FrameHeight,
    [property: JsonPropertyName("frameCount")] int FrameCount,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("frameSequence")] int[] FrameSequence
);

public sealed record SpecialEffectSprites(
    [property: JsonPropertyName("muabang")] string Muabang,
    [property: JsonPropertyName("skillDa")] string SkillDa,
    [property: JsonPropertyName("skillIce")] string SkillIce,
    [property: JsonPropertyName("swordKiem01")] string SwordKiem01,
    [property: JsonPropertyName("swordAll1")] string SwordAll1
);

public sealed record EffectsCatalog(
    [property: JsonPropertyName("classicEffects")] IReadOnlyList<VfxSpriteData> ClassicEffects,
    [property: JsonPropertyName("dEffectIds")] IReadOnlyList<string> DEffectIds,
    [property: JsonPropertyName("hieuungIds")] IReadOnlyList<string> HieuungIds,
    [property: JsonPropertyName("specialSprites")] SpecialEffectSprites SpecialSprites
);

public sealed record DEffectSmallImage(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H
);

public sealed record DEffectPartFrame(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy,
    [property: JsonPropertyName("smallId")] int SmallId,
    [property: JsonPropertyName("flip")] int Flip,
    [property: JsonPropertyName("onTop")] int OnTop
);

/// <summary>Decoded <c>d_effect</c> or <c>hieuung</c> descriptor JSON DTO.</summary>
public sealed record DEffectDescriptor(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("format")] string Format,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("smallImages")] IReadOnlyList<DEffectSmallImage> SmallImages,
    [property: JsonPropertyName("frames")] IReadOnlyList<IReadOnlyList<DEffectPartFrame>> Frames,
    [property: JsonPropertyName("sequence")] int[] Sequence,
    [property: JsonPropertyName("indexStartSkill")] int IndexStartSkill,
    [property: JsonPropertyName("frameChar")] IReadOnlyList<int[]> FrameChar
);

public readonly record struct CombatantStats(
    int Attack,
    int Defense,
    int MagicDefense,
    int MaxHp,
    int CurrentHp,
    int MaxMp,
    int CurrentMp,
    float CritChancePercent = 5f,
    float BaoKichChancePercent = 0f,
    float ArmorPiercePercent = 0f,
    float DodgeChancePercent = 0f,
    bool IsEliteOrBoss = false
);

public sealed record CombatTargetSnapshot(
    string Id,
    float X,
    float Y,
    int Height,
    bool IsDead,
    CombatantStats Stats,
    float KnockZ = 0f
);

public readonly record struct DamageCalculationResult(
    int FinalDamage,
    int TrueDamageBonus,
    bool IsCrit,
    bool IsBaoKich,
    bool IsArmorPierce,
    bool IsMiss,
    DamagePopupKind PopupKind
);

public sealed class ActiveBuffInstance
{
    public int BuffId { get; init; }
    public BuffKind Kind { get; init; }
    public int Level { get; init; }
    public float RemainingSec { get; set; }
    public float TotalDurationSec { get; init; }
    public int Value { get; init; }
    public int SecondaryValue { get; init; }
    public int EffectId { get; init; }
    public bool IsDebuff { get; init; }
    public bool IsPassive { get; init; }
    public bool IsCenter { get; init; }
    public string SourceActorId { get; init; } = string.Empty;
    public double PeriodicAccumSec { get; set; }
}

public readonly record struct CombatEffectDrawOp(
    CombatEffectLayer Layer,
    string TexturePath,
    int SrcX,
    int SrcY,
    int SrcW,
    int SrcH,
    float DestX,
    float DestY,
    SpriteTransform Transform = SpriteTransform.None,
    float Alpha = 1f,
    SpriteAnchorKind Anchor = SpriteAnchorKind.Center
)
{
    public SpriteRegionDrawOp ToSpriteRegionDrawOp()
    {
        bool flipX = Transform is SpriteTransform.Mirror or SpriteTransform.Rot180 or SpriteTransform.MirrorRot270 or SpriteTransform.MirrorRot90;
        return new SpriteRegionDrawOp(TexturePath, SrcX, SrcY, SrcW, SrcH, DestX, DestY, flipX, Anchor);
    }
}

public readonly record struct CombatBeamDrawOp(
    float X1,
    float Y1,
    float X2,
    float Y2,
    float Thickness,
    string ColorHex,
    float Alpha = 1f
);

public readonly record struct FloatingTextDrawOp(
    string Text,
    float X,
    float Y,
    string ColorHex,
    DamagePopupKind PopupKind,
    float Alpha = 1f
);

public sealed record CombatRenderCommand(
    IReadOnlyList<CombatEffectDrawOp> LowEffects,
    IReadOnlyList<CombatEffectDrawOp> Projectiles,
    IReadOnlyList<CombatEffectDrawOp> HighEffects,
    IReadOnlyList<CombatBeamDrawOp> Beams,
    IReadOnlyList<FloatingTextDrawOp> FloatingTexts
);

/// <summary>Conversion helpers for <see cref="SpriteTransform"/> (<c>0..7</c>).</summary>
public static class SpriteTransformHelper
{
    public static (float RotationDeg, float ScaleX, float ScaleY) ToTransform2D(SpriteTransform transform)
    {
        return transform switch
        {
            SpriteTransform.None => (0f, 1f, 1f),
            SpriteTransform.MirrorRot180 => (0f, 1f, -1f),
            SpriteTransform.Mirror => (0f, -1f, 1f),
            SpriteTransform.Rot180 => (0f, -1f, -1f),
            SpriteTransform.MirrorRot270 => (270f, -1f, 1f),
            SpriteTransform.Rot90 => (90f, 1f, 1f),
            SpriteTransform.Rot270 => (270f, 1f, 1f),
            SpriteTransform.MirrorRot90 => (270f, 1f, -1f),
            _ => (0f, 1f, 1f)
        };
    }
}
