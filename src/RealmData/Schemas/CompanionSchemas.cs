using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AetherCrown.RealmData;

public enum PetMotionState : byte
{
    Idle = 0,
    Follow = 1,
    Return = 2
}

public sealed record MountOffsetPerDir(
    [property: JsonPropertyName("dir")] int Dir,
    [property: JsonPropertyName("dxh")] int Dxh,
    [property: JsonPropertyName("dyh")] int Dyh,
    [property: JsonPropertyName("dyb")] int Dyb,
    [property: JsonPropertyName("dxs")] int Dxs,
    [property: JsonPropertyName("frameX")] int[] FrameX,
    [property: JsonPropertyName("frameW")] int[] FrameW,
    [property: JsonPropertyName("dxr")] int[] Dxr,
    [property: JsonPropertyName("dyr")] int[] Dyr
);

public sealed record MountDef(
    [property: JsonPropertyName("mountId")] string MountId,
    [property: JsonPropertyName("horseType")] int HorseType,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("category")] string Category,
    [property: JsonPropertyName("speedBonus")] int SpeedBonus,
    [property: JsonPropertyName("isFlying")] bool IsFlying,
    [property: JsonPropertyName("frameCount")] int FrameCount,
    [property: JsonPropertyName("frameHeight")] int FrameHeight,
    [property: JsonPropertyName("imageFiles")] IReadOnlyList<string> ImageFiles,
    [property: JsonPropertyName("offsetsPerDir")] IReadOnlyList<MountOffsetPerDir> OffsetsPerDir
);

public sealed record DragonPartRegion(
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H
);

public sealed record DragonOctantOffset(
    [property: JsonPropertyName("octant")] int Octant,
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy,
    [property: JsonPropertyName("partIndex")] int PartIndex,
    [property: JsonPropertyName("transform")] int Transform
);

public sealed record DragonSize(
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height
);

public sealed record DragonDef(
    [property: JsonPropertyName("dragonId")] string DragonId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("shadowFile")] string ShadowFile,
    [property: JsonPropertyName("altVariantFiles")] IReadOnlyList<string> AltVariantFiles,
    [property: JsonPropertyName("altVariantSizes")] IReadOnlyList<DragonSize> AltVariantSizes,
    [property: JsonPropertyName("bodySegmentCount")] int BodySegmentCount,
    [property: JsonPropertyName("bodyPartIndex")] int BodyPartIndex,
    [property: JsonPropertyName("altitudeOffsetY")] int AltitudeOffsetY,
    [property: JsonPropertyName("parts")] IReadOnlyList<DragonPartRegion> Parts,
    [property: JsonPropertyName("headOctants")] IReadOnlyList<DragonOctantOffset> HeadOctants,
    [property: JsonPropertyName("rearOctants")] IReadOnlyList<DragonOctantOffset> RearOctants
);

public sealed record ThanThuSmallImage(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H
);

public sealed record ThanThuPartFrame(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy,
    [property: JsonPropertyName("smallId")] int SmallId,
    [property: JsonPropertyName("flip")] int Flip,
    [property: JsonPropertyName("onTop")] int OnTop
);

public sealed record ThanThuFrameDef(
    [property: JsonPropertyName("bottomParts")] IReadOnlyList<ThanThuPartFrame> BottomParts,
    [property: JsonPropertyName("topParts")] IReadOnlyList<ThanThuPartFrame> TopParts,
    [property: JsonPropertyName("xShadow")] int XShadow,
    [property: JsonPropertyName("yShadow")] int YShadow
);

public sealed record ThanThuDef(
    [property: JsonPropertyName("thanThuId")] string ThanThuId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("idShadow")] int IdShadow,
    [property: JsonPropertyName("indexAction")] int[][] IndexAction,
    [property: JsonPropertyName("smallImages")] IReadOnlyList<ThanThuSmallImage> SmallImages,
    [property: JsonPropertyName("frames")] IReadOnlyList<ThanThuFrameDef> Frames,
    [property: JsonPropertyName("sequence")] int[] Sequence,
    [property: JsonPropertyName("animations")] int[][] Animations
);

public sealed record MountsConfig(
    [property: JsonPropertyName("mountBootLeftFile")] string MountBootLeftFile,
    [property: JsonPropertyName("mountBootRightFile")] string MountBootRightFile,
    [property: JsonPropertyName("shadowFile")] string ShadowFile,
    [property: JsonPropertyName("flyBobBody")] int[] FlyBobBody,
    [property: JsonPropertyName("flyBobWeapon")] int[] FlyBobWeapon,
    [property: JsonPropertyName("mounts")] IReadOnlyList<MountDef> Mounts,
    [property: JsonPropertyName("dragons")] IReadOnlyList<DragonDef> Dragons,
    [property: JsonPropertyName("thanThus")] IReadOnlyList<ThanThuDef> ThanThus
);

