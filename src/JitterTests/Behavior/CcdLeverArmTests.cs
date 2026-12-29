namespace JitterTests.Behavior;

public class CcdLeverArmTests
{
    // Near the end of the arc, the tip approaches the wall much more slowly
    // than it did at the start. The sweep must still stop it crossing the wall.
    [TestCase(false, 1)]
    [TestCase(true, 1)]
    [TestCase(false, 4)]
    [TestCase(true, 4)]
    public void RotatingBar_StopsBeforeCrossingTheWall(bool barFirst, int substeps)
    {
        using World world = new() { Gravity = JVector.Zero, SubstepCount = substeps };
        var bar = world.CreateRigidBody();
        var wall = world.CreateRigidBody();
        wall.MotionType = MotionType.Static;
        wall.Position = new JVector((Real)1.8, 0, 0);
        if (barFirst) bar.AddShape(new BoxShape(4, (Real)0.2, (Real)0.2));
        wall.AddShape(new BoxShape((Real)0.1, 10, 10));
        if (!barFirst) bar.AddShape(new BoxShape(4, (Real)0.2, (Real)0.2));
        bar.Orientation = JQuaternion.CreateRotationZ(MathR.PI / 2);
        bar.AngularVelocity = new JVector(0, 0, -150);
        bar.EnableCcd = true;
        bar.Damping = (0, 0);
        bar.Friction = bar.Restitution = wall.Friction = wall.Restitution = 0;

        world.Step((Real)0.01, false);

        bar.Shapes[0].CalculateBoundingBox(bar.Orientation, bar.Position, out var end);
        Real wallFace = wall.Position.X - (Real)0.05;
        Assert.That(end.Max.X, Is.LessThanOrEqualTo(wallFace + world.ContactSettings.AllowedPenetration));
        Assert.That(bar.AngularVelocity.Z, Is.GreaterThan(-149));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SpinningSphere_ClosesOnlyTheAllowedFractionOfTheGap(bool sphereFirst)
    {
        using World world = new() { Gravity = JVector.Zero };
        world.ContactSettings.CcdRelaxationFactor = (Real)0.5;
        var floor = world.CreateRigidBody();
        var sphere = world.CreateRigidBody();
        floor.MotionType = MotionType.Static;
        if (sphereFirst) sphere.AddShape(new SphereShape((Real)0.5));
        floor.AddShape(new BoxShape(10, 1, 10));
        if (!sphereFirst) sphere.AddShape(new SphereShape((Real)0.5));
        floor.Position = new JVector(0, (Real)(-0.5), 0);
        sphere.Position = new JVector(0, (Real)0.55, 0);
        sphere.Velocity = new JVector(0, -10, 0);
        sphere.AngularVelocity = new JVector(0, 0, 120);
        sphere.EnableCcd = true;
        sphere.Damping = (0, 0);
        sphere.Friction = sphere.Restitution = floor.Friction = floor.Restitution = 0;

        world.Step((Real)0.01, false);

        // The material point that hits the floor started well above the
        // bottom of the sphere. Spin cannot change the geometric gap of 0.05.
        Assert.That(sphere.Position.Y, Is.EqualTo((Real)0.525).Within((Real)0.0002));
        Assert.That(sphere.AngularVelocity.Z, Is.EqualTo(120).Within((Real)0.01));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SpinningCylinder_LandingIsNearlyTorqueFree(bool wheelFirst)
    {
        using World world = new() { Gravity = JVector.Zero, NarrowPhaseFilter = null };
        const Real radius = (Real)0.47;
        var floor = world.CreateRigidBody();
        floor.MotionType = MotionType.Static;
        var wheel = world.CreateRigidBody();
        var mesh = new TriangleMesh([new(-8, 0, 8), new(8, 0, 8), new(0, 0, -8)], [0, 1, 2]);
        if (wheelFirst) wheel.AddShape(new CylinderShape((Real)0.4, radius));
        floor.AddShape(new TriangleShape(mesh, 0), MassInertiaUpdateMode.Preserve);
        if (!wheelFirst) wheel.AddShape(new CylinderShape((Real)0.4, radius));

        wheel.SetMassInertia((Real)0.95);
        wheel.Friction = wheel.Restitution = floor.Friction = floor.Restitution = 0;
        wheel.Damping = (0, 0);
        wheel.EnableCcd = true;
        wheel.Orientation = JQuaternion.CreateRotationX(MathR.PI / 2);
        wheel.Position = new JVector((Real)(-0.06), radius + (Real)0.01, 0);
        wheel.Velocity = new JVector(12, -2, 0);
        wheel.AngularVelocity = -12 / radius * JVector.UnitZ;

        world.Step((Real)0.01, false);

        Assert.That(wheel.Velocity.Y, Is.Zero.Within((Real)0.03));
        Assert.That(wheel.AngularVelocity.Z, Is.EqualTo(-12 / radius).Within((Real)0.03));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SecondCorner_FrictionlessWallIgnoresSidewaysTravel(bool boxFirst)
    {
        // Only two passes. The second sweep sees the spin induced by the first impulse.
        (Real First, Real Second, Real Speed, Real Spin) Hit(Real sideways)
        {
            using World world = new() { Gravity = JVector.Zero, CcdIterations = 2 };
            var wall = world.CreateRigidBody();
            var box = world.CreateRigidBody();
            wall.MotionType = MotionType.Static;
            if (boxFirst) box.AddShape(new BoxShape(1, 1, (Real)0.5));
            wall.AddShape(new BoxShape((Real)0.2, 10, 10));
            if (!boxFirst) box.AddShape(new BoxShape(1, 1, (Real)0.5));
            wall.Position = new JVector((Real)(-0.1), 0, 0);
            box.SetMassInertia(1);
            // The sweep can pick any point along the edge parallel to Z. Prevent
            // that choice of Z coordinate from adding an unrelated rotation.
            box.AllowedMotion = MotionAxes.PlaneXY;
            box.Position = JVector.UnitX;
            box.Orientation = JQuaternion.CreateRotationZ((Real)0.3);
            box.Velocity = new JVector(-200, sideways, 0);
            box.Damping = (0, 0);
            box.Friction = box.Restitution = wall.Friction = wall.Restitution = 0;
            box.EnableCcd = true;

            Real first = 0, second = 0;
            world.PreSubStep += _ =>
            {
                ref var data = ref box.Contacts.Single().Handle.Data;
                Assert.That(data.UsageMask & ContactData.MaskContactAll, Is.EqualTo(3));
                first = (boxFirst ? data.Contact0.RelativePosition1 : data.Contact0.RelativePosition2).Y;
                second = (boxFirst ? data.Contact1.RelativePosition1 : data.Contact1.RelativePosition2).Y;

                // Both points on the stationary wall must also keep their true offsets.
                // Sharing one center delta would shift one of them by the sideways travel
                // between the two predicted impacts.
                foreach (var point in new[] { data.Contact0, data.Contact1 })
                {
                    JVector arm = boxFirst ? point.RelativePosition2 : point.RelativePosition1;
                    JVector anchor = boxFirst ? point.Position2 : point.Position1;
                    Assert.That(arm, Is.EqualTo(anchor));
                }
            };
            world.Step((Real)0.01, false);
            Assert.That(box.Velocity.Y, Is.EqualTo(sideways).Within((Real)0.001));
            Assert.That(first * second, Is.Negative);
            return (first, second, box.Velocity.X, box.AngularVelocity.Z);
        }

        var direct = Hit(0);
        var glancing = Hit(50);
        Assert.That(glancing.First, Is.EqualTo(direct.First).Within((Real)0.001));
        Assert.That(glancing.Second, Is.EqualTo(direct.Second).Within((Real)0.001));
        Assert.That(glancing.Speed, Is.EqualTo(direct.Speed).Within((Real)0.01));
        Assert.That(glancing.Spin, Is.EqualTo(direct.Spin).Within((Real)0.01));
    }
}
