using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace AetherCrown.RealmData;

/// <summary>Walkability states stored inside world collision grids.</summary>
public enum TileCollisionKind : byte
{
    Walkable = 0,
    Blocked = 1,
    Water = 2
}

/// <summary>Supported depth-sorted renderable kinds in unified Y-Sort pipelines.</summary>
public enum RenderableKind : byte
{
    Prop = 0,
    Npc = 1,
    Mob = 2,
    Character = 3,
    Pet = 4,
    Effect = 5
}

public enum TileSheetKind : byte
{
    Static = 0,
    Water = 1
}

public enum MonsterState : byte
{
    Idle = 0,
    Roam = 1,
    Chase = 2,
    Attack = 3,
    Dead = 4
}

public enum NpcQuestStatus : byte
{
    None = 0,
    Available = 1,
    InProgress = 2,
    TurnIn = 3
}

public enum SpriteAnchorKind : byte
{
    BottomCenter = 0,
    TopLeft = 1,
    Center = 2
}

public enum ShapeKind : byte
{
    Rect = 0,
    Circle = 1
}

public enum TextAlignKind : byte
{
    Center = 0,
    Left = 1,
    Right = 2
}

public sealed record TileOffset(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy
);

public sealed record MapBackgroundDef(
    [property: JsonPropertyName("type")] int Type,
    [property: JsonPropertyName("height")] int Height
);

public sealed record MapPropPlacement(
    [property: JsonPropertyName("templateId")] int TemplateId,
    [property: JsonPropertyName("tileX")] int TileX,
    [property: JsonPropertyName("tileY")] int TileY
);

public sealed record MapEffectPlacement(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("effectId")] int EffectId,
    [property: JsonPropertyName("tileX")] int TileX,
    [property: JsonPropertyName("tileY")] int TileY,
    [property: JsonPropertyName("offsetX")] int OffsetX,
    [property: JsonPropertyName("offsetY")] int OffsetY,
    [property: JsonPropertyName("layer")] int Layer,
    [property: JsonPropertyName("param")] int Param,
    [property: JsonPropertyName("key")] string Key
);

public sealed record MapSignLabel(
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("targetName")] string TargetName
);

public sealed record MapPortal(
    [property: JsonPropertyName("targetMapId")] int TargetMapId,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("targetName")] string TargetName,
    [property: JsonPropertyName("spawnX")] int SpawnX,
    [property: JsonPropertyName("spawnY")] int SpawnY
);

public sealed record MonsterSpawnDef(
    [property: JsonPropertyName("mobTemplateId")] int MobTemplateId,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y
);

public sealed record NpcSpawnDef(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("npcType")] int NpcType,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("blockWidthTiles")] int BlockWidthTiles,
    [property: JsonPropertyName("blockHeightTiles")] int BlockHeightTiles,
    [property: JsonPropertyName("sourceGroup")] string SourceGroup
);

public sealed record MapSpawns(
    [property: JsonPropertyName("npcs")] IReadOnlyList<NpcSpawnDef> Npcs,
    [property: JsonPropertyName("monsters")] IReadOnlyList<MonsterSpawnDef> Monsters
);

public sealed record MapFlags(
    [property: JsonPropertyName("mapType")] int MapType,
    [property: JsonPropertyName("isVillage")] bool IsVillage,
    [property: JsonPropertyName("showResurrect")] bool ShowResurrect,
    [property: JsonPropertyName("maxZone")] int MaxZone,
    [property: JsonPropertyName("maxPlayer")] int MaxPlayer,
    [property: JsonPropertyName("inSqlDatabase")] bool InSqlDatabase
);

