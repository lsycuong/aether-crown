using System;
using System.Runtime.CompilerServices;

namespace AetherCrown.SimCore.Colony;

public struct WardSquareRect
{
    public float MinX, MinY, MaxX, MaxY;
    public byte TeamId;
    public byte Level;
    public byte IsMainHall;
    public short BuildingIdx;
}

public struct WardPerimeterEdge
{
    public float X0, Y0, X1, Y1;
    public byte IsHorizontal;
    public byte NormalSign; // -1 = top/left outer edge, +1 = bottom/right outer edge
}

public struct WardFillSpan
{
    public float MinX, MinY, MaxX, MaxY;
}

public sealed partial class SettlementStore
{
    public const byte MaxMainHallLevel = 10;
    public const byte MaxWardBannerLevel = 10;
    public const float WardEdgeSnapMergePx = 10f;

    // 10-Level Main Hall square protective ward half-extents (Lv 1 = 180px [360x360] -> Lv 10 = 540px [1080x1080])
    private static readonly float[] MainHallWardHalfExtents =
    {
        180f, 220f, 260f, 300f, 340f, 380f, 420f, 460f, 500f, 540f
    };

    // 10-Level Ward Banner / Formation Tower square ward half-extents (always smaller than Main Hall at same level: 108px -> 324px)
    private static readonly float[] WardBannerHalfExtents =
    {
        108f, 132f, 156f, 180f, 204f, 228f, 252f, 276f, 300f, 324f
    };

    private static readonly float[] MainHallMaxHps =
    {
        2400f, 3600f, 5000f, 7500f, 10200f, 13500f, 17200f, 21500f, 26500f, 32500f
    };

    private static readonly float[] WardBannerMaxHps =
    {
        650f, 950f, 1300f, 1750f, 2300f, 2950f, 3700f, 4550f, 5500f, 6600f
    };

    // RoK-style timed upgrade durations (seconds) for Lv 1->2 up to Lv 9->10
    private static readonly float[] MainHallUpgradeSecTable =
    {
        12f, 18f, 26f, 36f, 48f, 62f, 78f, 96f, 120f
    };

