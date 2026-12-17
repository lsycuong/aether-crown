using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using AetherCrown.Map;

namespace AetherCrown.Pathing;

/// <summary>
/// Multi-threaded Flow-Field solver & LRU cache.
/// Workers run Dijkstra integration on thread-local pre-allocated buffers (zero GC churn)
/// with strict anti-corner-cutting and clearance preference gradient smoothing.
/// </summary>
public sealed partial class FlowFieldCache : IDisposable
{
    public const int MaxCachedFields = 1536;
    private const int MaxPooledBuffers = 512;

    private readonly record struct FieldKey(MovementType Layer, int GoalX, int GoalY, int Version);

    private sealed class WorkerScratch
    {
        public int[] Dist = Array.Empty<int>();
        public int[] HeapNodes = Array.Empty<int>();
        public int[] HeapCosts = Array.Empty<int>();

        public void EnsureCapacity(int tileCount)
        {
            if (Dist.Length < tileCount)
            {
                Dist = new int[tileCount];
                HeapNodes = new int[tileCount * 2 + 16];
                HeapCosts = new int[tileCount * 2 + 16];
            }
        }
    }

    [ThreadStatic]
    private static WorkerScratch? t_syncScratch;

    private readonly PathLayerGrid[] _layers;
    private readonly Dictionary<FieldKey, FlowField> _cache = new();
    private readonly ConcurrentDictionary<int, FlowField> _byId = new();
    private readonly object _cacheLock = new();
    private readonly ConcurrentQueue<FlowField> _playerQueue = new();
    private readonly ConcurrentQueue<FlowField> _aiQueue = new();
    private readonly SemaphoreSlim _workSignal = new(0);
    private readonly Queue<(byte[] Dir, long RetiredTick)> _bufferPool = new();
    private readonly List<Thread> _workers = new();

    private int _nextId = 1;
    private long _tickCounter;
    private long _totalSolved;
    private long _totalEvicted;
    private int _inFlightCount;
    private volatile bool _disposed;

    public long TotalSolvedCount => Interlocked.Read(ref _totalSolved);
    public long TotalEvictedCount => Interlocked.Read(ref _totalEvicted);

    private readonly int _localWindowSize;

    public int CachedCount { get { lock (_cacheLock) return _cache.Count; } }
    public int WorkerCount => _workers.Count;
    public bool DeterministicSync { get; set; }
    public int LocalWindowSize => _localWindowSize;

    public FlowFieldCache(PathLayerGrid[] layers, int workerCount = 0, int localWindowSize = 0)
    {
        _layers = layers;
        _localWindowSize = localWindowSize;
        int threads = workerCount > 0 ? workerCount : Math.Clamp(Environment.ProcessorCount - 2, 2, 6);
        for (int i = 0; i < threads; i++)
        {
            var t = new Thread(WorkerLoop) { IsBackground = true, Name = $"FlowFieldWorker-{i}" };
            t.Start();
            _workers.Add(t);
        }
    }

    public void AdvanceTick() => Interlocked.Increment(ref _tickCounter);

    public FlowField? GetById(int fieldId)
    {
        if (fieldId <= 0 || !_byId.TryGetValue(fieldId, out FlowField? ff))
            return null;
        long t = Volatile.Read(ref _tickCounter);
        if (Volatile.Read(ref ff.LastUsedTick) != t)
            Volatile.Write(ref ff.LastUsedTick, t);
        return ff;
    }

