using System;
using AetherCrown.Map;
using AetherCrown.Pathing;
using AetherCrown.RealmData;
using AetherCrown.SimCore.Colony;

namespace AetherCrown.SimCore.Ecology;

public static partial class WorldEcologySpawner
{
    private const float MinClusterAnchorSpacingPx = 56f;
    private const float MinBossSpacingPx = 185f;

    private static void SpawnAllMonstersAndBosses(
        SimWorld world,
        RealmMasterCatalog catalog,
        WorldMonsterStore monsters,
        RwTmxMap map,
        PathLayerGrid land,
        float homeX,
        float homeY,
        float mapW,
        float mapH,
        bool useOriginalBossStats,
        ref uint rng)
    {
        var allMonsters = catalog.AllMonsters;
        if (allMonsters.Length == 0) return;

        float homeWardHalf = world.Colony.Settlements.SettlementCount > 0 && world.Colony.Settlements.Active[0]
            ? SettlementStore.GetMainHallWardHalfExtentPx(world.Colony.Settlements.MainHallLevel[0])
            : SettlementStore.GetMainHallWardHalfExtentPx(1);
        ComputeRingRadii(homeX, homeY, mapW, mapH, homeWardHalf,
            out float r0Min, out float r1, out float r2, out float r3, out float rMax);

        int areaTiles = map.Width * map.Height;
        bool isGrandMap = areaTiles >= 2_000_000; // 2048x2048 Standard Continent
        bool isLargeMap = areaTiles >= 400_000;   // 1024x1024 Showcase Continent
        bool isMedMap = areaTiles >= 45_000;      // 220x220+

        int bossIndex = 0;
        for (int i = 0; i < allMonsters.Length; i++)
        {
            MonsterTemplate tpl = allMonsters[i];
            if (monsters.ActiveCount >= WorldMonsterStore.Capacity - 64) break;

            int effLevel = WorldMonsterStore.ResolveEffectiveLevel(tpl);
            byte ringTier = ClassifyRingTier(effLevel);
            byte element = (byte)(tpl.Id % 5);
            float levelFrac = ComputeBandLevelFraction(effLevel, ringTier);

            if (tpl.IsBoss)
            {
                int bossCopies = isGrandMap ? 5 : (isLargeMap ? 3 : (isMedMap ? 2 : 1));
                for (int bc = 0; bc < bossCopies; bc++)
                {
                    if (monsters.ActiveCount >= WorldMonsterStore.Capacity - 16) break;
                    FindBossSpawnPoint(world, monsters, tpl, ringTier, levelFrac, bossIndex++, bc, map, land,
                        homeX, homeY, mapW, mapH, r0Min, r1, r2, r3, rMax,
                        out float bx, out float by, out byte bz, ref rng);
                    int bSlot = monsters.Spawn(tpl, bx, by, bz, ringTier, useOriginalBossStats, NextFloat(ref rng) < 0.5f ? -1f : 1f, element);
                    if (bSlot >= 0) monsters.Grid.InsertSlot(monsters, bSlot);
                }
                continue;
            }

            // Abundant dynamic packs distributed across all continent rings inside WorldMonsterStore.Capacity (16,384)
            bool isAmbient = WorldMonsterStore.IsAmbientNonThreat(tpl);
            int clusterCount;
            int packSize;
            if (isAmbient)
            {
                clusterCount = isGrandMap ? 4 : (isLargeMap ? 3 : 2);
                packSize = 1;
            }
            else
            {
                (clusterCount, packSize) = ringTier switch
                {
                    0 => (isGrandMap ? 60 : (isLargeMap ? 42 : (isMedMap ? 26 : 14)), isGrandMap || isLargeMap ? 6 : (isMedMap ? 4 : 3)),
                    1 => (isGrandMap ? 32 : (isLargeMap ? 22 : (isMedMap ? 14 : 7)), isGrandMap || isLargeMap ? 5 : (isMedMap ? 4 : 3)),
                    2 => (isGrandMap ? 16 : (isLargeMap ? 10 : (isMedMap ? 6 : 3)), isGrandMap ? 5 : (isMedMap ? 4 : 2)),
                    _ => (isGrandMap ? 8 : (isLargeMap ? 6 : (isMedMap ? 3 : 2)), isGrandMap ? 4 : (isMedMap ? 3 : 2))
                };
            }

            for (int c = 0; c < clusterCount; c++)
            {
                if (monsters.ActiveCount >= WorldMonsterStore.Capacity - 64) break;
                FindRingSpawnPoint(world, monsters, tpl, ringTier, levelFrac, i * 29 + c * 11, map, land,
                    homeX, homeY, mapW, mapH, r0Min, r1, r2, r3, rMax,
                    out float cx, out float cy, out byte zoneId, ref rng);

                int countInCluster = (tpl.Id % 4 == 0 || c == 0) ? packSize : Math.Max(1, packSize - 1);
                for (int p = 0; p < countInCluster; p++)
                {
                    if (monsters.ActiveCount >= WorldMonsterStore.Capacity - 8) break;
                    float px = cx;
                    float py = cy;
                    if (p > 0)
                    {
                        bool placedPackMember = false;
                        for (int pa = 0; pa < 4; pa++)
                        {
                            float pAng = p * (MathF.Tau / Math.Max(1, countInCluster)) + pa * 1.15f + NextFloat(ref rng) * 0.7f;
                            float pDist = 44f + NextFloat(ref rng) * 68f;
                            float candPx = Math.Clamp(cx + MathF.Cos(pAng) * pDist, map.TileWidth * 2f, mapW - map.TileWidth * 2f);
                            float candPy = Math.Clamp(cy + MathF.Sin(pAng) * pDist, map.TileHeight * 2f, mapH - map.TileHeight * 2f);
                            if (!tpl.Ai.IsFlying)
                                SnapToWalkableOutsideVillages(world, land, map, ref candPx, ref candPy);
                            if (!IsInsideAnyVillageSafeZone(world.Colony.Settlements, candPx, candPy, VillageSafeRadiusPx + 6f) &&
                                !HasNearbyMonster(monsters, candPx, candPy, 26f))
                            {
                                px = candPx;
                                py = candPy;
                                placedPackMember = true;
                                break;
                            }
                        }
                        if (!placedPackMember) continue;
                    }
                    int mSlot = monsters.Spawn(tpl, px, py, zoneId, ringTier, useOriginalBossStats, NextFloat(ref rng) < 0.5f ? -1f : 1f, element);
                    if (mSlot >= 0) monsters.Grid.InsertSlot(monsters, mSlot);
                }
            }
        }
    }