    private static readonly float[] WardBannerUpgradeSecTable =
    {
        8f, 12f, 18f, 24f, 32f, 40f, 50f, 62f, 76f
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte GetDefaultHallLevelForTier(SettlementTier tier) => tier switch
    {
        SettlementTier.CitadelT3 => 8,
        SettlementTier.MarketTownT2 => 4,
        _ => 1
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static SettlementTier GetTierForMainHallLevel(byte level)
    {
        if (level >= 8) return SettlementTier.CitadelT3;
        if (level >= 4) return SettlementTier.MarketTownT2;
        return SettlementTier.HamletT1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetMainHallWardHalfExtentPx(byte level)
    {
        int idx = Math.Clamp((int)level - 1, 0, MaxMainHallLevel - 1);
        return MainHallWardHalfExtents[idx];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetWardBannerHalfExtentPx(byte level)
    {
        int idx = Math.Clamp((int)level - 1, 0, MaxWardBannerLevel - 1);
        return WardBannerHalfExtents[idx];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetMainHallMaxHp(byte level)
    {
        int idx = Math.Clamp((int)level - 1, 0, MaxMainHallLevel - 1);
        return MainHallMaxHps[idx];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static float GetWardBannerMaxHp(byte level)
    {
        int idx = Math.Clamp((int)level - 1, 0, MaxWardBannerLevel - 1);
        return WardBannerMaxHps[idx];
    }

    public static void GetMainHallUpgradeCost(
        byte currentLevel,
        out float alloyCost,
        out double crownsCost,
        out float rationsCost,
        out float fuelCost,
        out float durationSec)
    {
        if (currentLevel >= MaxMainHallLevel)
        {
            alloyCost = 0f; crownsCost = 0.0; rationsCost = 0f; fuelCost = 0f; durationSec = 0f;
            return;
        }
        int step = Math.Clamp((int)currentLevel - 1, 0, MaxMainHallLevel - 2);
        alloyCost = MathF.Round(120f + step * 95f + step * step * 35f);
        crownsCost = Math.Round(140.0 + step * 115.0 + step * step * 42.0);
        rationsCost = MathF.Round(60f + step * 45f + step * step * 14f);
        fuelCost = step >= 3 ? MathF.Round((step - 2) * 35f + (step - 2) * (step - 2) * 12f) : 0f;
        durationSec = MainHallUpgradeSecTable[step];
    }

    public static void GetWardBannerUpgradeCost(
        byte currentLevel,
        out float alloyCost,
        out double crownsCost,
        out float rationsCost,
        out float fuelCost,
        out float durationSec)
    {
        if (currentLevel >= MaxWardBannerLevel)
        {
            alloyCost = 0f; crownsCost = 0.0; rationsCost = 0f; fuelCost = 0f; durationSec = 0f;
            return;
        }
        int step = Math.Clamp((int)currentLevel - 1, 0, MaxWardBannerLevel - 2);
        alloyCost = MathF.Round(65f + step * 52f + step * step * 18f);
        crownsCost = Math.Round(75.0 + step * 60.0 + step * step * 22.0);
        rationsCost = MathF.Round(25f + step * 20f + step * step * 6f);
        fuelCost = step >= 4 ? MathF.Round((step - 3) * 20f + (step - 3) * (step - 3) * 8f) : 0f;
        durationSec = WardBannerUpgradeSecTable[step];
    }

    public int CountTeamSettlements(int teamId)
    {
        int count = 0;
        for (int i = 0; i < SettlementCount; i++)
        {
            if (Active[i] && OwnerTeam[i] == teamId)
                count++;
        }
        return count;
    }

    public int CollectActiveWardRects(Span<WardSquareRect> dest, int filterTeamId = -1)
    {
        int count = 0;
        for (int i = 0; i < BuildingCount && count < dest.Length; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active == 0) continue;
            if (filterTeamId >= 0 && b.TeamId != filterTeamId) continue;

            if (b.Kind == ColonyBuildingKind.SettlementHall)
            {
                if ((uint)b.SettlementId >= MaxSettlements || !Active[b.SettlementId]) continue;
                byte lv = Math.Clamp(MainHallLevel[b.SettlementId], (byte)1, MaxMainHallLevel);
                float half = GetMainHallWardHalfExtentPx(lv);
                dest[count++] = new WardSquareRect
                {
                    MinX = b.PosX - half,
                    MinY = b.PosY - half,
                    MaxX = b.PosX + half,
                    MaxY = b.PosY + half,
                    TeamId = b.TeamId,
                    Level = lv,
                    IsMainHall = 1,
                    BuildingIdx = (short)i
                };
            }
            else if (b.Kind == ColonyBuildingKind.WardBanner)
            {
                byte lv = Math.Clamp(b.Level == 0 ? (byte)1 : b.Level, (byte)1, MaxWardBannerLevel);
                float half = GetWardBannerHalfExtentPx(lv);
                dest[count++] = new WardSquareRect
                {
                    MinX = b.PosX - half,
                    MinY = b.PosY - half,
                    MaxX = b.PosX + half,
                    MaxY = b.PosY + half,
                    TeamId = b.TeamId,
                    Level = lv,
                    IsMainHall = 0,
                    BuildingIdx = (short)i
                };
            }
        }
        return count;
    }

    public bool IsPointInsideAnyWard(float x, float y, float paddingPx = 0f)
        => IsPointInsideAnyWard(x, y, paddingPx, out _, out _, out _);

    public bool IsPointInsideAnyWard(
        float x,
        float y,
        float paddingPx,
        out byte wardTeamId,
        out float pushOutX,
        out float pushOutY)
    {
        wardTeamId = 255;
        pushOutX = x;
        pushOutY = y;
        bool inside = false;
        float bestEscapeDist = float.MaxValue;

        for (int i = 0; i < BuildingCount; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active == 0) continue;
            float half;
            if (b.Kind == ColonyBuildingKind.SettlementHall)
            {
                if ((uint)b.SettlementId >= MaxSettlements || !Active[b.SettlementId]) continue;
                half = GetMainHallWardHalfExtentPx(MainHallLevel[b.SettlementId]) + paddingPx;
            }
            else if (b.Kind == ColonyBuildingKind.WardBanner)
            {
                half = GetWardBannerHalfExtentPx(b.Level == 0 ? (byte)1 : b.Level) + paddingPx;
            }
            else
            {
                continue;
            }

            float minX = b.PosX - half;
            float maxX = b.PosX + half;
            float minY = b.PosY - half;
            float maxY = b.PosY + half;
            if (x < minX || x > maxX || y < minY || y > maxY) continue;

            inside = true;
            wardTeamId = b.TeamId;

            float dLeft = x - minX;
            float dRight = maxX - x;
            float dTop = y - minY;
            float dBot = maxY - y;
            float minD = dLeft;
            float ex = minX - 4f, ey = y;
            if (dRight < minD) { minD = dRight; ex = maxX + 4f; ey = y; }
            if (dTop < minD) { minD = dTop; ex = x; ey = minY - 4f; }
            if (dBot < minD) { minD = dBot; ex = x; ey = maxY + 4f; }
            if (minD < bestEscapeDist)
            {
                bestEscapeDist = minD;
                pushOutX = ex;
                pushOutY = ey;
            }
        }
        return inside;
    }

    public bool IsPointNearTeamWard(int teamId, float x, float y, float marginPx)
    {
        for (int i = 0; i < BuildingCount; i++)
        {
            ref readonly var b = ref Buildings[i];
            if (b.Active == 0 || b.TeamId != teamId) continue;
            float half;
            if (b.Kind == ColonyBuildingKind.SettlementHall)
            {
                if ((uint)b.SettlementId >= MaxSettlements || !Active[b.SettlementId]) continue;
                half = GetMainHallWardHalfExtentPx(MainHallLevel[b.SettlementId]) + marginPx;
            }
            else if (b.Kind == ColonyBuildingKind.WardBanner)
            {
                half = GetWardBannerHalfExtentPx(b.Level == 0 ? (byte)1 : b.Level) + marginPx;
            }
            else
            {
                continue;
            }

            if (x >= b.PosX - half && x <= b.PosX + half && y >= b.PosY - half && y <= b.PosY + half)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Computes exact 0-alloc orthogonal union of axis-aligned ward squares:
    /// produces disjoint interior fill rectangles (zero overlapping alpha) and outer perimeter
    /// boundary segments with ALL shared/internal edges between adjacent or overlapping squares removed.
    /// Adjacent squares within <paramref name="snapTolerancePx"/> seamlessly snap-merge their shared border.
    /// </summary>
    public static void BuildMergedWardUnion(
        ReadOnlySpan<WardSquareRect> rects,
        Span<WardFillSpan> outFillSpans,
        out int fillCount,
        Span<WardPerimeterEdge> outEdges,
        out int edgeCount,
        float snapTolerancePx = WardEdgeSnapMergePx)
    {
        fillCount = 0;
        edgeCount = 0;
        int n = Math.Min(rects.Length, 48);
        if (n == 0) return;

        // Expand slightly by half snapTolerance for seamless touching-edge union if two squares are nearly flush
        Span<WardSquareRect> snapped = stackalloc WardSquareRect[n];
        for (int i = 0; i < n; i++) snapped[i] = rects[i];

        if (snapTolerancePx > 0.01f)
        {
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    bool yOverlap = snapped[i].MinY < snapped[j].MaxY && snapped[j].MinY < snapped[i].MaxY;
                    if (yOverlap)
                    {
                        float gapRight = snapped[j].MinX - snapped[i].MaxX;
                        if (gapRight > 0f && gapRight <= snapTolerancePx)
                        {
                            float mid = 0.5f * (snapped[i].MaxX + snapped[j].MinX);
                            snapped[i].MaxX = mid;
                            snapped[j].MinX = mid;
                        }
                        float gapLeft = snapped[i].MinX - snapped[j].MaxX;
                        if (gapLeft > 0f && gapLeft <= snapTolerancePx)
                        {
                            float mid = 0.5f * (snapped[j].MaxX + snapped[i].MinX);
                            snapped[j].MaxX = mid;
                            snapped[i].MinX = mid;
                        }
                    }
                    bool xOverlap = snapped[i].MinX < snapped[j].MaxX && snapped[j].MinX < snapped[i].MaxX;
                    if (xOverlap)
                    {
                        float gapBot = snapped[j].MinY - snapped[i].MaxY;
                        if (gapBot > 0f && gapBot <= snapTolerancePx)
                        {
                            float mid = 0.5f * (snapped[i].MaxY + snapped[j].MinY);
                            snapped[i].MaxY = mid;
                            snapped[j].MinY = mid;
                        }
                        float gapTop = snapped[i].MinY - snapped[j].MaxY;
                        if (gapTop > 0f && gapTop <= snapTolerancePx)
                        {
                            float mid = 0.5f * (snapped[j].MaxY + snapped[i].MinY);
                            snapped[j].MaxY = mid;
                            snapped[i].MinY = mid;
                        }
                    }
                }
            }
        }

        // Coordinate compression (at most 96 X coords and 96 Y coords)
        Span<float> xs = stackalloc float[n * 2];
        Span<float> ys = stackalloc float[n * 2];
        for (int i = 0; i < n; i++)
        {
            xs[i * 2] = snapped[i].MinX;
            xs[i * 2 + 1] = snapped[i].MaxX;
            ys[i * 2] = snapped[i].MinY;
            ys[i * 2 + 1] = snapped[i].MaxY;
        }
        xs.Sort();
        ys.Sort();

        int ux = DeduplicateCoords(xs, 0.5f);
        int uy = DeduplicateCoords(ys, 0.5f);
        int cols = ux - 1;
        int rows = uy - 1;
        if (cols <= 0 || rows <= 0) return;

        Span<byte> occ = stackalloc byte[cols * rows];
        occ.Clear();

        for (int r = 0; r < rows; r++)
        {
            float cy = 0.5f * (ys[r] + ys[r + 1]);
            for (int c = 0; c < cols; c++)
            {
                float cx = 0.5f * (xs[c] + xs[c + 1]);
                for (int i = 0; i < n; i++)
                {
                    if (cx >= snapped[i].MinX && cx <= snapped[i].MaxX &&
                        cy >= snapped[i].MinY && cy <= snapped[i].MaxY)
                    {
                        occ[r * cols + c] = 1;
                        break;
                    }
                }
            }
        }

        // 1. Disjoint horizontal fill spans (zero double-alpha overlap!)
        for (int r = 0; r < rows; r++)
        {
            int c = 0;
            while (c < cols)
            {
                while (c < cols && occ[r * cols + c] == 0) c++;
                if (c >= cols) break;
                int start = c;
                while (c < cols && occ[r * cols + c] != 0) c++;
                if (fillCount < outFillSpans.Length)
                {
                    outFillSpans[fillCount++] = new WardFillSpan
                    {
                        MinX = xs[start],
                        MinY = ys[r],
                        MaxX = xs[c],
                        MaxY = ys[r + 1]
                    };
                }
            }
        }

        // 2. Merged horizontal outer edges (top & bottom of occupied regions; shared internal edges vanish!)
        for (int r = 0; r < rows; r++)
        {
            // Top outer edges (row r occupied, row r-1 empty)
            int c = 0;
            while (c < cols)
            {
                while (c < cols && !(occ[r * cols + c] != 0 && (r == 0 || occ[(r - 1) * cols + c] == 0))) c++;
                if (c >= cols) break;
                int start = c;
                while (c < cols && occ[r * cols + c] != 0 && (r == 0 || occ[(r - 1) * cols + c] == 0)) c++;
                if (edgeCount < outEdges.Length)
                    outEdges[edgeCount++] = new WardPerimeterEdge { X0 = xs[start], Y0 = ys[r], X1 = xs[c], Y1 = ys[r], IsHorizontal = 1, NormalSign = 0 };
            }

            // Bottom outer edges (row r occupied, row r+1 empty)
            c = 0;
            while (c < cols)
            {
                while (c < cols && !(occ[r * cols + c] != 0 && (r == rows - 1 || occ[(r + 1) * cols + c] == 0))) c++;
                if (c >= cols) break;
                int start = c;
                while (c < cols && occ[r * cols + c] != 0 && (r == rows - 1 || occ[(r + 1) * cols + c] == 0)) c++;
                if (edgeCount < outEdges.Length)
                    outEdges[edgeCount++] = new WardPerimeterEdge { X0 = xs[start], Y0 = ys[r + 1], X1 = xs[c], Y1 = ys[r + 1], IsHorizontal = 1, NormalSign = 1 };
            }
        }

        // 3. Merged vertical outer edges (left & right of occupied regions; shared internal edges vanish!)
        for (int c = 0; c < cols; c++)
        {
            // Left outer edges
            int r = 0;
            while (r < rows)
            {
                while (r < rows && !(occ[r * cols + c] != 0 && (c == 0 || occ[r * cols + (c - 1)] == 0))) r++;
                if (r >= rows) break;
                int start = r;
                while (r < rows && occ[r * cols + c] != 0 && (c == 0 || occ[r * cols + (c - 1)] == 0)) r++;
                if (edgeCount < outEdges.Length)
                    outEdges[edgeCount++] = new WardPerimeterEdge { X0 = xs[c], Y0 = ys[start], X1 = xs[c], Y1 = ys[r], IsHorizontal = 0, NormalSign = 0 };
            }

            // Right outer edges
            r = 0;
            while (r < rows)
            {
                while (r < rows && !(occ[r * cols + c] != 0 && (c == cols - 1 || occ[r * cols + (c + 1)] == 0))) r++;
                if (r >= rows) break;
                int start = r;
                while (r < rows && occ[r * cols + c] != 0 && (c == cols - 1 || occ[r * cols + (c + 1)] == 0)) r++;
                if (edgeCount < outEdges.Length)
                    outEdges[edgeCount++] = new WardPerimeterEdge { X0 = xs[c + 1], Y0 = ys[start], X1 = xs[c + 1], Y1 = ys[r], IsHorizontal = 0, NormalSign = 1 };
            }
        }
    }

    private static int DeduplicateCoords(Span<float> sorted, float eps)
    {
        if (sorted.Length == 0) return 0;
        int w = 1;
        for (int i = 1; i < sorted.Length; i++)
        {
            if (sorted[i] - sorted[w - 1] > eps)
                sorted[w++] = sorted[i];
        }
        return w;
    }
}