    public FlowField RequestOrGet(MovementType layerType, int goalX, int goalY, bool waitIfPending = false, bool highPriority = false)
    {
        PathLayerGrid layer = _layers[(int)layerType];
        goalX = Math.Clamp(goalX, 0, layer.Width - 1);
        goalY = Math.Clamp(goalY, 0, layer.Height - 1);

        var key = new FieldKey(layerType, goalX, goalY, layer.Version);
        FlowField? field;
        bool needEnqueue = false;
        bool promoteQueued = false;
        long curTick = Interlocked.Read(ref _tickCounter);
        bool useWindow = _localWindowSize > 0 && (layer.Width > _localWindowSize || layer.Height > _localWindowSize);
        int fieldW = useWindow ? Math.Min(_localWindowSize, layer.Width) : layer.Width;
        int fieldH = useWindow ? Math.Min(_localWindowSize, layer.Height) : layer.Height;
        int originX = useWindow ? Math.Clamp(goalX - (fieldW >> 1), 0, Math.Max(0, layer.Width - fieldW)) : 0;
        int originY = useWindow ? Math.Clamp(goalY - (fieldH >> 1), 0, Math.Max(0, layer.Height - fieldH)) : 0;
        int expectedLen = fieldW * fieldH;

        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out field))
            {
                field.LastUsedTick = curTick;
                if (highPriority && !field.IsReady && field.TryMarkUrgent())
                    promoteQueued = true;
            }
            else
            {
                if (_cache.Count >= MaxCachedFields)
                    EvictOldestLocked(curTick, expectedLen);

                byte[]? pooledDir = null;
                while (_bufferPool.Count > 0)
                {
                    var head = _bufferPool.Peek();
                    if (head.Dir.Length != expectedLen)
                    {
                        _bufferPool.Dequeue();
                        continue;
                    }
                    if (head.RetiredTick > 0 && curTick - head.RetiredTick < 1)
                        break;
                    _bufferPool.Dequeue();
                    pooledDir = head.Dir;
                    break;
                }

                int id = _nextId++;
                field = new FlowField(id, layerType, goalX, goalY, fieldW, fieldH, layer.Version, pooledDir, originX, originY, useWindow)
                {
                    LastUsedTick = curTick
                };
                if (highPriority)
                    field.TryMarkUrgent();
                _cache[key] = field;
                _byId[id] = field;
                needEnqueue = true;
            }
        }

        bool syncWait = waitIfPending || DeterministicSync;
        if (needEnqueue)
        {
            if (syncWait)
            {
                if (field.TryBeginSolve())
                    SolveField(field, layer, t_syncScratch ??= new WorkerScratch());
            }
            else
            {
                Interlocked.Increment(ref _inFlightCount);
                (highPriority ? _playerQueue : _aiQueue).Enqueue(field);
                _workSignal.Release();
            }
        }
        else if (promoteQueued && !syncWait)
        {
            Interlocked.Increment(ref _inFlightCount);
            _playerQueue.Enqueue(field);
            _workSignal.Release();
        }
        else if (syncWait && !field.IsReady)
        {
            SpinWait sw = default;
            while (!field.IsReady && !_disposed)
                sw.SpinOnce();
        }

        return field;
    }

    public void FlushPending()
    {
        if (Volatile.Read(ref _inFlightCount) <= 0) return;
        WorkerScratch scratch = t_syncScratch ??= new WorkerScratch();
        SpinWait sw = default;
        while (Volatile.Read(ref _inFlightCount) > 0 && !_disposed)
        {
            if (_playerQueue.TryDequeue(out FlowField? field) || _aiQueue.TryDequeue(out field))
            {
                try
                {
                    if (!field.IsReady && _byId.ContainsKey(field.Id) && field.TryBeginSolve())
                        SolveField(field, _layers[(int)field.LayerType], scratch);
                }
                finally
                {
                    Interlocked.Decrement(ref _inFlightCount);
                }
            }
            else
            {
                sw.SpinOnce();
            }
        }
    }

    public void Clear()
    {
        FlushPending();
        long curTick = Interlocked.Read(ref _tickCounter);
        lock (_cacheLock)
        {
            foreach (var kv in _cache)
                TryRecycleFieldLocked(kv.Value, curTick, kv.Value.DirPacked.Length);
            _cache.Clear();
            _byId.Clear();
        }
    }

    private void EvictOldestLocked(long curTick, int expectedLen)
    {
        FieldKey oldestKey = default;
        FlowField? oldestField = null;
        long oldestTick = long.MaxValue;
        int oldestId = -1;

        foreach (var kv in _cache)
        {
            long used = Volatile.Read(ref kv.Value.LastUsedTick);
            if (used < oldestTick)
            {
                oldestTick = used;
                oldestKey = kv.Key;
                oldestField = kv.Value;
                oldestId = kv.Value.Id;
            }
        }

        if (oldestField != null)
        {
            Interlocked.Increment(ref _totalEvicted);
            _cache.Remove(oldestKey);
            if (oldestId > 0) _byId.TryRemove(oldestId, out _);
            TryRecycleFieldLocked(oldestField, curTick, expectedLen);
        }
    }

    private void TryRecycleFieldLocked(FlowField field, long curTick, int expectedLen)
    {
        if (field.DirPacked.Length != expectedLen || _bufferPool.Count >= MaxPooledBuffers) return;
        if (field.IsReady)
        {
            field.IsReady = false;
            _bufferPool.Enqueue((field.DirPacked, curTick));
        }
        else if (field.TryCancelBeforeSolve())
        {
            _bufferPool.Enqueue((field.DirPacked, 0L));
        }
    }

    private void WorkerLoop()
    {
        var scratch = new WorkerScratch();
        while (!_disposed)
        {
            try
            {
                _workSignal.Wait();
            }
            catch (ObjectDisposedException)
            {
                break;
            }

            if (_disposed) break;

            if (_playerQueue.TryDequeue(out FlowField? field) || _aiQueue.TryDequeue(out field))
            {
                try
                {
                    if (!field.IsReady && _byId.ContainsKey(field.Id) && field.TryBeginSolve())
                    {
                        PathLayerGrid layer = _layers[(int)field.LayerType];
                        SolveField(field, layer, scratch);
                    }
                }
                finally
                {
                    Interlocked.Decrement(ref _inFlightCount);
                }
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _workSignal.Release(_workers.Count + 4);
        foreach (Thread t in _workers)
        {
            if (t.IsAlive) t.Join(300);
        }
        _workSignal.Dispose();
    }
}