    private static void ComputeRingRadii(
        float homeX,
        float homeY,
        float mapW,
        float mapH,
        float homeWardHalfPx,
        out float r0Min,
        out float r1,
        out float r2,
        out float r3,
        out float rMax)
    {
        float maxHalfSpan = MathF.Max(MathF.Max(homeX, mapW - homeX), MathF.Max(homeY, mapH - homeY));
        float desiredMin = MathF.Max(VillageSafeRadiusPx + 40f, homeWardHalfPx + WardSpawnBufferPx);
        r0Min = MathF.Min(desiredMin, maxHalfSpan * 0.36f);
        float usable = MathF.Max(220f, maxHalfSpan * 0.94f - r0Min);
        r1 = r0Min + usable * 0.24f;
        r2 = r0Min + usable * 0.52f;
        r3 = r0Min + usable * 0.78f;
        rMax = r0Min + usable;
    }

    public static byte ClassifyRingTier(int effectiveLevel)
    {
        if (effectiveLevel <= 12) return 0;
        if (effectiveLevel <= 38) return 1;
        if (effectiveLevel <= 78) return 2;
        return 3;
    }

    private static float ComputeBandLevelFraction(int effLevel, byte ringTier)
    {
        (int minLv, int maxLv) = ringTier switch
        {
            0 => (1, 12),
            1 => (13, 38),
            2 => (39, 78),
            _ => (79, 135)
        };
        return Math.Clamp((effLevel - minLv) / (float)Math.Max(1, maxLv - minLv), 0f, 1f);
    }

    private static (float MinD, float MaxD) GetBandRadii(
        byte ringTier, float r0Min, float r1, float r2, float r3, float rMax)
    {
        (float minD, float maxD) = ringTier switch
        {
            0 => (r0Min, r1),
            1 => (r1, r2),
            2 => (r2, r3),
            _ => (r3, rMax)
        };
        if (maxD <= minD) maxD = minD + 80f;
        return (minD, maxD);
    }

