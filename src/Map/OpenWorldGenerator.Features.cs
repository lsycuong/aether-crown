using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AetherCrown.Map;

public static partial class OpenWorldGenerator
{
    private static List<ProceduralRegionInfo> BuildVoronoiRegions(int width, int height, int seed)
    {
        int area = width * height;
        int regionCount = area >= 3000 * 3000 ? 32 : (area >= 2000 * 2000 ? 20 : 12);
        var regions = new List<ProceduralRegionInfo>(regionCount);

        // Ring 1 Heartland center at (~0.25, 0.72) or center-southwest so player spawns safely
        int cols = (int)MathF.Ceiling(MathF.Sqrt(regionCount));
        int rows = (regionCount + cols - 1) / cols;

        // Deterministic pool of all 8 biomes so every map >= 12 regions contains all 8 biomes
        BiomeId[] ring2Biomes = { BiomeId.IronspineCanyons, BiomeId.BrimstoneMarshes, BiomeId.TempestArchipelago };
        BiomeId[] ring3Biomes = { BiomeId.PrismfrostTundra, BiomeId.CinderforgeWastes, BiomeId.MycelialCanopy };

        int idx = 0;
        for (int gy = 0; gy < rows && idx < regionCount; gy++)
        {
            for (int gx = 0; gx < cols && idx < regionCount; gx++)
            {
                float jitterX = 0.25f + HashFloat01(gx, gy, seed + 11) * 0.50f;
                float jitterY = 0.25f + HashFloat01(gx, gy, seed + 29) * 0.50f;
                int cx = Math.Clamp((int)(((gx + jitterX) / cols) * width), 36, width - 37);
                int cy = Math.Clamp((int)(((gy + jitterY) / rows) * height), 36, height - 37);

                float dx = (float)cx / width - 0.5f;
                float dy = (float)cy / height - 0.5f;
                float dist = MathF.Sqrt(dx * dx + dy * dy);

                byte ringTier;
                BiomeId biome;
                if (idx == 0 || dist < 0.16f)
                {
                    ringTier = 1;
                    biome = BiomeId.WindmillHeartlands;
                }
                else if (idx <= 3 || dist < 0.30f)
                {
                    ringTier = 2;
                    biome = ring2Biomes[(idx - 1) % ring2Biomes.Length];
                }
                else if (idx <= 6 || dist < 0.46f)
                {
                    ringTier = 3;
                    biome = ring3Biomes[(idx - 1) % ring3Biomes.Length];
                }
                else
                {
                    ringTier = 4;
                    biome = BiomeId.AbyssalScar;
                }

                // Force guarantee all 8 biomes exist at least once across first 8 regions
                if (idx > 0 && idx < 8)
                {
                    biome = (BiomeId)idx;
                    ringTier = BiomeCatalog.Get(biome).RingTier;
                }

                regions.Add(new ProceduralRegionInfo(
                    idx,
                    biome,
                    cx,
                    cy,
                    ringTier,
                    $"{BiomeCatalog.Get(biome).DisplayName} #{idx + 1}"));
                idx++;
            }
        }
        return regions;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static BiomeId ResolveVoronoiBiome(float x, float y, List<ProceduralRegionInfo> regions)
    {
        float bestD2 = float.MaxValue;
        BiomeId best = BiomeId.WindmillHeartlands;
        for (int i = 0; i < regions.Count; i++)
        {
            var r = regions[i];
            float dx = x - r.CenterTileX;
            float dy = y - r.CenterTileY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = r.Biome;
            }
        }
        return best;
    }

    private static byte[] BuildCausewayMask(int width, int height, List<ProceduralRegionInfo> regions, int seed)
    {
        byte[] mask = new byte[width * height];
        if (regions.Count <= 1) return mask;

        // Prim MST connecting all region centers + 1 loop edge per 4 regions for tactical flanking
        var inTree = new bool[regions.Count];
        inTree[0] = true;
        int connected = 1;

        while (connected < regions.Count)
        {
            int bestU = 0, bestV = 0;
            float bestD2 = float.MaxValue;
            for (int u = 0; u < regions.Count; u++)
            {
                if (!inTree[u]) continue;
                for (int v = 0; v < regions.Count; v++)
                {
                    if (inTree[v]) continue;
                    float dx = regions[u].CenterTileX - regions[v].CenterTileX;
                    float dy = regions[u].CenterTileY - regions[v].CenterTileY;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestU = u;
                        bestV = v;
                    }
                }
            }
            CarveCausewaySegment(mask, width, height, regions[bestU].CenterTileX, regions[bestU].CenterTileY,
                regions[bestV].CenterTileX, regions[bestV].CenterTileY, halfWidth: 4, seed + bestU * 31 + bestV);
            inTree[bestV] = true;
            connected++;
        }

