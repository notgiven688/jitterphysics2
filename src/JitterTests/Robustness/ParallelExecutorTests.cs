using JitterTests.TriangleEdges;

namespace JitterTests.Robustness;

[NonParallelizable]
public class ParallelExecutorTests
{
    private const Real Dt = (Real)0.01;

    // Independent jobs can run in any order. The solver needs both workers to make progress.
    private sealed class Executor : IParallelExecutor
    {
        private int caller;
        public int ThreadCount { get; init; } = 2;
        public int Begins { get; private set; }
        public int Ends { get; private set; }
        public int JobDispatches { get; private set; }
        public int WorkerDispatches { get; private set; }
        public Action? OnBegin { get; set; }
        public Action? OnEnd { get; set; }

        public void BeginStep()
        {
            Assert.That(Begins, Is.EqualTo(Ends));
            caller = Environment.CurrentManagedThreadId;
            OnBegin?.Invoke();
            Begins++;
        }

        public void EndStep()
        {
            Assert.That(Begins, Is.EqualTo(Ends + 1));
            Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(caller));
            Ends++;
            OnEnd?.Invoke();
        }

        public void DispatchJobs(int jobCount, Action<int> job)
        {
            Assert.That(Begins, Is.EqualTo(Ends + 1));
            JobDispatches++;
            for (int i = jobCount - 1; i >= 0; i--) job(i);
        }

        public void DispatchWorkers(int workerCount, Action<int> worker)
        {
            Assert.That(Begins, Is.EqualTo(Ends + 1));
            Assert.That(workerCount, Is.EqualTo(2));
            WorkerDispatches++;
            var other = Task.Factory.StartNew(() => worker(1), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            try
            {
                worker(0);
            }
            finally
            {
                other.GetAwaiter().GetResult();
            }
        }
    }

    private static World CreateWorld(IParallelExecutor? executor)
    {
        var world = new World(executor)
        {
            SolveMode = SolveMode.Deterministic,
            SubstepCount = 2,
            AllowDeactivation = false
        };
        // Enough bodies and contacts for the solver to choose multiple workers.
        Helper.BuildSimpleStack(world, 300);
        return world;
    }

    [Test]
    public void World_DefaultsToSharedPoolAndAcceptsNullForSerialExecution()
    {
        using var world = new World();
        Assert.That(world.ParallelExecutor, Is.SameAs(JitterThreadPool.Shared));
        using var serial = new World(null);
        Assert.That(serial.ParallelExecutor, Is.Null);
    }

    [Test]
    public void ReplacingAndClearingExecutor_AffectsTheNextStepAndStabilization()
    {
        var first = new Executor();
        var second = new Executor();
        using var world = CreateWorld(first);
        world.Step(Dt);
        world.ParallelExecutor = second;
        world.Step(Dt);
        world.Stabilize(Dt, 3);
        world.ParallelExecutor = null;
        world.Step(Dt);
        world.Stabilize(Dt, 3);
        Assert.That(first.Begins, Is.EqualTo(1));
        Assert.That(second.Begins, Is.EqualTo(2));
        Assert.That(first.JobDispatches, Is.Positive);
        Assert.That(second.JobDispatches, Is.Positive);
        Assert.That(second.WorkerDispatches, Is.EqualTo(2 * world.SubstepCount));

        world.ParallelExecutor = first;
        world.Step(Dt);
        Assert.That(first.Ends, Is.EqualTo(2));
    }

    [Test]
    public void SerialStep_CannotEnableExecutorInCallbackButCanAfterFailure()
    {
        using var world = new World(null);
        var executor = new Executor();
        void ChangeExecutor(TimeStep _) => world.ParallelExecutor = executor;

        world.PreStep += ChangeExecutor;
        Assert.Throws<InvalidOperationException>(() => world.Step(Dt));
        Assert.That(world.ParallelExecutor, Is.Null);
        world.PreStep -= ChangeExecutor;
        world.ParallelExecutor = executor;
        world.Step(Dt);
        Assert.That(executor.Ends, Is.EqualTo(1));
    }

    [Test]
    public void Stabilize_ProtectsExecutorThroughBothLifecycleCallbacksAndReleasesItOnFailure()
    {
        var executor = new Executor();
        using var world = new World(executor);
        executor.OnBegin = () => world.ParallelExecutor = null;
        Assert.Throws<InvalidOperationException>(() => world.Stabilize(Dt, 3));
        Assert.That(world.ParallelExecutor, Is.SameAs(executor));
        Assert.That(executor.Ends, Is.Zero);

        executor.OnBegin = null;
        executor.OnEnd = () => world.ParallelExecutor = null;
        Assert.Throws<InvalidOperationException>(() => world.Stabilize(Dt, 3));
        Assert.That(world.ParallelExecutor, Is.SameAs(executor));
        Assert.That(executor.Ends, Is.EqualTo(1));

        world.ParallelExecutor = null;
        world.Stabilize(Dt, 3);
    }

    [Test]
    public void CustomExecutor_MatchesSerialStepAndStabilize()
    {
        var executor = new Executor();
        using var expected = CreateWorld(null);
        using var actual = CreateWorld(executor);
        Assert.That(actual.ParallelExecutor, Is.SameAs(executor));

        for (int i = 0; i < 5; i++)
        {
            expected.Step(Dt);
            actual.Step(Dt);
        }

        Assert.That(executor.JobDispatches, Is.Positive);
        Assert.That(executor.WorkerDispatches, Is.EqualTo(5 * actual.SubstepCount));
        expected.Stabilize(Dt, 3, 1);
        actual.Stabilize(Dt, 3, 1);
        Assert.That(executor.WorkerDispatches, Is.EqualTo(6 * actual.SubstepCount));
        Assert.That(executor.Begins, Is.EqualTo(6));
        Assert.That(executor.Ends, Is.EqualTo(6));

        static (JVector, JQuaternion, JVector, JVector) State(RigidBody body) =>
            (body.Position, body.Orientation, body.Velocity, body.AngularVelocity);

        Assert.That(actual.RigidBodies.Select(State), Is.EqualTo(expected.RigidBodies.Select(State)));
    }