    private static void FindRingSpawnPoint(
        SimWorld world,
        WorldMonsterStore monsters,
        MonsterTemplate tpl,
        byte ringTier,
        float levelFrac,
        int salt,
        RwTmxMap map,
        PathLayerGrid land,
        float homeX,
        float homeY,
        float mapW,
        float mapH,
        float r0Min,
        float r1,
        float r2,
        float r3,
        float rMax,
        out float outX,
        out float outY,
        out byte outZoneId,
        ref uint rng)
    {
        outZoneId = 0;
        (float minD, float maxD) = GetBandRadii(ringTier, r0Min, r1, r2, r3, rMax);
        float settleGuard = MathF.Max(VillageSafeRadiusPx, ringTier >= 1 ? r1 * 0.85f : VillageSafeRadiusPx);

        if (map.WorldZones.Count > 1)
        {
            int matchedCount = 0;
            int selectedIdx = -1;
            for (int z = 0; z < map.WorldZones.Count; z++)
            {
                WorldZoneMetadata wz = map.WorldZones[z];
                if (wz.IsVillageSafeZone) continue;
                if (wz.RingTier == ringTier + 1)
                {
                    matchedCount++;
                    if (selectedIdx < 0 || (salt % matchedCount) == 0)
                        selectedIdx = z;
                }
            }
            if (selectedIdx >= 0)
            {
                WorldZoneMetadata wz = map.WorldZones[selectedIdx];
                float zx = (wz.CenterTileX + 0.5f) * map.TileWidth;
                float zy = (wz.CenterTileY + 0.5f) * map.TileHeight;
                float maxZr = MathF.Max(64f, wz.RadiusTiles * map.TileWidth * 0.78f);

                for (int a = 0; a < 8; a++)
                {
                    float ang = (salt + a * 7) * 2.3999632f + NextFloat(ref rng) * 0.55f;
                    float dist = (0.10f + NextFloat(ref rng) * 0.85f) * maxZr;
                    float candX = Math.Clamp(zx + MathF.Cos(ang) * dist, map.TileWidth * 2f, mapW - map.TileWidth * 2f);
                    float candY = Math.Clamp(zy + MathF.Sin(ang) * dist, map.TileHeight * 2f, mapH - map.TileHeight * 2f);
                    if (!tpl.Ai.IsFlying)
                        SnapToWalkableOutsideVillages(world, land, map, ref candX, ref candY);

                    if (!IsInsideAnyVillageSafeZone(world.Colony.Settlements, candX, candY, settleGuard) &&
                        !HasNearbyMonster(monsters, candX, candY, MinClusterAnchorSpacingPx))
                    {
                        outZoneId = (byte)Math.Clamp(wz.ZoneId, 0, 255);
                        outX = candX;
                        outY = candY;
                        return;
                    }
                }
            }
        }

        float bandSpan = maxD - minD;
        float fallbackX = 0f, fallbackY = 0f;
        bool hasFallback = false;
        Span<int> nearbyScratch = stackalloc int[8];

        for (int attempt = 0; attempt < 24; attempt++)
        {
            float ang = ((salt + attempt * 5) * 2.3999632f) + NextFloat(ref rng) * 0.40f;
            float spreadFrac = Math.Clamp(levelFrac * 0.70f + NextFloat(ref rng) * 0.30f, 0f, 1f);
            float rad = minD + spreadFrac * bandSpan;
            float candX = Math.Clamp(homeX + MathF.Cos(ang) * rad, map.TileWidth * 2f, mapW - map.TileWidth * 2f);
            float candY = Math.Clamp(homeY + MathF.Sin(ang) * rad, map.TileHeight * 2f, mapH - map.TileHeight * 2f);

            if (!tpl.Ai.IsFlying)
                SnapToWalkableOutsideVillages(world, land, map, ref candX, ref candY);

            if (IsInsideAnyVillageSafeZone(world.Colony.Settlements, candX, candY, VillageSafeRadiusPx))
                continue;
            if (ringTier >= 1 && IsInsideAnyVillageSafeZone(world.Colony.Settlements, candX, candY, settleGuard * 0.85f))
                continue;

            if (!hasFallback) { fallbackX = candX; fallbackY = candY; hasFallback = true; }

            if (monsters.Grid.QueryRadius(monsters, candX, candY, MinClusterAnchorSpacingPx, nearbyScratch) == 0)
            {
                outX = candX;
                outY = candY;
                return;
            }
        }

        outX = hasFallback ? fallbackX : Math.Clamp(homeX + MathF.Max(minD, VillageSafeRadiusPx + WardSpawnBufferPx), map.TileWidth * 2f, mapW - map.TileWidth * 2f);
        outY = hasFallback ? fallbackY : Math.Clamp(homeY + 180f, map.TileHeight * 2f, mapH - map.TileHeight * 2f);
    }

