using System;
using System.Collections.Generic;
using AetherCrown.Map;

namespace AetherCrown.RealmData;

public enum WorldPropCategory : byte
{
    StaticDecor = 0,
    Tree = 1,
    Rock = 2,
    ResourceDeposit = 3,
    VillageBuilding = 4
}

public readonly record struct WorldPropClassification(
    ushort TemplateId,
    WorldPropCategory Category,
    WorldPropFlags Flags,
    PropKind RtsKind,
    bool IsHarvestable,
    bool IsSingleTileBlock,
    float DefaultResourceAmount);

/// <summary>
/// Deterministic O(1) classifier for all 363 world <c>table_item.json</c> props into RTS Living Resources
/// (Trees, Rocks, Resource Nodes) vs Static Decor / Village Architecture, preserving exact block rules.
/// </summary>
public static class WorldPropClassifier
{
    public static WorldPropClassification[] BuildClassificationTable(RealmMasterCatalog catalog)
    {
        MapObjectProp?[] byId = catalog.PropsById;
        var table = new WorldPropClassification[byId.Length];
        for (int id = 0; id < byId.Length; id++)
        {
            MapObjectProp? prop = byId[id];
            if (prop != null)
                table[id] = Classify(prop);
        }
        return table;
    }

    public static WorldPropClassification Classify(MapObjectProp prop)
    {
        int blocks = prop.Blocks?.Count ?? 0;
        int w = prop.ImageWidth ?? 24;
        int h = prop.ImageHeight ?? 24;
        bool hasBlocks = blocks > 0;
        bool isSingleOriginBlock = blocks == 1 && prop.Blocks![0].Dx == 0 && prop.Blocks[0].Dy == 0;

        // Large multi-tile footprints (>= 4 blocked tiles or wide >= 64px structures with >= 3 blocks) -> Village / Landmark architecture
        if (blocks >= 4 || (blocks >= 3 && w >= 64))
        {
            return new WorldPropClassification(
                (ushort)prop.Id,
                WorldPropCategory.VillageBuilding,
                WorldPropFlags.VillageStructure | WorldPropFlags.StaticDecor | WorldPropFlags.Blocking,
                PropKind.Landmark,
                IsHarvestable: false,
                IsSingleTileBlock: false,
                DefaultResourceAmount: 0f);
        }

        // Tall vertical canopy props with compact trunk footprint (1-2 blocks, tall sprite with negative offsetY) -> Harvestable Tree
        if (hasBlocks && blocks <= 2 && h >= 44 && prop.OffsetY <= -20)
        {
            return new WorldPropClassification(
                (ushort)prop.Id,
                WorldPropCategory.Tree,
                WorldPropFlags.HarvestableTree | WorldPropFlags.Blocking,
                PropKind.Tree,
                IsHarvestable: isSingleOriginBlock,
                IsSingleTileBlock: isSingleOriginBlock,
                DefaultResourceAmount: 100f);
        }

        // Compact 1-tile blocking stones / ore / crystal / stump props -> Harvestable Rock or Resource Node
        if (isSingleOriginBlock && w >= 20 && h >= 18 && h < 44)
        {
            bool crystalOrMine = prop.Id is >= 45 and <= 65 or >= 130 and <= 155 or >= 180 and <= 198 or >= 245 and <= 270;
            if (crystalOrMine && ((prop.Id % 3) == 0))
            {
                return new WorldPropClassification(
                    (ushort)prop.Id,
                    WorldPropCategory.ResourceDeposit,
                    WorldPropFlags.ResourceNode | WorldPropFlags.Blocking,
                    PropKind.AetherDeposit,
                    IsHarvestable: true,
                    IsSingleTileBlock: true,
                    DefaultResourceAmount: 420f);
            }

            return new WorldPropClassification(
                (ushort)prop.Id,
                WorldPropCategory.Rock,
                WorldPropFlags.HarvestableRock | WorldPropFlags.Blocking,
                PropKind.Rock,
                IsHarvestable: true,
                IsSingleTileBlock: true,
                DefaultResourceAmount: 160f);
        }

        // Everything else (0-block flowers/grass/rugs or 2-3 block fences/barrels/carts) -> Static Decor
        WorldPropFlags flags = WorldPropFlags.StaticDecor;
        if (hasBlocks) flags |= WorldPropFlags.Blocking;

        return new WorldPropClassification(
            (ushort)prop.Id,
            WorldPropCategory.StaticDecor,
            flags,
            PropKind.Landmark,
            IsHarvestable: false,
            IsSingleTileBlock: isSingleOriginBlock,
            DefaultResourceAmount: 0f);
    }
}
