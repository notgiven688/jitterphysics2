using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class CcdSeamTests
{
    private const Real Radius = (Real)0.47;

    private static RigidBody Roller(World world, JVector position, Real speed, RigidBodyShape? shape = null)
    {
        var wheel = world.CreateRigidBody();
        wheel.AddShape(shape ?? new CylinderShape((Real)0.4, Radius));
        wheel.Friction = wheel.Restitution = 0;
        wheel.Damping = (0, 0);
        wheel.EnableCcd = true;
        wheel.Position = position;
        wheel.Orientation = JQuaternion.CreateRotationX(MathR.PI / 2);
        wheel.Velocity = speed * JVector.UnitX;
        wheel.AngularVelocity = -speed / Radius * JVector.UnitZ;
        return wheel;
    }

    // At the start of the step the wheel touches the left face. Its leading
    // rim will reach the right triangle before the bottom crosses the seam.
    [TestCase(0, false)]
    [TestCase(0, true)]
    [TestCase(0.005, false)]
    [TestCase(0.005, true)]
    public void RollingWheel_SeamCrossingIsNotAnImpact(double overlap, bool wheelFirst)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, SolverIterations = (6, 2) };
        const Real speed = 12;
        if (!wheelFirst) FrictionlessGround(world, Diamond());
        var wheel = Roller(world, new((Real)(-0.1), Radius - (Real)overlap, 0), speed);
        if (wheelFirst) FrictionlessGround(world, Diamond());

        world.Step((Real)0.01, false);

        Assert.That(wheel.Position.X, Is.Positive);
        Assert.That(wheel.Velocity.Y, Is.Zero.Within((Real)1e-3));
        Assert.That(wheel.AngularVelocity.Z, Is.EqualTo(-speed / Radius).Within((Real)1e-3));
    }

    // Start on the ground, with no overlap. A 2 mm change in height over two
    // metres must not launch the wheel, even when it crosses a shared vertex.
    [TestCase("cylinder", -0.002, false)]
    [TestCase("cylinder", 0.002, false)]
    [TestCase("cylinder", -0.002, true)]
    [TestCase("cylinder", 0.002, true)]
    [TestCase("capsule", -0.002, true)]
    [TestCase("capsule", 0.002, true)]
    [TestCase("ellipsoid", -0.002, true)]
    [TestCase("ellipsoid", 0.002, true)]
    public void RollingBody_StaysOnGentleFold(string kind, double rise, bool split)
    {
        using World world = new() { SubstepCount = 10, SolverIterations = (6, 2) };
        TriangleMesh road = split
            ? Strip([new(-2, 0, 0), JVector.Zero, new(2, (Real)rise, 0)], [-2, 0, 2])
            : Fold(0, rise);
        FrictionlessGround(world, road);
        RigidBodyShape shape = kind switch
        {
            "cylinder" => new CylinderShape((Real)0.4, Radius),
            "capsule" => new CapsuleShape(Radius, (Real)0.4),
            "ellipsoid" => new TransformedShape(new SphereShape(Radius), JMatrix.CreateScale(1, (Real)1.5, 1)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var wheel = Roller(world, new((Real)(-1.32), Radius, 0), 12, shape);

        for (int i = 0; i < 19; i++)
        {
            world.Step((Real)0.01, false);
            Real height = MathR.Max(0, wheel.Position.X) * (Real)rise / 2;
            Assert.That(wheel.Position.Y - height, Is.LessThan(Radius + (Real)0.001), $"Step {i}");
            Assert.That(wheel.Velocity.Y, Is.LessThan((Real)0.02), $"Step {i}");
        }

        Assert.That(wheel.Position.X, Is.GreaterThan((Real)0.9));
    }

    // The leading rim reaches the seam before the bottom of the wheel reaches
    // the ramp. Discarding the entire hit lets the wheel sink into the ramp.
    [TestCase(false, false)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(true, true)]
    public void RollingWheel_ClimbsRampWithoutSpinImpulse(bool wheelFirst, bool split)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, SolverIterations = (6, 2) };
        const Real speed = 100, slope = (Real)0.1;
        // A later sweep can also reach the diagonal across the ramp.
        var road = split
            ? Strip([new(-2, 0, 0), JVector.Zero, new(2, 2 * slope, 0)], [-2, 2])
            : Fold(0, 2 * slope);
        if (!wheelFirst) FrictionlessGround(world, road);
        var wheel = Roller(world, new((Real)(-0.35), Radius - (Real)0.005, 0), speed);
        if (wheelFirst) FrictionlessGround(world, road);

        world.Step((Real)0.01, false);

        // CCD can leave a small gap while the wheel is still approaching the ramp.
        // Measure clearance along the ramp normal, then check tangency on the next step.
        Real clearance = (wheel.Position.Y - slope * wheel.Position.X) / MathR.Sqrt(1 + slope * slope) - Radius;
        Assert.That(wheel.Position.X, Is.GreaterThan((Real)0.6));
        Assert.That(clearance, Is.InRange((Real)(-1e-4), world.ContactSettings.BreakThreshold));
        Assert.That(wheel.AngularVelocity.Z, Is.EqualTo(-speed / Radius).Within((Real)0.01));

        world.Step((Real)0.01, false);

        Assert.That(wheel.Velocity.Y, Is.EqualTo(slope * wheel.Velocity.X).Within((Real)0.02));
        Assert.That(wheel.AngularVelocity.Z, Is.EqualTo(-speed / Radius).Within((Real)0.01));
    }

    // At a 5 cm lateral offset the sweep used to fail on one of the two
    // diagonals, leaving the wheel 44 mm inside the ramp after one step.
    [Test]
    public void OffsetWheel_ClimbsEitherRampDiagonal([Values] bool flip, [Values] bool wheelFirst)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, SolverIterations = (6, 2) };
        const Real slope = (Real)0.1, speed = 60;
        var road = Strip([new(-2, 0, 0), JVector.Zero, new(2, 2 * slope, 0)], [-2, 2], flip);
        if (!wheelFirst) FrictionlessGround(world, road);
        var wheel = Roller(world, new((Real)(-0.18), Radius, (Real)0.05), speed);
        if (wheelFirst) FrictionlessGround(world, road);

        world.Step((Real)0.01, false);

        Real clearance = (wheel.Position.Y - slope * wheel.Position.X) / MathR.Sqrt(1 + slope * slope) - Radius;
        Assert.That(wheel.Position.X, Is.GreaterThan((Real)0.3));
        Assert.That(clearance, Is.InRange((Real)(-1e-4), world.ContactSettings.BreakThreshold));
        Assert.That(wheel.Velocity.Y, Is.EqualTo(slope * wheel.Velocity.X).Within((Real)0.001));
        Assert.That(wheel.AngularVelocity.X, Is.Zero.Within((Real)0.001));
        Assert.That(wheel.AngularVelocity.Z, Is.EqualTo(-speed / Radius).Within((Real)0.001));
    }

    // The tread spans two rows. Choosing whichever end swept into the
    // vertex first would tip the wheel even though both ends are supported.
    [TestCase(false)]
    [TestCase(true)]
    public void RollingWheel_ClimbsAcrossSplitRampWithoutTipping(bool flip)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, SolverIterations = (6, 2) };
        const Real speed = 60, slope = (Real)0.02;
        FrictionlessGround(world, Strip([new(-2, 0, 0), JVector.Zero, new(2, 2 * slope, 0)], [-2, 0, 2], flip));
        var wheel = Roller(world, new((Real)(-0.198), Radius - (Real)0.005, (Real)0.05), speed);

        world.Step((Real)0.01, false);

        Assert.That(wheel.Velocity.Y, Is.EqualTo(slope * wheel.Velocity.X).Within((Real)0.001));
        Assert.That(wheel.AngularVelocity.X, Is.Zero.Within((Real)0.001));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SpinningBody_LandsWithoutConvertingSpinIntoLift(bool capsule)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, SolverIterations = (6, 2) };
        // One large triangle for the cylinder. The capsule spans several grid faces.
        Real half = (Real)0.5;
        FrictionlessGround(world, capsule
            ? Strip([new(-half, 0, 0), JVector.Zero, new(half, 0, 0)], [-half, 0, half])
            : new TriangleMesh([new(-8, 0, 8), new(8, 0, 8), new(0, 0, -8)], [0, 1, 2]));
        Real radius = capsule ? (Real)0.26 : Radius;
        var body = Roller(world, new((Real)(-0.05), radius + (Real)0.006, 0), 0,
            capsule ? new CapsuleShape(radius, (Real)0.72) : null);
        body.Velocity = -3 * JVector.UnitY;
        JVector spin = -30 / radius * JVector.UnitZ;
        body.AngularVelocity = spin;

        world.Step((Real)0.01, false);

        Assert.That(body.Velocity.Y, Is.Zero.Within((Real)0.001));
        Assert.That((body.AngularVelocity - spin).Length(), Is.LessThan((Real)0.001));
    }

    [Test]
    public void SpinningWheel_OverhangingLedge_TipsAboutTheSupportedEnd()
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, SolverIterations = (6, 2) };
        FrictionlessGround(world, new TriangleMesh([new(-4, 0, 0), new(4, 0, 0), new(0, 0, -4)], [0, 1, 2]));
        // Only the last 7 cm of the tread lie over the platform.
        var wheel = Roller(world, new(0, Radius + (Real)0.02, (Real)0.13), 12);
        wheel.Velocity -= 4 * JVector.UnitY;

        world.Step((Real)0.01, false);

        Assert.That(wheel.AngularVelocity.X, Is.GreaterThan(1));
        Assert.That(wheel.Velocity.Y, Is.Negative);
    }

    [Test]
    public void RollingWheel_FlatSeamsDoNotUseUpCcdPassesBeforeWall()
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 10, CcdIterations = 4 };
        // Four seams before the wheel reaches the wall. Each false hit
        // would consume one discovery pass, leaving none for the wall.
        Real[] x = [-2, (Real)0.08, (Real)0.13, (Real)0.18, (Real)0.23, 2];
        FrictionlessGround(world, Strip(x.Select(t => new JVector(t, 0, 0)).ToArray(), [-1, 1]));
        var wheel = Roller(world, new(0, Radius - (Real)0.005, 0), 42);
        var wall = world.CreateRigidBody();
        wall.MotionType = MotionType.Static;
        wall.AddShape(new BoxShape((Real)0.1, 4, 4));
        wall.Position = new JVector((Real)0.77, 0, 0);
        wall.Friction = wall.Restitution = 0;

        world.Step((Real)0.01, false);

        Assert.That(wall.Contacts, Is.Not.Empty);
        Assert.That(wheel.Position.X + Radius, Is.LessThanOrEqualTo((Real)0.72));
    }

    // All four triangles meet at the origin. A sweep can return only oblique
    // hits on the diagonals, or need a second hit after the first impulse.
    [TestCase(true)]
    [TestCase(false)]
    public void FallingBody_ObliqueSeamHitsStillSupportLanding(bool capsule)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 1 };
        FrictionlessGround(world, new TriangleMesh(
            [new(-8, 0, 8), new(8, 0, 8), new(0, 0, -8), new(0, 0, 8), JVector.Zero],
            [0, 3, 4, 0, 4, 2, 3, 1, 4, 4, 1, 2]));
        var body = world.CreateRigidBody();
        if (capsule)
        {
            body.AddShape(new CapsuleShape((Real)0.26, (Real)0.72));
            body.Orientation = JQuaternion.CreateRotationZ((Real)0.092);
            body.AngularVelocity = -20 * JVector.UnitZ;
        }
        else body.AddShape(new CylinderShape((Real)0.21, (Real)0.44));
        body.Position = new JVector(capsule ? (Real)0.1 : (Real)0.001, 1, (Real)0.2);
        body.Velocity = -200 * JVector.UnitY;
        body.Damping = (0, 0);
        body.Friction = body.Restitution = 0;
        body.EnableCcd = true;

        world.Step((Real)0.01, false);

        Assert.That(body.Position.Y, Is.Positive);
    }

    [Test]
    public void FallingSphere_HitsFlatSeamFromAbove()
    {
        using World world = new() { Gravity = JVector.Zero };
        FrictionlessGround(world, Diamond());
        var ball = DropSphere(world, new SphereShape((Real)0.5), JVector.UnitY);
        ball.Velocity = -200 * JVector.UnitY;
        ball.EnableCcd = true;

        world.Step((Real)0.01, false);

        Assert.That(ball.Position.Y, Is.GreaterThanOrEqualTo((Real)0.5));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RotatingPlatform_SeamNormalFollowsTheSurfaceAtImpact(bool sphereFirst)
    {
        using World world = new() { Gravity = JVector.Zero };
        const Real radius = (Real)0.5, speed = 20;
        var sphere = world.CreateRigidBody();
        if (sphereFirst) sphere.AddShape(new SphereShape(radius));

        // The seam lies one metre from the platform's rotation axis.
        var platform = FrictionlessGround(world, new TriangleMesh(
            [new(-1, 0, 0), new(1, 0, 2), new(1, 0, -2), new(3, 0, 0)],
            [0, 1, 2, 1, 3, 2]));
        platform.MotionType = MotionType.Kinematic;
        platform.AngularVelocity = speed * JVector.UnitZ;
        if (!sphereFirst) sphere.AddShape(new SphereShape(radius));

        // At 5 ms the sphere is tangent to the platform at the midpoint of the seam.
        var rotation = JQuaternion.CreateRotationZ(speed * (Real)0.005);
        JVector expectedNormal = JVector.Transform(JVector.UnitY, rotation);
        JVector expectedArm = JVector.Transform(JVector.UnitX, rotation);
        sphere.Position = expectedArm + radius * expectedNormal + (Real)0.5 * JVector.UnitY;
        sphere.Velocity = -100 * JVector.UnitY;
        sphere.AngularVelocity = -15 * JVector.UnitZ;
        sphere.Friction = sphere.Restitution = 0;
        sphere.Damping = (0, 0);
        sphere.EnableCcd = true;

        world.PreSubStep += _ =>
        {
            ref var data = ref sphere.Contacts.Single().Handle.Data;
            JVector normal = sphereFirst ? -data.Normal : data.Normal;
            JVector arm = sphereFirst ? data.Contact0.RelativePosition2 : data.Contact0.RelativePosition1;
            Assert.That((normal - expectedNormal).Length(), Is.LessThan((Real)0.001));
            Assert.That((arm - expectedArm).Length(), Is.LessThan((Real)0.002));
        };
        world.Step((Real)0.01, false);

        Assert.That((sphere.AngularVelocity + 15 * JVector.UnitZ).Length(), Is.LessThan((Real)1));
    }

    // One end begins below the plane, outside the platform. The other end
    // sweeps down onto the platform at its internal seam.
    [Test]
    public void RotatingBoxOverhang_FaceHitAtSeamStillCounts()
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = 1 };
        TriangleMesh platform = new(
            [new((Real)(-0.75), 0, 1), new((Real)0.75, 0, 1), new(0, 0, -1), new(0, 0, 1)],
            [0, 3, 2, 3, 1, 2]);
        FrictionlessGround(world, platform);
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(2, (Real)0.1, (Real)0.1));
        box.Damping = (0, 0);
        box.Friction = box.Restitution = 0;
        box.Orientation = JQuaternion.CreateRotationZ((Real)0.5);
        // Put the corner's circular path through the seam at x = y = 0.
        // The squared horizontal offset is 1² + 0.05² - 0.3².
        box.Position = new JVector(-MathR.Sqrt((Real)0.9125), (Real)0.3, 0);
        box.AngularVelocity = -100 * JVector.UnitZ;
        box.EnableCcd = true;

        world.Step((Real)0.01, false);

        Assert.That(box.AngularVelocity.Z, Is.GreaterThan((Real)(-99)));
    }
}