public sealed record PetFollowBehavior(
    [property: JsonPropertyName("moveType")] int MoveType,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("followRadius")] float FollowRadius,
    [property: JsonPropertyName("maxDistanceX")] float MaxDistanceX,
    [property: JsonPropertyName("maxDistanceY")] float MaxDistanceY,
    [property: JsonPropertyName("baseSpeedPxPerSec")] float BaseSpeedPxPerSec,
    [property: JsonPropertyName("bobAmplitudePx")] float BobAmplitudePx,
    [property: JsonPropertyName("bobFrequencyHz")] float BobFrequencyHz,
    [property: JsonPropertyName("baseOffsetY")] float BaseOffsetY,
    [property: JsonPropertyName("flipOnLeft")] bool FlipOnLeft,
    [property: JsonPropertyName("standFramesPerDir")] int[][] StandFramesPerDir,
    [property: JsonPropertyName("moveFramesPerDir")] int[][] MoveFramesPerDir
);

public sealed record PetEffectFrameDef(
    [property: JsonPropertyName("xShadow")] int XShadow,
    [property: JsonPropertyName("yShadow")] int YShadow,
    [property: JsonPropertyName("parts")] IReadOnlyList<ThanThuPartFrame> Parts
);

public sealed record PetEffectData(
    [property: JsonPropertyName("isFly")] bool IsFly,
    [property: JsonPropertyName("smallImages")] IReadOnlyList<ThanThuSmallImage> SmallImages,
    [property: JsonPropertyName("frames")] IReadOnlyList<PetEffectFrameDef> Frames,
    [property: JsonPropertyName("animations")] int[][] Animations
);

public sealed record PetDef(
    [property: JsonPropertyName("petId")] string PetId,
    [property: JsonPropertyName("sourceKey")] string SourceKey,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("spriteFile")] string SpriteFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("frameCount")] int FrameCount,
    [property: JsonPropertyName("frameWidth")] int FrameWidth,
    [property: JsonPropertyName("frameHeight")] int FrameHeight,
    [property: JsonPropertyName("moveType")] int MoveType,
    [property: JsonPropertyName("effectData")] PetEffectData? EffectData = null
);

public sealed record AnimalIconDef(
    [property: JsonPropertyName("iconId")] string IconId,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height
);

public sealed record CompanionAvatarDef(
    [property: JsonPropertyName("avatarId")] string AvatarId,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height
);

public sealed record PetsConfig(
    [property: JsonPropertyName("shadowFile")] string ShadowFile,
    [property: JsonPropertyName("shadowWidth")] int ShadowWidth,
    [property: JsonPropertyName("shadowHeight")] int ShadowHeight,
    [property: JsonPropertyName("linhThuStripFile")] string LinhThuStripFile,
    [property: JsonPropertyName("linhThuStripCount")] int LinhThuStripCount,
    [property: JsonPropertyName("linhThuAltStripFile")] string LinhThuAltStripFile,
    [property: JsonPropertyName("linhThuAltStripCount")] int LinhThuAltStripCount,
    [property: JsonPropertyName("behaviors")] IReadOnlyList<PetFollowBehavior> Behaviors,
    [property: JsonPropertyName("pets")] IReadOnlyList<PetDef> Pets,
    [property: JsonPropertyName("animalIcons")] IReadOnlyList<AnimalIconDef> AnimalIcons,
    [property: JsonPropertyName("avatars")] IReadOnlyList<CompanionAvatarDef> Avatars
);

public sealed record EquipmentIconSheetDef(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("imageFile")] string ImageFile,
    [property: JsonPropertyName("imageWidth")] int ImageWidth,
    [property: JsonPropertyName("imageHeight")] int ImageHeight,
    [property: JsonPropertyName("cellWidth")] int CellWidth,
    [property: JsonPropertyName("cellHeight")] int CellHeight,
    [property: JsonPropertyName("cols")] int Cols,
    [property: JsonPropertyName("rows")] int Rows
);

public sealed record EquipmentIconsConfig(
    [property: JsonPropertyName("sheets")] IReadOnlyList<EquipmentIconSheetDef> Sheets
);

/// <summary>Computed per-part rider offsets and mount draw commands.</summary>
public readonly record struct MountRiderOffsets(
    float BodyDx,
    float BodyDy,
    float HeadDx,
    float HeadDy,
    float HatDx,
    float HatDy,
    float CoatDx,
    float CoatDy,
    float WeaponDx,
    float WeaponDy,
    bool DrawBodyBeforeMount,
    SpriteDrawCommand? MountShadow,
    SpriteDrawCommand? MountSprite,
    SpriteDrawCommand? MountBoot
);
