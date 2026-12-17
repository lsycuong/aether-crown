using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AetherCrown.RealmData;

/// <summary>The 5 playable elemental character classes (Ngu Hanh).</summary>
public enum ClassId : byte
{
    KiemKhach = 0,
    ChienBinh = 1,
    PhapSu = 2,
    DauSi = 3,
    CungThu = 4
}

/// <summary>
/// Gender code matching <c>ItemTemplate.gender</c> and <c>Char.gender</c>
/// (<c>0 = Unisex</c>, <c>1 = Male</c>, <c>2 = Female</c>).
/// </summary>
public enum CharacterGender : byte
{
    Unisex = 0,
    Male = 1,
    Female = 2
}

/// <summary>Cardinal facing direction matching <c>Char.dir</c> (0=Down, 1=Up, 2=Left, 3=Right).</summary>
public enum CharacterDirection : byte
{
    Down = 0,
    Up = 1,
    Left = 2,
    Right = 3
}

/// <summary>High-level animation finite-state-machine states for realm actors.</summary>
public enum CharacterAnimState : byte
{
    Idle = 0,
    Walk = 1,
    Ride = 2,
    Attack = 3,
    Dead = 4
}

/// <summary>Character visual part layer indices matching <c>ORDER_PAINT</c>.</summary>
public enum CharacterPartSlot : byte
{
    Leg = 0,
    Body = 1,
    Head = 2,
    Hat = 3,
    Coat = 4,
    Weapon = 5
}

public sealed record CharPartAvatar(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H,
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy
);

public sealed record CharPartRegion(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H
);

public sealed record CharPartOffset(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy
);

public sealed record CharPartDirectionData(
    [property: JsonPropertyName("regions")] IReadOnlyList<CharPartRegion> Regions,
    [property: JsonPropertyName("offsets")] IReadOnlyList<CharPartOffset> Offsets
);

/// <summary>Normalized JSON DTO for <c>char/{leg,body,head,hat}/{id}.json</c> and <c>coat_{id}.json</c>.</summary>
public sealed record CharPartData(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("partType")] string PartType,
    [property: JsonPropertyName("typeId")] int TypeId,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("avatar")] CharPartAvatar Avatar,
    [property: JsonPropertyName("framesPerDir")] int FramesPerDir,
    [property: JsonPropertyName("partOfFrame")] int[] PartOfFrame,
    [property: JsonPropertyName("directions")] IReadOnlyList<CharPartDirectionData> Directions
);

public sealed record PartSlotIndexEntry(
    [property: JsonPropertyName("typeId")] int TypeId,
    [property: JsonPropertyName("count")] int Count,
    [property: JsonPropertyName("ids")] int[] Ids,
    [property: JsonPropertyName("hasBasePreview")] bool HasBasePreview,
    [property: JsonPropertyName("maleIds")] int[]? MaleIds = null,
    [property: JsonPropertyName("femaleIds")] int[]? FemaleIds = null,
    [property: JsonPropertyName("unisexIds")] int[]? UnisexIds = null,
    [property: JsonPropertyName("genderById")] IReadOnlyDictionary<string, int>? GenderById = null,
    [property: JsonPropertyName("counterparts")] IReadOnlyDictionary<string, int>? Counterparts = null,
    [property: JsonPropertyName("names")] IReadOnlyDictionary<string, string>? Names = null
);

public sealed record SkinDef(
    [property: JsonPropertyName("skinId")] string SkinId,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("styleId")] int StyleId,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("partMetaFile")] string? PartMetaFile,
    [property: JsonPropertyName("extraImageFiles")] IReadOnlyList<string> ExtraImageFiles,
    [property: JsonPropertyName("gender")] int Gender = 0
)
{
    [JsonIgnore]
    public CharacterGender GenderKind => Gender switch
    {
        1 => CharacterGender.Male,
        2 => CharacterGender.Female,
        _ => CharacterGender.Unisex
    };
}

public sealed record SkinCatalog(
    [property: JsonPropertyName("skins")] IReadOnlyList<SkinDef> Skins
);

public sealed record WeaponAvatarOffset(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy
);

public sealed record WeaponDirMetrics(
    [property: JsonPropertyName("dir")] int Dir,
    [property: JsonPropertyName("srcX")] int SrcX,
    [property: JsonPropertyName("srcW")] int SrcW,
    [property: JsonPropertyName("srcH")] int SrcH,
    [property: JsonPropertyName("flipMode")] int FlipMode,
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy,
    [property: JsonPropertyName("fixY")] int FixY
);

public sealed record WeaponEnhanceAnchor(
    [property: JsonPropertyName("dir")] int Dir,
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy
);

public sealed record WeaponStyleDef(
    [property: JsonPropertyName("weaponId")] string WeaponId,
    [property: JsonPropertyName("classId")] int ClassId,
    [property: JsonPropertyName("classKey")] string ClassKey,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("styleId")] int StyleId,
    [property: JsonPropertyName("weaponType")] int WeaponType,
    [property: JsonPropertyName("colorFiles")] IReadOnlyList<string> ColorFiles,
    [property: JsonPropertyName("avatarFiles")] IReadOnlyList<string> AvatarFiles,
    [property: JsonPropertyName("avatarOffset")] WeaponAvatarOffset AvatarOffset,
    [property: JsonPropertyName("offsetsPerDir")] IReadOnlyList<WeaponDirMetrics> OffsetsPerDir,
    [property: JsonPropertyName("enhancePointPerDir")] IReadOnlyList<WeaponEnhanceAnchor> EnhancePointPerDir
);

