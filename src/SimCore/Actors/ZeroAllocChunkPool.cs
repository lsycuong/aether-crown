using System;
using System.Threading;

namespace AetherCrown.SimCore.Actors;

/// <summary>
/// Zero-allocation persistent worker-thread dispatcher for parallel actor chunks (> 512 units),
/// avoiding per-tick Parallel.For Task/RangeManager heap allocations.
/// </summary>
internal static class ZeroAllocChunkPool
{
    private static readonly int s_workerCount = Math.Clamp(Environment.ProcessorCount - 1, 1, 7);
    private static readonly AutoResetEvent[] s_wakeEvents = CreateEvents(s_workerCount);
    private static readonly AutoResetEvent s_doneEvent = new(false);
    private static int s_busy;
    private static int s_numChunks;
    private static int s_cursor;
    private static int s_remainingWorkers;
    private static ActorMotionStore? s_store;
    private static Action<ActorMotionStore, int>? s_callback;

    static ZeroAllocChunkPool()
    {
        for (int w = 0; w < s_workerCount; w++)
        {
            int workerId = w;
            var thread = new Thread(() => WorkerLoop(workerId))
            {
                IsBackground = true,
                Name = $"AcMotionWorker_{workerId}"
            };
            thread.Start();
        }
    }

    private static AutoResetEvent[] CreateEvents(int n)
    {
        var arr = new AutoResetEvent[n];
        for (int i = 0; i < n; i++) arr[i] = new AutoResetEvent(false);
        return arr;
    }

    private static void WorkerLoop(int workerId)
    {
        AutoResetEvent wake = s_wakeEvents[workerId];
        while (true)
        {
            wake.WaitOne();
            ActorMotionStore? store = s_store;
            Action<ActorMotionStore, int>? cb = s_callback;
            int total = s_numChunks;
            if (store != null && cb != null)
            {
                while (true)
                {
                    int c = Interlocked.Increment(ref s_cursor) - 1;
                    if (c >= total) break;
                    cb(store, c);
                }
            }
            if (Interlocked.Decrement(ref s_remainingWorkers) == 0)
                s_doneEvent.Set();
        }
    }

    public static void Dispatch(int numChunks, ActorMotionStore store, Action<ActorMotionStore, int> callback)
    {
        if (numChunks <= 1 || Interlocked.CompareExchange(ref s_busy, 1, 0) != 0)
        {
            for (int c = 0; c < numChunks; c++) callback(store, c);
            return;
        }

        int activeWorkers = Math.Min(s_workerCount, numChunks - 1);
        s_store = store;
        s_callback = callback;
        s_numChunks = numChunks;
        s_cursor = 0;
        Volatile.Write(ref s_remainingWorkers, activeWorkers);

        for (int w = 0; w < activeWorkers; w++)
            s_wakeEvents[w].Set();

        while (true)
        {
            int c = Interlocked.Increment(ref s_cursor) - 1;
            if (c >= numChunks) break;
            callback(store, c);
        }

        for (int spins = 0; spins < 512 && Volatile.Read(ref s_remainingWorkers) > 0; spins++)
            Thread.SpinWait(32);

        // Wait unconditionally so the single worker-done signal is always consumed before leaving Dispatch.
        s_doneEvent.WaitOne();

        s_store = null;
        s_callback = null;
        Volatile.Write(ref s_busy, 0);
    }
}