        // Extra cross-links
        for (int i = 0; i + 2 < regions.Count; i += 3)
        {
            CarveCausewaySegment(mask, width, height, regions[i].CenterTileX, regions[i].CenterTileY,
                regions[i + 2].CenterTileX, regions[i + 2].CenterTileY, halfWidth: 3, seed + i * 97);
        }

        return mask;
    }

    private static void CarveCausewaySegment(byte[] mask, int w, int h, int x0, int y0, int x1, int y1, int halfWidth, int seed)
    {
        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps <= 0) return;

        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            float bend = MathF.Sin(t * MathF.PI) * ((HashFloat01(x0, y1, seed) - 0.5f) * 28f);
            int cx = (int)MathF.Round(x0 + (x1 - x0) * t + bend);
            int cy = (int)MathF.Round(y0 + (y1 - y0) * t - bend * 0.5f);

            for (int dy = -halfWidth; dy <= halfWidth; dy++)
            {
                int py = cy + dy;
                if ((uint)py >= (uint)h) continue;
                int row = py * w;
                for (int dx = -halfWidth; dx <= halfWidth; dx++)
                {
                    int px = cx + dx;
                    if ((uint)px < (uint)w && dx * dx + dy * dy <= halfWidth * halfWidth + 1)
                        mask[row + px] = 1;
                }
            }
        }
    }

    private static (int SpawnX, int SpawnY, int TeamId)[] ComputeSpawnAnchors(int width, int height, List<ProceduralRegionInfo> regions)
    {
        int count = Math.Min(6, regions.Count);
        var anchors = new (int, int, int)[count];
        for (int i = 0; i < count; i++)
            anchors[i] = (regions[i].CenterTileX, regions[i].CenterTileY, i);
        return anchors;
    }

    private static void PopulateLivingPropsAndSpawns(
        RwTmxMap map,
        List<ProceduralRegionInfo> regions,
        byte[] roadMask,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors,
        int seed)
    {
        int w = map.Width;
        int h = map.Height;

        // Add guaranteed starting units in Region 0 (Team 0) & optional rival command centers
        for (int i = 0; i < spawnAnchors.Length; i++)
        {
            var (sx, sy, teamId) = spawnAnchors[i];
            map.UnitSpawns.Add(new UnitSpawnPoint(sx, sy, "bld_command_citadel", teamId, "Units"));
            if (teamId == 0)
            {
                map.UnitSpawns.Add(new UnitSpawnPoint(sx + 4, sy + 2, "t1_gatherer", 0, "Units"));
                map.UnitSpawns.Add(new UnitSpawnPoint(sx - 4, sy + 2, "t1_spear", 0, "Units"));
                map.UnitSpawns.Add(new UnitSpawnPoint(sx + 4, sy - 3, "t1_scout", 0, "Units"));
            }
        }

        // Deterministic stride sampling for Trees, Rocks, and Aether Deposits across the continent
        // Cap total props safely within BuildingAndPropStore.Capacity (131,072)
        int step = (w * h >= 3500 * 3500) ? 5 : (w * h >= 2000 * 2000 ? 4 : 3);
        int maxProps = 96000;

        for (int y = 4; y < h - 4 && map.ProceduralProps.Count < maxProps; y += step)
        {
            int rowOff = y * w;
            for (int x = 4; x < w - 4 && map.ProceduralProps.Count < maxProps; x += step)
            {
                int jx = x + (int)(HashFloat01(x, y, seed + 701) * (step - 1));
                int jy = y + (int)(HashFloat01(x, y, seed + 709) * (step - 1));
                if ((uint)jx >= (uint)w || (uint)jy >= (uint)h) continue;

                int idx = jy * w + jx;
                if (roadMask[idx] != 0) continue;
                if ((map.PassabilityGrid[idx] & (1 << (int)MovementType.Land)) == 0) continue;

                // Keep spawn clear
                bool nearSpawn = false;
                for (int s = 0; s < spawnAnchors.Length; s++)
                {
                    int dx = jx - spawnAnchors[s].SpawnX;
                    int dy = jy - spawnAnchors[s].SpawnY;
                    if (dx * dx + dy * dy <= 14 * 14) { nearSpawn = true; break; }
                }
                if (nearSpawn) continue;

                BiomeId biome = (BiomeId)map.BiomeGrid[idx];
                ref readonly BiomeSpec spec = ref BiomeCatalog.Get(biome);
                float roll = HashFloat01(jx, jy, seed + 719);

                float aetherCutoff = spec.AetherDensity * step * step;
                float rockCutoff = aetherCutoff + spec.RockDensity * step * step;
                float treeCutoff = rockCutoff + spec.TreeDensity * step * step;

                if (roll < aetherCutoff)
                {
                    map.ProceduralProps.Add(new ProceduralPropSpawn(PropKind.AetherDeposit, biome, jx, jy, 400f));
                    map.ResourcePools.Add((jx, jy));
                    map.TerrainGrid[idx] |= TileTerrainFlags.ResPool;
                }
                else if (roll < rockCutoff)
                {
                    map.ProceduralProps.Add(new ProceduralPropSpawn(PropKind.Rock, biome, jx, jy, 150f));
                    map.TerrainGrid[idx] |= TileTerrainFlags.LargeRock;
                    map.PassabilityGrid[idx] = ComputePassabilityMask(map.TerrainGrid[idx]);
                }
                else if (roll < treeCutoff)
                {
                    PropKind tk = spec.UsesMushrooms ? PropKind.MushroomTree : PropKind.Tree;
                    map.ProceduralProps.Add(new ProceduralPropSpawn(tk, biome, jx, jy, 100f));
                    map.TerrainGrid[idx] |= TileTerrainFlags.Tree;
                    map.PassabilityGrid[idx] = ComputePassabilityMask(map.TerrainGrid[idx]);
                }
            }
        }

        // Guarantee at least 2 Aether Deposits near every Region Center for macro economy
        for (int r = 0; r < regions.Count; r++)
        {
            var reg = regions[r];
            for (int k = 0; k < 2; k++)
            {
                int ax = Math.Clamp(reg.CenterTileX + (k == 0 ? 11 : -11), 6, w - 7);
                int ay = Math.Clamp(reg.CenterTileY + (k == 0 ? -7 : 9), 6, h - 7);
                int aIdx = ay * w + ax;
                if ((map.TerrainGrid[aIdx] & (TileTerrainFlags.Cliff | TileTerrainFlags.Water | TileTerrainFlags.Lava | TileTerrainFlags.LavaCliff)) != 0)
                    continue;
                if ((map.TerrainGrid[aIdx] & TileTerrainFlags.ResPool) == 0)
                {
                    map.ProceduralProps.Add(new ProceduralPropSpawn(PropKind.AetherDeposit, reg.Biome, ax, ay, 500f));
                    map.ResourcePools.Add((ax, ay));
                    map.TerrainGrid[aIdx] |= TileTerrainFlags.ResPool;
                }
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static uint HashCoord(int x, int y, int seed)
    {
        unchecked
        {
            uint h = (uint)seed * 374761393u + (uint)x * 668265263u + (uint)y * 2147483647u;
            h = (h ^ (h >> 13)) * 1274126177u;
            return h ^ (h >> 16);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float HashFloat01(int x, int y, int seed)
        => (HashCoord(x, y, seed) & 0x00FFFFFFu) / 16777215f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static float HashFloatSigned(int x, int y, int seed)
        => HashFloat01(x, y, seed) * 2f - 1f;

    private static float ValueNoise2D(float x, float y, int seed)
    {
        int xi = (int)MathF.Floor(x);
        int yi = (int)MathF.Floor(y);
        float fx = x - xi;
        float fy = y - yi;
        float ux = fx * fx * (3f - 2f * fx);
        float uy = fy * fy * (3f - 2f * fy);

        float v00 = HashFloatSigned(xi, yi, seed);
        float v10 = HashFloatSigned(xi + 1, yi, seed);
        float v01 = HashFloatSigned(xi, yi + 1, seed);
        float v11 = HashFloatSigned(xi + 1, yi + 1, seed);

        float a = v00 + (v10 - v00) * ux;
        float b = v01 + (v11 - v01) * ux;
        return a + (b - a) * uy;
    }

    private static float Fbm2D(float x, float y, int seed, int octaves)
    {
        float sum = 0f;
        float amp = 0.55f;
        float freq = 1f;
        float norm = 0f;
        for (int o = 0; o < octaves; o++)
        {
            sum += ValueNoise2D(x * freq, y * freq, seed + o * 131) * amp;
            norm += amp;
            amp *= 0.5f;
            freq *= 2.02f;
        }
        return norm > 0f ? sum / norm : 0f;
    }
}
