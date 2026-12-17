using System;
using System.Collections.Generic;
using System.Numerics;
using AetherCrown.RealmData;

namespace AetherCrown.Map;

public sealed partial class MapTemplateLibrary
{
    private static ushort[] BuildShoreMaskTable(
        int ts,
        TileInfo ti,
        List<WorldMapData> maps,
        Dictionary<int, int> sfMap,
        HashSet<int> wfSet,
        ushort pureWater,
        bool hasNativeWater)
    {
        var table = new ushort[16];
        for (int i = 0; i < 16; i++) table[i] = pureWater;
        if (!hasNativeWater || pureWater == 0 || maps.Count == 0) return table;

        sfMap.TryGetValue(pureWater, out int maxWaterSame4);
        int shoreMaxSame4 = Math.Max(15, maxWaterSame4 / 3);

        var maskCounts = new Dictionary<int, int>[16];
        for (int i = 0; i < maps.Count; i++)
        {
            WorldMapData m = maps[i];
            int w = m.WidthTiles;
            int h = m.HeightTiles;
            int[] g = m.GroundTiles;
            if (w < 3 || h < 3 || g.Length < w * h) continue;

            for (int y = 1; y < h - 1; y++)
            {
                int row = y * w;
                for (int x = 1; x < w - 1; x++)
                {
                    int v = g[row + x];
                    if (v <= 0 || v == pureWater || wfSet.Contains(v)) continue;
                    if (!IsTilesetWaterTile(ts, ti, v)) continue;
                    sfMap.TryGetValue(v, out int vs4);
                    if (vs4 >= shoreMaxSame4) continue;

                    int mask = 0;
                    if (IsShoreNeighborWalkableLand(ts, ti, g[row - w + x])) mask |= 1;
                    if (IsShoreNeighborWalkableLand(ts, ti, g[row + x + 1])) mask |= 2;
                    if (IsShoreNeighborWalkableLand(ts, ti, g[row + w + x])) mask |= 4;
                    if (IsShoreNeighborWalkableLand(ts, ti, g[row + x - 1])) mask |= 8;
                    if (mask == 0) continue;

                    maskCounts[mask] ??= new Dictionary<int, int>(4);
                    maskCounts[mask].TryGetValue(v, out int c);
                    maskCounts[mask][v] = c + 1;
                }
            }
        }

        var found = new bool[16];
        for (int m = 1; m < 16; m++)
        {
            if (maskCounts[m] == null) continue;
            int bestTile = pureWater, bestCount = 0;
            foreach (var kv in maskCounts[m])
            {
                if (kv.Value > bestCount) { bestCount = kv.Value; bestTile = kv.Key; }
            }
            if (bestCount > 0) { table[m] = (ushort)bestTile; found[m] = true; }
        }

        for (int m = 1; m < 16; m++)
        {
            if (found[m]) continue;
            int bestScore = -1;
            ushort bestVal = pureWater;
            for (int cand = 1; cand < 16; cand++)
            {
                if (!found[cand] || (cand & m) == 0) continue;
                int overlap = BitOperations.PopCount((uint)(cand & m));
                int extra = BitOperations.PopCount((uint)(cand & ~m));
                int score = overlap * 8 - extra * 3;
                if (score > bestScore) { bestScore = score; bestVal = table[cand]; }
            }
            table[m] = bestVal;
        }
        return table;
    }

    private static bool IsShoreNeighborWalkableLand(int ts, TileInfo ti, int tv) =>
        tv > 0 && tv < ti.WalkableMaxExclusive && !IsTilesetWaterTile(ts, ti, tv);

    private static (WorldMapData[] Field, WorldMapData[] Special) ClassifyAndDedupeTemplates(
        List<WorldMapData> maps, HashSet<int> wfSet)
    {
        var field = new List<WorldMapData>(maps.Count);
        var special = new List<WorldMapData>(maps.Count);
        var seenLayout = new HashSet<ulong>();

        for (int i = 0; i < maps.Count; i++)
        {
            WorldMapData m = maps[i];
            ulong hash = 14695981039346656037UL;
            hash = (hash ^ (ulong)m.WidthTiles) * 1099511628211UL;
            hash = (hash ^ (ulong)m.HeightTiles) * 1099511628211UL;
            int step = Math.Max(1, m.GroundTiles.Length / 48);
            for (int k = 0; k < m.GroundTiles.Length; k += step)
                hash = (hash ^ (ulong)(uint)m.GroundTiles[k]) * 1099511628211UL;
            if (!seenLayout.Add(hash)) continue;

            bool hasWaterfall = false;
            if (wfSet.Count > 0)
            {
                for (int k = 0; k < m.GroundTiles.Length; k++)
                {
                    if (wfSet.Contains(m.GroundTiles[k])) { hasWaterfall = true; break; }
                }
            }

            bool isTownOrEvent = (m.Spawns?.Npcs?.Count ?? 0) > 0 ||
                                 hasWaterfall ||
                                 (m.WidthTiles == 20 && m.HeightTiles == 20) ||
                                 (m.Name != null && (m.Name.Contains("Làng", StringComparison.OrdinalIgnoreCase) ||
                                                     m.Name.Contains("Thị", StringComparison.OrdinalIgnoreCase) ||
                                                     m.Name.Contains("Thành", StringComparison.OrdinalIgnoreCase) ||
                                                     m.Name.Contains("Đấu", StringComparison.OrdinalIgnoreCase) ||
                                                     m.Name.Contains("Loi Dai", StringComparison.OrdinalIgnoreCase)));
            if (isTownOrEvent) special.Add(m);
            else field.Add(m);
        }

        if (field.Count == 0 && special.Count > 0) field.AddRange(special);
        return (field.ToArray(), special.ToArray());
    }
}
