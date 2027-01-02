/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using Jitter2.Unmanaged;

namespace Jitter2.Parallelization;

/// <summary>
/// Runs independent jobs and cooperating workers on reusable threads and the caller.
/// </summary>
/// <remarks>
/// Worlds sharing a pool can step concurrently. The pool runs one dispatch at a time,
/// so a worker group always has all its participants. Do not dispatch recursively to
/// the same pool from a callback. Dispose private pools after their last use.
/// </remarks>
public sealed class JitterThreadPool : IParallelExecutor, IDisposable
{
    /// <summary>The fraction of available processors used to suggest a thread count.</summary>
    public const float ThreadsPerProcessor = 0.9f;

    /// <summary>Suggested total thread count, including the caller.</summary>
    public static int ThreadCountSuggestion => Math.Max((int)(Environment.ProcessorCount * ThreadsPerProcessor), 1);

    private static int InitialThreadCount()
    {
#if !NET9_0_OR_GREATER
        // Avoid debugger hangs on older runtimes. See dotnet/runtime#95555.
        if (!OperatingSystem.IsWindows() && Debugger.IsAttached) return 1;
#endif
        return ThreadCountSuggestion;
    }

    /// <summary>The process-wide default pool. Its worker threads start on first use.</summary>
    public static JitterThreadPool Shared { get; } = new(InitialThreadCount());

    // Only the submitting thread holds dispatchLock, from publication through completion.
    // The short stateLock also lets other worlds begin and end their serial phases while
    // this pool is busy. No callback runs under stateLock.
    private readonly object dispatchLock = new();
    private readonly object stateLock = new();
    private int activeSteps;
    private bool dispatching;
    private bool disposed;
    private volatile int threadCount;
    private volatile bool keepWorkersAwake;

    // A synchronous dispatch keeps its caller's pool alive until all callbacks return.
    // Follow this chain to detect recursive dispatch even through another pool.
    [ThreadStatic] private static JitterThreadPool? executingPool;
    private JitterThreadPool? callerPool;

    private readonly ManualResetEventSlim awake = new(false);
    private Thread[] threads = [];
    private ConcurrentQueue<int>[] queues = [];
    private volatile bool running;

    // Both dispatch modes publish one action. Jobs take indices from the queues.
    // Cooperating workers each use their own index and bypass the queues entirely.
    private Action<int>? callback;
    private MemoryHelper.IsolatedInt remaining;
    private ExceptionDispatchInfo? capturedException;

    // The ticket publishes the loop sequence and participant count in one atomic read.
    // Workers outside a smaller group park across consecutive loops so they don't
    // compete with the participants for processor time.
    private long workerLoopTicket = 1L << 32;
    private readonly object parkLock = new();
    private long parkTicket;
    private int parkedFrom = int.MaxValue;

