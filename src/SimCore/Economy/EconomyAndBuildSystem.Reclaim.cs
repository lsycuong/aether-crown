using System;
using System.Collections.Generic;
using AetherCrown.Map;
using AetherCrown.Units;

namespace AetherCrown.SimCore;

public sealed partial class EconomyAndBuildSystem
{
    public const TileTerrainFlags ReclaimableTerrainMask =
        TileTerrainFlags.Tree | TileTerrainFlags.SmallRock | TileTerrainFlags.LargeRock;

    private readonly Dictionary<int, (int TileX, int TileY)> _reclaimTileTargets = new();
    private readonly Dictionary<int, (float Hp, float MaxHp, float Credits)> _reclaimTileHp = new();
    private readonly List<(int TileX, int TileY)> _clearedTerrainTiles = new();

    public IReadOnlyList<(int TileX, int TileY)> ClearedTerrainTiles => _clearedTerrainTiles;

    public void DrainClearedTerrainTiles(List<(int TileX, int TileY)> destination)
    {
        if (_clearedTerrainTiles.Count == 0) return;
        destination.AddRange(_clearedTerrainTiles);
        _clearedTerrainTiles.Clear();
    }

    public static bool IsReclaimableTile(RwTmxMap? map, int tx, int ty)
    {
        if (map == null || !map.InBounds(tx, ty)) return false;
        TileTerrainFlags flags = map.GetTerrainFlags(tx, ty);
        if ((flags & ReclaimableTerrainMask) != 0) return true;
        return map.IsProcedural && (flags & TileTerrainFlags.ResPool) != 0;
    }

