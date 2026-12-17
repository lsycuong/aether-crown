using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using AetherCrown.Map;

namespace AetherCrown.Tests;

internal static class Phase1Tests
{
    public static int Run()
    {
        string root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        string assetsRoot = Path.Combine(root, "game_data", "assets");
        string mapsDir = Path.Combine(assetsRoot, "maps");

        if (!Directory.Exists(mapsDir))
        {
            Console.Error.WriteLine($"[FAIL] Missing synced maps dir: {mapsDir}");
            return 1;
        }

        string[] tmxFiles = Directory.Exists(mapsDir)
            ? Directory.GetFiles(mapsDir, "*.tmx", SearchOption.AllDirectories)
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .ToArray()
            : Array.Empty<string>();

        Console.WriteLine($"[INFO] Found {tmxFiles.Length} .tmx maps in {mapsDir}");
        if (tmxFiles.Length == 0)
        {
            if (VerifyAll8TileFlipCombinations() != 0)
                return 1;
            if (VerifySetLayerExclusionAndExtendedTileProperties(assetsRoot) != 0)
                return 1;
            return 0;
        }

        var loader = new RwTmxLoader(assetsRoot);
        var sw = Stopwatch.StartNew();

        int failed = 0;
        int totalMissingImages = 0;
        var allMissing = new List<string>();
        RwTmxMap? crucible = null;

        foreach (string file in tmxFiles)
        {
            try
            {
                RwTmxMap map = loader.Load(file);
                if (map.Width <= 0 || map.Height <= 0 || map.PassabilityGrid.Length != map.Width * map.Height)
                {
                    Console.Error.WriteLine($"[FAIL] Invalid grid in {file}");
                    failed++;
                    continue;
                }

                if (map.MissingImages.Count > 0)
                {
                    totalMissingImages += map.MissingImages.Count;
                    foreach (string m in map.MissingImages)
                        allMissing.Add($"{Path.GetFileName(file)} -> {m}");
                }

                if (Path.GetFileName(file).Equals("[z;p20]Emerald Bastion 10x (20p).tmx", StringComparison.OrdinalIgnoreCase))
                {
                    crucible = map;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FAIL] Exception parsing {file}: {ex.Message}");
                failed++;
            }
        }

        sw.Stop();
        Console.WriteLine($"[PASS] Parsed {tmxFiles.Length - failed}/{tmxFiles.Length} maps in {sw.ElapsedMilliseconds}ms. Missing images: {totalMissingImages}");

        if (allMissing.Count > 0)
        {
            foreach (string msg in allMissing.Take(20))
                Console.Error.WriteLine($"[MISSING_IMG] {msg}");
        }

        if (crucible == null)
        {
            Console.Error.WriteLine("[FAIL] Crucible 20p map not found");
            return 1;
        }

        // Verify Crucible 20p deep invariants
        var teams = crucible.UnitSpawns.Where(s => s.TeamId >= 0).Select(s => s.TeamId).Distinct().OrderBy(t => t).ToArray();
        int landPassable = 0, waterPassable = 0, airPassable = 0, hoverPassable = 0, overCliffPassable = 0;
        for (int i = 0; i < crucible.Width * crucible.Height; i++)
        {
            byte m = crucible.PassabilityGrid[i];
            if ((m & (1 << (int)MovementType.Land)) != 0) landPassable++;
            if ((m & (1 << (int)MovementType.Water)) != 0) waterPassable++;
            if ((m & (1 << (int)MovementType.Air)) != 0) airPassable++;
            if ((m & (int)(1 << (int)MovementType.Hover)) != 0) hoverPassable++;
            if ((m & (int)(1 << (int)MovementType.OverCliff)) != 0) overCliffPassable++;
        }

        Console.WriteLine(
            $"[CRUCIBLE] {crucible.Width}x{crucible.Height} tile={crucible.TileWidth}x{crucible.TileHeight} " +
            $"layers={crucible.Layers.Count} tilesets={crucible.Tilesets.Count} resPools={crucible.ResourcePools.Count} " +
            $"spawns={crucible.UnitSpawns.Count} distinctTeams={teams.Length} objs={crucible.Objects.Count}");
        Console.WriteLine(
            $"[CRUCIBLE_PASSABILITY] Land={landPassable} Water={waterPassable} Hover={hoverPassable} OverCliff={overCliffPassable} Air={airPassable}");

        if (crucible.Width != 700 || crucible.Height != 700 || crucible.ResourcePools.Count == 0)
        {
            Console.Error.WriteLine("[FAIL] Emerald Bastion invariants did not match 700x700 expectation");
            return 1;
        }

        if (VerifyAll8TileFlipCombinations() != 0)
            return 1;

        if (VerifySetLayerExclusionAndExtendedTileProperties(assetsRoot) != 0)
            return 1;

        return (failed == 0 && totalMissingImages == 0) ? 0 : 1;
    }

