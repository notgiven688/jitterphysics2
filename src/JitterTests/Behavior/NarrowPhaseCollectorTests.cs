namespace JitterTests.Behavior;

public class NarrowPhaseCollectorTests
{
    // Each scene below has at most one discrete pair. Replay the contact through
    // the public API without any knowledge of triangles or the world's internals.
    private sealed class Collector : INarrowPhaseCollector
    {
        public readonly List<string> Calls = [];
        public int BeginThread, FlushThread;
        public bool Interrupt;
        public IParallelExecutor? Executor;
        public World? Current;
        private (RigidBodyShape A, RigidBodyShape B, JVector PA, JVector PB, JVector Normal)? pending;

        public void Begin(World world, IParallelExecutor? executor)
        {
            Calls.Add("Begin");
            BeginThread = Environment.CurrentManagedThreadId;
            Executor = executor;
            Current = world;
            pending = null;
        }

        public bool Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration)
        {
            if (Current == null)
            {
                Calls.Add("Sweep");
                return true;
            }

            Calls.Add("Filter");
            pending = (a, b, pointA, pointB, normal);
            if (Interrupt) throw new InvalidOperationException("Interrupted pass.");
            return false;
        }

        public void Flush(World world)
        {
            Calls.Add("Flush");
            FlushThread = Environment.CurrentManagedThreadId;
            Assert.That(world, Is.SameAs(Current));
            Current = null;
            if (pending is not { } hit) return;
            Assert.That(world.GetArbiter(hit.A.ShapeId, hit.B.ShapeId, out _), Is.False);
            world.RegisterContact(hit.A.ShapeId, hit.B.ShapeId, hit.A.RigidBody, hit.B.RigidBody,
                hit.PA, hit.PB, hit.Normal);
            pending = null;
        }

        public void Reset(World world)
        {
            Calls.Add("Reset");
            Current = null;
            pending = null;
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void DeferredContact_IsRegisteredBeforeCcdAndSolvedInTheSameStep(bool multiThread)
    {
        var collector = new Collector();
        using World world = new(multiThread ? JitterThreadPool.Shared : null)
        {
            NarrowPhaseFilter = collector, Gravity = JVector.Zero, SubstepCount = 2, CcdIterations = 1
        };
        var floor = world.CreateRigidBody();
        floor.MotionType = MotionType.Static;
        floor.AddShape(new BoxShape(12, 1, 6), MassInertiaUpdateMode.Preserve);
        floor.Position = new JVector(0, (Real)(-0.5), 0);

        var resting = world.CreateRigidBody();
        resting.AddShape(new SphereShape((Real)0.5));
        resting.Position = new JVector(-2, (Real)0.49, 0);
        resting.Velocity = -JVector.UnitY;
        var falling = world.CreateRigidBody();
        falling.AddShape(new SphereShape((Real)0.5));
        falling.Position = new JVector(2, 1, 0);
        falling.Velocity = -200 * JVector.UnitY;
        falling.EnableCcd = true;

        int thread = Environment.CurrentManagedThreadId;
        world.PreSubStep += _ => collector.Calls.Add("Solve");
        world.Step((Real)0.01);

        Assert.That(collector.Calls, Is.EqualTo(new[] { "Begin", "Filter", "Flush", "Sweep", "Solve", "Solve" }));
        Assert.That(collector.BeginThread, Is.EqualTo(thread));
        Assert.That(collector.FlushThread, Is.EqualTo(thread));
        Assert.That(collector.Executor, Is.SameAs(world.ParallelExecutor));
        Assert.That(resting.Contacts.Count, Is.EqualTo(1));
        Assert.That(resting.Velocity.Y, Is.GreaterThan((Real)(-0.01)));
        Assert.That(falling.Position.Y, Is.GreaterThanOrEqualTo((Real)0.5));
    }

    [Test]
    public void InterruptedPass_ResetsWithoutFlushingAndCanRestart()
    {
        var collector = new Collector { Interrupt = true };
        using var world = new World(null) { NarrowPhaseFilter = collector };
        var a = world.CreateRigidBody();
        a.AddShape(new SphereShape(1));
        var b = world.CreateRigidBody();
        b.AddShape(new SphereShape(1));
        b.Position = JVector.UnitX;

        Assert.Throws<InvalidOperationException>(() => world.Step((Real)0.01));
        Assert.That(collector.Calls, Is.EqualTo(new[] { "Begin", "Filter", "Reset" }));
        Assert.That(a.Contacts, Is.Empty);

        collector.Interrupt = false;
        collector.Calls.Clear();
        world.Step((Real)0.01);
        Assert.That(collector.Calls, Is.EqualTo(new[] { "Begin", "Filter", "Flush" }));
        Assert.That(a.Contacts.Count, Is.EqualTo(1));
    }

    [Test]
    public void EmptyPass_BeginsAndFlushesOnlyTheInstalledCollector()
    {
        var collector = new Collector();
        using var world = new World(null) { NarrowPhaseFilter = collector };
        world.Step((Real)0.01);
        world.NarrowPhaseFilter = null;
        world.Step((Real)0.01);
        world.NarrowPhaseFilter = collector;
        world.Stabilize((Real)0.01, 1, 0);
        world.Step(0);
        Assert.That(collector.Calls, Is.EqualTo(new[] { "Begin", "Flush" }));

        world.Trim();
        Assert.That(collector.Calls, Is.EqualTo(new[] { "Begin", "Flush", "Reset" }));
    }
}
