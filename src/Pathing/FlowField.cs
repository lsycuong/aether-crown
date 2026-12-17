using System;
using System.Runtime.CompilerServices;
using System.Threading;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

/// <summary>
/// Baked Flow-Field mirroring Aether Crown's gameFramework.k.g / k.f / k.h:
/// stores exact 8-direction parent pointers (0 = goal/unvisited, 1..8 = parent step dir)
/// computed by k.o.g() Dijkstra with turn + clearance penalties, sampled with 3-step lookahead.
/// </summary>
public sealed class FlowField
{
    private const float InvSqrt2 = 0.70710678f;

    // Exact Java k.f.a(byte, Point) 8-direction table (index 0..7 -> outward expansion from goal)
    internal static readonly int[] ExpandDx = { 1, 1, 0, -1, -1, -1, 0, 1 };
    internal static readonly int[] ExpandDy = { 0, 1, 1, 1, 0, -1, -1, -1 };

    // Step toward goal for DirPacked code 0..8 (negation of ExpandDx/Dy for code-1, matching k.h.a)
    internal static readonly int[] GoalStepDx = { 0, -1, -1, 0, 1, 1, 1, 0, -1 };
    internal static readonly int[] GoalStepDy = { 0, 0, -1, -1, -1, 0, 1, 1, 1 };
    private static readonly float[] GoalNormVx = { 0f, -1f, -InvSqrt2, 0f, InvSqrt2, 1f, InvSqrt2, 0f, -InvSqrt2 };
    private static readonly float[] GoalNormVy = { 0f, 0f, -InvSqrt2, -1f, -InvSqrt2, 0f, InvSqrt2, 1f, InvSqrt2 };

    public int Id { get; }
    public MovementType LayerType { get; }
    public int GoalTileX { get; }
    public int GoalTileY { get; }
    public int OriginX { get; }
    public int OriginY { get; }
    public int Width { get; }
    public int Height { get; }
    public int LayerVersion { get; }
    public bool IsLocalWindow { get; }

    public volatile bool IsReady;
    public long LastUsedTick;
    private int _solveState;
    private int _urgentQueued;

    /// <summary>
    /// Exact Java k.g.e[] direction byte per tile: 0 = goal/unreachable, 1..8 = outward expansion dir + 1.
    /// Walking by (GoalStepDx[code], GoalStepDy[code]) monotonically descends to the goal.
    /// </summary>
    public readonly byte[] DirPacked;

    internal bool TryBeginSolve() => Interlocked.CompareExchange(ref _solveState, 1, 0) == 0;
    internal bool TryCancelBeforeSolve() => Interlocked.CompareExchange(ref _solveState, 2, 0) == 0;
    internal bool TryMarkUrgent() => Interlocked.CompareExchange(ref _urgentQueued, 1, 0) == 0;