    private static int VerifyAll8TileFlipCombinations()
    {
        // Asymmetric 4x4 source tile: distinct corners & top-edge asymmetric pixel (1,0)
        // Layout (x, y):
        //   TL(0,0)=R(1), (1,0)=C(5), (3,0)=G(2)
        //   BL(0,3)=B(3), BR(3,3)=Y(4)
        const int W = 4;
        const int H = 4;
        byte[] src = new byte[W * H * 4];
        void SetSrc(int x, int y, byte tag)
        {
            int p = (y * W + x) * 4;
            src[p] = tag;
            src[p + 1] = tag;
            src[p + 2] = tag;
            src[p + 3] = 255;
        }
        byte GetPx(byte[] buf, int stride, int x, int y) => buf[(y * stride + x) * 4];

        SetSrc(0, 0, 1); // TL
        SetSrc(1, 0, 5); // asymmetry helper near TL along top edge
        SetSrc(3, 0, 2); // TR
        SetSrc(0, 3, 3); // BL
        SetSrc(3, 3, 4); // BR

        // Forward Tiled transform for point (sx, sy):
        //   1) if flipD: (sx, sy) -> (sy, sx)
        //   2) if flipH: x -> W - 1 - x
        //   3) if flipV: y -> H - 1 - y
        // Expected mapping of our 5 tagged source pixels under all 8 (flipH, flipV, flipD) combinations:
        for (int mask = 0; mask < 8; mask++)
        {
            bool flipH = (mask & 4) != 0;
            bool flipV = (mask & 2) != 0;
            bool flipD = (mask & 1) != 0;

            byte[] dst = new byte[W * H * 4];
            RwTileBlitter.BlitTileRgba(src, W, H, 0, 0, W, H, dst, W, 0, 0, flipH, flipV, flipD);

            (int, int, byte)[] expectedPoints =
            {
                (0, 0, 1),
                (1, 0, 5),
                (3, 0, 2),
                (0, 3, 3),
                (3, 3, 4)
            };

            foreach (var (sx, sy, tag) in expectedPoints)
            {
                int fx = flipD ? sy : sx;
                int fy = flipD ? sx : sy;
                if (flipH) fx = W - 1 - fx;
                if (flipV) fy = H - 1 - fy;

                byte actual = GetPx(dst, W, fx, fy);
                if (actual != tag)
                {
                    Console.Error.WriteLine($"[FAIL] Flip combo mask={mask} (H={flipH},V={flipV},D={flipD}): expected tag {tag} at ({fx},{fy}), got {actual}");
                    return 1;
                }
            }
        }

        // Verify explicit Tiled rotation angles (90 CW = D|H, 180 = H|V, 270 CW = D|V)
        byte[] rot90 = new byte[W * H * 4];
        RwTileBlitter.BlitTileRgba(src, W, H, 0, 0, W, H, rot90, W, 0, 0, flipH: true, flipV: false, flipD: true);
        if (GetPx(rot90, W, 3, 0) != 1 || GetPx(rot90, W, 3, 1) != 5 || GetPx(rot90, W, 3, 3) != 2 || GetPx(rot90, W, 0, 3) != 4 || GetPx(rot90, W, 0, 0) != 3)
        {
            Console.Error.WriteLine("[FAIL] Tiled 90 deg CW (flipD|flipH) rotation mismatch");
            return 1;
        }

        byte[] rot180 = new byte[W * H * 4];
        RwTileBlitter.BlitTileRgba(src, W, H, 0, 0, W, H, rot180, W, 0, 0, flipH: true, flipV: true, flipD: false);
        if (GetPx(rot180, W, 3, 3) != 1 || GetPx(rot180, W, 2, 3) != 5 || GetPx(rot180, W, 0, 3) != 2 || GetPx(rot180, W, 3, 0) != 3 || GetPx(rot180, W, 0, 0) != 4)
        {
            Console.Error.WriteLine("[FAIL] Tiled 180 deg (flipH|flipV) rotation mismatch");
            return 1;
        }

        byte[] rot270 = new byte[W * H * 4];
        RwTileBlitter.BlitTileRgba(src, W, H, 0, 0, W, H, rot270, W, 0, 0, flipH: false, flipV: true, flipD: true);
        if (GetPx(rot270, W, 0, 3) != 1 || GetPx(rot270, W, 0, 2) != 5 || GetPx(rot270, W, 0, 0) != 2 || GetPx(rot270, W, 3, 0) != 4 || GetPx(rot270, W, 3, 3) != 3)
        {
            Console.Error.WriteLine("[FAIL] Tiled 270 deg CW (flipD|flipV) rotation mismatch");
            return 1;
        }

        // Non-square 4x2 rotated 90 CW -> 2x4 destination
        byte[] nonSqSrc = new byte[4 * 2 * 4];
        int nsp = (0 * 4 + 1) * 4;
        nonSqSrc[nsp] = 9; // (1, 0)
        nonSqSrc[nsp + 1] = 9;
        nonSqSrc[nsp + 2] = 9;
        nonSqSrc[nsp + 3] = 255;
        byte[] nonSqDst = new byte[2 * 4 * 4];
        RwTileBlitter.BlitTileRgba(nonSqSrc, 4, 2, 0, 0, 4, 2, nonSqDst, 2, 0, 0, flipH: true, flipV: false, flipD: true);
        if (GetPx(nonSqDst, 2, 1, 1) != 9)
        {
            Console.Error.WriteLine("[FAIL] Non-square 4x2 90 deg CW flipD|flipH failed");
            return 1;
        }

        Console.WriteLine("[PASS] All 8 Tiled (flipH, flipV, flipD) flip/rotation combinations + non-square transform verified");
        return 0;
    }

