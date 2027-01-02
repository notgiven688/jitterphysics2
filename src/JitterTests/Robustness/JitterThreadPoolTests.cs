using System.Runtime.CompilerServices;

namespace JitterTests.Robustness;

public class JitterThreadPoolTests
{
    // Use dedicated callers so a blocked submitter cannot starve the other one.
    // The outer deadline also covers a stuck dispatch or shutdown.
    private static Task OnCaller(Action action) =>
        Task.Factory.StartNew(action, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
            .WaitAsync(TimeSpan.FromSeconds(30));

    private static void Meet(Barrier barrier)
    {
        if (!barrier.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Missing participant.");
    }

    [TestCase(-1)]
    [TestCase(0)]
    public void InvalidThreadCount_IsRejectedWithoutResizingThePool(int threadCount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new JitterThreadPool(threadCount));
        using var pool = new JitterThreadPool(2);
        var exception = Assert.Throws<ArgumentOutOfRangeException>(() => pool.ChangeThreadCount(threadCount));
        Assert.That(exception!.ParamName, Is.EqualTo("numThreads"));
        Assert.That(pool.ThreadCount, Is.EqualTo(2));
    }

    [Test]
    public void Dispatch_RejectsNullCallbacks()
    {
        using var pool = new JitterThreadPool(2);
        Assert.Throws<ArgumentNullException>(() => pool.DispatchJobs(1, null!));
        Assert.Throws<ArgumentNullException>(() => pool.DispatchWorkers(1, null!));
    }

    [Test, NonParallelizable]
    public void DispatchJobs_ReleasesCallbackAndCapturedState([Values] bool fail)
    {
        // Run on the caller so no worker can still be returning from the callback during collection.
        using var pool = new JitterThreadPool(1);
        var (callback, state) = DispatchJob(pool, fail);

        GC.Collect();
        Assert.That(callback.IsAlive, Is.False);
        Assert.That(state.IsAlive, Is.False);
    }

    // Keep the callback and its local references off the stack during collection.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Callback, WeakReference State) DispatchJob(JitterThreadPool pool, bool fail)
    {
        var state = new object();
        Action<int> job = _ =>
        {
            // A retained exception would also keep the captured state alive.
            if (fail) throw new InvalidOperationException { Data = { ["state"] = state } };
            GC.KeepAlive(state);
        };

        if (fail) Assert.Throws<InvalidOperationException>(() => pool.DispatchJobs(1, job));
        else pool.DispatchJobs(1, job);
        return (new WeakReference(job), new WeakReference(state));
    }

    [Test]
    public Task SharedPool_SerializesJobAndWorkerDispatches() => OnCaller(() =>
    {
        using var pool = new JitterThreadPool(3);
        using var start = new Barrier(2);
        int[]? active = null;

        void Submit(int count, Action<int, Action<int>> dispatch)
        {
            for (int round = 0; round < 128; round++)
            {
                var calls = new int[count];
                int remaining = count;
                Meet(start);
                dispatch(count, i =>
                {
                    // Whichever group starts first owns the pool until its last callback.
                    var owner = Interlocked.CompareExchange(ref active, calls, null);
                    if (owner != null && owner != calls) throw new InvalidOperationException("Dispatches overlapped.");
                    Interlocked.Increment(ref calls[i]);
                    if (Interlocked.Decrement(ref remaining) == 0) Volatile.Write(ref active, null);
                });
                Assert.That(calls, Is.All.EqualTo(1));
            }
        }

        var other = OnCaller(() => Submit(2, pool.DispatchWorkers));
        Submit(17, pool.DispatchJobs);
        other.GetAwaiter().GetResult();
    });

    [Test]
    public Task StepLifetime_CanOverlapAnotherWorldsDispatch() => OnCaller(() =>
    {
        using var pool = new JitterThreadPool(2);
        using var barrier = new Barrier(2);
        var caller = OnCaller(() => pool.DispatchWorkers(2, i =>
        {
            if (i != 1) return;
            Meet(barrier);
            Meet(barrier);
        }));

        Meet(barrier);
        pool.BeginStep();
        pool.EndStep();
        Assert.That(pool.IsPaused, Is.False);
        Meet(barrier);
        caller.GetAwaiter().GetResult();
        Assert.That(pool.IsPaused, Is.True);
    });

    [Test]
    public Task SeparatePools_CanDispatchWorkersSimultaneously() => OnCaller(() =>
    {
        using var first = new JitterThreadPool(2);
        using var second = new JitterThreadPool(2);
        using var all = new Barrier(4);
        var other = OnCaller(() => first.DispatchWorkers(2, _ => Meet(all)));
        second.DispatchWorkers(2, _ => Meet(all));
        other.GetAwaiter().GetResult();
        Assert.That(all.CurrentPhaseNumber, Is.EqualTo(1));
    });

    [Test]
    public Task WorkerFailure_JoinsTheGroupAndReleasesPoolForAnotherCaller() => OnCaller(() =>
    {
        using var pool = new JitterThreadPool(3);
        var failure = new InvalidOperationException();
        int calls = 0;
        var caught = Assert.Throws<InvalidOperationException>(() => pool.DispatchWorkers(2, i =>
        {
            Interlocked.Increment(ref calls);
            if (i == 1) throw failure;
        }));
        Assert.That(caught, Is.SameAs(failure));
        Assert.That(calls, Is.EqualTo(2));

        OnCaller(() => pool.DispatchJobs(7, _ => Interlocked.Increment(ref calls))).GetAwaiter().GetResult();
        Assert.That(calls, Is.EqualTo(9));
    });

    [Test]
    public Task RecursiveDispatch_ThroughAnotherPoolFailsWithoutLosingTheOuterGroup() => OnCaller(() =>
    {
        using var outer = new JitterThreadPool(2);
        using var inner = new JitterThreadPool(2);
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() => outer.DispatchWorkers(2, i =>
        {
            Interlocked.Increment(ref calls);
            if (i == 1) inner.DispatchWorkers(2, _ => outer.DispatchJobs(1, _ => { }));
        }));
        Assert.That(calls, Is.EqualTo(2));
        outer.DispatchJobs(1, _ => Interlocked.Increment(ref calls));
        Assert.That(calls, Is.EqualTo(3));
    });

    [Test]
    public Task Dispose_RequiresAnIdlePoolAndPreventsFurtherDispatches() => OnCaller(() =>
    {
        using var pool = new JitterThreadPool(2);
        pool.BeginStep();
        try
        {
            Assert.Throws<InvalidOperationException>(pool.Dispose);
            pool.DispatchWorkers(1, _ => { });
        }
        finally
        {
            pool.EndStep();
        }

        Assert.That(pool.IsPaused, Is.True);
        pool.Dispose();
        Assert.Throws<ObjectDisposedException>(() => pool.DispatchJobs(1, _ => { }));
        Assert.Throws<ObjectDisposedException>(() => pool.DispatchWorkers(1, _ => { }));
        Assert.Throws<ObjectDisposedException>(pool.BeginStep);
    });
}
