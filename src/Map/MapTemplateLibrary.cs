using System;
using System.Collections.Generic;
using AetherCrown.RealmData;
using AetherCrown.SimCore;

namespace AetherCrown.Map;

/// <summary>
/// Per-tileset ground tile &amp; prop statistical palette derived directly from all 121 world maps.
/// </summary>
public sealed class WorldTilesetPalette
{
    public byte TilesetId { get; init; }
    public TileInfo TileInfo { get; init; } = null!;
    public ushort[] WalkableGroundTiles { get; init; } = Array.Empty<ushort>();
    public ushort[] RoadDetailTiles { get; init; } = Array.Empty<ushort>();
    public ushort[] WaterTiles { get; init; } = Array.Empty<ushort>();
    public ushort[] BlockedCliffTiles { get; init; } = Array.Empty<ushort>();
    public ushort[] WaterfallTiles { get; init; } = Array.Empty<ushort>();
    public ushort[] TreePropIds { get; init; } = Array.Empty<ushort>();
    public ushort[] RockPropIds { get; init; } = Array.Empty<ushort>();
    public ushort[] ResourcePropIds { get; init; } = Array.Empty<ushort>();
    public ushort[] DecorPropIds { get; init; } = Array.Empty<ushort>();
    public ushort[] BuildingPropIds { get; init; } = Array.Empty<ushort>();
    public ushort PureBaseGroundTile { get; init; }
    public ushort PureRoadTile { get; init; }
    public ushort PureWaterTile { get; init; }
    public ushort PureCliffTile { get; init; }
    public bool HasNativeWater { get; init; }
    public ushort[] ShoreAutoTileByMask { get; init; } = new ushort[16];
    public WorldMapData[] FieldTemplates { get; init; } = Array.Empty<WorldMapData>();
    public WorldMapData[] SpecialTemplates { get; init; } = Array.Empty<WorldMapData>();
}

/// <summary>
/// Cached library of real world <c>map_*.json</c> templates and statistical per-tileset palettes.
/// Built once per <see cref="RealmMasterCatalog"/> so repeated continent generation is &lt; 1s.
/// </summary>
public sealed partial class MapTemplateLibrary
{
    public const int MaxTilesets = 17;

    public RealmMasterCatalog Catalog { get; }
    public WorldPropClassification[] PropClassifications { get; }
    public WorldTilesetPalette?[] Palettes { get; } = new WorldTilesetPalette?[MaxTilesets];
    public Dictionary<int, WorldMapData> MapsById { get; } = new(128);
    public List<WorldMapData>[] MapsByTileset { get; } = new List<WorldMapData>[MaxTilesets];

    public int LoadedMapCount => MapsById.Count;

    private MapTemplateLibrary(RealmMasterCatalog catalog)
    {
        Catalog = catalog;
        PropClassifications = WorldPropClassifier.BuildClassificationTable(catalog);
        for (int i = 0; i < MaxTilesets; i++)
            MapsByTileset[i] = new List<WorldMapData>();
        BuildFromCatalog();
    }

    private static readonly object s_cacheLock = new();
    private static RealmMasterCatalog? s_cachedCatalog;
    private static MapTemplateLibrary? s_cachedLibrary;

    public static MapTemplateLibrary GetOrBuild(RealmMasterCatalog catalog)
    {
        lock (s_cacheLock)
        {
            if (ReferenceEquals(s_cachedCatalog, catalog) && s_cachedLibrary != null)
                return s_cachedLibrary;
            var lib = new MapTemplateLibrary(catalog);
            s_cachedCatalog = catalog;
            s_cachedLibrary = lib;
            return lib;
        }
    }

