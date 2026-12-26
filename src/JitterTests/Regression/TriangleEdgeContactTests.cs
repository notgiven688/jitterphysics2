namespace JitterTests.Regression;

public class TriangleEdgeContactTests
{
    private const Real SphereRadius = (Real)0.5;
    private const Real CenterHeight = SphereRadius - (Real)0.005;

    private static RigidBody SphereOnGrid(World world, Real friction)
    {
        List<JTriangle> triangles = new();
        for (int x = -3; x < 3; x++)
        for (int z = -1; z < 1; z++)
        {
            JVector a = new(x, 0, z), b = new(x + 1, 0, z);
            JVector c = new(x, 0, z + 1), d = new(x + 1, 0, z + 1);
            triangles.Add(new JTriangle(a, c, b));
            triangles.Add(new JTriangle(b, c, d));
        }

        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(new TriangleMesh(triangles)), MassInertiaUpdateMode.Preserve);

        var ball = world.CreateRigidBody();
        ball.AddShape(new SphereShape(SphereRadius));
        ball.Damping = (0, 0);
        ball.Friction = ground.Friction = friction;
        ball.Restitution = ground.Restitution = 0;
        return ball;
    }

    [TestCase(0.02, false)]
    [TestCase(0.02, true)]
    [TestCase(0.25, false)]
    [TestCase(0.25, true)]
    public void SphereSlidingAcrossGrid_KeepsStraightPath(double z, bool auxiliaryContacts)
    {
        using World world = new() { EnableAuxiliaryContactPoints = auxiliaryContacts };
        var ball = SphereOnGrid(world, 0);
        const Real dt = (Real)1 / 128;
        JVector velocity = 4 * JVector.UnitX;

        // Start half a step off the grid. The sphere overlaps several triangles near
        // a seam, but its lowest point is strictly inside one face at each sample.
        JVector start = new((Real)(-2.5) + velocity.X * dt / 2, CenterHeight, (Real)z);
        ball.Position = start;
        ball.Velocity = velocity;

        for (int i = 1; i <= 160; i++)
        {
            world.Step(dt, false);
            JVector expected = start + (i * dt) * velocity;
            Assert.That(JVector.MaxAbs(ball.Velocity - velocity), Is.LessThan((Real)2e-4), $"Step {i}");
            Assert.That(JVector.MaxAbs(ball.Position - expected), Is.LessThan((Real)1e-4), $"Step {i}");
            Assert.That(ball.Contacts.Count, Is.EqualTo(1), $"Step {i}");
        }
    }

    // Roll along a seam or cut diagonally across it. Both paths go through the
    // central vertex, where several triangles can support the same contact.
    [TestCase(0)]
    [TestCase(1)]
    public void SphereRollingThroughGridVertex_KeepsSpeedAndSpin(int lateralSpeed)
    {
        using World world = new();
        var ball = SphereOnGrid(world, (Real)0.5);
        const int steps = 160;
        const Real dt = (Real)1 / 128;
        JVector velocity = new(4, 0, lateralSpeed);
        JVector spin = (1 / SphereRadius) * (JVector.UnitY % velocity);
        JVector start = CenterHeight * JVector.UnitY - (steps / 2 * dt) * velocity;
        ball.Position = start;
        ball.Velocity = velocity;
        ball.AngularVelocity = spin;

        for (int i = 1; i <= steps; i++)
        {
            world.Step(dt, false);
            JVector expected = start + (i * dt) * velocity;
            Assert.That(JVector.MaxAbs(ball.Position - expected), Is.LessThan((Real)1e-4), $"Step {i}");
            Assert.That(JVector.MaxAbs(ball.Velocity - velocity), Is.LessThan((Real)2e-4), $"Step {i}");
            Assert.That(JVector.MaxAbs(ball.AngularVelocity - spin), Is.LessThan((Real)2e-4), $"Step {i}");
        }
    }

    // Bisect one flat triangle along x = 0. The curved tread overlaps the second
    // triangle before the cylinder's resting line reaches it.
    [TestCase(true)]
    [TestCase(false)]
    public void CylinderRollingAcrossFlatSeam_StaysOnTheGround(bool auxiliaryContacts)
    {
        using World world = new()
        {
            SubstepCount = 10,
            SolverIterations = (6, 2),
            EnableAuxiliaryContactPoints = auxiliaryContacts
        };

        TriangleMesh mesh = new(
            [new JVector(-8, 0, 8), new JVector(8, 0, 8), new JVector(0, 0, -8), new JVector(0, 0, 8)],
            [0, 3, 2, 3, 1, 2]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);

        const Real radius = (Real)0.47;
        const Real width = (Real)0.4;
        var wheel = world.CreateRigidBody();
        wheel.AddShape(new CylinderShape(width, radius));
        wheel.SetMassInertia((Real)0.95);
        wheel.Friction = (Real)1.2;
        wheel.Orientation = JQuaternion.CreateRotationY(-4 * MathR.PI / 180) *
            JQuaternion.CreateRotationZ(-MathR.PI / 2);
        wheel.Position = new JVector((Real)(-0.24), radius - (Real)0.003, 0);
        JVector axle = wheel.Orientation.GetBasisY();
        wheel.Velocity = 20 * radius * (JVector.UnitY % axle);
        wheel.AngularVelocity = -20 * axle;

        for (int i = 0; i < 40; i++)
        {
            world.Step((Real)0.01, false);
            Real tilt = wheel.Orientation.GetBasisY().Y;
            Real extent = radius * MathR.Sqrt(1 - tilt * tilt) + width / 2 * MathR.Abs(tilt);
            Assert.That(wheel.Position.Y - extent, Is.InRange((Real)(-0.012), (Real)0.001), $"Step {i}");
        }

        Assert.That(wheel.Position.X, Is.GreaterThan(0));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SphereOverlappingSharedEdge_OnlyTheSupportingFaceContributes(bool sphereFirst)
    {
        using World world = new();
        TriangleMesh mesh = new(
            [new JVector(-2, 0, 0), new JVector(0, 0, 2), new JVector(0, 0, -2), new JVector(2, 0, 0)],
            [0, 1, 2, 1, 3, 2]);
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

    [TestCase(0.002)]
    [TestCase(0.02)]
    [TestCase(0.4)]
    public void SphereOnConvexRidge_KeepsSupportWhenBothFaceProjectionsMiss(double slope)
    {
        using World world = new();
        Real height = -2 * (Real)slope;
        TriangleMesh mesh = new(
            [new JVector(-2, height, 0), new JVector(0, 0, 2), new JVector(0, 0, -2), new JVector(2, height, 0)],
            [0, 1, 2, 1, 3, 2]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);

        var ball = world.CreateRigidBody();
        ball.AddShape(new SphereShape((Real)0.5));
        ball.Position = new JVector(0, (Real)0.496, 0);
        world.Step((Real)0.01, false);
        Assert.That(ball.Contacts, Is.Not.Empty);
        Assert.That(ball.Velocity.Y, Is.GreaterThan((Real)(-0.01)));
    }

    [Test]
    public void TiltedRimAtBottomOfCrease_KeepsAFiniteEdgeContact()
    {
        using World world = new();
        TriangleMesh mesh = new(
            [new JVector(-3, (Real)0.15, 0), new JVector(0, 0, 3),
                new JVector(0, 0, -3), new JVector(3, (Real)0.15, 0)],
            [0, 1, 2, 1, 3, 2]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);

        // Align the bottom of the rim with the crease. At positive penetration
        // each face's normal projects the rim just past the shared edge.
        var body = world.CreateRigidBody();
        var wheel = new CylinderShape((Real)0.4, (Real)0.47);
        body.AddShape(wheel);
        body.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 2 + MathR.PI / 16);
        wheel.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, body.Orientation), out var rim);
        body.Position = -JVector.Transform(rim, body.Orientation) - (Real)0.007 * JVector.UnitY;

        world.Step((Real)0.01, false);
        Assert.That(body.Contacts, Is.Not.Empty);
    }

    [Test]
    public void BoxOnShallowPeak_KeepsTheVertexContact()
    {
        using World world = new();
        const Real y = (Real)(-0.04);
        TriangleMesh mesh = new(
            [JVector.Zero, new JVector(2, y, 0), new JVector(1, y, -2), new JVector(-1, y, -2),
                new JVector(-2, y, 0), new JVector(-1, y, 2), new JVector(1, y, 2)],
            [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5, 0, 5, 6, 0, 6, 1]);

        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(1));
        box.Position = new JVector(0, (Real)0.496, 0);
        world.Step((Real)0.01, false);
        Assert.That(box.Contacts, Is.Not.Empty);
    }

    [Test]
    public void SeparatedEdgeContact_PreservesSweepAnchors()
    {
        using World world = new();
        TriangleMesh mesh = new(
            [new JVector(-2, 0, 0), new JVector(0, 0, 2), new JVector(0, 0, -2), new JVector(2, 0, 0)],
            [0, 1, 2, 1, 3, 2]);
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);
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
