using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AetherCrown.RealmData;
using AetherCrown.SimCore;

namespace AetherCrown.Map;

public static partial class ContinentWorldGenerator
{
    private static List<(WorldMapData Template, BiomeId Biome, int CenterX, int CenterY)> ComposeStitchedContinentWorld(
        RwTmxMap map,
        MapTemplateLibrary lib,
        List<WorldZoneMetadata> zones,
        byte[] roadMask,
        byte[] stampProtect,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors,
        int matchSeed)
    {
        int w = map.Width;
        int h = map.Height;
        int len = w * h;

        // 1. Build clean low-frequency ocean belt along South/East edges + 1-pass shore smoothing
        byte[] oceanMask = BuildSmoothOceanMask(w, h, matchSeed);

        // 2. Partition land into compact atomic map slots matching median template map size (38x30 on 2048)
        int slotW = w >= 1536 ? 38 : (w >= 512 ? 34 : 30);
        int slotH = h >= 1536 ? 30 : (h >= 512 ? 28 : 26);
        int cols = Math.Max(1, (w + slotW - 1) / slotW);
        int rows = Math.Max(1, (h + slotH - 1) / slotH);
        int totalSlots = cols * rows;

        int[] slotZoneIdx = new int[totalSlots];
        bool[] slotIsHero = new bool[totalSlots];
        AssignProvinceSlots(w, h, cols, rows, slotW, slotH, zones, slotZoneIdx, slotIsHero, matchSeed);

        // 3. Assign real map_*.json templates per slot (Hero capitals -> portal neighbors -> diverse peers)
        WorldMapData?[] slotTpl = AssignRealMapsToSlots(
            cols, rows, zones, slotZoneIdx, slotIsHero, lib, matchSeed);

        // 4. Fill clean uniform province base ground, ocean, and coastal buffer with organic sinuous province seams
        WorldTilesetPalette fallbackPal = lib.Palettes[0]!;
        Parallel.For(0, h, y =>
        {
            int sr = Math.Min(rows - 1, y / slotH);
            int rowOff = y * w;
            bool borderY = y <= 1 || y >= h - 2;

            for (int x = 0; x < w; x++)
            {
                int idx = rowOff + x;
                int sc = Math.Min(cols - 1, x / slotW);
                int baseSlot = sr * cols + sc;
                int zIdx = slotZoneIdx[baseSlot];

                // Sinuous province boundary warp (+/- 6 tiles) along slot edges separating distinct tileset families
                if (!slotIsHero[baseSlot] && sc > 0 && sc < cols - 1 && sr > 0 && sr < rows - 1)
                {
                    int wx = Math.Clamp(x + (int)MathF.Round(Fbm2D(x * 0.045f, y * 0.045f, matchSeed + 313, 2) * 7f), 0, w - 1);
                    int wy = Math.Clamp(y + (int)MathF.Round(Fbm2D(x * 0.045f, y * 0.045f, matchSeed + 419, 2) * 7f), 0, h - 1);
                    int wSlot = Math.Min(rows - 1, wy / slotH) * cols + Math.Min(cols - 1, wx / slotW);
                    if (!slotIsHero[wSlot]) zIdx = slotZoneIdx[wSlot];
                }

                WorldZoneMetadata z = zones[zIdx];
                byte tsId = z.TilesetId;
                BiomeId biome = z.CompatBiome;
                WorldTilesetPalette pal = lib.Palettes[tsId] ?? fallbackPal;

                map.BiomeGrid[idx] = (byte)biome;
                map.ZoneTilesetIdGrid[idx] = tsId;

                if (borderY || x <= 1 || x >= w - 2)
                {
                    map.WorldGroundTileGrid[idx] = pal.PureCliffTile;
                    ApplyWorldTileSemantics(
                        map, idx, tsId, pal.PureCliffTile, pal.TileInfo, biome,
                        isRoad: false, isBridge: false, forceCliff: true);
                    continue;
                }

                if (oceanMask[idx] != 0)
                {
                    map.ZoneTilesetIdGrid[idx] = 0;
                    map.WorldGroundTileGrid[idx] = fallbackPal.PureWaterTile;
                    ApplyWorldTileSemantics(
                        map, idx, 0, fallbackPal.PureWaterTile, fallbackPal.TileInfo, biome,
                        isRoad: false, isBridge: false, isCoastalSea: true, isShallowCoast: false,
                        forceWater: true, navigableWater: true);
                    continue;
                }

                // Coastal rim (3 tiles inland of ocean): match TS 0 Meadow Shore for dry/snow/lava tilesets
                if (!pal.HasNativeWater && IsNearMask(oceanMask, w, h, x, y, 3))
                {
                    map.ZoneTilesetIdGrid[idx] = 0;
                    map.WorldGroundTileGrid[idx] = fallbackPal.PureBaseGroundTile;
                    ApplyWorldTileSemantics(
                        map, idx, 0, fallbackPal.PureBaseGroundTile, fallbackPal.TileInfo, biome,
                        isRoad: false, isBridge: false);
                    continue;
                }

                map.WorldGroundTileGrid[idx] = pal.PureBaseGroundTile;
                ApplyWorldTileSemantics(
                    map, idx, tsId, pal.PureBaseGroundTile, pal.TileInfo, biome,
                    isRoad: false, isBridge: false);
            }
        });

        // 5. Stitch every real template map onto its assigned slot (uncropped capitals + seam-welded field rooms on >=384 maps)
        var stamps = new List<(WorldMapData Template, BiomeId Biome, int CenterX, int CenterY)>(totalSlots);
        if (w >= 384 && h >= 384)
        {
            StampAllSlotTemplates(
                map, lib, zones, cols, rows, slotW, slotH,
                slotZoneIdx, slotIsHero, slotTpl, roadMask, oceanMask, stampProtect, spawnAnchors, stamps);

            // 6. Add natural open boulder/ridge clusters along non-Heartlands province seams without sealing pockets
            CarveProvinceBoundaryRidges(map, lib, oceanMask, roadMask, stampProtect, spawnAnchors, matchSeed);
        }

        // 7. Re-apply MST highways onto gaps, cliffs & bridges while preserving intact real town interiors
        ApplyRoadMaskToTerrain(map, lib, roadMask, oceanMask, stampProtect);

        // 8. Smooth 4-bit Shoreline Auto-Tile Pass across oceans, bays, and interior lakes
        ApplyFourBitShoreAutoTiling(map, lib);

        return stamps;
    }