public sealed record WorldMapData(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("widthTiles")] int WidthTiles,
    [property: JsonPropertyName("heightTiles")] int HeightTiles,
    [property: JsonPropertyName("tileSize")] int TileSize,
    [property: JsonPropertyName("tilesetId")] int TilesetId,
    [property: JsonPropertyName("background")] MapBackgroundDef Background,
    [property: JsonPropertyName("groundTiles")] int[] GroundTiles,
    [property: JsonPropertyName("props")] IReadOnlyList<MapPropPlacement> Props,
    [property: JsonPropertyName("effects")] IReadOnlyList<MapEffectPlacement> Effects,
    [property: JsonPropertyName("signs")] IReadOnlyList<MapSignLabel> Signs,
    [property: JsonPropertyName("portals")] IReadOnlyList<MapPortal> Portals,
    [property: JsonPropertyName("spawns")] MapSpawns Spawns,
    [property: JsonPropertyName("flags")] MapFlags Flags
);

public sealed record MapIndexEntry(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("widthTiles")] int WidthTiles,
    [property: JsonPropertyName("heightTiles")] int HeightTiles,
    [property: JsonPropertyName("tilesetId")] int TilesetId,
    [property: JsonPropertyName("propsCount")] int PropsCount = 0,
    [property: JsonPropertyName("effectsCount")] int EffectsCount = 0,
    [property: JsonPropertyName("portalsCount")] int PortalsCount = 0,
    [property: JsonPropertyName("signsCount")] int SignsCount = 0,
    [property: JsonPropertyName("npcSpawnsCount")] int NpcSpawnsCount = 0,
    [property: JsonPropertyName("monsterSpawnsCount")] int MonsterSpawnsCount = 0,
    [property: JsonPropertyName("tilesetPngAvailable")] bool TilesetPngAvailable = true
);

public sealed record WaterfallTileRule(
    [property: JsonPropertyName("tileValue")] int TileValue,
    [property: JsonPropertyName("waterfallType")] int WaterfallType,
    [property: JsonPropertyName("spriteFile")] string SpriteFile
);

public sealed record TileInfo(
    [property: JsonPropertyName("tilesetId")] int TilesetId,
    [property: JsonPropertyName("tileSize")] int TileSize,
    [property: JsonPropertyName("walkableMaxExclusive")] int WalkableMaxExclusive,
    [property: JsonPropertyName("waterMinInclusive")] int WaterMinInclusive,
    [property: JsonPropertyName("animWaterMinInclusive")] int AnimWaterMinInclusive,
    [property: JsonPropertyName("animWaterMaxExclusive")] int AnimWaterMaxExclusive,
    [property: JsonPropertyName("waterfalls")] IReadOnlyList<WaterfallTileRule> Waterfalls,
    [property: JsonPropertyName("rawBytes")] int[] RawBytes,
    [property: JsonPropertyName("tilesetFile")] string? TilesetFile,
    [property: JsonPropertyName("waterTilesetFile")] string? WaterTilesetFile
);

public sealed record MapObjectProp(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("imageId")] int ImageId,
    [property: JsonPropertyName("kind")] int Kind,
    [property: JsonPropertyName("offsetX")] int OffsetX,
    [property: JsonPropertyName("offsetY")] int OffsetY,
    [property: JsonPropertyName("blocks")] IReadOnlyList<TileOffset> Blocks,
    [property: JsonPropertyName("imageWidth")] int? ImageWidth,
    [property: JsonPropertyName("imageHeight")] int? ImageHeight,
    [property: JsonPropertyName("imageFile")] string? ImageFile,
    [property: JsonPropertyName("imageAvailable")] bool ImageAvailable
);

public sealed record WeatherEffect(
    [property: JsonPropertyName("typeId")] int TypeId,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("spriteFile")] string? SpriteFile,
    [property: JsonPropertyName("densityDivisor")] int DensityDivisor
);

public sealed record AmbientSpriteDef(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height
);

public sealed record AmbientConfig(
    [property: JsonPropertyName("weatherPresets")] IReadOnlyList<WeatherEffect> WeatherPresets,
    [property: JsonPropertyName("sprites")] IReadOnlyList<AmbientSpriteDef> Sprites,
    [property: JsonPropertyName("jarEffects")] int[] JarEffects,
    [property: JsonPropertyName("serverMapEffects")] int[] ServerMapEffects
);

