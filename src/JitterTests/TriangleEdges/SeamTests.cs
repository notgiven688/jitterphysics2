using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class SeamTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void SphereOverlappingSharedEdge_OnlyTheSupportingFaceContributes(bool sphereFirst)
    {
        using World world = new();
        var mesh = Diamond();
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Kinematic;
        ground.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 6);
        ground.Position = new JVector(2, 3, 4);
        var left = new TriangleShape(mesh, 0);
        var right = new TriangleShape(mesh, 1);
        ground.AddShapes([right, left], MassInertiaUpdateMode.Preserve);

        var body = world.CreateRigidBody();
        var sphere = new SphereShape((Real)0.5);
        body.AddShape(sphere);
        body.Position = ground.Position + JVector.Transform(new JVector((Real)(-0.005), (Real)0.496, 0),
            ground.Orientation);

        foreach (var face in new[] { left, right })
        {
            RigidBodyShape a = sphereFirst ? sphere : face;
            RigidBodyShape b = sphereFirst ? face : sphere;
            Assert.That(NarrowPhase.MprEpa(a, b, a.RigidBody.Orientation, b.RigidBody.Orientation,
                a.RigidBody.Position, b.RigidBody.Position, out var pA, out var pB, out var normal, out var depth),
                Is.True);
            bool keep = world.NarrowPhaseFilter!.Filter(a, b, ref pA, ref pB, ref normal, ref depth);
            Assert.That(keep, Is.EqualTo(face == left));
            if (!keep) continue;

            JVector up = ground.Orientation.GetBasisY();
            Assert.That(depth, Is.EqualTo((Real)0.004).Within((Real)1e-5));
            JVector expected = body.Position - (Real)0.5 * up;
            Assert.That(JVector.MaxAbs((sphereFirst ? pA : pB) - expected), Is.LessThan((Real)1e-5));
            Assert.That(JVector.MaxAbs(pA - pB - depth * normal), Is.LessThan((Real)1e-5));
        }
    }

    [TestCase(0.04)]
    [TestCase(0.4)]
    [TestCase(4)]
    public void FlatSeam_OnlyTheSupportingFaceContributes(double edgeLength)
    {
        using World world = new(null) { Gravity = JVector.Zero };
        FrictionlessGround(world, Diamond(halfEdge: (Real)(edgeLength / 2)));
        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector((Real)0.02, (Real)0.496, 0));
        world.Step((Real)0.01);
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(ball.Velocity.X, Is.Zero.Within((Real)1e-5));
        Assert.That(ball.Velocity.Y, Is.Zero.Within((Real)1e-5));
    }

    // The seam follows X. The edge leading to the ramp at negative X
    // drops only two micrometers over four meters, within the flat tolerance.
    [Test]
    public void NearlyCoplanarSeam_LongEdgeDoesNotHideTheSupportingFace()
    {
        using World world = new(null) { Gravity = JVector.Zero };
        TriangleMesh mesh = new(
            [JVector.Zero, new(0, 0, 4), new(2, 0, 0), new(0, (Real)(-2e-6), -4), new(-2, (Real)0.06, 0)],
            [0, 1, 2, 0, 2, 3, 0, 3, 4]);
        FrictionlessGround(world, mesh);

        // Only the low rim reaches across the seam onto triangle 0.
        var wheel = world.CreateRigidBody();
        wheel.AddShape(new CylinderShape((Real)0.4, (Real)0.47));
        wheel.Orientation = JQuaternion.CreateRotationX(MathR.PI / 2 + (Real)0.015);
        wheel.Position = new JVector((Real)0.65, (Real)0.46, (Real)(-0.185));
        wheel.Velocity = -JVector.UnitY;

        world.Step((Real)0.01);

        Assert.That(wheel.Contacts, Is.Not.Empty);
    }

    // The sphere overlaps all three triangles. The closest edge of triangle 2
    // leads to 1, but only 0 covers the bottom of the sphere. Stopping at 1
    // would apply a spurious lateral impulse at the second seam.
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void TwoSeamsUnderOneShape_ResolveToTheSupportingFace(bool reversed, bool parallel)
    {
        using World world = new(parallel ? JitterThreadPool.Shared : null) { Gravity = JVector.Zero };
        TriangleMesh mesh = new(
            [new JVector(-2, 0, 0), new JVector(0, 0, 2), new JVector(0, 0, -2),
                new JVector((Real)0.04, 0, 0), new JVector(2, 0, 0)],
            [0, 1, 2, 1, 3, 2, 1, 4, 3]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        for (int i = 0; i < 3; i++)
            ground.AddShape(new TriangleShape(mesh, reversed ? 2 - i : i), MassInertiaUpdateMode.Preserve);

        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector((Real)(-0.03), (Real)0.496, 1));
        world.Step((Real)0.01);
        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(JVector.MaxAbs(ball.Velocity), Is.LessThan((Real)1e-5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CoplanarSeam_BoxKeepsFullDepthAndSurfaceAnchors(bool boxFirst)
    {
        using World world = new(null) { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = false };
        var shape = boxFirst ? new BoxShape(1) : null;
        FrictionlessGround(world, Diamond());
        var box = world.CreateRigidBody();
        box.AddShape(shape ?? new BoxShape(1));
        box.Position = new JVector((Real)0.35, (Real)0.48, 0);

        world.Step((Real)0.001);
        Assert.That(box.Contacts, Is.Not.Empty);
        foreach (var arbiter in box.Contacts)
        {
            ref var data = ref arbiter.Handle.Data;
            var contact = data.Contact0;
            JVector onGround = boxFirst ? contact.Position2 : contact.Position1;
            JVector onBox = boxFirst ? contact.Position1 : contact.Position2;
            Assert.That(onGround.Y, Is.Zero.Within((Real)1e-5));
            Assert.That(onBox.Y, Is.EqualTo((Real)(-0.5)).Within((Real)1e-5));
        }
    }

    // Rounding the contact through world space can put a vertex hit just
    // beyond both incident segments. It is still an internal vertex.
    [Test]
    public void OffsetGrid_InternalVertexDoesNotKickTheSphereSideways()
    {
        using World world = new(null) { Gravity = JVector.Zero };
        JVector center = new((Real)0.1, 0, (Real)0.1);
        var mesh = new TriangleMesh(
            [center, center + JVector.UnitZ, center + JVector.UnitX, center - JVector.UnitZ, center - JVector.UnitX],
            [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1]);
        var ground = Ground(world, mesh);
        ground.Orientation = JQuaternion.CreateRotationZ((Real)0.32);
        ground.Position = new JVector(27, 4, -68);

        JVector up = ground.Orientation.GetBasisY();
        JVector local = center + new JVector((Real)(-0.03), (Real)0.496, (Real)(-0.03));
        var ball = DropSphere(world, new SphereShape((Real)0.5),
            ground.Position + JVector.Transform(local, ground.Orientation));
        ball.Velocity = -up;
        world.Step((Real)0.01);

        Assert.That(ball.Contacts.Count, Is.EqualTo(1));
        Assert.That(JVector.MaxAbs(ball.Contacts.Single().Handle.Data.Normal - up), Is.LessThan((Real)1e-4));
        Assert.That(JVector.MaxAbs(ball.Velocity), Is.LessThan((Real)1e-4));
    }

    // Reduced from a wheel rolling on a 40 mm grid. At this orientation the
    // side of the wheel just touches the first triangle. Its discrete MPR
    // depth can round to -8e-9. Preserving that point as a sweep anchor puts
    // the load 79 mm ahead of the axle and launches the wheel at 1.38 m/s.
    [Test]
    public void TangentWheelOnGrid_DiscreteContactDoesNotBecomeASweep()
    {
        using World world = new(null) { SubstepCount = 10, SolverIterations = (6, 2) };
        TriangleMesh mesh = new(
            [new JVector(0.2f, 0, 1.4f), new JVector(0.2f, 0, 1.44f), new JVector(0.24f, 0, 1.4f),
                new JVector(-1, 0, 1.4f), new JVector(-1, 0, 2), new JVector(0.2f, 0, 2),
                new JVector(0.24f, 0, 1.44f)],
            [0, 1, 2, 0, 3, 1, 1, 3, 4, 1, 4, 5, 2, 1, 6]);
        Ground(world, mesh);

        var wheel = world.CreateRigidBody();
        wheel.AddShape(new CylinderShape((Real)0.4, (Real)0.47));
        wheel.SetMassInertia((Real)0.95);
        wheel.Friction = (Real)1.2;
        wheel.Orientation = new JQuaternion(-0.20835686f, -0.20835699f, -0.67571247f, 0.6757126f);
        wheel.Position = new JVector(-1.14145536e-7f, 0.46200034f, 1.5188459f);
        JVector axle = wheel.Orientation.GetBasisY();
        wheel.Velocity = (Real)9.4 * (JVector.UnitY % axle);
        wheel.AngularVelocity = -20 * axle;
        world.Step((Real)0.01);

        Assert.That(wheel.Contacts, Is.Not.Empty);
        Assert.That(MathR.Abs(wheel.Velocity.Y), Is.LessThan((Real)0.01));
    }
}
