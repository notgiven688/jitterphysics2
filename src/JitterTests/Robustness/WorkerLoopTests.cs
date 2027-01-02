namespace JitterTests.Robustness;

[TestFixture, NonParallelizable]
public class WorkerLoopTests
{
    private const int Threads = 6;
    private JitterThreadPool pool = null!;
    private readonly int[] calls = new int[Threads];
    private Action<int> countCall = null!;

    [SetUp]
    public void EnableWorkers()
    {
        pool = new JitterThreadPool(Threads);
        Array.Clear(calls);
        countCall = worker => Interlocked.Increment(ref calls[worker]);
    }

    [TearDown]
    public void DisposePool() => pool.Dispose();

    private void AssertCalls(int participants, int loops)
    {
        for (int worker = 0; worker < Threads; worker++)
            Assert.That(calls[worker], Is.EqualTo(worker < participants ? loops : 0), $"worker {worker}");
    }

    [TestCase(1)]
    [TestCase(3)]
    [TestCase(Threads)]
    public void WorkerLoop_RunsOnceOnEachParticipant(int participants)
    {
        int caller = Environment.CurrentManagedThreadId;
        int[] threads = new int[participants];
        using var everyone = new Barrier(participants);
        pool.DispatchWorkers(participants, worker =>
        {
            countCall(worker);
            threads[worker] = Environment.CurrentManagedThreadId;
            if (!everyone.SignalAndWait(TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Not all participating workers reached the barrier.");
        });
        AssertCalls(participants, 1);
        Assert.That(threads[0], Is.EqualTo(caller));
        Assert.That(threads, Is.Unique);
        Assert.That(pool.IsPaused, Is.True);
    }

    [TestCase(0)]
    [TestCase(Threads + 1)]
    public void WorkerLoop_RejectsInvalidCountBeforeStartingAnyParticipants(int participants)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => pool.DispatchWorkers(participants, countCall));
        AssertCalls(0, 0);
    }

    [Test]
    public void DispatchJobs_JoinsBeforeRethrowingAndCanRunAgain()
    {
        var executed = new int[Threads * 3];
        var failure = new InvalidOperationException();
        var caught = Assert.Throws<InvalidOperationException>(() => pool.DispatchJobs(executed.Length, i =>
        {
            Interlocked.Increment(ref executed[i]);
            if (i == 1) throw failure;
        }));
        Assert.That(caught, Is.SameAs(failure));
        Assert.That(executed, Is.All.EqualTo(1));
        Assert.That(pool.IsPaused, Is.True);
        pool.DispatchJobs(executed.Length, i => Interlocked.Increment(ref executed[i]));
        Assert.That(executed, Is.All.EqualTo(2));
    }

    [Test]
    public void ParkedWorkers_JoinALargerLoop()
    {
        for (int i = 0; i < 50; i++) pool.DispatchWorkers(2, countCall);
        AssertCalls(2, 50);

        Array.Clear(calls);
        pool.DispatchWorkers(Threads, countCall);
        AssertCalls(Threads, 1);
    }

    [Test]
    public void ParkedWorkers_ReturnForIndependentJobs()
    {
        pool.DispatchWorkers(1, countCall);

        // Jobs that only finish once every thread of the pool is inside one prove that the
        // parked workers were woken; the caller alone could not complete them.
        using var everyone = new Barrier(Threads);
        pool.DispatchJobs(Threads, _ =>
        {
            if (!everyone.SignalAndWait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException("The pool did not wake all parked workers.");
        });
    }

    [Test]
    public void ChangingParticipants_NeverLosesOrRepeatsALoop()
    {
        pool.KeepWorkersAwake = true;
        var random = new Random(1234);
        int[] expected = new int[Threads];
        int jobsRun = 0, jobsQueued = 0;

        for (int i = 0; i < 5000; i++)
        {
            int participants = 1 + random.Next(Threads);
            pool.DispatchWorkers(participants, countCall);
            for (int worker = 0; worker < participants; worker++) expected[worker]++;

            if (random.Next(8) == 0)
            {
                int count = 1 + random.Next(2 * Threads);
                pool.DispatchJobs(count, _ => Interlocked.Increment(ref jobsRun));
                jobsQueued += count;
            }

            if (random.Next(64) == 0) pool.PauseWorkers();
        }

        Assert.That(calls, Is.EqualTo(expected));
        Assert.That(jobsRun, Is.EqualTo(jobsQueued));
    }

    [Test]
    public void ChangingTheThreadCount_ReleasesParkedWorkers()
    {
        pool.DispatchWorkers(1, countCall);
        pool.ChangeThreadCount(3);
        pool.DispatchWorkers(3, countCall);
        Assert.That(calls[..3], Is.EqualTo(new[] { 2, 1, 1 }));
    }

    [Test]
    public void ChangingTheThreadCount_IsRejectedUntilTheStepEnds()
    {
        using var world = new World(pool);
        world.PreStep += _ => Assert.Throws<InvalidOperationException>(() => pool.ChangeThreadCount(2));
        world.Step((Real)0.01);
        Assert.That(pool.ThreadCount, Is.EqualTo(Threads));
        pool.ChangeThreadCount(2);
        Assert.That(pool.ThreadCount, Is.EqualTo(2));
    }
}