    private static byte[] BuildSmoothOceanMask(int w, int h, int seed)
    {
        var ocean = new byte[w * h];
        int coastBand = Math.Clamp(Math.Min(w, h) / 9, 16, 40);

        Parallel.For(2, h - 2, y =>
        {
            float ny = (float)y / h;
            float waveX = MathF.Sin(ny * MathF.Tau * 2.1f) * (coastBand * 0.14f)
                        + Fbm2D(0.5f, ny * 3.8f, seed + 707, 2) * (coastBand * 0.20f);
            int rightCoast = Math.Clamp(w - coastBand + (int)MathF.Round(waveX), w / 2, w - 6);
            int rowOff = y * w;

            for (int x = 2; x < w - 2; x++)
            {
                float nx = (float)x / w;
                float waveY = MathF.Cos(nx * MathF.Tau * 2.1f) * (coastBand * 0.14f)
                            + Fbm2D(nx * 3.8f, 0.5f, seed + 719, 2) * (coastBand * 0.20f);
                int bottomCoast = Math.Clamp(h - coastBand + (int)MathF.Round(waveY), h / 2, h - 6);

                if (x >= rightCoast || y >= bottomCoast)
                    ocean[rowOff + x] = 1;
            }
        });

        // Clean 1-tile isolated noise jags along coast
        var cleaned = new byte[ocean.Length];
        Array.Copy(ocean, cleaned, ocean.Length);
        Parallel.For(3, h - 3, y =>
        {
            int row = y * w;
            for (int x = 3; x < w - 3; x++)
            {
                int idx = row + x;
                int seaNeighbors = ocean[idx - w] + ocean[idx + w] + ocean[idx - 1] + ocean[idx + 1];
                if (ocean[idx] == 0 && seaNeighbors >= 3) cleaned[idx] = 1;
                else if (ocean[idx] == 1 && seaNeighbors <= 1) cleaned[idx] = 0;
            }
        });
        return cleaned;
    }

