using System;
using System.Diagnostics;

namespace AetherCrown;

public enum PerfScope : byte
{
    Sim = 0,
    Ai = 1,
    MeshSync = 2,
    Overlay = 3,
    MapAnim = 4,
    Fog = 5,
    Minimap = 6,
    Vfx = 7,
    Hud = 8,
    Count = 9
}

public readonly record struct PerfSnapshot(
    int SampleCount,
    double Fps,
    double AvgMs,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double MaxMs,
    double SimMs,
    double AiMs,
    double MeshSyncMs,
    double OverlayMs,
    double MapAnimMs,
    double FogMs,
    double MinimapMs,
    double VfxMs,
    double HudMs,
    int GcGen0Delta,
    int GcGen1Delta,
    int GcGen2Delta,
    int TotalGcGen0,
    int TotalGcGen1,
    int TotalGcGen2);

/// <summary>
/// Zero-allocation runtime frame-time &amp; subsystem profiler driven by Stopwatch ticks.
/// </summary>
public static class RwFrameProfiler
{
    private const int WindowCapacity = 300;
    private static readonly double InvFreqMs = 1000.0 / Stopwatch.Frequency;

    private static readonly double[] _frameMsRing = new double[WindowCapacity];
    private static readonly double[] _sortScratch = new double[WindowCapacity];
    private static readonly double[] _scopeRing = new double[(int)PerfScope.Count * WindowCapacity];
    private static readonly double[] _curFrameScopeMs = new double[(int)PerfScope.Count];

    private static int _ringCursor;
    private static int _ringCount;
    private static long _lastFrameTimestamp;
    private static int _baseGen0;
    private static int _baseGen1;
    private static int _baseGen2;
    private static int _stageStartGen0;
    private static int _stageStartGen1;
    private static int _stageStartGen2;

    public static bool Enabled { get; set; }

    public static void ResetSessionBaseline()
    {
        _ringCursor = 0;
        _ringCount = 0;
        _lastFrameTimestamp = 0;
        Array.Clear(_curFrameScopeMs);
        _baseGen0 = GC.CollectionCount(0);
        _baseGen1 = GC.CollectionCount(1);
        _baseGen2 = GC.CollectionCount(2);
        _stageStartGen0 = _baseGen0;
        _stageStartGen1 = _baseGen1;
        _stageStartGen2 = _baseGen2;
    }

    public static void BeginStageWindow()
    {
        _ringCursor = 0;
        _ringCount = 0;
        _lastFrameTimestamp = 0;
        Array.Clear(_curFrameScopeMs);
        _stageStartGen0 = GC.CollectionCount(0);
        _stageStartGen1 = GC.CollectionCount(1);
        _stageStartGen2 = GC.CollectionCount(2);
    }

    public static long BeginScope() => Enabled ? Stopwatch.GetTimestamp() : 0L;

    public static void EndScope(PerfScope scope, long startTimestamp)
    {
        if (!Enabled || startTimestamp == 0L) return;
        double ms = (Stopwatch.GetTimestamp() - startTimestamp) * InvFreqMs;
        _curFrameScopeMs[(int)scope] += ms;
    }

    public static void MarkFrameEnd()
    {
        if (!Enabled)
        {
            _lastFrameTimestamp = 0;
            return;
        }

        long now = Stopwatch.GetTimestamp();
        if (_lastFrameTimestamp != 0L)
        {
            double frameMs = (now - _lastFrameTimestamp) * InvFreqMs;
            int idx = _ringCursor;
            _frameMsRing[idx] = frameMs;
            int nScopes = (int)PerfScope.Count;
            for (int s = 0; s < nScopes; s++)
                _scopeRing[s * WindowCapacity + idx] = _curFrameScopeMs[s];

            _ringCursor = (idx + 1) % WindowCapacity;
            if (_ringCount < WindowCapacity) _ringCount++;
        }

        _lastFrameTimestamp = now;
        Array.Clear(_curFrameScopeMs);
    }

    public static PerfSnapshot CaptureSnapshot()
    {
        int n = _ringCount;
        int g0 = GC.CollectionCount(0);
        int g1 = GC.CollectionCount(1);
        int g2 = GC.CollectionCount(2);
        if (n == 0)
        {
            return new PerfSnapshot(
                0, 0, 0, 0, 0, 0, 0,
                0, 0, 0, 0, 0, 0, 0, 0, 0,
                g0 - _stageStartGen0, g1 - _stageStartGen1, g2 - _stageStartGen2,
                g0 - _baseGen0, g1 - _baseGen1, g2 - _baseGen2);
        }

        double sum = 0.0;
        double max = 0.0;
        for (int i = 0; i < n; i++)
        {
            double v = _frameMsRing[i];
            _sortScratch[i] = v;
            sum += v;
            if (v > max) max = v;
        }

        Array.Sort(_sortScratch, 0, n);
        double avg = sum / n;
        double p50 = _sortScratch[(int)Math.Clamp((n - 1) * 0.50, 0, n - 1)];
        double p95 = _sortScratch[(int)Math.Clamp((n - 1) * 0.95, 0, n - 1)];
        double p99 = _sortScratch[(int)Math.Clamp((n - 1) * 0.99, 0, n - 1)];
        double fps = avg > 0.001 ? 1000.0 / avg : 0.0;

        Span<double> scopeAvgs = stackalloc double[(int)PerfScope.Count];
        for (int s = 0; s < (int)PerfScope.Count; s++)
        {
            double sSum = 0.0;
            int baseOff = s * WindowCapacity;
            for (int i = 0; i < n; i++)
                sSum += _scopeRing[baseOff + i];
            scopeAvgs[s] = sSum / n;
        }

        return new PerfSnapshot(
            n, fps, avg, p50, p95, p99, max,
            scopeAvgs[(int)PerfScope.Sim],
            scopeAvgs[(int)PerfScope.Ai],
            scopeAvgs[(int)PerfScope.MeshSync],
            scopeAvgs[(int)PerfScope.Overlay],
            scopeAvgs[(int)PerfScope.MapAnim],
            scopeAvgs[(int)PerfScope.Fog],
            scopeAvgs[(int)PerfScope.Minimap],
            scopeAvgs[(int)PerfScope.Vfx],
            scopeAvgs[(int)PerfScope.Hud],
            g0 - _stageStartGen0, g1 - _stageStartGen1, g2 - _stageStartGen2,
            g0 - _baseGen0, g1 - _baseGen1, g2 - _baseGen2);
    }
}