public sealed record BackgroundAssetDef(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("width")] int Width,
    [property: JsonPropertyName("height")] int Height
);

public sealed record RenderableProp(
    int TemplateId,
    int ImageId,
    string? ImageFile,
    bool ImageAvailable,
    int TileX,
    int TileY,
    int WorldX,
    int WorldY,
    int DrawX,
    int DrawY,
    int SortY,
    int Width,
    int Height,
    IReadOnlyList<TileOffset> Blocks
);

public sealed record WaterfallSpawn(
    int WaterfallType,
    string SpriteFile,
    int X,
    int Y
);

public readonly record struct GroundTileDrawOp(
    TileSheetKind Sheet,
    int SrcX,
    int SrcY,
    int DestX,
    int DestY,
    int Size
);

public sealed record LoadedWorld(
    WorldMapData Map,
    TileInfo TileInfo,
    IReadOnlyList<RenderableProp> RenderableProps,
    IReadOnlyList<WaterfallSpawn> Waterfalls,
    WeatherEffect? Weather
);

public sealed record PartSpriteRegion(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("w")] int W,
    [property: JsonPropertyName("h")] int H
);

public sealed record PartFrameElement(
    [property: JsonPropertyName("dx")] int Dx,
    [property: JsonPropertyName("dy")] int Dy,
    [property: JsonPropertyName("regionIndex")] int RegionIndex
);

public sealed record PartSpriteFrameData(
    [property: JsonPropertyName("spriteRegions")] IReadOnlyList<PartSpriteRegion> SpriteRegions,
    [property: JsonPropertyName("frames")] IReadOnlyList<IReadOnlyList<PartFrameElement>> Frames,
    [property: JsonPropertyName("sequence")] IReadOnlyList<int> Sequence
);

public sealed record MonsterAnimationSequences(
    [property: JsonPropertyName("idle")] int[] Idle,
    [property: JsonPropertyName("roam")] int[] Roam,
    [property: JsonPropertyName("chase")] int[] Chase,
    [property: JsonPropertyName("attack")] int[] Attack,
    [property: JsonPropertyName("hurt")] int[] Hurt,
    [property: JsonPropertyName("dead")] int[] Dead
);

public sealed record MonsterSpriteLayout(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("cols")] int Cols,
    [property: JsonPropertyName("rows")] int Rows,
    [property: JsonPropertyName("frameWidth")] int FrameWidth,
    [property: JsonPropertyName("frameHeight")] int FrameHeight,
    [property: JsonPropertyName("sequences")] MonsterAnimationSequences Sequences,
    [property: JsonPropertyName("parts")] PartSpriteFrameData? Parts
);

public sealed record MonsterAttachedEffect(
    [property: JsonPropertyName("effectId")] int EffectId,
    [property: JsonPropertyName("spriteFile")] string? SpriteFile,
    [property: JsonPropertyName("sheetWidth")] int SheetWidth,
    [property: JsonPropertyName("sheetHeight")] int SheetHeight,
    [property: JsonPropertyName("parts")] PartSpriteFrameData? Parts
);

public sealed record MonsterAiProfile(
    [property: JsonPropertyName("canMove")] bool CanMove,
    [property: JsonPropertyName("isFlying")] bool IsFlying,
    [property: JsonPropertyName("moveSpeed")] float MoveSpeed,
    [property: JsonPropertyName("aggroRange")] float AggroRange,
    [property: JsonPropertyName("attackRange")] float AttackRange,
    [property: JsonPropertyName("leashRange")] float LeashRange,
    [property: JsonPropertyName("patrolRadius")] float PatrolRadius,
    [property: JsonPropertyName("attackCooldownSec")] float AttackCooldownSec,
    [property: JsonPropertyName("respawnSec")] float RespawnSec
);

public sealed record BossSpawnDef(
    [property: JsonPropertyName("mapId")] int MapId,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("respawnSec")] float RespawnSec,
    [property: JsonPropertyName("levelOverride")] int? LevelOverride,
    [property: JsonPropertyName("hpOverride")] int? HpOverride
);