    private static void FindBossSpawnPoint(
        SimWorld world,
        WorldMonsterStore monsters,
        MonsterTemplate tpl,
        byte ringTier,
        float levelFrac,
        int bossIndex,
        int bossCopyIndex,
        RwTmxMap map,
        PathLayerGrid land,
        float homeX,
        float homeY,
        float mapW,
        float mapH,
        float r0Min,
        float r1,
        float r2,
        float r3,
        float rMax,
        out float outX,
        out float outY,
        out byte outZoneId,
        ref uint rng)
    {
        outZoneId = 0;
        (float minD, float maxD) = GetBandRadii(ringTier, r0Min, r1, r2, r3, rMax);
        float bossMinHome = MathF.Max(VillageSafeRadiusPx + 95f, minD + (maxD - minD) * 0.45f);
        if (bossMinHome >= maxD) bossMinHome = MathF.Max(VillageSafeRadiusPx + 64f, (minD + maxD) * 0.5f);

        if (map.WorldZones.Count > 1)
        {
            if (bossCopyIndex == 0)
            {
                for (int z = 0; z < map.WorldZones.Count; z++)
                {
                    WorldZoneMetadata wz = map.WorldZones[z];
                    if (wz.SuggestedBossId == tpl.Id && !wz.IsVillageSafeZone)
                    {
                        float zx = (wz.CenterTileX + 0.5f) * map.TileWidth;
                        float zy = (wz.CenterTileY + 0.5f) * map.TileHeight;
                        if (!tpl.Ai.IsFlying)
                            SnapToWalkableOutsideVillages(world, land, map, ref zx, ref zy);
                        zx = Math.Clamp(zx, map.TileWidth * 3f, mapW - map.TileWidth * 3f);
                        zy = Math.Clamp(zy, map.TileHeight * 3f, mapH - map.TileHeight * 3f);
                        if (!IsInsideAnyVillageSafeZone(world.Colony.Settlements, zx, zy, VillageSafeRadiusPx + 40f))
                        {
                            outZoneId = (byte)Math.Clamp(wz.ZoneId, 0, 255);
                            outX = zx;
                            outY = zy;
                            return;
                        }
                    }
                }
            }
            else
            {
                int matched = 0;
                int chosen = -1;
                for (int z = 0; z < map.WorldZones.Count; z++)
                {
                    WorldZoneMetadata wz = map.WorldZones[z];
                    if (wz.IsVillageSafeZone) continue;
                    if (wz.RingTier == ringTier + 1)
                    {
                        matched++;
                        if (chosen < 0 || ((bossIndex + bossCopyIndex * 3) % matched) == 0)
                            chosen = z;
                    }
                }
                if (chosen >= 0)
                {
                    WorldZoneMetadata wz = map.WorldZones[chosen];
                    float maxZr = MathF.Max(80f, wz.RadiusTiles * map.TileWidth * 0.72f);
                    float ang = (bossIndex + bossCopyIndex * 5) * 2.3999632f;
                    float dist = (0.35f + NextFloat(ref rng) * 0.55f) * maxZr;
                    float zx = Math.Clamp((wz.CenterTileX + 0.5f) * map.TileWidth + MathF.Cos(ang) * dist, map.TileWidth * 3f, mapW - map.TileWidth * 3f);
                    float zy = Math.Clamp((wz.CenterTileY + 0.5f) * map.TileHeight + MathF.Sin(ang) * dist, map.TileHeight * 3f, mapH - map.TileHeight * 3f);
                    if (!tpl.Ai.IsFlying)
                        SnapToWalkableOutsideVillages(world, land, map, ref zx, ref zy);
                    if (!IsInsideAnyVillageSafeZone(world.Colony.Settlements, zx, zy, VillageSafeRadiusPx + 40f))
                    {
                        outZoneId = (byte)Math.Clamp(wz.ZoneId, 0, 255);
                        outX = zx;
                        outY = zy;
                        return;
                    }
                }
            }
        }

        float fbX = 0f, fbY = 0f;
        bool hasFb = false;
        Span<int> nearby = stackalloc int[12];
        for (int attempt = 0; attempt < 20; attempt++)
        {
            float ang = (bossIndex + attempt * 5) * 2.3999632f + 0.31f + NextFloat(ref rng) * 0.25f;
            float rad = bossMinHome + Math.Clamp(levelFrac * 0.65f + NextFloat(ref rng) * 0.35f, 0f, 1f) * MathF.Max(40f, maxD - bossMinHome);
            float bx = Math.Clamp(homeX + MathF.Cos(ang) * rad, map.TileWidth * 3f, mapW - map.TileWidth * 3f);
            float by = Math.Clamp(homeY + MathF.Sin(ang) * rad, map.TileHeight * 3f, mapH - map.TileHeight * 3f);

            if (!tpl.Ai.IsFlying)
                SnapToWalkableOutsideVillages(world, land, map, ref bx, ref by);
            if (IsInsideAnyVillageSafeZone(world.Colony.Settlements, bx, by, VillageSafeRadiusPx + 40f))
                continue;

            if (!hasFb) { fbX = bx; fbY = by; hasFb = true; }

            bool bossTooClose = false;
            int found = monsters.Grid.QueryRadius(monsters, bx, by, MinBossSpacingPx, nearby);
            for (int k = 0; k < found; k++)
            {
                if (monsters.IsBoss[nearby[k]] != 0)
                {
                    bossTooClose = true;
                    break;
                }
            }
            if (!bossTooClose)
            {
                outX = bx;
                outY = by;
                return;
            }
        }

        outX = hasFb ? fbX : Math.Clamp(homeX + bossMinHome, map.TileWidth * 3f, mapW - map.TileWidth * 3f);
        outY = hasFb ? fbY : Math.Clamp(homeY + 180f, map.TileHeight * 3f, mapH - map.TileHeight * 3f);
    }

