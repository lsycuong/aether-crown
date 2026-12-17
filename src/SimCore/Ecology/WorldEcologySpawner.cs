using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Ecology;

/// <summary>
/// Deterministic 0-alloc world spawner that populates all 220 <see cref="MonsterTemplate"/>s (across 4 level
/// progression rings around villages), all 36 World Bosses, and all 86 <see cref="NpcTemplate"/>s onto any
/// <see cref="RwTmxMap"/> while keeping starter settlement yards safe.
/// </summary>
public static partial class WorldEcologySpawner
{
    public const float VillageSafeRadiusPx = 220f;
    public const float WardSpawnBufferPx = 260f;
    public const float BossMinHomeDistancePx = 560f;
    public const float NpcMinSpacingPx = 44f;

    public static void PopulateWorld(
        SimWorld world,
        RealmMasterCatalog catalog,
        WorldMonsterStore monsters,
        WorldNpcStore npcs,
        int matchSeed,
        bool useOriginalBossStats = false)
    {
        monsters.Clear();
        npcs.Clear();
        if (world.CurrentMap == null) return;

        RwTmxMap map = world.CurrentMap;
        PathLayerGrid land = world.Pathing.GetLayer(MovementType.Land);
        uint rng = (uint)(matchSeed ^ 0x5A3C_91E7);
        if (rng == 0) rng = 0x9E37_79B9u;

        float mapW = map.Width * map.TileWidth;
        float mapH = map.Height * map.TileHeight;
        ComputeHomeCenter(world, map, out float homeX, out float homeY);

        SpawnAllNpcs(world, catalog, npcs, map, land, homeX, homeY, ref rng);
        SpawnAllMonstersAndBosses(world, catalog, monsters, map, land, homeX, homeY, mapW, mapH, useOriginalBossStats, ref rng);
        monsters.Grid.Rebuild(monsters);
    }

    private static void ComputeHomeCenter(SimWorld world, RwTmxMap map, out float hx, out float hy)
    {
        SettlementStore s = world.Colony.Settlements;
        if (s.SettlementCount > 0 && s.Active[0])
        {
            hx = s.PosX[0];
            hy = s.PosY[0];
            return;
        }
        if (map.Regions.Count > 0)
        {
            hx = (map.Regions[0].CenterTileX + 0.5f) * map.TileWidth;
            hy = (map.Regions[0].CenterTileY + 0.5f) * map.TileHeight;
            return;
        }
        hx = map.Width * map.TileWidth * 0.5f;
        hy = map.Height * map.TileHeight * 0.5f;
    }

    private static void SpawnAllNpcs(
        SimWorld world,
        RealmMasterCatalog catalog,
        WorldNpcStore npcs,
        RwTmxMap map,
        PathLayerGrid land,
        float homeX,
        float homeY,
        ref uint rng)
    {
        var allNpcs = catalog.AllNpcs;
        if (allNpcs.Length == 0) return;

        // Gather candidate settlement / safe village zone centers
        SettlementStore settlements = world.Colony.Settlements;
        Span<float> anchorX = stackalloc float[64];
        Span<float> anchorY = stackalloc float[64];
        Span<short> anchorSid = stackalloc short[64];
        Span<byte> anchorZone = stackalloc byte[64];
        int anchorCount = 0;

        for (int i = 0; i < settlements.SettlementCount && anchorCount < 64; i++)
        {
            if (!settlements.Active[i]) continue;
            anchorX[anchorCount] = settlements.PosX[i];
            anchorY[anchorCount] = settlements.PosY[i];
            anchorSid[anchorCount] = (short)i;
            anchorZone[anchorCount] = 0;
            anchorCount++;
        }

        for (int z = 0; z < map.WorldZones.Count && anchorCount < 64; z++)
        {
            WorldZoneMetadata wz = map.WorldZones[z];
            if (!wz.IsVillageSafeZone && anchorCount > 0) continue;
            anchorX[anchorCount] = (wz.CenterTileX + 0.5f) * map.TileWidth;
            anchorY[anchorCount] = (wz.CenterTileY + 0.5f) * map.TileHeight;
            anchorSid[anchorCount] = -1;
            anchorZone[anchorCount] = (byte)Math.Clamp(wz.ZoneId, 0, 255);
            anchorCount++;
        }

        if (anchorCount == 0)
        {
            anchorX[0] = homeX;
            anchorY[0] = homeY;
            anchorSid[0] = -1;
            anchorZone[0] = 0;
            anchorCount = 1;
        }

        for (int idx = 0; idx < allNpcs.Length; idx++)
        {
            NpcTemplate tpl = allNpcs[idx];
            if (npcs.ActiveCount >= WorldNpcStore.Capacity) break;

            int aIdx;
            float baseRadius;
            if (tpl.IsZoneChanger && map.WorldZones.Count > 1)
            {
                // Zone changers sit at settlement gates / waygate zone boundaries
                int wzIdx = idx % map.WorldZones.Count;
                WorldZoneMetadata wz = map.WorldZones[wzIdx];
                float wx = (wz.CenterTileX + 0.5f) * map.TileWidth;
                float wy = (wz.CenterTileY + 0.5f) * map.TileHeight;
                TryPlaceSingleNpc(world, npcs, tpl, map, land, wx, wy, 48f, (byte)Math.Clamp(wz.ZoneId, 0, 255), -1, ref rng);
                continue;
            }

            aIdx = idx % anchorCount;
            int slotInAnchor = idx / anchorCount;
            baseRadius = 64f + (slotInAnchor / 6) * 44f;
            float angle = (slotInAnchor % 6) * (MathF.Tau / 6f) + (aIdx * 0.41f);
            float targetX = anchorX[aIdx] + MathF.Cos(angle) * baseRadius;
            float targetY = anchorY[aIdx] + MathF.Sin(angle) * baseRadius;

            TryPlaceSingleNpc(world, npcs, tpl, map, land, targetX, targetY, 0f, anchorZone[aIdx], anchorSid[aIdx], ref rng);
        }
    }