    public static bool IsTilesetWaterTile(int ts, TileInfo ti, int tv)
    {
        if (ts < 9)
            return tv >= ti.WaterMinInclusive && tv < ti.WalkableMaxExclusive;

        int animMaxExcl = ti.AnimWaterMaxExclusive;
        if (ts == 12 && ti.RawBytes != null && ti.RawBytes.Length >= 2 && ti.RawBytes[1] > animMaxExcl)
            animMaxExcl = ti.RawBytes[1];

        return animMaxExcl > ti.AnimWaterMinInclusive &&
               tv >= ti.AnimWaterMinInclusive && tv < animMaxExcl;
    }

    private void BuildFromCatalog()
    {
        var tileFreqs = new Dictionary<int, int>[MaxTilesets];
        var same4Freqs = new Dictionary<int, int>[MaxTilesets];
        var portalFreqs = new Dictionary<int, int>[MaxTilesets];
        var propFreqs = new Dictionary<int, int>[MaxTilesets];
        for (int t = 0; t < MaxTilesets; t++)
        {
            tileFreqs[t] = new Dictionary<int, int>(64);
            same4Freqs[t] = new Dictionary<int, int>(64);
            portalFreqs[t] = new Dictionary<int, int>(32);
            propFreqs[t] = new Dictionary<int, int>(64);
        }

        // Load every map_*.json file from VFS in deterministic ascending ID order (all 121 maps)
        var mapIds = new List<int>(128);
        var seenIds = new HashSet<int>();
        foreach (string vfsPath in Catalog.Bridge.EnumerateWorldFiles("maps", ".json"))
        {
            int slash = vfsPath.LastIndexOf('/');
            string fileName = slash >= 0 ? vfsPath[(slash + 1)..] : vfsPath;
            if (!fileName.StartsWith("map_", StringComparison.OrdinalIgnoreCase) ||
                !fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                continue;
            if (int.TryParse(fileName.AsSpan(4, fileName.Length - 9), out int mid) && seenIds.Add(mid))
                mapIds.Add(mid);
        }
        mapIds.Sort();

        for (int i = 0; i < mapIds.Count; i++)
        {
            int fileMapId = mapIds[i];
            WorldMapData mapData = Catalog.LoadMapData(fileMapId);
            MapsById[fileMapId] = mapData;
            int ts = mapData.TilesetId;
            if ((uint)ts >= MaxTilesets) continue;

            MapsByTileset[ts].Add(mapData);

            Dictionary<int, int> tf = tileFreqs[ts];
            Dictionary<int, int> sf = same4Freqs[ts];
            int[] ground = mapData.GroundTiles;
            int mw = mapData.WidthTiles;
            int mh = mapData.HeightTiles;
            for (int k = 0; k < ground.Length; k++)
            {
                int v = ground[k];
                if (v <= 0) continue;
                tf.TryGetValue(v, out int c);
                tf[v] = c + 1;
            }
            if (mw >= 3 && mh >= 3 && ground.Length >= mw * mh)
            {
                for (int y = 1; y < mh - 1; y++)
                {
                    int row = y * mw;
                    for (int x = 1; x < mw - 1; x++)
                    {
                        int v = ground[row + x];
                        if (v <= 0) continue;
                        if (ground[row - mw + x] == v &&
                            ground[row + mw + x] == v &&
                            ground[row + x - 1] == v &&
                            ground[row + x + 1] == v)
                        {
                            sf.TryGetValue(v, out int sc);
                            sf[v] = sc + 1;
                        }
                    }
                }
                if (mapData.Portals != null)
                {
                    Dictionary<int, int> ptf = portalFreqs[ts];
                    for (int p = 0; p < mapData.Portals.Count; p++)
                    {
                        int px = Math.Clamp(mapData.Portals[p].X / 24, 0, mw - 1);
                        int py = Math.Clamp(mapData.Portals[p].Y / 24, 0, mh - 1);
                        for (int dy = -2; dy <= 2; dy++)
                        {
                            int ny = py + dy;
                            if ((uint)ny >= (uint)mh) continue;
                            for (int dx = -2; dx <= 2; dx++)
                            {
                                int nx = px + dx;
                                if ((uint)nx >= (uint)mw) continue;
                                int pv = ground[ny * mw + nx];
                                if (pv > 0) { ptf.TryGetValue(pv, out int pc); ptf[pv] = pc + 1; }
                            }
                        }
                    }
                }
            }

            Dictionary<int, int> pf = propFreqs[ts];
            IReadOnlyList<MapPropPlacement> props = mapData.Props;
            for (int k = 0; k < props.Count; k++)
            {
                int tid = props[k].TemplateId;
                pf.TryGetValue(tid, out int c);
                pf[tid] = c + 1;
            }
        }

        // Global fallback prop pools across all available table_item.json entries
        var globalTrees = new List<ushort>(32);
        var globalRocks = new List<ushort>(32);
        var globalResources = new List<ushort>(16);
        var globalDecors = new List<ushort>(32);
        var globalBuildings = new List<ushort>(24);

        for (int id = 0; id < PropClassifications.Length; id++)
        {
            MapObjectProp? mp = Catalog.GetProp(id);
            if (mp == null || !mp.ImageAvailable) continue;
            WorldPropClassification cls = PropClassifications[id];
            switch (cls.Category)
            {
                case WorldPropCategory.Tree when cls.IsSingleTileBlock:
                    globalTrees.Add((ushort)id);
                    break;
                case WorldPropCategory.Rock when cls.IsSingleTileBlock:
                    globalRocks.Add((ushort)id);
                    break;
                case WorldPropCategory.ResourceDeposit when cls.IsSingleTileBlock:
                    globalResources.Add((ushort)id);
                    break;
                case WorldPropCategory.VillageBuilding:
                    globalBuildings.Add((ushort)id);
                    break;
                case WorldPropCategory.StaticDecor when (mp.Blocks?.Count ?? 0) == 0:
                    globalDecors.Add((ushort)id);
                    break;
            }
        }

        // Build exact palette per tileset (0..16)
        for (int ts = 0; ts < MaxTilesets; ts++)
        {
            TileInfo? ti = Catalog.GetTileset(ts);
            if (ti == null) continue;

            var wfSet = new HashSet<int>();
            var wfList = new List<ushort>();
            if (ti.Waterfalls != null)
            {
                for (int w = 0; w < ti.Waterfalls.Count; w++)
                {
                    int tv = ti.Waterfalls[w].TileValue;
                    if (wfSet.Add(tv)) wfList.Add((ushort)tv);
                }
            }

            var walkCandidates = new List<(int Tile, int Freq, int Same4)>();
            var waterCandidates = new List<(int Tile, int Freq, int Same4)>();
            var cliffCandidates = new List<(int Tile, int Freq, int Same4)>();
            Dictionary<int, int> sfMap = same4Freqs[ts];

            foreach (var kv in tileFreqs[ts])
            {
                int tv = kv.Key;
                int freq = kv.Value;
                if (wfSet.Contains(tv)) continue;
                sfMap.TryGetValue(tv, out int s4);

                bool isWaterTs = IsTilesetWaterTile(ts, ti, tv);
                if (isWaterTs)
                    waterCandidates.Add((tv, freq, s4));
                else if (tv > 0 && tv < ti.WalkableMaxExclusive)
                    walkCandidates.Add((tv, freq, s4));
                else if (tv >= ti.WalkableMaxExclusive)
                    cliffCandidates.Add((tv, freq, s4));
            }

            // Base ground: prefer pure self-tiling (same4 >= 4) sorted by highest total frequency
            walkCandidates.Sort(static (a, b) =>
            {
                int aPure = a.Same4 >= 4 ? 1 : 0;
                int bPure = b.Same4 >= 4 ? 1 : 0;
                if (aPure != bPure) return bPure.CompareTo(aPure);
                return b.Freq != a.Freq ? b.Freq.CompareTo(a.Freq) : a.Tile.CompareTo(b.Tile);
            });

            ushort pureBaseGround = walkCandidates.Count > 0 ? (ushort)walkCandidates[0].Tile : (ushort)1;

            // Road: pick portal-connected / pure same4 walkable tile distinct from PureBaseGroundTile
            Dictionary<int, int> ptfMap = portalFreqs[ts];
            ushort pureRoad = pureBaseGround;
            int bestRoadScore = -1;
            for (int i = 0; i < walkCandidates.Count; i++)
            {
                var c = walkCandidates[i];
                if (c.Tile == pureBaseGround || c.Same4 < 6) continue;
                ptfMap.TryGetValue(c.Tile, out int pFreq);
                int score = (pFreq > 0 ? 1000 : 0) + c.Same4;
                if (score > bestRoadScore)
                {
                    bestRoadScore = score;
                    pureRoad = (ushort)c.Tile;
                }
            }
            if (pureRoad == pureBaseGround)
            {
                for (int i = 0; i < walkCandidates.Count; i++)
                {
                    if (walkCandidates[i].Tile != pureBaseGround && walkCandidates[i].Same4 >= 4)
                    {
                        pureRoad = (ushort)walkCandidates[i].Tile;
                        break;
                    }
                }
            }

            ushort[] groundTiles = { pureBaseGround };
            ushort[] roadTiles = { pureRoad };

            // Water: pick ONLY pure interior water tiles (largest same4) so shoreline corner tiles NEVER checkerboard water
            waterCandidates.Sort(static (a, b) =>
            {
                int c = b.Same4.CompareTo(a.Same4);
                return c != 0 ? c : b.Freq.CompareTo(a.Freq);
            });

            bool hasNativeWater = false;
            ushort pureWater = 0;
            var waterTilesList = new List<ushort>(4);
            if (waterCandidates.Count > 0 && waterCandidates[0].Same4 >= 12)
            {
                hasNativeWater = true;
                pureWater = (ushort)waterCandidates[0].Tile;
                waterTilesList.Add(pureWater);
                int minPureSame4 = Math.Max(12, waterCandidates[0].Same4 / 3);
                for (int i = 1; i < waterCandidates.Count && waterTilesList.Count < 2; i++)
                {
                    if (waterCandidates[i].Same4 >= minPureSame4)
                        waterTilesList.Add((ushort)waterCandidates[i].Tile);
                }
            }
            else if (ts < 9 && ti.WaterMinInclusive < ti.WalkableMaxExclusive)
            {
                pureWater = (ushort)ti.WaterMinInclusive;
                waterTilesList.Add(pureWater);
            }
            else if (ts >= 9 && ti.AnimWaterMaxExclusive > ti.AnimWaterMinInclusive)
            {
                pureWater = (ushort)ti.AnimWaterMinInclusive;
                waterTilesList.Add(pureWater);
            }

            // Cliffs: prefer self-tiling blocks first, then frequency
            cliffCandidates.Sort(static (a, b) =>
            {
                int aPure = a.Same4 >= 4 ? 1 : 0;
                int bPure = b.Same4 >= 4 ? 1 : 0;
                if (aPure != bPure) return bPure.CompareTo(aPure);
                return b.Freq != a.Freq ? b.Freq.CompareTo(a.Freq) : a.Tile.CompareTo(b.Tile);
            });
            var cliffTiles = new List<ushort>(6);
            for (int i = 0; i < Math.Min(6, cliffCandidates.Count); i++)
                cliffTiles.Add((ushort)cliffCandidates[i].Tile);
            if (cliffTiles.Count == 0)
                cliffTiles.Add((ushort)Math.Max(1, ti.WalkableMaxExclusive));
            ushort pureCliff = (ts == 3 && cliffTiles[0] == 58 && cliffTiles.Count > 1) ? cliffTiles[1] : cliffTiles[0];

            // Extract 4-bit shoreline auto-tile mapping (N=1, E=2, S=4, W=8 where bit=1 -> neighbor is non-water land)
            ushort[] shoreAuto = BuildShoreMaskTable(ts, ti, MapsByTileset[ts], sfMap, wfSet, pureWater, hasNativeWater);

            // Deduplicate identical layout clones & split Special (village/arena/waterfall) vs Field templates
            var (fieldTemplates, specialTemplates) = ClassifyAndDedupeTemplates(MapsByTileset[ts], wfSet);

            var sortedProps = new List<(int Id, int Freq)>(propFreqs[ts].Count);
            foreach (var kv in propFreqs[ts]) sortedProps.Add((kv.Key, kv.Value));
            sortedProps.Sort(static (a, b) => b.Freq != a.Freq ? b.Freq.CompareTo(a.Freq) : a.Id.CompareTo(b.Id));

            var tsTrees = new List<ushort>(12);
            var tsRocks = new List<ushort>(12);
            var tsRes = new List<ushort>(8);
            var tsDecor = new List<ushort>(16);
            var tsBld = new List<ushort>(8);

            for (int i = 0; i < sortedProps.Count; i++)
            {
                int pid = sortedProps[i].Id;
                MapObjectProp? mp = Catalog.GetProp(pid);
                if (mp == null || !mp.ImageAvailable) continue;
                WorldPropClassification cls = PropClassifications[pid];
                switch (cls.Category)
                {
                    case WorldPropCategory.Tree when cls.IsSingleTileBlock:
                        tsTrees.Add((ushort)pid);
                        break;
                    case WorldPropCategory.Rock when cls.IsSingleTileBlock:
                        tsRocks.Add((ushort)pid);
                        break;
                    case WorldPropCategory.ResourceDeposit when cls.IsSingleTileBlock:
                        tsRes.Add((ushort)pid);
                        break;
                    case WorldPropCategory.VillageBuilding:
                        tsBld.Add((ushort)pid);
                        break;
                    case WorldPropCategory.StaticDecor when (mp.Blocks?.Count ?? 0) == 0:
                        tsDecor.Add((ushort)pid);
                        break;
                }
            }

            if (tsTrees.Count == 0) tsTrees.AddRange(globalTrees.GetRange(0, Math.Min(6, globalTrees.Count)));
            if (tsRocks.Count == 0) tsRocks.AddRange(globalRocks.GetRange(0, Math.Min(6, globalRocks.Count)));
            if (tsRes.Count == 0) tsRes.AddRange(globalResources.Count > 0 ? globalResources.GetRange(0, Math.Min(4, globalResources.Count)) : tsRocks);
            if (tsDecor.Count == 0) tsDecor.AddRange(globalDecors.GetRange(0, Math.Min(6, globalDecors.Count)));
            if (tsBld.Count == 0) tsBld.AddRange(globalBuildings.GetRange(0, Math.Min(4, globalBuildings.Count)));

            Palettes[ts] = new WorldTilesetPalette
            {
                TilesetId = (byte)ts,
                TileInfo = ti,
                WalkableGroundTiles = groundTiles,
                RoadDetailTiles = roadTiles,
                WaterTiles = waterTilesList.ToArray(),
                BlockedCliffTiles = cliffTiles.ToArray(),
                WaterfallTiles = wfList.ToArray(),
                TreePropIds = tsTrees.ToArray(),
                RockPropIds = tsRocks.ToArray(),
                ResourcePropIds = tsRes.ToArray(),
                DecorPropIds = tsDecor.ToArray(),
                BuildingPropIds = tsBld.ToArray(),
                PureBaseGroundTile = pureBaseGround,
                PureRoadTile = pureRoad,
                PureWaterTile = pureWater,
                PureCliffTile = pureCliff,
                HasNativeWater = hasNativeWater,
                ShoreAutoTileByMask = shoreAuto,
                FieldTemplates = fieldTemplates,
                SpecialTemplates = specialTemplates
            };
        }
    }
}