    private static int VerifySetLayerExclusionAndExtendedTileProperties(string assetsRoot)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), $"rw_phase1_test_{Guid.NewGuid():N}");
        string tempAssets = Path.Combine(tempRoot, "game_data", "assets");
        string tempMaps = Path.Combine(tempAssets, "maps");
        Directory.CreateDirectory(tempMaps);
        try
        {
            // Minimal valid 1x1 PNG bytes not required for Loader unless image exists, use existing relative bitmap reference or omit file
            File.WriteAllText(Path.Combine(tempMaps, "anim_test.tsx"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <tileset name="AnimTest" tilewidth="20" tileheight="20" tilecount="8" columns="4">
                 <image source="" width="80" height="40"/>
                 <tile id="0">
                  <properties><property name="water" value=""/></properties>
                  <animation>
                   <frame tileid="0" duration="150"/>
                   <frame tileid="1" duration="250"/>
                  </animation>
                 </tile>
                 <tile id="2"><properties><property name="water-bridge" value=""/></properties></tile>
                 <tile id="3"><properties><property name="large-rock" value=""/></properties></tile>
                 <tile id="4"><properties><property name="block-buildings" value=""/></properties></tile>
                 <tile id="5"><properties><property name="small-rock" value=""/></properties></tile>
                </tileset>
                """);

            File.WriteAllText(Path.Combine(tempMaps, "test.tmx"), """
                <?xml version="1.0" encoding="UTF-8"?>
                <map version="1.0" orientation="orthogonal" width="4" height="1" tilewidth="20" tileheight="20">
                 <tileset firstgid="1" source="anim_test.tsx"/>
                 <layer name="Ground" width="4" height="1" opacity="0.5">
                  <data encoding="csv">1,4,5,6</data>
                 </layer>
                 <layer name="Items" width="4" height="1">
                  <data encoding="csv">3,0,0,0</data>
                 </layer>
                 <layer name="set" width="4" height="1" opacity="0.6">
                  <data encoding="csv">0,1,1,1</data>
                 </layer>
                </map>
                """);

            var tempLoader = new RwTmxLoader(tempAssets);
            RwTmxMap map = tempLoader.Load("assets/maps/test.tmx");

            RwTileset ts = map.Tilesets[0];
            if (!ts.TryGetAnimation(0, out AnimatedTileInfo? anim) || anim == null ||
                anim.Frames.Length != 2 || anim.TotalDurationMs != 400 ||
                ts.ResolveAnimatedLocalId(0, 50) != 0 ||
                ts.ResolveAnimatedLocalId(0, 200) != 1 ||
                ts.ResolveAnimatedLocalId(0, 450) != 0)
            {
                Console.Error.WriteLine("[FAIL] TSX <animation> frame resolution mismatch");
                return 1;
            }

            // Tile (0,0) has water + water-bridge => Land must be passable
            if (!map.IsPassable(0, 0, MovementType.Land))
            {
                Console.Error.WriteLine("[FAIL] water-bridge over water must be Land-passable");
                return 1;
            }
            // Tile (1,0) has large-rock => Land blocked, Hover passable, and `set` layer water did NOT pollute it
            if (map.IsPassable(1, 0, MovementType.Land) || !map.IsPassable(1, 0, MovementType.Hover) ||
                (map.GetTerrainFlags(1, 0) & TileTerrainFlags.Water) != 0)
            {
                Console.Error.WriteLine("[FAIL] large-rock passability or set-layer isolation failed");
                return 1;
            }
            // Tile (2,0) has block-buildings => Land passable, Building blocked
            if (!map.IsPassable(2, 0, MovementType.Land) || map.IsPassable(2, 0, MovementType.Building))
            {
                Console.Error.WriteLine("[FAIL] block-buildings passability failed");
                return 1;
            }
            // Tile (3,0) has small-rock => SmallRock flag set, Land passable
            if ((map.GetTerrainFlags(3, 0) & TileTerrainFlags.SmallRock) == 0 || !map.IsPassable(3, 0, MovementType.Land))
            {
                Console.Error.WriteLine("[FAIL] small-rock metadata failed");
                return 1;
            }
        }
        finally
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
        }

        Console.WriteLine("[PASS] Set-layer exclusion, TSX <animation>, water-bridge, large-rock, small-rock, block-buildings verified");
        return 0;
    }
}