public sealed record WeaponCatalog(
    [property: JsonPropertyName("weapons")] IReadOnlyList<WeaponStyleDef> Weapons
);

public sealed record SplashFrameRect(
    [property: JsonPropertyName("srcX")] int SrcX,
    [property: JsonPropertyName("srcY")] int SrcY,
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy,
    [property: JsonPropertyName("srcW")] int SrcW,
    [property: JsonPropertyName("srcH")] int SrcH
);

public sealed record SplashDirectionFrames(
    [property: JsonPropertyName("dir")] int Dir,
    [property: JsonPropertyName("frames")] IReadOnlyList<SplashFrameRect> Frames
);

public sealed record SplashVariantDef(
    [property: JsonPropertyName("variantId")] int VariantId,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("directions")] IReadOnlyList<SplashDirectionFrames> Directions
);

public sealed record SplashAnimDef(
    [property: JsonPropertyName("classId")] int ClassId,
    [property: JsonPropertyName("classKey")] string ClassKey,
    [property: JsonPropertyName("variants")] IReadOnlyList<SplashVariantDef> Variants
);

public sealed record SplashCatalog(
    [property: JsonPropertyName("splashes")] IReadOnlyList<SplashAnimDef> Splashes
);

public sealed record ClassDefaults(
    [property: JsonPropertyName("headId")] int HeadId,
    [property: JsonPropertyName("bodyId")] int BodyId,
    [property: JsonPropertyName("legId")] int LegId
);

public sealed record SplashSpawnOffset(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy
);

public sealed record AttackFrameStep(
    [property: JsonPropertyName("tick")] int Tick,
    [property: JsonPropertyName("charFrame")] int CharFrame,
    [property: JsonPropertyName("weaponFrame")] int WeaponFrame
);

public sealed record CharacterClassDef(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("key")] string Key,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("weaponName")] string WeaponName,
    [property: JsonPropertyName("region")] string Region,
    [property: JsonPropertyName("element")] string Element,
    [property: JsonPropertyName("weaponType")] int WeaponType,
    [property: JsonPropertyName("defaultWeaponStyle")] int DefaultWeaponStyle,
    [property: JsonPropertyName("defaultMale")] ClassDefaults DefaultMale,
    [property: JsonPropertyName("defaultFemale")] ClassDefaults DefaultFemale,
    [property: JsonPropertyName("skillSplashTypes")] int[] SkillSplashTypes,
    [property: JsonPropertyName("splashOffset")] IReadOnlyList<SplashSpawnOffset> SplashOffset,
    [property: JsonPropertyName("attackTickCount")] int AttackTickCount,
    [property: JsonPropertyName("attackSteps")] IReadOnlyList<AttackFrameStep> AttackSteps
);

public sealed record OrderPaintTable(
    [property: JsonPropertyName("normal")] int[][] Normal,
    [property: JsonPropertyName("raised")] int[][] Raised
);

public sealed record ClassesConfig(
    [property: JsonPropertyName("classes")] IReadOnlyList<CharacterClassDef> Classes,
    [property: JsonPropertyName("orderPaint")] OrderPaintTable OrderPaint,
    [property: JsonPropertyName("standFrames")] int[] StandFrames,
    [property: JsonPropertyName("runFramesWalk")] int[] RunFramesWalk,
    [property: JsonPropertyName("runFramesRide")] int[] RunFramesRide,
    [property: JsonPropertyName("partOfFrame")] int[][] PartOfFrame,
    [property: JsonPropertyName("lightFrames")] int[] LightFrames,
    [property: JsonPropertyName("enhanceLightFile")] string EnhanceLightFile,
    [property: JsonPropertyName("shadowFile")] string ShadowFile,
    [property: JsonPropertyName("dieFile")] string DieFile,
    [property: JsonPropertyName("eyeFile")] string EyeFile,
    [property: JsonPropertyName("mountBootLeftFile")] string MountBootLeftFile,
    [property: JsonPropertyName("mountBootRightFile")] string MountBootRightFile
);

/// <summary>Engine-agnostic draw command emitted in exact painter order.</summary>
public readonly record struct SpriteDrawCommand(
    string SlotTag,
    int LayerOrder,
    string TexturePath,
    int SrcX,
    int SrcY,
    int SrcW,
    int SrcH,
    float DestX,
    float DestY,
    bool FlipX,
    SpriteAnchorKind Anchor = SpriteAnchorKind.TopLeft
)
{
    public SpriteRegionDrawOp ToSpriteRegionDrawOp()
    {
        return new SpriteRegionDrawOp(
            TexturePath,
            SrcX,
            SrcY,
            SrcW,
            SrcH,
            DestX,
            DestY,
            FlipX,
            Anchor
        );
    }
}

public sealed record CharacterRenderFrame(
    ShadowDrawOp Shadow,
    IReadOnlyList<SpriteDrawCommand> Commands,
    TextDrawOp? NameTag
);