    /// <summary>Creates a private pool. The caller counts as one thread.</summary>
    /// <param name="threadCount">Total number of threads. Use one to run only on the caller.</param>
    public JitterThreadPool(int threadCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threadCount, 1);
        this.threadCount = threadCount;
    }

    /// <inheritdoc/>
    public int ThreadCount => threadCount;

    /// <summary>
    /// Keep workers awake between steps to reduce wake-up latency at the cost of higher CPU usage.
    /// By default, workers pause when the pool becomes idle.
    /// </summary>
    public bool KeepWorkersAwake
    {
        get => keepWorkersAwake;
        set
        {
            lock (stateLock)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                keepWorkersAwake = value;
                PauseIfIdle();
            }
        }
    }

    /// <summary>Whether the pool has requested its idle workers to pause.</summary>
    public bool IsPaused => !awake.IsSet;

    /// <summary>
    /// Changes the total thread count between steps. Stops the old workers and starts
    /// replacements on the next use. The count includes the caller.
    /// </summary>
    public void ChangeThreadCount(int numThreads)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(numThreads, 1);
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (numThreads == threadCount) return;
            StopWorkers();
            threadCount = numThreads;
        }
    }

    /// <summary>Stops and joins all workers of a private pool.</summary>
    /// <exception cref="InvalidOperationException">
    /// This is the shared pool, or a step or dispatch is still active.
    /// </exception>
    public void Dispose()
    {
        if (ReferenceEquals(this, Shared)) throw new InvalidOperationException("The shared pool cannot be disposed.");
        lock (stateLock)
        {
            if (disposed) return;
            StopWorkers();
            awake.Dispose();
            disposed = true;
        }
    }

    private void WakeWorkers()
    {
        if (queues.Length == 0) StartWorkers();
        awake.Set();
    }

    // Keep thread startup and its closures off the per-step path. Capture the ticket
    // before starting each thread so even a late starter sees the first worker dispatch.
    private void StartWorkers()
    {
        var newQueues = new ConcurrentQueue<int>[threadCount];
        for (int i = 0; i < newQueues.Length; i++) newQueues[i] = new ConcurrentQueue<int>();
        threads = new Thread[threadCount - 1];
        queues = newQueues;
        running = true;
        long seen = Volatile.Read(ref workerLoopTicket);
        try
        {
            for (int i = 0; i < threads.Length; i++)
            {
                int index = i + 1;
                var thread = new Thread(() => ThreadProc(index, seen)) { IsBackground = true };
                // Long-lived workers must not retain the first step's execution context.
                thread.UnsafeStart();
                threads[i] = thread;
            }
        }
        catch
        {
            StopWorkers();
            throw;
        }
    }

    private void StopWorkers()
    {
        if (activeSteps != 0 || dispatching)
            throw new InvalidOperationException("Cannot stop workers during a step or dispatch.");

        running = false;
        awake.Set();
        UnparkWorkers();
        foreach (var thread in threads) thread?.Join();
        threads = [];
        queues = [];
        awake.Reset();
    }

    /// <inheritdoc/>
    public void BeginStep()
    {
        ThrowIfNested();
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (activeSteps == 0) WakeWorkers();
            activeSteps++;
        }
    }

    /// <inheritdoc/>
    public void EndStep()
    {
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (activeSteps == 0) throw new InvalidOperationException("No step is active.");
            activeSteps--;
            PauseIfIdle();
        }
    }

    private void PauseIfIdle()
    {
        if (activeSteps == 0 && !dispatching && !keepWorkersAwake) awake.Reset();
    }

    /// <summary>Wakes the workers before the next dispatch.</summary>
    public void ResumeWorkers()
    {
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            WakeWorkers();
        }
    }

    /// <summary>Pauses idle workers. Active steps and dispatches keep their workers awake.</summary>
    public void PauseWorkers()
    {
        lock (stateLock)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (activeSteps == 0 && !dispatching) awake.Reset();
        }
    }

    /// <inheritdoc/>
    public void DispatchJobs(int jobCount, Action<int> job)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(jobCount);
        ArgumentNullException.ThrowIfNull(job);
        Dispatch(jobCount, job, cooperative: false);
    }

    /// <inheritdoc/>
    public void DispatchWorkers(int workerCount, Action<int> worker)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workerCount, 1);
        ArgumentNullException.ThrowIfNull(worker);
        Dispatch(workerCount, worker, cooperative: true);
    }

    private void ThrowIfNested()
    {
        for (var pool = executingPool; pool != null; pool = pool.callerPool)
        {
            if (pool == this) throw new InvalidOperationException("Cannot dispatch recursively to the same pool.");
        }
    }

    private void Dispatch(int count, Action<int> action, bool cooperative)
    {
        ThrowIfNested();
        lock (dispatchLock)
        {
            lock (stateLock)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (count == 0) return;
                if (cooperative) ArgumentOutOfRangeException.ThrowIfGreaterThan(count, threadCount, "workerCount");
                if (activeSteps == 0) WakeWorkers();
                dispatching = true;
            }

            callerPool = executingPool;
            executingPool = this;
            try
            {
                callback = action;
                Volatile.Write(ref remaining.Value, count);
                if (cooperative) RunWorkerLoop(count);
                else RunJobs(count);

                while (Volatile.Read(ref remaining.Value) > 0) Thread.SpinWait(1);
                Interlocked.Exchange(ref capturedException, null)?.Throw();
            }
            finally
            {
                callback = null;
                executingPool = callerPool;
                callerPool = null;
                lock (stateLock)
                {
                    dispatching = false;
                    PauseIfIdle();
                }
            }
        }
    }

    private void RunJobs(int jobCount)
    {
        UnparkWorkers();
        for (int i = 0; i < jobCount; i++) queues[i % queues.Length].Enqueue(i);
        // The caller takes its own queue first, then steals from all other queues.
        for (int i = 0; i < queues.Length; i++) Drain(queues[i]);
    }

    private void RunWorkerLoop(int participants)
    {
        if (participants > parkedFrom) UnparkWorkers();

        long ticket = (((workerLoopTicket >> 32) + 1) << 32) | (uint)participants;
        if (participants < threadCount)
        {
            parkedFrom = Math.Min(parkedFrom, participants);
            lock (parkLock) parkTicket = ticket;
        }

        // Every participant must see this ticket before another dispatch can start.
        Volatile.Write(ref workerLoopTicket, ticket);
        Perform(0);
    }

    private void ThreadProc(int index, long seenWorkerLoopTicket)
    {
        executingPool = this;
        var myQueue = queues[index];
        while (running)
        {
            long ticket = Volatile.Read(ref workerLoopTicket);
            if (ticket != seenWorkerLoopTicket)
            {
                seenWorkerLoopTicket = ticket;
                if (index < (int)ticket) Perform(index);
                else Park(ticket);
            }

            // Start stealing only after processing work in our own queue.
            if (Drain(myQueue))
            {
                for (int i = 1; i < queues.Length; i++) Drain(queues[(i + index) % queues.Length]);
            }

            Thread.Sleep(0);
            awake.Wait();
        }
    }

    private bool Drain(ConcurrentQueue<int> queue)
    {
        bool performed = false;
        while (queue.TryDequeue(out int index))
        {
            Perform(index);
            performed = true;
        }
        return performed;
    }

    private void Perform(int index)
    {
        var action = callback!;
        try
        {
            Tracer.ProfileBegin(action);
            try
            {
                action(index);
            }
            finally
            {
                Tracer.ProfileEnd(action);
            }
        }
        catch (Exception exception)
        {
            Interlocked.CompareExchange(ref capturedException, ExceptionDispatchInfo.Capture(exception), null);
        }
        finally
        {
            Interlocked.Decrement(ref remaining.Value);
        }
    }

    private void Park(long ticket)
    {
        lock (parkLock)
        {
            while (parkTicket == ticket && running) Monitor.Wait(parkLock);
        }
    }

    private void UnparkWorkers()
    {
        if (parkedFrom == int.MaxValue) return;
        parkedFrom = int.MaxValue;
        lock (parkLock)
        {
            parkTicket = 0;
            Monitor.PulseAll(parkLock);
        }
    }
}
