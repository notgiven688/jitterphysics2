using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class FilterTests
{
    [TestCase]
    public void TriangleEdgeFilter_LeavesDynamicTriangleContactsUnmodified()
    {
        using var world = new World();
        var triangleBody = world.CreateRigidBody();
        TriangleMesh mesh = new(
            [new JVector(-1, 0, 0), new JVector(1, 0, 0), new JVector(0, 1, 0)],
            [0, 1, 2]);
        var triangle = new TriangleShape(mesh, 0);
        triangleBody.AddShape(triangle, MassInertiaUpdateMode.Preserve);

        var otherBody = world.CreateRigidBody();
        var other = new BoxShape(1);
        otherBody.AddShape(other);
        otherBody.MotionType = MotionType.Static;

        JVector pointA = new(1, 2, 3);
        JVector pointB = new(4, 5, 6);
        JVector normal = new(0, 1, 0);
        Real penetration = (Real)0.25;

        var filter = new TriangleEdgeCollisionFilter();
        bool keep = filter.Filter(triangle, other, ref pointA, ref pointB, ref normal, ref penetration);

        Assert.That(keep, Is.True);
        Assert.That(pointA, Is.EqualTo(new JVector(1, 2, 3)));
        Assert.That(pointB, Is.EqualTo(new JVector(4, 5, 6)));
        Assert.That(normal, Is.EqualTo(new JVector(0, 1, 0)));
        Assert.That(penetration, Is.EqualTo((Real)0.25));
    }

    [TestCase]
    public void TriangleEdgeFilter_CanFilterDynamicTrianglesWhenEnabled()
    {
        using var world = new World();
        var triangleBody = world.CreateRigidBody();
        TriangleMesh mesh = new(
            [new JVector(-1, 0, 0), new JVector(1, 0, 0), new JVector(0, 1, 0)],
            [0, 1, 2]);
        var triangle = new TriangleShape(mesh, 0);
        triangleBody.AddShape(triangle, MassInertiaUpdateMode.Preserve);

        var otherBody = world.CreateRigidBody();
        var other = new BoxShape(1);
        otherBody.AddShape(other);
        otherBody.MotionType = MotionType.Static;

        JVector pointA = JVector.Zero;
        JVector pointB = JVector.Zero;
        JVector normal = -JVector.UnitZ;
        Real penetration = (Real)0.25;

        var filter = new TriangleEdgeCollisionFilter
        {
            FilterDynamicBodies = true
        };

        Assert.That(filter.Filter(triangle, other, ref pointA, ref pointB, ref normal, ref penetration), Is.False);
    }

    private sealed class RejectMesh : TriangleEdgeCollisionFilter, INarrowPhaseFilter
    {
        public int Calls;
        bool INarrowPhaseFilter.Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration)
        {
            Interlocked.Increment(ref Calls);
            return false;
        }
    }

    [Test]
    public void CustomEdgeFilter_ReceivesEachPairOnce()
    {
        var filter = new RejectMesh();
        using World world = new() { NarrowPhaseFilter = filter };
        FrictionlessGround(world, Diamond());
        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector((Real)0.05, (Real)0.496, 0));
        world.Step((Real)0.01);
        Assert.That(filter.Calls, Is.EqualTo(2));
        Assert.That(ball.Contacts, Is.Empty);
    }

    private sealed class IgnoreGhosts : TriangleEdgeCollisionFilter, INarrowPhaseFilter
    {
        bool INarrowPhaseFilter.Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration) =>
            base.Filter(a, b, ref pointA, ref pointB, ref normal, ref penetration) &&
            a.RigidBody.Tag is not "ghost" && b.RigidBody.Tag is not "ghost";
    }

    [TestCase(-0.25)] // Face
    [TestCase(0.05)]  // Exposed edge
    public void DerivedFilter_CanRejectAfterCallingBase(double x)
    {
        using World world = new(null) { Gravity = JVector.Zero, NarrowPhaseFilter = new IgnoreGhosts() };
        RemoveRightHalf(FrictionlessGround(world, Diamond()));
        var ghost = DropSphere(world, new SphereShape((Real)0.5), new((Real)x, (Real)0.496, (Real)(-0.75)));
        var solid = DropSphere(world, new SphereShape((Real)0.5), new((Real)x, (Real)0.496, (Real)0.75));
        ghost.Tag = "ghost";

        world.Step((Real)0.001);

        Assert.That(ghost.Contacts, Is.Empty);
        Assert.That(ghost.Velocity.Y, Is.LessThan((Real)(-0.99)));
        Assert.That(solid.Contacts.Count, Is.EqualTo(1));
        Assert.That(solid.Velocity.Y, Is.GreaterThan((Real)(-0.03)));
    }

    private sealed class WrappedFilter : INarrowPhaseCollector
    {
        private readonly INarrowPhaseCollector edges = new TriangleEdgeCollisionFilter();

        public void Begin(World world, IParallelExecutor? executor) => edges.Begin(world, executor);
        public void Flush(World world) => edges.Flush(world);
        public void Reset(World world) => edges.Reset(world);

        public bool Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration) =>
            edges.Filter(a, b, ref pointA, ref pointB, ref normal, ref penetration);
    }

    [Test]
    public void WrappedCollector_CombinesHitsOnSharedRidge()
    {
        using World world = new(null) { Gravity = JVector.Zero, NarrowPhaseFilter = new WrappedFilter() };
        FrictionlessGround(world, Fold(-0.2, -0.2));
        var ball = DropSphere(world, new SphereShape((Real)0.5), (Real)0.496 * JVector.UnitY);

        world.Step((Real)0.001);

        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
    }

    private static void RemoveRightHalf(RigidBody ground)
    {
        var triangle = (TriangleShape)ground.Shapes[1];
        ground.RemoveShape(triangle, MassInertiaUpdateMode.Preserve);
        triangle.Mesh.DisconnectTriangle(triangle.Index);
    }

    // Hiding one half of this diamond also turns its diagonal into a real
    // boundary. The application knows which shapes see the cut. For them
    // the remaining triangle has no internal edges to smooth.
    private sealed class CutDiamond(RigidBodyShape? onlyFor = null) : IBroadPhaseFilter, INarrowPhaseFilter
    {
        private readonly TriangleEdgeCollisionFilter edges = new();
        public int Calls;

        private bool CutApplies(IDynamicTreeProxy a, IDynamicTreeProxy b) =>
            onlyFor == null || a == onlyFor || b == onlyFor;

        public bool Filter(IDynamicTreeProxy a, IDynamicTreeProxy b)
        {
            Interlocked.Increment(ref Calls);
            if (!CutApplies(a, b)) return true;
            return a is not TriangleShape { Index: 1 } && b is not TriangleShape { Index: 1 };
        }

        public bool Filter(RigidBodyShape a, RigidBodyShape b, ref JVector pointA, ref JVector pointB,
            ref JVector normal, ref Real penetration) =>
            CutApplies(a, b) || edges.Filter(a, b, ref pointA, ref pointB, ref normal, ref penetration);
    }

    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void DisconnectedOrFilteredNeighbor_PreservesEdgeContact(bool filtered, bool auxiliary)
    {
        using World world = new() { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = auxiliary };
        var filter = new CutDiamond();
        world.BroadPhaseFilter = filter;
        var ground = FrictionlessGround(world, Diamond());
        if (filtered) world.NarrowPhaseFilter = filter;
        else RemoveRightHalf(ground);
        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector((Real)0.05, (Real)0.496, 0));

        world.Step((Real)0.01);
        Assert.That(filter.Calls, Is.EqualTo(filtered ? 2 : 1));
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.03)));
        Assert.That(ball.Velocity.X, Is.GreaterThan((Real)0.07));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void FilterCanExposeTheDiagonalForOnlyOneShape(bool customFilter)
    {
        using World world = new() { Gravity = JVector.Zero };
        var ground = FrictionlessGround(world, Diamond());
        var excluded = new SphereShape((Real)0.5);
        var ordinary = new SphereShape((Real)0.5);
        var ball = DropSphere(world, excluded, new JVector((Real)0.05, (Real)0.496, 0));
        ball.AddShape(ordinary);
        var filter = new CutDiamond(excluded);
        world.BroadPhaseFilter = filter;
        // The collector sees only the triangles that passed the broad phase for each shape.
        if (customFilter) world.NarrowPhaseFilter = filter;

        world.Step((Real)0.01);

        // The ordinary sphere uses the right face. The excluded sphere hits the left edge.
        Assert.That(filter.Calls, Is.EqualTo(4));
        var keys = ball.Contacts.Select(a => a.Handle.Data.Key).ToArray();
        Assert.That(keys, Is.EquivalentTo(new[]
        {
            new ArbiterKey(ground.Shapes[1].ShapeId, ordinary.ShapeId),
            new ArbiterKey(ground.Shapes[0].ShapeId, excluded.ShapeId)
        }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CollectedFloorContact_DoesNotHideAnExposedWall(bool sharedVertex)
    {
        using World world = new(null)
        {
            Gravity = JVector.Zero,
            BroadPhaseFilter = new CutDiamond()
        };
        // The broad phase hides the upper half of the wall (triangle 1).
        // The wall's exposed edge may have one endpoint on the floor.
        const Real h = (Real)0.446;
        Real rise = sharedVertex ? h : 0;
        var mesh = new TriangleMesh(
            [new(0, h - 2, 0), new(0, h - rise, -2), new(0, h + rise, 2), new(0, h + 2, 0),
                new(0, 0, -2), new(-2, 0, 5), new(5, 0, 5)],
            [0, 1, 2, 1, 3, 2, 4, 5, 6]);
        FrictionlessGround(world, mesh);
        var ball = DropSphere(world, new SphereShape((Real)0.5), new((Real)0.496, (Real)0.496, 0));
        ball.Velocity = new JVector(-1, -1, 0);

        world.Step((Real)0.001);

        Assert.That(ball.Contacts.Count, Is.EqualTo(2));
        Assert.That(ball.Velocity.X, Is.GreaterThan((Real)(-0.01)));
        Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.01)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void ExposedWall_SeparateSupportsDoNotCoverTheDeferredEdge(bool multiThread)
    {
        using World world = new(multiThread ? JitterThreadPool.Shared : null)
        {
            Gravity = JVector.Zero,
            BroadPhaseFilter = new CutDiamond()
        };
        // Triangle 1 is hidden. The floor and side touch one endpoint each
        // of the exposed diagonal, so neither can replace the wall contact.
        const Real h = (Real)1.04;
        var mesh = new TriangleMesh(
            [new(0, 2, 2), new(0, 0, h), new(0, h, 0), JVector.Zero, new(-4, 0, 0), new(4, 0, 0)],
            [0, 1, 2, 3, 2, 1, 4, 1, 5, 4, 5, 2]);
        FrictionlessGround(world, mesh);
        var ball = DropSphere(world, new SphereShape((Real)0.5), new((Real)0.496, (Real)0.496, (Real)0.496));
        ball.Velocity = -JVector.UnitX;

        world.Step((Real)0.005);

        Assert.That(ball.Contacts.Count, Is.EqualTo(3));
        Assert.That(ball.Velocity.X, Is.GreaterThan((Real)(-0.01)));
    }

    [TestCase(0, false)]
    [TestCase(0, true)]
    [TestCase(0.9, false)]
    [TestCase(0.9, true)]
    public void SweptSphereAgainstExposedEdge_PreservesTheSweep(double relaxation, bool excluded)
    {
        using World world = new(null) { Gravity = JVector.Zero };
        world.ContactSettings.CcdRelaxationFactor = (Real)relaxation;
        if (excluded)
        {
            var filter = new CutDiamond();
            world.BroadPhaseFilter = filter;
            world.NarrowPhaseFilter = filter;
        }
        var ground = FrictionlessGround(world, Diamond());
        if (!excluded) RemoveRightHalf(ground);
        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector((Real)0.05, 1, 0));
        ball.Velocity = -200 * JVector.UnitY;
        ball.EnableCcd = true;

        // A zero relaxation factor makes the filter's scaled depth zero.
        // A fresh discrete query at the start of this sweep would miss.
        JVector normal = default;
        world.PreSubStep += _ =>
        {
            foreach (var arbiter in ball.Contacts) normal = arbiter.Handle.Data.Normal;
        };
        world.Step((Real)0.01);
        Assert.That(normal.X, Is.GreaterThan((Real)0.05));
        Assert.That(normal.Y, Is.GreaterThan((Real)0.98));
        Assert.That(ball.Position.Y, Is.GreaterThanOrEqualTo((Real)0.5));
    }

    [Test]
    public void SeparatedEdgeContact_PreservesSweepAnchors()
    {
        using World world = new();
        var mesh = Diamond();
        var ground = Ground(world, mesh);
        var body = world.CreateRigidBody();
        var ball = new SphereShape((Real)0.5);
        body.AddShape(ball);
        body.Position = new JVector((Real)(-0.05), 1, 0);
        JVector pA = JVector.Zero, pB = new(0, (Real)0.5, 0);
        JVector normal = JVector.Normalize(new JVector(-1, 10, 0));
        Real depth = JVector.Dot(pA - pB, normal);
        Real originalDepth = depth;

        bool keep = world.NarrowPhaseFilter!.Filter(ground.Shapes[1], ball, ref pA, ref pB, ref normal, ref depth);
        Assert.That(keep, Is.True);
        Assert.That(normal, Is.EqualTo(JVector.UnitY));
        Assert.That(pA, Is.EqualTo(JVector.Zero));
        Assert.That(pB, Is.EqualTo(new JVector(0, (Real)0.5, 0)));
        Assert.That(depth, Is.EqualTo(originalDepth));
    }
}