    [TestCase(0)]
    [TestCase(-1)]
    public void InvalidThreadCount_IsCheckedOnlyWhenUsingTheExecutor(int threadCount)
    {
        var executor = new Executor { ThreadCount = threadCount };
        using var world = CreateWorld(executor);
        world.Step(0);
        world.Stabilize(0, 3);
        Assert.That(executor.Begins, Is.Zero);
        Assert.That(executor.Ends, Is.Zero);

        Assert.Throws<InvalidOperationException>(() => world.Step(Dt));
        Assert.Throws<InvalidOperationException>(() => world.Stabilize(Dt, 3));
        world.ParallelExecutor = null;
        world.Step(Dt);
        world.Stabilize(Dt, 3);
        Assert.That(executor.JobDispatches, Is.Zero);
        Assert.That(executor.WorkerDispatches, Is.Zero);
    }

    [Test]
    public void CustomExecutor_HandlesOverlapsTriangleContactsAndCcd()
    {
        var executor = new Executor();
        using var world = new World(executor) { CcdIterations = 1 };
        var mesh = MeshSetup.Fold(-0.2, -0.2);
        // Cross the parallel thresholds for both triangle resolution and CCD discovery.
        for (int i = 0; i < 96; i++)
        {
            var ground = MeshSetup.Ground(world, mesh);
            ground.Position = 5 * i * JVector.UnitX;
            var ball = MeshSetup.DropSphere(world, new SphereShape((Real)0.5),
                ground.Position + (Real)0.496 * JVector.UnitY);
            ball.EnableCcd = true;
        }

        // All three collision stages submit jobs before the first solver pass.
        world.PreSubStep += _ => Assert.That(executor.JobDispatches, Is.EqualTo(3));
        world.Step(Dt);
        Assert.That(world.RawData.ActiveContacts.Length, Is.Positive);
    }

    private sealed class ThrowingFilter(Exception failure) : IBroadPhaseFilter
    {
        public bool Filter(IDynamicTreeProxy proxyA, IDynamicTreeProxy proxyB) => throw failure;
    }

    [Test]
    public void CustomExecutor_EndsInterruptedStepAndCanRunAgain()
    {
        var executor = new Executor();
        var failure = new InvalidOperationException();
        using var world = new World(executor) { BroadPhaseFilter = new ThrowingFilter(failure) };
        Helper.BuildSimpleStack(world);
        Assert.That(Assert.Throws<InvalidOperationException>(() => world.Step(Dt)), Is.SameAs(failure));
        Assert.That(executor.JobDispatches, Is.Positive);
        Assert.That(executor.Ends, Is.EqualTo(1));

        world.BroadPhaseFilter = null;
        world.Step(Dt);
        Assert.That(executor.Ends, Is.EqualTo(2));
    }

    [Test]
    public void ReplacingExecutorAndDisposingWorld_LeaveBorrowedPoolAvailable()
    {
        using var pool = new JitterThreadPool(2) { KeepWorkersAwake = true };
        using (var first = new World(pool))
        {
            first.Step(Dt);
            first.ParallelExecutor = null;
            Assert.That(pool.IsPaused, Is.False);
            first.ParallelExecutor = pool;
            first.Step(Dt);
        }
        Assert.That(pool.IsPaused, Is.False);

        pool.KeepWorkersAwake = false;
        using var second = CreateWorld(pool);
        second.Step(Dt);
        Assert.That(pool.IsPaused, Is.True);
    }

    [Test]
    public async Task WorldsUsingOnePool_OverlapStepsAndPauseOnlyAfterLastExit([Values] bool interrupted)
    {
        using var pool = new JitterThreadPool(3);
        using var first = CreateWorld(pool);
        using var second = CreateWorld(pool);
        using var barrier = new Barrier(2);
        using var releaseFirst = new ManualResetEventSlim();
        var timeout = TimeSpan.FromSeconds(10);
        var failure = new InvalidOperationException();

        void Rendezvous(TimeStep _)
        {
            if (!barrier.SignalAndWait(timeout)) throw new TimeoutException("World steps did not overlap.");
            Assert.That(pool.IsPaused, Is.False);
        }

        first.PreStep += Rendezvous;
        second.PreStep += Rendezvous;
        first.PostStep += time =>
        {
            Rendezvous(time);
            if (!releaseFirst.Wait(timeout)) throw new TimeoutException("First world was not released.");
        };
        second.PostStep += Rendezvous;
        if (interrupted) second.PostStep += _ => throw failure;

        var running = Task.Factory.StartNew(() => first.Step(Dt), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
        try
        {
            if (interrupted)
                Assert.That(Assert.Throws<InvalidOperationException>(() => second.Step(Dt)), Is.SameAs(failure));
            else
                second.Step(Dt);

            // The first world is still in PostStep, with no jobs left to wake the workers.
            Assert.That(pool.IsPaused, Is.False);
            Assert.Throws<InvalidOperationException>(() => first.ParallelExecutor = null);
            Assert.That(first.ParallelExecutor, Is.SameAs(pool));
        }
        finally
        {
            releaseFirst.Set();
            await running;
        }

        Assert.That(pool.IsPaused, Is.True);
    }
}
