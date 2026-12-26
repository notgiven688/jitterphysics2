using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class MotionTests
{
    private const Real SphereRadius = (Real)0.5;
    private const Real CenterHeight = SphereRadius - (Real)0.005;

    private static RigidBody SphereOnGrid(World world, Real friction)
    {
        JVector[] profile = [new(-3, 0, 0), new(-2, 0, 0), new(-1, 0, 0), JVector.Zero,
            new(1, 0, 0), new(2, 0, 0), new(3, 0, 0)];
        var ground = Ground(world, Strip(profile, [-1, 0, 1]));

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

    // The tread overlaps the second triangle before the resting line reaches it.
    // Repeat on a 28% cross slope, measuring separation along the surface normal.
    [TestCase(0, true)]
    [TestCase(0, false)]
    [TestCase(-0.28, true)]
    [TestCase(-0.28, false)]
    public void CylinderRollingAcrossCoplanarSeam_StaysOnTheGround(double slope, bool auxiliaryContacts)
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
        var ground = Ground(world, mesh);
        var bank = JQuaternion.CreateRotationZ(MathR.Atan((Real)slope));
        ground.Orientation = bank;
        var up = bank.GetBasisY();

        const Real radius = (Real)0.47;
        const Real width = (Real)0.4;
        var wheel = world.CreateRigidBody();
        wheel.AddShape(new CylinderShape(width, radius));
        wheel.SetMassInertia((Real)0.95);
        wheel.Friction = (Real)1.2;
        wheel.Orientation = bank * JQuaternion.CreateRotationY(-4 * MathR.PI / 180) *
            JQuaternion.CreateRotationZ(-MathR.PI / 2);
        wheel.Position = JVector.Transform(new JVector((Real)(-0.24), radius - (Real)0.003, 0), bank);
        JVector axle = wheel.Orientation.GetBasisY();
        wheel.Velocity = 20 * radius * (up % axle);
        wheel.AngularVelocity = -20 * axle;

        for (int i = 0; i < 40; i++)
        {
            world.Step((Real)0.01, false);
            Real tilt = JVector.Dot(wheel.Orientation.GetBasisY(), up);
            Real extent = radius * MathR.Sqrt(1 - tilt * tilt) + width / 2 * MathR.Abs(tilt);
            Real gap = JVector.Dot(wheel.Position, up) - extent;
            Assert.That(gap, Is.InRange((Real)(-0.012), (Real)0.001), $"Step {i}");
        }

        Assert.That(JVector.Dot(wheel.Position, bank.GetBasisX()), Is.GreaterThan(0));
    }

    [Test]
    public void SlidingBox_ClearsCliffWithoutHittingBackOfWall()
    {
        using World world = new();
        var ground = Ground(world, Strip([new(-4, 0, 0), JVector.Zero, new(0, -2, 0)], [-3, 3]));
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(1));
        box.Damping = (0, 0);
        box.Friction = ground.Friction = box.Restitution = ground.Restitution = 0;
        box.Position = new JVector((Real)(-1.038), (Real)0.495, 0);
        box.Velocity = 3 * JVector.UnitX;

        for (int i = 0; i < 80; i++)
        {
            world.Step((Real)0.01, false);
            Assert.That(box.Velocity.X, Is.GreaterThan((Real)2.99), $"Step {i}");
        }
    }

    private static Real MinimumHeightAfterDrop(World world, RigidBodyShape shape, JVector start, double degrees, int hz)
    {
        var body = world.CreateRigidBody();
        body.AddShape(shape);
        body.Position = start;
        body.Orientation = JQuaternion.CreateRotationZ((Real)(degrees * Math.PI / 180));

        Real minY = start.Y;
        for (int i = 0; i < hz; i++)
        {
            world.Step((Real)1 / hz, false);
            minY = MathR.Min(minY, body.Position.Y);
        }

        return minY;
    }

    private static TriangleMesh Floor(bool split) =>
        Strip([new(-2, 0, 0), JVector.Zero, new(2, 0, 0)], split ? [-2, 0, 2] : [-2, 2]);

    [TestCase(false, 0)]
    [TestCase(true, 0)]
    [TestCase(true, 0.005)]
    public void TiltedBox_LandsOnFlatSeam(bool split, double offset)
    {
        using World world = new();
        Ground(world, Floor(split));
        JVector start = new((Real)offset, (Real)1.5, (Real)0.75);
        Real minY = MinimumHeightAfterDrop(world, new BoxShape(1), start, 45, 100);
        Assert.That(minY, Is.GreaterThan((Real)0.4));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TiltedCylinder_LandsOnFlatSeam(bool split)
    {
        using World world = new();
        Ground(world, Floor(split));
        // A wheel with 10 degrees of camber. Its low rim is within 1 mm of the seam.
        var wheel = new CylinderShape((Real)0.4, (Real)0.47);
        JVector start = new((Real)0.115, (Real)1.5, (Real)0.75);
        Real minY = MinimumHeightAfterDrop(world, wheel, start, 100, 100);
        Assert.That(minY, Is.GreaterThan((Real)0.1));
    }

    [TestCase(0, 0, 0)]            // Flat
    [TestCase(0, 0.5, 0)]          // Floor to ramp
    [TestCase(0, 0.5, 0.001)]
    [TestCase(0.25, 0.25, 0)]      // Valley
    [TestCase(0.25, 0.25, 0.001)]
    [TestCase(-0.25, -0.25, 0)]    // Ridge
    [TestCase(-0.25, -0.25, 0.001)]
    public void TiltedBox_LandsBetweenTwoTriangles(double leftY, double rightY, double offset)
    {
        using World world = new();
        Ground(world, Fold(leftY, rightY));

        Real minY = MinimumHeightAfterDrop(world, new BoxShape(1), new((Real)offset, (Real)1.5, 0), 45, 100);
        Assert.That(minY, Is.GreaterThan((Real)0.4));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Sphere_LandsOnCrestWithoutSinking(bool split)
    {
        using World world = new();
        Ground(world, Strip([new(-2, (Real)(-0.25), 0), JVector.Zero, new(2, (Real)(-0.25), 0)],
            split ? [-2, 0, 2] : [-2, 2]));

        Real minY = MinimumHeightAfterDrop(world, new SphereShape((Real)0.5), new(0, (Real)1.1, 0), 0, 60);
        // The first step that detects overlap starts at y = 0.479.
        Assert.That(minY, Is.GreaterThan((Real)0.45));
    }
}
