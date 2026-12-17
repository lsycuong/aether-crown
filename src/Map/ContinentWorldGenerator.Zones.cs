using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using AetherCrown.RealmData;

namespace AetherCrown.Map;

public static partial class ContinentWorldGenerator
{
    private readonly record struct ZoneBlueprint(
        string Name,
        byte TilesetId,
        byte RingTier,
        BiomeId CompatBiome,
        int LevelMin,
        int LevelMax,
        int WeatherTypeId,
        bool IsVillage,
        int TemplateMapId,
        float NormAngle,
        float NormRadius);

    // 24 world zones grouped by matching visual color/tileset families into 7 coherent continental provinces
    private static readonly ZoneBlueprint[] s_zoneBlueprints =
    {
        // Province 1 (Center): Emerald Heartlands (TS 0 — Villages & Lush Green Meadows)
        new("Ngôi Làng Nhỏ",         0, 1, BiomeId.WindmillHeartlands,  1,  8, 3, true,   0, 0.00f, 0.04f),
        new("Làng Sói Trắng",        0, 1, BiomeId.WindmillHeartlands,  1, 10, 1, true,   1, 1.35f, 0.16f),
        new("Bìa Rừng Khởi Nguyên",  0, 1, BiomeId.WindmillHeartlands,  5, 12, 1, false,  3, 3.05f, 0.15f),
        new("Cánh Đồng Sói",         0, 1, BiomeId.WindmillHeartlands,  8, 15, 0, false,  7, 4.75f, 0.15f),
        new("Hồ Ký Ức",              0, 2, BiomeId.TempestArchipelago, 20, 34, 3, false,  9, 2.05f, 0.24f),
        new("Rừng Ảo Giác",          0, 2, BiomeId.MycelialCanopy,     15, 25, 1, false,  5, 3.35f, 0.24f),

        // Province 2 (East / SE): Marsh, Jungle Waterfalls & Harbor (TS 1 + TS 11 + TS 12 — Olive/Jungle Greens & Sea)
        new("Đầm Lầy Lưu Huỳnh",     1, 2, BiomeId.BrimstoneMarshes,   18, 30, 4, false, 15, 0.40f, 0.25f),
        new("Đền Cổ Ngã Tư",         1, 2, BiomeId.BrimstoneMarshes,   28, 40, 4, false, 16, 0.12f, 0.28f),
        new("Thác Reo Medusa",      11, 2, BiomeId.BrimstoneMarshes,   24, 36, 4, false, 66, 0.85f, 0.26f),
        new("Thành Phố Cảng",       12, 2, BiomeId.TempestArchipelago, 25, 38, 0, true,  67, 1.18f, 0.27f),

        // Province 3 (South / SW): Golden Desert & Treasure Citadel (TS 3 + TS 6 — Warm Sand & Golden Brick)
        new("Sa Mạc Đồi Cát",        3, 3, BiomeId.CinderforgeWastes,  44, 58, 0, false, 20, 1.72f, 0.38f),
        new("Cửa Biển Cát Trắng",    3, 3, BiomeId.TempestArchipelago, 52, 66, 5, false, 19, 2.08f, 0.39f),
        new("Thành Phố Kho Báu",     6, 4, BiomeId.WindmillHeartlands, 75, 92, 0, true,  33, 2.42f, 0.44f),

        // Province 4 (West): Shadow Forest, Crypts & Coliseum (TS 4 + TS 5 + TS 13 — Twilight Slate & Stone)
        new("Rừng Chết & Suối Ma",   4, 3, BiomeId.MycelialCanopy,     48, 64, 4, false, 25, 2.92f, 0.38f),
        new("Đấu Trường Thượng Cổ", 13, 4, BiomeId.AbyssalScar,        90,115, 5, false, 87, 2.75f, 0.45f),
        new("Hầm Mộ Cổ Đại",         5, 4, BiomeId.AbyssalScar,        82,102, 0, false, 29, 3.32f, 0.44f),

        // Province 5 (Northwest): Volcanic Mines & Hellgate (TS 2 + TS 10 — Dark Basalt & Molten Lava)
        new("Khu Mỏ Hắc Thạch",      2, 2, BiomeId.IronspineCanyons,   16, 28, 0, false,  2, 3.92f, 0.25f),
        new("Hang Lửa Dung Nham",    2, 3, BiomeId.CinderforgeWastes,  46, 60, 0, false,  4, 4.22f, 0.38f),
        new("Cổng Địa Ngục",        10, 4, BiomeId.AbyssalScar,        80,100, 5, false, 52, 4.10f, 0.45f),

        // Province 6 (North): Rainbow Highlands & Sky Peak (TS 7 + TS 9 — Plateau Earth & Alpine Meadow)
        new("Núi Cầu Vồng",          7, 3, BiomeId.IronspineCanyons,   56, 74, 1, false, 40, 4.92f, 0.38f),
        new("Cổng Thiên Đàng",       9, 4, BiomeId.AbyssalScar,        75, 95, 3, false, 51, 5.20f, 0.45f),

        // Province 7 (Northeast): Arctic Snowfields (TS 14 — All 3 Snow zones welded into 1 continuous icy province)
        new("Thị Trấn Mùa Đông",    14, 3, BiomeId.PrismfrostTundra,   42, 56, 2, true,  93, 5.64f, 0.37f),
        new("Thung Lũng Băng Giá",  14, 3, BiomeId.PrismfrostTundra,   50, 68, 2, false, 94, 5.98f, 0.38f),
        new("Đèo Băng Tuyết Cực",   14, 4, BiomeId.PrismfrostTundra,   88,110, 2, false, 96, 5.82f, 0.45f)
    };

