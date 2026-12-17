using System;
using AetherCrown.Map;

namespace AetherCrown.Tests;

internal static class TestCompatMap
{
    /// <summary>
    /// Deterministic 700x700 20-team procedural map for legacy SimCore/AI regression tests
    /// after purging game_data/assets/maps/skirmish/*.tmx for Cleanroom IP compliance.
    /// </summary>
    public static RwTmxMap Create20TeamMap(int width = 700, int height = 700, int seed = 4242)
    {
        RwTmxMap map = OpenWorldGenerator.Generate(width, height, seed);

        // Carve a controlled non-border stepped cliff & open-land test corridor in quadrant (width*0.12..0.45, height*0.12..0.42)
        // so stepped-cliff detour tests always find a clean interior wall with regUp == regDn.
        int wallY = (int)(height * 0.25f);
        int wallX0 = (int)(width * 0.20f);
        int wallX1 = wallX0 + 24;
        for (int ty = wallY - 14; ty <= wallY + 26; ty++)
        {
            for (int tx = wallX0 - 16; tx <= wallX1 + 16; tx++)
            {
                if (!map.InBounds(tx, ty)) continue;
                int idx = ty * width + tx;
                map.TerrainGrid[idx] = TileTerrainFlags.None;
                map.PassabilityGrid[idx] = (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air) | (1 << (int)MovementType.Building));
            }
        }
        for (int tx = wallX0; tx <= wallX1; tx++)
        {
            for (int ty = wallY; ty <= wallY + 1; ty++)
            {
                int idx = ty * width + tx;
                map.TerrainGrid[idx] = TileTerrainFlags.Cliff;
                map.PassabilityGrid[idx] = (byte)((1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air));
            }
        }

        // Populate 20 distinct team spawn anchors + 3 nearby resource pools each (60 total)
        map.UnitSpawns.Clear();
        map.ResourcePools.Clear();
        for (int t = 0; t < 20; t++)
        {
            float ang = (t / 20f) * MathF.Tau;
            int sx = Math.Clamp((int)(width * (0.5f + 0.28f * MathF.Cos(ang))), 28, width - 28);
            int sy = Math.Clamp((int)(height * (0.5f + 0.28f * MathF.Sin(ang))), 28, height - 28);
            ClearLandPad(map, sx, sy, 14);

            map.UnitSpawns.Add(new UnitSpawnPoint
            {
                UnitName = "bld_command_citadel",
                TeamId = t,
                TileX = sx,
                TileY = sy
            });
            map.UnitSpawns.Add(new UnitSpawnPoint
            {
                UnitName = "t1_gatherer",
                TeamId = t,
                TileX = sx + 3,
                TileY = sy
            });

            for (int r = 0; r < 3; r++)
            {
                float ra = (r / 3f) * MathF.Tau;
                int rx = Math.Clamp(sx + (int)MathF.Round(MathF.Cos(ra) * 7), 6, width - 6);
                int ry = Math.Clamp(sy + (int)MathF.Round(MathF.Sin(ra) * 7), 6, height - 6);
                int rIdx = ry * width + rx;
                map.TerrainGrid[rIdx] |= TileTerrainFlags.ResPool;
                map.ResourcePools.Add((rx, ry));
            }

            // Outer expansion resource pool outside BaseZoneRadiusMain (r=0.38) + clear corridor
            int ox = Math.Clamp((int)(width * (0.5f + 0.38f * MathF.Cos(ang))), 16, width - 16);
            int oy = Math.Clamp((int)(height * (0.5f + 0.38f * MathF.Sin(ang))), 16, height - 16);
            for (int s = 0; s <= 12; s++)
            {
                int px = sx + (ox - sx) * s / 12;
                int py = sy + (oy - sy) * s / 12;
                ClearLandPad(map, px, py, 4);
            }
            ClearLandPad(map, ox, oy, 7);
            map.TerrainGrid[oy * width + ox] |= TileTerrainFlags.ResPool;
            map.ResourcePools.Add((ox, oy));
        }

        // Carve passable land ring connecting consecutive team spawns so 20-AI Crucible fights cleanly on Land
        for (int t = 0; t < 20; t++)
        {
            float a0 = (t / 20f) * MathF.Tau;
            float a1 = ((t + 1) / 20f) * MathF.Tau;
            int x0 = Math.Clamp((int)(width * (0.5f + 0.28f * MathF.Cos(a0))), 28, width - 28);
            int y0 = Math.Clamp((int)(height * (0.5f + 0.28f * MathF.Sin(a0))), 28, height - 28);
            int x1 = Math.Clamp((int)(width * (0.5f + 0.28f * MathF.Cos(a1))), 28, width - 28);
            int y1 = Math.Clamp((int)(height * (0.5f + 0.28f * MathF.Sin(a1))), 28, height - 28);
            for (int s = 0; s <= 40; s++)
            {
                int px = x0 + (x1 - x0) * s / 40;
                int py = y0 + (y1 - y0) * s / 40;
                ClearLandPad(map, px, py, 5);
            }
        }

        // Ensure center has passable land + a water body nearby for naval/hover tests + 1 isolated legacy Tree tile for reclaim test
        ClearLandPad(map, width / 2, height / 2, 20);
        int treeIdx = (height / 2 - 8) * width + (width / 2 - 8);
        map.TerrainGrid[treeIdx] = TileTerrainFlags.Tree;
        map.PassabilityGrid[treeIdx] = (byte)(1 << (int)MovementType.Air);
        for (int wy = height / 2 + 24; wy < height / 2 + 46; wy++)
        {
            for (int wx = width / 2 - 14; wx <= width / 2 + 14; wx++)
            {
                int idx = wy * width + wx;
                map.TerrainGrid[idx] = TileTerrainFlags.Water;
                map.PassabilityGrid[idx] = (byte)((1 << (int)MovementType.Water) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.Air));
            }
        }

        return map;
    }

    private static void ClearLandPad(RwTmxMap map, int cx, int cy, int rad)
    {
        for (int dy = -rad; dy <= rad; dy++)
        {
            for (int dx = -rad; dx <= rad; dx++)
            {
                int tx = cx + dx;
                int ty = cy + dy;
                if (!map.InBounds(tx, ty)) continue;
                int idx = ty * map.Width + tx;
                map.TerrainGrid[idx] = TileTerrainFlags.None;
                map.PassabilityGrid[idx] = (byte)((1 << (int)MovementType.Land) | (1 << (int)MovementType.Hover) | (1 << (int)MovementType.OverCliff) | (1 << (int)MovementType.Air) | (1 << (int)MovementType.Building));
            }
        }
    }
}
