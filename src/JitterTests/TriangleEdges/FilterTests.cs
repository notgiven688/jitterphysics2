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
        world.Step((Real)0.01, true);
        Assert.That(filter.Calls, Is.EqualTo(2));
        Assert.That(ball.Contacts, Is.Empty);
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

        world.Step((Real)0.01, true);
        Assert.That(filter.Calls, Is.EqualTo(filtered ? 2 : 1));
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.03)));
        Assert.That(ball.Velocity.X, Is.GreaterThan((Real)0.07));
    }

    [Test]
    public void FilterCanExposeTheDiagonalForOnlyOneShape()
    {
        using World world = new() { Gravity = JVector.Zero };
        var ground = FrictionlessGround(world, Diamond());
        var excluded = new SphereShape((Real)0.5);
        var ordinary = new SphereShape((Real)0.5);
        var ball = DropSphere(world, excluded, new JVector((Real)0.05, (Real)0.496, 0));
        ball.AddShape(ordinary);
        var filter = new CutDiamond(excluded);
        world.BroadPhaseFilter = filter;
        world.NarrowPhaseFilter = filter;

        world.Step((Real)0.01, true);

        // The ordinary sphere uses the right face. The excluded sphere hits the left edge.
        var keys = ball.Contacts.Select(a => a.Handle.Data.Key).ToArray();
        Assert.That(keys, Is.EquivalentTo(new[]
        {
            new ArbiterKey(ground.Shapes[1].ShapeId, ordinary.ShapeId),
            new ArbiterKey(ground.Shapes[0].ShapeId, excluded.ShapeId)
        }));
    }

    [TestCase(0, false)]
    [TestCase(0, true)]
    [TestCase(0.9, false)]
    [TestCase(0.9, true)]
    public void SweptSphereAgainstExposedEdge_PreservesTheSweep(double relaxation, bool excluded)
    {
        using World world = new() { Gravity = JVector.Zero };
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
        world.Step((Real)0.01, false);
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