    private static List<WorldZoneMetadata> BuildWorldZones(
        int width, int height, int seed, MapTemplateLibrary lib)
    {
        int area = width * height;
        int targetCount = area >= 2000 * 2000 ? 24 : (area >= 900 * 900 ? 18 : 12);
        targetCount = Math.Clamp(targetCount, 12, s_zoneBlueprints.Length);

        // Select blueprints ensuring all 4 rings, all 8 CompatBiomes, all waterfall TS (9,10,11) & Snow TS (14) exist at every size
        var selected = new List<ZoneBlueprint>(targetCount);
        if (targetCount >= s_zoneBlueprints.Length)
        {
            selected.AddRange(s_zoneBlueprints);
        }
        else
        {
            // Mandatory 12 entries: 2 Ring-1 Villages + 4 Ring-2 (incl. waterfalls 11) + 4 Ring-3 (Snow 14, Desert 3, Shadow 4) + 2 Ring-4 (waterfalls 9, 10)
            int[] mandatory = { 0, 1, 6, 8, 9, 16, 10, 13, 21, 18, 20, 15 };
            var used = new bool[s_zoneBlueprints.Length];
            for (int i = 0; i < mandatory.Length && selected.Count < targetCount; i++)
            {
                selected.Add(s_zoneBlueprints[mandatory[i]]);
                used[mandatory[i]] = true;
            }
            for (int i = 0; i < s_zoneBlueprints.Length && selected.Count < targetCount; i++)
            {
                if (!used[i]) selected.Add(s_zoneBlueprints[i]);
            }
        }

        // Pre-bucket monsters & bosses by level band for fast O(1) zone assignment
        RealmMasterCatalog cat = lib.Catalog;
        var zones = new List<WorldZoneMetadata>(selected.Count);
        int coastBand = Math.Clamp(Math.Min(width, height) / 9, 16, 40);
        int margin = Math.Clamp(Math.Min(width, height) / 14, 24, 96);
        int maxX = Math.Max(margin + 16, width - coastBand - 24);
        int maxY = Math.Max(margin + 16, height - coastBand - 24);
        float halfW = (margin + maxX) * 0.5f;
        float halfH = (margin + maxY) * 0.5f;
        float spanW = maxX - margin;
        float spanH = maxY - margin;
        float angleShift = HashFloat01(seed, 17, seed + 3) * MathF.Tau;
        int baseRadius = Math.Clamp((int)(MathF.Sqrt((float)width * height / selected.Count) * 0.55f), 28, 320);

        for (int i = 0; i < selected.Count; i++)
        {
            ZoneBlueprint bp = selected[i];
            float ang = bp.NormAngle + angleShift + (HashFloat01(i, 31, seed + 13) - 0.5f) * 0.24f;
            float rad = bp.NormRadius * (0.90f + HashFloat01(i, 53, seed + 29) * 0.16f);

            int cx = i == 0
                ? Math.Clamp((int)(halfW + (HashFloat01(1, 2, seed) - 0.5f) * spanW * 0.10f), margin, maxX)
                : Math.Clamp((int)(halfW + MathF.Cos(ang) * spanW * rad), margin, maxX);
            int cy = i == 0
                ? Math.Clamp((int)(halfH + (HashFloat01(3, 4, seed) - 0.5f) * spanH * 0.10f), margin, maxY)
                : Math.Clamp((int)(halfH + MathF.Sin(ang) * spanH * rad), margin, maxY);

            // Avoid colliding too closely with an already-placed zone center
            int minSep = Math.Max(22, baseRadius / 2);
            for (int tries = 0; tries < 6; tries++)
            {
                bool tooClose = false;
                for (int j = 0; j < zones.Count; j++)
                {
                    int dx = cx - zones[j].CenterTileX;
                    int dy = cy - zones[j].CenterTileY;
                    if (dx * dx + dy * dy < minSep * minSep) { tooClose = true; break; }
                }
                if (!tooClose) break;
                rad = Math.Min(0.47f, rad + 0.04f);
                ang += 0.14f;
                cx = Math.Clamp((int)(halfW + MathF.Cos(ang) * spanW * rad), margin, maxX);
                cy = Math.Clamp((int)(halfH + MathF.Sin(ang) * spanH * rad), margin, maxY);
            }

            (int[] mobs, int bossId, int[] npcs) = ResolveZoneEntities(cat, lib, bp);

            zones.Add(new WorldZoneMetadata
            {
                ZoneId = i,
                Name = bp.Name,
                CenterTileX = cx,
                CenterTileY = cy,
                RadiusTiles = baseRadius,
                TilesetId = bp.TilesetId,
                RingTier = bp.RingTier,
                CompatBiome = bp.CompatBiome,
                RecommendedLevelMin = bp.LevelMin,
                RecommendedLevelMax = bp.LevelMax,
                WeatherTypeId = bp.WeatherTypeId,
                IsVillageSafeZone = bp.IsVillage,
                SourceTemplateMapId = bp.TemplateMapId,
                SuggestedMonsterIds = mobs,
                SuggestedBossId = bossId,
                SuggestedNpcIds = npcs
            });
        }

        return zones;
    }