    private static void TryPlaceSingleNpc(
        SimWorld world,
        WorldNpcStore npcs,
        NpcTemplate tpl,
        RwTmxMap map,
        PathLayerGrid land,
        float nearX,
        float nearY,
        float fallbackRadius,
        byte zoneId,
        short sid,
        ref uint rng)
    {
        float rawX = Math.Clamp(nearX, map.TileWidth * 2f, (map.Width - 2) * map.TileWidth);
        float rawY = Math.Clamp(nearY, map.TileHeight * 2f, (map.Height - 2) * map.TileHeight);

        int seedTx = world.Pathing.WorldToTileX(rawX);
        int seedTy = world.Pathing.WorldToTileY(rawY);
        int bestTx = seedTx;
        int bestTy = seedTy;
        bool placed = false;

        // Deterministic spiral search for a clear walkable tile not colliding with other NPCs or village buildings
        for (int attempt = 0; attempt < 48; attempt++)
        {
            int ring = 1 + (attempt / 8);
            float ang = (attempt % 8) * (MathF.Tau / 8f) + NextFloat(ref rng) * 0.35f;
            int tx = Math.Clamp(seedTx + (int)MathF.Round(MathF.Cos(ang) * (ring + fallbackRadius / map.TileWidth * 0.3f)), 2, map.Width - 3);
            int ty = Math.Clamp(seedTy + (int)MathF.Round(MathF.Sin(ang) * (ring + fallbackRadius / map.TileHeight * 0.3f)), 2, map.Height - 3);

            if (!land.IsPassable(tx, ty))
            {
                if (!PathingWorld.TryFindNearestPassableTile(land, tx, ty, 12, out tx, out ty))
                    continue;
            }

            float cx = tx * map.TileWidth;
            float cy = (ty + 0.5f) * map.TileHeight;
            if (IsTooCloseToOtherNpc(npcs, cx + 12f, cy, NpcMinSpacingPx)) continue;
            if (IsInsideAnyBuildingFootprint(world.Colony.Settlements, cx + 12f, cy, 28f)) continue;

            bestTx = tx;
            bestTy = ty;
            placed = true;
            break;
        }

        if (!placed && PathingWorld.TryFindNearestPassableTile(land, seedTx, seedTy, 24, out int fbTx, out int fbTy))
        {
            bestTx = fbTx;
            bestTy = fbTy;
        }

        float placeRawX = bestTx * map.TileWidth;
        float placeRawY = (bestTy + 0.5f) * map.TileHeight;
        NpcQuestStatus badge = tpl.IsZoneChanger
            ? NpcQuestStatus.None
            : (tpl.MenuOptions.Count > 0 ? NpcQuestStatus.Available : NpcQuestStatus.None);

        int npcSlot = npcs.Spawn(tpl, placeRawX, placeRawY, zoneId, sid, badge, applyCenterOffset: true);
        if (npcSlot >= 0 && tpl.IsZoneChanger && tpl.BlockWidthTiles > 0 && tpl.BlockHeightTiles > 0)
        {
            int bw = Math.Clamp(tpl.BlockWidthTiles, 1, 2);
            int bh = Math.Clamp(tpl.BlockHeightTiles, 1, 2);
            int minTx = Math.Clamp(bestTx, 1, map.Width - bw - 1);
            int minTy = Math.Clamp(bestTy - bh + 1, 1, map.Height - bh - 1);
            world.Pathing.SetBuildingFootprint(minTx, minTy, bw, bh, blocked: true);
        }
    }
}