public sealed record MonsterTemplate(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("level")] int Level,
    [property: JsonPropertyName("maxHp")] int MaxHp,
    [property: JsonPropertyName("typeMove")] int TypeMove,
    [property: JsonPropertyName("isBoss")] bool IsBoss,
    [property: JsonPropertyName("spriteFile")] string? SpriteFile,
    [property: JsonPropertyName("spriteAvailable")] bool SpriteAvailable,
    [property: JsonPropertyName("spriteLayout")] MonsterSpriteLayout SpriteLayout,
    [property: JsonPropertyName("attachedEffect")] MonsterAttachedEffect? AttachedEffect,
    [property: JsonPropertyName("ai")] MonsterAiProfile Ai,
    [property: JsonPropertyName("bossSpawn")] BossSpawnDef? BossSpawn
);

public sealed record NpcAnimationSequences(
    [property: JsonPropertyName("idle")] int[] Idle,
    [property: JsonPropertyName("interact")] int[] Interact
);

public sealed record NpcSpriteLayout(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("cols")] int Cols,
    [property: JsonPropertyName("rows")] int Rows,
    [property: JsonPropertyName("frameWidth")] int FrameWidth,
    [property: JsonPropertyName("frameHeight")] int FrameHeight,
    [property: JsonPropertyName("sequences")] NpcAnimationSequences Sequences,
    [property: JsonPropertyName("parts")] PartSpriteFrameData? Parts
);

public sealed record NpcPlacementEntry(
    [property: JsonPropertyName("sourceGroup")] string SourceGroup,
    [property: JsonPropertyName("x")] int X,
    [property: JsonPropertyName("y")] int Y,
    [property: JsonPropertyName("blockWidthTiles")] int BlockWidthTiles,
    [property: JsonPropertyName("blockHeightTiles")] int BlockHeightTiles
);

public sealed record NpcTemplate(
    [property: JsonPropertyName("id")] int Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("idImg")] int IdImg,
    [property: JsonPropertyName("npcType")] int NpcType,
    [property: JsonPropertyName("spriteFile")] string? SpriteFile,
    [property: JsonPropertyName("spriteAvailable")] bool SpriteAvailable,
    [property: JsonPropertyName("spriteLayout")] NpcSpriteLayout SpriteLayout,
    [property: JsonPropertyName("tickDivisor")] int TickDivisor,
    [property: JsonPropertyName("blockWidthTiles")] int BlockWidthTiles,
    [property: JsonPropertyName("blockHeightTiles")] int BlockHeightTiles,
    [property: JsonPropertyName("greeting")] string Greeting,
    [property: JsonPropertyName("chatHint")] string ChatHint,
    [property: JsonPropertyName("autoChats")] IReadOnlyList<string> AutoChats,
    [property: JsonPropertyName("menuOptions")] IReadOnlyList<string> MenuOptions,
    [property: JsonPropertyName("isZoneChanger")] bool IsZoneChanger,
    [property: JsonPropertyName("placements")] IReadOnlyList<NpcPlacementEntry> Placements
);

public readonly record struct SpriteRegionDrawOp(
    string SpriteFile,
    int SrcX,
    int SrcY,
    int SrcW,
    int SrcH,
    float DestX,
    float DestY,
    bool FlipX,
    SpriteAnchorKind Anchor,
    bool HitFlash = false
);

public readonly record struct ShadowDrawOp(
    float X,
    float Y,
    float RadiusX,
    float RadiusY
);

public readonly record struct TextDrawOp(
    string Text,
    float X,
    float Y,
    string ColorHex,
    TextAlignKind Align
);

public readonly record struct ShapeDrawOp(
    ShapeKind Kind,
    float X,
    float Y,
    float Width,
    float Height,
    string ColorHex,
    bool Filled
);

public readonly record struct DamageResult(
    int Applied,
    bool Killed
);