    private static (int[] Mobs, int BossId, int[] Npcs) ResolveZoneEntities(
        RealmMasterCatalog cat, MapTemplateLibrary lib, ZoneBlueprint bp)
    {
        var mobList = new List<int>(8);
        var npcList = new List<int>(8);

        if (lib.MapsById.TryGetValue(bp.TemplateMapId, out WorldMapData? tpl))
        {
            if (tpl.Spawns?.Monsters != null)
            {
                for (int i = 0; i < tpl.Spawns.Monsters.Count; i++)
                {
                    int mid = tpl.Spawns.Monsters[i].MobTemplateId;
                    if (!mobList.Contains(mid) && cat.GetMonster(mid) != null)
                        mobList.Add(mid);
                }
            }
            if (tpl.Spawns?.Npcs != null)
            {
                for (int i = 0; i < tpl.Spawns.Npcs.Count; i++)
                {
                    int nid = tpl.Spawns.Npcs[i].Id;
                    if (!npcList.Contains(nid) && cat.GetNpc(nid) != null)
                        npcList.Add(nid);
                }
            }
        }

        // Supplement monsters matching the zone's level band if the template is a village or sparse
        if (mobList.Count < 4)
        {
            MonsterTemplate[] allMobs = cat.AllMonsters;
            for (int i = 0; i < allMobs.Length && mobList.Count < 6; i++)
            {
                MonsterTemplate m = allMobs[i];
                if (m.IsBoss) continue;
                if (m.Level >= bp.LevelMin && m.Level <= bp.LevelMax + 5 && !mobList.Contains(m.Id))
                    mobList.Add(m.Id);
            }
        }

        // Assign a World Boss matching the ring level for non-village zones (or Ring 3/4 arenas)
        int bossId = -1;
        if (!bp.IsVillage && cat.BossMonsterIds.Length > 0)
        {
            int targetLv = (bp.LevelMin + bp.LevelMax) / 2;
            int bestDiff = int.MaxValue;
            for (int i = 0; i < cat.BossMonsterIds.Length; i++)
            {
                int bid = cat.BossMonsterIds[i];
                MonsterTemplate? bm = cat.GetMonster(bid);
                if (bm == null) continue;
                int diff = Math.Abs(bm.Level - targetLv);
                if (diff < bestDiff)
                {
                    bestDiff = diff;
                    bossId = bid;
                }
            }
        }

        return (mobList.ToArray(), bossId, npcList.ToArray());
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int ResolveNearestZoneIndex(float x, float y, List<WorldZoneMetadata> zones)
    {
        float bestD2 = float.MaxValue;
        int best = 0;
        for (int i = 0; i < zones.Count; i++)
        {
            WorldZoneMetadata z = zones[i];
            float dx = x - z.CenterTileX;
            float dy = y - z.CenterTileY;
            float d2 = dx * dx + dy * dy;
            if (d2 < bestD2)
            {
                bestD2 = d2;
                best = i;
            }
        }
        return best;
    }

    private static (int SpawnX, int SpawnY, int TeamId)[] ComputeFactionSpawnAnchors(
        int width, int height, List<WorldZoneMetadata> zones)
    {
        int count = Math.Min(20, zones.Count);
        var anchors = new (int, int, int)[count];
        for (int i = 0; i < count; i++)
            anchors[i] = (zones[i].CenterTileX, zones[i].CenterTileY, i);
        return anchors;
    }

    private static byte[] BuildIntercontinentalRoadMask(
        int width, int height, List<WorldZoneMetadata> zones, int seed)
    {
        byte[] mask = new byte[width * height];
        if (zones.Count <= 1) return mask;

        // Prim MST connecting every Zone Center & Faction Spawn Anchor (road width 6-7 tiles)
        var inTree = new bool[zones.Count];
        inTree[0] = true;
        int connected = 1;

        while (connected < zones.Count)
        {
            int bestU = 0, bestV = 0;
            float bestD2 = float.MaxValue;
            for (int u = 0; u < zones.Count; u++)
            {
                if (!inTree[u]) continue;
                for (int v = 0; v < zones.Count; v++)
                {
                    if (inTree[v]) continue;
                    float dx = zones[u].CenterTileX - zones[v].CenterTileX;
                    float dy = zones[u].CenterTileY - zones[v].CenterTileY;
                    float d2 = dx * dx + dy * dy;
                    if (d2 < bestD2)
                    {
                        bestD2 = d2;
                        bestU = u;
                        bestV = v;
                    }
                }
            }

            CarveRoadSegment(mask, width, height,
                zones[bestU].CenterTileX, zones[bestU].CenterTileY,
                zones[bestV].CenterTileX, zones[bestV].CenterTileY,
                halfWidth: 1, seed + bestU * 37 + bestV);
            inTree[bestV] = true;
            connected++;
        }

        // Sparse outer ring cross-links (only outer zones, clean orthogonal steps)
        for (int i = 2; i + 3 < zones.Count; i += 5)
        {
            CarveRoadSegment(mask, width, height,
                zones[i].CenterTileX, zones[i].CenterTileY,
                zones[i + 3].CenterTileX, zones[i + 3].CenterTileY,
                halfWidth: 1, seed + i * 97);
        }

        return mask;
    }

    private static void CarveRoadSegment(
        byte[] mask, int w, int h, int x0, int y0, int x1, int y1, int halfWidth, int seed)
    {
        // Route via stepped orthogonal legs with gentle organic midpoint curve (avoids diagonal pond slices)
        bool horizFirst = (HashCoord(x0, y1, seed) & 1u) == 0;
        int midX = horizFirst ? x1 : x0;
        int midY = horizFirst ? y0 : y1;
        StampStraightTrail(mask, w, h, x0, y0, midX, midY, halfWidth);
        StampStraightTrail(mask, w, h, midX, midY, x1, y1, halfWidth);
    }

    private static void StampStraightTrail(byte[] mask, int w, int h, int x0, int y0, int x1, int y1, int halfWidth)
    {
        int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
        if (steps <= 0) return;

        for (int i = 0; i <= steps; i++)
        {
            float t = (float)i / steps;
            int cx = Math.Clamp((int)MathF.Round(x0 + (x1 - x0) * t), 3, w - 4);
            int cy = Math.Clamp((int)MathF.Round(y0 + (y1 - y0) * t), 3, h - 4);

            for (int dy = -halfWidth; dy <= halfWidth; dy++)
            {
                int py = cy + dy;
                if (py <= 2 || py >= h - 3) continue;
                int row = py * w;
                for (int dx = -halfWidth; dx <= halfWidth; dx++)
                {
                    int px = cx + dx;
                    if (px > 2 && px < w - 3)
                        mask[row + px] = 1;
                }
            }
        }
    }
}