    public static bool TryFindNearbyReclaimableTile(RwTmxMap? map, int originTx, int originTy, int maxRadius, out int foundTx, out int foundTy)
    {
        foundTx = originTx;
        foundTy = originTy;
        if (map == null) return false;
        if (IsReclaimableTile(map, originTx, originTy)) return true;

        int bestDistSq = int.MaxValue;
        bool found = false;
        for (int dy = -maxRadius; dy <= maxRadius; dy++)
        {
            for (int dx = -maxRadius; dx <= maxRadius; dx++)
            {
                int nx = originTx + dx;
                int ny = originTy + dy;
                if (!IsReclaimableTile(map, nx, ny)) continue;
                int dSq = dx * dx + dy * dy;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    foundTx = nx;
                    foundTy = ny;
                    found = true;
                }
            }
        }
        return found;
    }

    public void AssignBuilderTileReclaim(int builderSlot, int tileX, int tileY)
    {
        _reclaimTileTargets[builderSlot] = (tileX, tileY);
    }

    public void ClearBuilderTileReclaim(int builderSlot)
    {
        _reclaimTileTargets.Remove(builderSlot);
    }

    public bool TryGetBuilderReclaimTileWorldPos(SimWorld world, int builderSlot, out float wx, out float wy)
    {
        wx = 0f;
        wy = 0f;
        if (!_reclaimTileTargets.TryGetValue(builderSlot, out var tile) || world.CurrentMap == null)
            return false;
        wx = world.Pathing.TileToWorldCenterX(tile.TileX);
        wy = world.Pathing.TileToWorldCenterY(tile.TileY);
        return true;
    }

    private void ProcessTileReclaimOrder(SimWorld world, int builderSlot, RwUnitDef builderDef, float dt)
    {
        UnitStore store = world.Store;
        RwTmxMap? map = world.CurrentMap;
        if (map == null || !_reclaimTileTargets.TryGetValue(builderSlot, out var tile))
        {
            store.Order[builderSlot] = OrderType.None;
            store.TargetSlot[builderSlot] = -1;
            return;
        }

        if (!IsReclaimableTile(map, tile.TileX, tile.TileY))
        {
            _reclaimTileTargets.Remove(builderSlot);
            store.Order[builderSlot] = OrderType.None;
            store.TargetSlot[builderSlot] = -1;
            return;
        }

        float wx = world.Pathing.TileToWorldCenterX(tile.TileX);
        float wy = world.Pathing.TileToWorldCenterY(tile.TileY);
        float dx = wx - store.PosX[builderSlot];
        float dy = wy - store.PosY[builderSlot];
        float range = MathF.Max(90f, builderDef.Core.NanoRange + map.TileWidth * 0.6f);

        if (dx * dx + dy * dy > range * range)
        {
            store.TargetX[builderSlot] = wx;
            store.TargetY[builderSlot] = wy;
            return;
        }

        int propSlot = world.Props.FindPropAtTile(tile.TileX, tile.TileY);
        if (propSlot >= 0)
        {
            if (world.Props.Amount[propSlot] <= 0.01f)
            {
                _reclaimTileTargets.Remove(builderSlot);
                store.Order[builderSlot] = OrderType.None;
                store.TargetSlot[builderSlot] = -1;
                return;
            }
            float drainProp = 160f * MathF.Max(0.2f, builderDef.Core.NanoBuildSpeed) * dt;
            if (world.Props.TryHarvestSlot(world, propSlot, drainProp, out float gained, out bool depletedNow))
            {
                GetTeam(store.TeamId[builderSlot]).Credits += gained;
                if (depletedNow)
                {
                    _reclaimTileTargets.Remove(builderSlot);
                    store.Order[builderSlot] = OrderType.None;
                    store.TargetSlot[builderSlot] = -1;
                    world.TryPopNextQueuedOrder(builderSlot);
                }
            }
            return;
        }

        int key = tile.TileY * map.Width + tile.TileX;
        if (!_reclaimTileHp.TryGetValue(key, out var state))
        {
            TileTerrainFlags flags = map.GetTerrainFlags(tile.TileX, tile.TileY);
            float maxHp = (flags & TileTerrainFlags.LargeRock) != 0 ? 150f : 100f;
            float credits = (flags & TileTerrainFlags.LargeRock) != 0
                ? 100f
                : ((flags & TileTerrainFlags.SmallRock) != 0 ? 60f : 50f);
            state = (maxHp, maxHp, credits);
        }

        float drain = 160f * MathF.Max(0.2f, builderDef.Core.NanoBuildSpeed) * dt;
        float actualDrain = MathF.Min(state.Hp, drain);
        state.Hp -= actualDrain;

        float ratio = actualDrain / MathF.Max(1f, state.MaxHp);
        GetTeam(store.TeamId[builderSlot]).Credits += state.Credits * ratio;

        if (state.Hp <= 0.01f)
        {
            _reclaimTileHp.Remove(key);
            _reclaimTileTargets.Remove(builderSlot);
            ClearReclaimedTerrainTile(world, map, tile.TileX, tile.TileY);
            store.Order[builderSlot] = OrderType.None;
            store.TargetSlot[builderSlot] = -1;
            world.TryPopNextQueuedOrder(builderSlot);
        }
        else
        {
            _reclaimTileHp[key] = state;
        }
    }

    private void ClearReclaimedTerrainTile(SimWorld world, RwTmxMap map, int tx, int ty)
    {
        if (!map.InBounds(tx, ty)) return;
        int idx = ty * map.Width + tx;

        TileTerrainFlags updated = map.TerrainGrid[idx] & ~ReclaimableTerrainMask;
        map.TerrainGrid[idx] = updated;

        // Clear tree/rock visual tile GIDs from overlay/item layers (preserve Ground base)
        for (int i = 0; i < map.Layers.Count; i++)
        {
            RwMapLayer layer = map.Layers[i];
            if (layer.Name.Equals("Ground", StringComparison.OrdinalIgnoreCase)) continue;
            if (tx >= layer.Width || ty >= layer.Height) continue;
            int lIdx = ty * layer.Width + tx;
            uint rawGid = layer.Gids[lIdx];
            if ((rawGid & RwTmxMap.GidMask) == 0) continue;

            RwTileset? ts = map.ResolveGid(rawGid, out int localId);
            bool isItemLayer = layer.Name.Contains("items", StringComparison.OrdinalIgnoreCase);
            bool hasReclaimFlag = ts != null &&
                ts.TryGetTileMetadata(localId, out TileMetadata? meta) &&
                (meta.Flags & ReclaimableTerrainMask) != 0;
            if (isItemLayer || hasReclaimFlag)
                layer.Gids[lIdx] = 0u;
        }

        // Recompute passability bitmask for cleared tile if no hard cliff/water/lava remains
        bool hardCliff = (updated & (TileTerrainFlags.Cliff | TileTerrainFlags.LargeCliff | TileTerrainFlags.LavaCliff | TileTerrainFlags.CliffSoft)) != 0;
        bool water = (updated & (TileTerrainFlags.Water | TileTerrainFlags.ShallowWater | TileTerrainFlags.DeepWater)) != 0;
        bool lava = (updated & TileTerrainFlags.Lava) != 0;
        bool bridge = (updated & TileTerrainFlags.WaterBridge) != 0;

        byte mask = map.PassabilityGrid[idx];
        if (!hardCliff && (!water || bridge) && (!lava || bridge))
        {
            mask |= (byte)(1 << (int)MovementType.Land);
            mask |= (byte)(1 << (int)MovementType.Hover);
            mask |= (byte)(1 << (int)MovementType.OverCliff);
            mask |= (byte)(1 << (int)MovementType.OverCliffWater);
            if ((updated & TileTerrainFlags.BlockBuildings) == 0)
                mask |= (byte)(1 << (int)MovementType.Building);
            map.PassabilityGrid[idx] = mask;
            world.Pathing.RefreshTilePassabilityFromMask(tx, ty, mask);
        }

        _clearedTerrainTiles.Add((tx, ty));
        map.HasRuntimeTerrainEdits = true;
    }

    public int DamageTreesInRadius(SimWorld world, float wx, float wy, float radius, float damage)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null || damage <= 0f || radius <= 0f) return 0;

        int minTx = Math.Max(0, world.Pathing.WorldToTileX(wx - radius));
        int maxTx = Math.Min(map.Width - 1, world.Pathing.WorldToTileX(wx + radius));
        int minTy = Math.Max(0, world.Pathing.WorldToTileY(wy - radius));
        int maxTy = Math.Min(map.Height - 1, world.Pathing.WorldToTileY(wy + radius));

        int cleared = 0;
        float rSq = radius * radius;
        for (int ty = minTy; ty <= maxTy; ty++)
        {
            float cy = world.Pathing.TileToWorldCenterY(ty);
            for (int tx = minTx; tx <= maxTx; tx++)
            {
                if ((map.GetTerrainFlags(tx, ty) & TileTerrainFlags.Tree) == 0) continue;
                float cx = world.Pathing.TileToWorldCenterX(tx);
                float dx = cx - wx, dy = cy - wy;
                if (dx * dx + dy * dy > rSq) continue;

                int propSlot = world.Props.FindPropAtTile(tx, ty);
                if (propSlot >= 0)
                {
                    float distP = MathF.Sqrt(dx * dx + dy * dy);
                    float falloffP = MathF.Max(0.25f, 1f - distP / MathF.Max(1f, radius));
                    if (world.Props.TryHarvestSlot(world, propSlot, damage * falloffP, out _, out bool depletedNow) && depletedNow)
                    {
                        world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, cx, cy, cx, cy, 14f, -1, 0.28f));
                        cleared++;
                    }
                    continue;
                }

                int key = ty * map.Width + tx;
                if (!_reclaimTileHp.TryGetValue(key, out var state))
                    state = (100f, 100f, 50f);

                float dist = MathF.Sqrt(dx * dx + dy * dy);
                float falloff = MathF.Max(0.25f, 1f - dist / MathF.Max(1f, radius));
                state.Hp -= damage * falloff;
                if (state.Hp <= 0.01f)
                {
                    _reclaimTileHp.Remove(key);
                    ClearReclaimedTerrainTile(world, map, tx, ty);
                    world.Combat.RecentVfx.Add(new VfxEvent(VfxKind.Explosion, cx, cy, cx, cy, 14f, -1, 0.28f));
                    cleared++;
                }
                else
                {
                    _reclaimTileHp[key] = state;
                }
            }
        }
        return cleared;
    }

    public int CrushTreesNearUnit(SimWorld world, int unitSlot)
    {
        RwTmxMap? map = world.CurrentMap;
        if (map == null) return 0;
        float wx = world.Store.PosX[unitSlot];
        float wy = world.Store.PosY[unitSlot];
        float crushR = MathF.Max(map.TileWidth * 0.85f, world.Store.Radius[unitSlot] + 8f);
        return DamageTreesInRadius(world, wx, wy, crushR, 200f);
    }
}