    private static void AssignProvinceSlots(
        int w, int h, int cols, int rows, int slotW, int slotH,
        List<WorldZoneMetadata> zones, int[] slotZoneIdx, bool[] slotIsHero, int seed)
    {
        float warpScale = Math.Max(slotW, slotH) * 0.72f;
        for (int sr = 0; sr < rows; sr++)
        {
            int cy = Math.Min(h - 1, sr * slotH + (slotH >> 1));
            for (int sc = 0; sc < cols; sc++)
            {
                int cx = Math.Min(w - 1, sc * slotW + (slotW >> 1));
                float wx = Fbm2D(sc * 0.16f, sr * 0.16f, seed + 101, 2) * warpScale;
                float wy = Fbm2D(sc * 0.16f, sr * 0.16f, seed + 202, 2) * warpScale;
                slotZoneIdx[sr * cols + sc] = ResolveNearestZoneIndex(cx + wx, cy + wy, zones);
            }
        }

        // Lock each Zone Center to a unique non-overlapping Hero Slot
        var locked = new bool[cols * rows];
        for (int i = 0; i < zones.Count; i++)
        {
            WorldZoneMetadata z = zones[i];
            int sc = Math.Clamp(z.CenterTileX / slotW, 0, cols - 1);
            int sr = Math.Clamp(z.CenterTileY / slotH, 0, rows - 1);
            int idx = sr * cols + sc;
            if (locked[idx])
            {
                for (int r = 1; r <= 3 && locked[idx]; r++)
                {
                    for (int dy = -r; dy <= r && locked[idx]; dy++)
                    {
                        for (int dx = -r; dx <= r && locked[idx]; dx++)
                        {
                            int nsc = sc + dx, nsr = sr + dy;
                            if ((uint)nsc < (uint)cols && (uint)nsr < (uint)rows && !locked[nsr * cols + nsc])
                            {
                                sc = nsc; sr = nsr; idx = nsr * cols + nsc;
                            }
                        }
                    }
                }
            }
            slotZoneIdx[idx] = i;
            slotIsHero[idx] = true;
            locked[idx] = true;
        }

        // 1-pass cellular majority smoothing so province silhouettes never isolate single 1-slot freckles
        var smoothed = (int[])slotZoneIdx.Clone();
        for (int sr = 1; sr < rows - 1; sr++)
        {
            for (int sc = 1; sc < cols - 1; sc++)
            {
                int idx = sr * cols + sc;
                if (locked[idx]) continue;

                int n = slotZoneIdx[(sr - 1) * cols + sc];
                int s = slotZoneIdx[(sr + 1) * cols + sc];
                int e = slotZoneIdx[sr * cols + sc + 1];
                int we = slotZoneIdx[sr * cols + sc - 1];
                int cur = slotZoneIdx[idx];

                int curCount = (n == cur ? 1 : 0) + (s == cur ? 1 : 0) + (e == cur ? 1 : 0) + (we == cur ? 1 : 0);
                if (curCount >= 1) continue;

                if (n == s || n == e || n == we) smoothed[idx] = n;
                else if (s == e || s == we) smoothed[idx] = s;
                else if (e == we) smoothed[idx] = e;
            }
        }
        Array.Copy(smoothed, slotZoneIdx, slotZoneIdx.Length);
    }