    public FlowField(
        int id,
        MovementType layerType,
        int goalX,
        int goalY,
        int width,
        int height,
        int layerVersion,
        byte[]? pooledDir = null,
        int originX = 0,
        int originY = 0,
        bool isLocalWindow = false)
    {
        Id = id;
        LayerType = layerType;
        GoalTileX = goalX;
        GoalTileY = goalY;
        OriginX = originX;
        OriginY = originY;
        Width = width;
        Height = height;
        LayerVersion = layerVersion;
        IsLocalWindow = isLocalWindow;

        int len = width * height;
        DirPacked = pooledDir != null && pooledDir.Length == len ? pooledDir : new byte[len];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool ContainsTile(int tx, int ty)
        => (uint)(tx - OriginX) < (uint)Width && (uint)(ty - OriginY) < (uint)Height;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static byte EncodeVector(float dx, float dy)
    {
        int sx = dx > 0.35f ? 1 : (dx < -0.35f ? -1 : 0);
        int sy = dy > 0.35f ? 1 : (dy < -0.35f ? -1 : 0);
        if (sx == 0 && sy == 0) return 0;
        // Find code 1..8 whose GoalStep matches (sx, sy)
        for (byte c = 1; c <= 8; c++)
            if (GoalStepDx[c] == sx && GoalStepDy[c] == sy)
                return c;
        return 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySampleStep(int tx, int ty, out int stepX, out int stepY)
    {
        int lx = tx - OriginX;
        int ly = ty - OriginY;
        if (!IsReady || (uint)lx >= (uint)Width || (uint)ly >= (uint)Height)
        {
            stepX = 0;
            stepY = 0;
            return false;
        }

        byte code = DirPacked[ly * Width + lx];
        if (code == 0 || code > 8)
        {
            stepX = 0;
            stepY = 0;
            return false;
        }

        stepX = GoalStepDx[code];
        stepY = GoalStepDy[code];
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySampleDirection(int tx, int ty, out float vx, out float vy)
    {
        int lx = tx - OriginX;
        int ly = ty - OriginY;
        if (!IsReady || (uint)lx >= (uint)Width || (uint)ly >= (uint)Height)
        {
            vx = 0f;
            vy = 0f;
            return false;
        }

        byte code = DirPacked[ly * Width + lx];
        if (code == 0 || code > 8)
        {
            vx = 0f;
            vy = 0f;
            return false;
        }

        vx = GoalNormVx[code];
        vy = GoalNormVy[code];
        return true;
    }

    /// <summary>
    /// Exact Java gameFramework.k.h.a(am) 3-step parent-pointer lookahead:
    /// walks up to 3 steps along DirPacked (stopping at goal or if corner would clip a wall)
    /// and returns the unit vector from (px, py) to the lookahead tile center.
    /// </summary>
    public bool TrySampleLookaheadDirection(
        PathLayerGrid layer,
        int curTx,
        int curTy,
        float px,
        float py,
        int tileW,
        int tileH,
        out float vx,
        out float vy,
        out int stepX,
        out int stepY)
    {
        if (!TrySampleStep(curTx, curTy, out int s1x, out int s1y))
        {
            if (curTx == GoalTileX && curTy == GoalTileY)
            {
                vx = 0f; vy = 0f; stepX = 0; stepY = 0;
                return false;
            }

            // If pushed onto a border/impassable tile, sample an adjacent valid tile with a flow vector
            for (int oy = -1; oy <= 1; oy++)
            {
                for (int ox = -1; ox <= 1; ox++)
                {
                    if (ox == 0 && oy == 0) continue;
                    int nx = curTx + ox, ny = curTy + oy;
                    if (!layer.IsPassable(nx, ny)) continue;
                    if (ox != 0 && oy != 0 && (!layer.IsPassable(nx, curTy) || !layer.IsPassable(curTx, ny))) continue;
                    if (!TrySampleStep(nx, ny, out _, out _)) continue;
                    float dx = (nx + 0.5f) * tileW - px;
                    float dy = (ny + 0.5f) * tileH - py;
                    float mag = MathF.Sqrt(dx * dx + dy * dy);
                    if (mag > 0.001f)
                    {
                        vx = dx / mag; vy = dy / mag; stepX = ox; stepY = oy;
                        return true;
                    }
                }
            }

            vx = 0f; vy = 0f; stepX = 0; stepY = 0;
            return false;
        }

        stepX = s1x;
        stepY = s1y;

        // Walk up to 3 parent steps (Java k.h.a(am): step1 -> step2 -> step3)
        bool open3 = layer.Clearance.Length > 0 && layer.Clearance[curTy * layer.Width + curTx] >= 4;
        int lx = curTx + s1x;
        int ly = curTy + s1y;

        for (int s = 1; s < 3; s++)
        {
            if (lx == GoalTileX && ly == GoalTileY) break;
            if (!TrySampleStep(lx, ly, out int sx, out int sy)) break;
            int nx = lx + sx, ny = ly + sy;
            if (!open3 && !IsTileBoxPassable(layer, curTx, curTy, nx, ny)) break;
            lx = nx;
            ly = ny;
        }

        float tx = (lx + 0.5f) * tileW - px;
        float ty = (ly + 0.5f) * tileH - py;
        float dist = MathF.Sqrt(tx * tx + ty * ty);
        if (dist > 0.001f)
        {
            vx = tx / dist;
            vy = ty / dist;
            return true;
        }

        byte code = DirPacked[(curTy - OriginY) * Width + (curTx - OriginX)];
        vx = GoalNormVx[code];
        vy = GoalNormVy[code];
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsStepPassable(PathLayerGrid layer, int tx, int ty, int sx, int sy)
        => (sx == 0 && sy == 0) ||
           (layer.IsPassable(tx + sx, ty + sy) &&
            (sx == 0 || sy == 0 || (layer.IsPassable(tx + sx, ty) && layer.IsPassable(tx, ty + sy))));

    public static bool IsTileBoxPassable(PathLayerGrid layer, int x0, int y0, int x1, int y1)
    {
        int minX = Math.Min(x0, x1), maxX = Math.Max(x0, x1);
        int minY = Math.Min(y0, y1), maxY = Math.Max(y0, y1);
        if (minX < 0 || minY < 0 || maxX >= layer.Width || maxY >= layer.Height) return false;
        for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
                if (!layer.IsPassable(x, y)) return false;
        return true;
    }

    public static bool IsDirectRayClear(PathLayerGrid layer, int x0, int y0, int x1, int y1, int maxSteps = 12)
    {
        if (!layer.IsPassable(x0, y0)) return false;
        int dx = Math.Abs(x1 - x0);
        int dy = Math.Abs(y1 - y0);
        int sx = x1 >= x0 ? 1 : -1;
        int sy = y1 >= y0 ? 1 : -1;
        int err = dx - dy;
        int cx = x0, cy = y0;

        for (int i = 0; i < maxSteps && (cx != x1 || cy != y1); i++)
        {
            int e2 = err << 1;
            bool stepX = e2 > -dy;
            bool stepY = e2 < dx;
            int nx = stepX ? cx + sx : cx;
            int ny = stepY ? cy + sy : cy;
            if (stepX && stepY && (!layer.IsPassable(nx, cy) || !layer.IsPassable(cx, ny)))
                return false;
            if (!layer.IsPassable(nx, ny))
                return false;
            if (stepX) err -= dy;
            if (stepY) err += dx;
            cx = nx;
            cy = ny;
        }
        return true;
    }
}