    private static bool HasNearbyMonster(WorldMonsterStore monsters, float x, float y, float radius)
    {
        Span<int> buf = stackalloc int[2];
        return monsters.Grid.QueryRadius(monsters, x, y, radius, buf) > 0;
    }

    private static void SnapToWalkableOutsideVillages(SimWorld world, PathLayerGrid land, RwTmxMap map, ref float px, ref float py)
    {
        int tx = world.Pathing.WorldToTileX(px);
        int ty = world.Pathing.WorldToTileY(py);
        if (!land.IsPassable(tx, ty) && PathingWorld.TryFindNearestPassableTile(land, tx, ty, 16, out int ntx, out int nty))
        {
            px = (ntx + 0.5f) * map.TileWidth;
            py = (nty + 0.5f) * map.TileHeight;
        }
    }

    private static bool IsInsideAnyVillageSafeZone(SettlementStore s, float x, float y, float radiusPx)
    {
        if (s.IsPointInsideAnyWard(x, y, WardSpawnBufferPx))
            return true;
        float effR = MathF.Max(radiusPx, VillageSafeRadiusPx);
        float rSq = effR * effR;
        for (int i = 0; i < s.SettlementCount; i++)
        {
            if (!s.Active[i]) continue;
            float dx = s.PosX[i] - x;
            float dy = s.PosY[i] - y;
            if (dx * dx + dy * dy < rSq) return true;
        }
        return false;
    }

    private static bool IsInsideAnyBuildingFootprint(SettlementStore s, float x, float y, float minDist)
    {
        float dSq = minDist * minDist;
        for (int i = 0; i < s.BuildingCount; i++)
        {
            if (s.Buildings[i].Active == 0) continue;
            float dx = s.Buildings[i].PosX - x;
            float dy = s.Buildings[i].PosY - y;
            if (dx * dx + dy * dy < dSq) return true;
        }
        return false;
    }

    private static bool IsTooCloseToOtherNpc(WorldNpcStore npcs, float x, float y, float minSpacing)
    {
        float dSq = minSpacing * minSpacing;
        for (int i = 0; i < npcs.ActiveCount; i++)
        {
            int s = npcs.ActiveSlots[i];
            if (npcs.Active[s] == 0) continue;
            float dx = npcs.PosX[s] - x;
            float dy = npcs.PosY[s] - y;
            if (dx * dx + dy * dy < dSq) return true;
        }
        return false;
    }

    private static float NextFloat(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FF_FFFFu) / 16777216f;
    }
}