    private static WorldMapData?[] AssignRealMapsToSlots(
        int cols, int rows,
        List<WorldZoneMetadata> zones,
        int[] slotZoneIdx,
        bool[] slotIsHero,
        MapTemplateLibrary lib,
        int seed)
    {
        int total = cols * rows;
        var slotTpl = new WorldMapData?[total];

        // Pass 1: Stamp exact Hero / Capital template onto each Zone Center slot
        for (int i = 0; i < total; i++)
        {
            if (!slotIsHero[i]) continue;
            WorldZoneMetadata z = zones[slotZoneIdx[i]];
            lib.MapsById.TryGetValue(z.SourceTemplateMapId, out slotTpl[i]);
        }

        // Pass 2: Match real portal-connected neighbor maps adjacent to Heroes within same tileset
        for (int sr = 0; sr < rows; sr++)
        {
            for (int sc = 0; sc < cols; sc++)
            {
                int i = sr * cols + sc;
                WorldMapData? hero = slotTpl[i];
                if (!slotIsHero[i] || hero == null || hero.Portals == null) continue;

                byte tsId = zones[slotZoneIdx[i]].TilesetId;
                for (int p = 0; p < hero.Portals.Count; p++)
                {
                    MapPortal pt = hero.Portals[p];
                    if (!lib.MapsById.TryGetValue(pt.TargetMapId, out WorldMapData? target)) continue;
                    if (target.TilesetId != tsId) continue;

                    float dx = (float)pt.X / Math.Max(1, hero.WidthTiles * 24) - 0.5f;
                    float dy = (float)pt.Y / Math.Max(1, hero.HeightTiles * 24) - 0.5f;
                    int dc = MathF.Abs(dx) >= MathF.Abs(dy) ? (dx >= 0 ? 1 : -1) : 0;
                    int dr = MathF.Abs(dy) > MathF.Abs(dx) ? (dy >= 0 ? 1 : -1) : 0;
                    int nsc = sc + dc, nsr = sr + dr;
                    if ((uint)nsc >= (uint)cols || (uint)nsr >= (uint)rows) continue;

                    int ni = nsr * cols + nsc;
                    if (slotTpl[ni] == null && zones[slotZoneIdx[ni]].TilesetId == tsId)
                        slotTpl[ni] = target;
                }
            }
        }

        // Pass 3: Fill remaining slots from curated FieldTemplates while avoiding identical orthogonal twins
        for (int sr = 0; sr < rows; sr++)
        {
            for (int sc = 0; sc < cols; sc++)
            {
                int i = sr * cols + sc;
                if (slotTpl[i] != null) continue;

                WorldZoneMetadata z = zones[slotZoneIdx[i]];
                WorldTilesetPalette? pal = lib.Palettes[z.TilesetId];
                WorldMapData[] pool = pal != null && pal.FieldTemplates.Length > 0
                    ? pal.FieldTemplates
                    : lib.MapsByTileset[z.TilesetId].ToArray();
                if (pool.Length == 0) continue;

                WorldMapData? westTpl = sc > 0 ? slotTpl[i - 1] : null;
                WorldMapData? northTpl = sr > 0 ? slotTpl[i - cols] : null;

                uint hVal = HashCoord(sc * 131 + z.TilesetId, sr * 197 + z.ZoneId, seed + 613);
                int start = (int)(hVal % (uint)pool.Length);
                WorldMapData picked = pool[start];
                if (pool.Length >= 3)
                {
                    for (int k = 0; k < pool.Length; k++)
                    {
                        WorldMapData cand = pool[(start + k) % pool.Length];
                        if (!ReferenceEquals(cand, westTpl) && !ReferenceEquals(cand, northTpl))
                        {
                            picked = cand;
                            break;
                        }
                    }
                }
                else if (pool.Length == 2 && (ReferenceEquals(picked, westTpl) || ReferenceEquals(picked, northTpl)))
                {
                    WorldMapData alt = pool[(start + 1) % 2];
                    if (!ReferenceEquals(alt, westTpl) || !ReferenceEquals(alt, northTpl)) picked = alt;
                }

                slotTpl[i] = picked;
            }
        }

        return slotTpl;
    }

    private static void StampAllSlotTemplates(
        RwTmxMap map,
        MapTemplateLibrary lib,
        List<WorldZoneMetadata> zones,
        int cols, int rows, int slotW, int slotH,
        int[] slotZoneIdx, bool[] slotIsHero, WorldMapData?[] slotTpl,
        byte[] roadMask, byte[] oceanMask, byte[] stampProtect,
        (int SpawnX, int SpawnY, int TeamId)[] spawnAnchors,
        List<(WorldMapData Template, BiomeId Biome, int CenterX, int CenterY)> stamps)
    {
        int w = map.Width;
        int h = map.Height;

        int minX, maxX, minY, maxY;
        // Pass A: non-Hero field maps first (skipped on tiny <256 test maps so spawn yards stay clean), Pass B: Hero capitals on top
        for (int pass = 0; pass < 2; pass++)
        {
            bool wantHero = pass == 1;
            for (int sr = 0; sr < rows; sr++)
            {
                for (int sc = 0; sc < cols; sc++)
                {
                    int slotIdx = sr * cols + sc;
                    if (slotIsHero[slotIdx] != wantHero) continue;
                    if (!wantHero && (w < 256 || h < 256)) continue;
                    WorldMapData? tpl = slotTpl[slotIdx];
                    if (tpl == null) continue;

                    WorldZoneMetadata z = zones[slotZoneIdx[slotIdx]];
                    bool isHero = slotIsHero[slotIdx];
                    byte tsId = z.TilesetId;
                    WorldTilesetPalette pal = lib.Palettes[tsId] ?? lib.Palettes[0]!;
                    TileInfo ti = pal.TileInfo;

                    int slotCenterX = Math.Min(w - 6, sc * slotW + (slotW >> 1));
                    int slotCenterY = Math.Min(h - 6, sr * slotH + (slotH >> 1));
                    if (oceanMask[slotCenterY * w + slotCenterX] != 0) continue;

                    int cx = isHero ? z.CenterTileX : slotCenterX;
                    int cy = isHero ? z.CenterTileY : slotCenterY;

                    int srcW = tpl.WidthTiles;
                    int srcH = tpl.HeightTiles;
                    int ox = cx - (srcW >> 1);
                    int oy = cy - (srcH >> 1);

                    // Clamp non-hero maps cleanly inside their slot cell; Hero capitals render uncropped
                    minX = isHero ? 2 : Math.Max(2, sc * slotW + 1);
                    maxX = isHero ? w - 3 : Math.Min(w - 3, (sc + 1) * slotW - 2);
                    minY = isHero ? 2 : Math.Max(2, sr * slotH + 1);
                    maxY = isHero ? h - 3 : Math.Min(h - 3, (sr + 1) * slotH - 2);

                    if (isHero)
                        stamps.Insert(0, (tpl, z.CompatBiome, cx, cy));
                    else if ((w >= 1024 && h >= 1024) || ((sc + sr) & 1) == 0)
                        stamps.Add((tpl, z.CompatBiome, cx, cy));

                    for (int sy = 0; sy < srcH; sy++)
                    {
                        int gy = oy + sy;
                        if (gy < minY || gy > maxY) continue;
                        int srcRow = sy * srcW;
                        int dstRow = gy * w;

                        for (int sx = 0; sx < srcW; sx++)
                        {
                            int gx = ox + sx;
                            if (gx < minX || gx > maxX) continue;
                            int dstIdx = dstRow + gx;
                            if (oceanMask[dstIdx] != 0) continue;
                            if (!isHero && map.ZoneTilesetIdGrid[dstIdx] != tsId) continue;
                            if (!pal.HasNativeWater && IsNearMask(oceanMask, w, h, gx, gy, 3)) continue;

                            int tv = tpl.GroundTiles[srcRow + sx];
                            if (tv <= 0) continue;

                            bool onOuterRim = sx <= 1 || sy <= 1 || sx >= srcW - 2 || sy >= srcH - 2;
                            bool isWaterfall = IsWaterfallTile(ti, tv);
                            bool isWater = !isWaterfall && MapTemplateLibrary.IsTilesetWaterTile(tsId, ti, tv);

                            if (onOuterRim && !isWaterfall && !isWater && tv >= ti.WalkableMaxExclusive)
                                tv = pal.PureBaseGroundTile;

                            if (!isWaterfall && MapTemplateStamper.IsInsideSpawnClearance(gx, gy, spawnAnchors, 14) && tv >= ti.WalkableMaxExclusive)
                                tv = pal.PureBaseGroundTile;

                            map.ZoneTilesetIdGrid[dstIdx] = tsId;
                            map.WorldGroundTileGrid[dstIdx] = (ushort)tv;
                            map.BiomeGrid[dstIdx] = (byte)z.CompatBiome;
                            stampProtect[dstIdx] = 1;

                            ApplyWorldTileSemantics(
                                map, dstIdx, tsId, (ushort)tv, ti, z.CompatBiome,
                                isRoad: false, isBridge: false, navigableWater: false);
                        }
                    }
                }
            }
        }
    }
}
