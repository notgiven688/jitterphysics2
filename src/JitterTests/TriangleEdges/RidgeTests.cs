using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class RidgeTests
{
    [TestCase(-0.2)]
    [TestCase(0.2)]
    public void Fold_SharesOneRidgeContactAndKeepsBothValleyFaces(double height)
    {
        using World world = new() { Gravity = JVector.Zero };
        var ground = FrictionlessGround(world, Fold(height, height));
        var ball = DropSphere(world, new SphereShape((Real)0.5), new JVector(0, (Real)0.496, 0));
        world.Step((Real)0.01, false);

        // A ridge has one shared feature. In a valley each face supports the sphere.
        Assert.That(ball.Contacts.Count, Is.EqualTo(height < 0 ? 1 : 2));
        if (height < 0) Assert.That(MathR.Abs(ball.Velocity.X), Is.LessThan((Real)0.005));
        foreach (var arbiter in ball.Contacts)
        {
            ref var contact = ref arbiter.Handle.Data;
            JVector normal = contact.Normal;
            if (height < 0)
                Assert.That(JVector.MaxAbs(normal - JVector.UnitY), Is.LessThan((Real)0.005));
            else
            {
                var slope = contact.Key.Key1 == ground.Shapes[0].ShapeId ? (Real)0.1 : (Real)(-0.1);
                Assert.That(normal.X / normal.Y, Is.EqualTo(slope).Within((Real)1e-5));
            }
        }
    }

    [Test]
    public void SphereBesideRidge_CanBeSupportedByEitherTriangle()
    {
        using World world = new() { Gravity = JVector.Zero };
        FrictionlessGround(world, Fold(-0.2, -0.2));
        var outward = JVector.Normalize(new JVector((Real)0.1, 1, 0));
        var center = (Real)0.496 * outward + (Real)0.005 * JVector.UnitX;
        var ball = DropSphere(world, new SphereShape((Real)0.5), center);
        world.Step((Real)0.01, false);

        // The two estimates can fall on opposite sides of the ridge's
        // angular limit. Assigning it to triangle 0 can lose all support.
        Assert.That(ball.Contacts, Is.Not.Empty);
        foreach (var hit in ball.Contacts)
            Assert.That(JVector.Dot(hit.Handle.Data.Normal, outward), Is.GreaterThan((Real)0.999));
    }

    [TestCase(0.002)]
    [TestCase(0.02)]
    [TestCase(0.4)]
    public void SphereOnConvexRidge_KeepsSupportWhenBothFaceProjectionsMiss(double slope)
    {
        using World world = new();
        Ground(world, Fold(-2 * slope, -2 * slope));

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
        Ground(world, Fold(0.15, 0.15, span: 3));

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
    public void SlightlyYawedBox_OnRidge_KeepsFirstImpact()
    {
        using World world = new() { Gravity = JVector.Zero };
        Ground(world, Fold(-0.25, -0.25));

        // The bottom edge crosses the crest. Each triangle in isolation reports
        // a different oblique box normal at this depth.
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(1));
        box.Orientation = JQuaternion.CreateRotationY(MathR.PI / 900) * JQuaternion.CreateRotationZ(MathR.PI / 4);
        box.Position = new JVector((Real)0.000255, (Real)0.694898, 0);
        box.Velocity = -JVector.UnitY;
        world.Step((Real)0.01, false);

        Assert.That(box.Contacts.Count, Is.Positive);
        foreach (var contact in box.Contacts)
            Assert.That(contact.Handle.Data.Normal.Y, Is.GreaterThan((Real)0.999));
    }

    // The box crosses a ridge subdivided at z = 0. Its nearest triangle
    // feature can be a flat diagonal ending at the ridge.
    [TestCase(1, 12, 0.3765079, 0.5036501, -0.5901996, 0.005, true)]
    [TestCase(20, 0.2, 0.2890891, 0.6179446, -0.50104, 0.02, false)]
    [TestCase(20, 1, 0.2980645, 0.6208564, -0.2051393, 0.02, false)]
    public void YawedBox_OnSplitRidge_HasNoDeeperDiagonalContact(double roll, double yaw, double x,
        double y, double z, double clearance, bool flip)
    {
        using World world = new() { Gravity = JVector.Zero, EnableAuxiliaryContactPoints = false };
        Ground(world, Strip([new(-2, -2, 0), JVector.Zero, new(2, -2, 0)], [-2, 0, 2], flip));
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(1));
        box.Orientation = JQuaternion.CreateRotationY((Real)(yaw * Math.PI / 180)) *
                          JQuaternion.CreateRotationZ((Real)(roll * Math.PI / 180));
        box.Position = new JVector((Real)x, (Real)y, (Real)z);
        box.Velocity = -JVector.UnitY;
        world.Step((Real)0.001, false);

        Assert.That(box.Contacts.Count, Is.Positive);
        foreach (var arbiter in box.Contacts)
        {
            ref var contact = ref arbiter.Handle.Data;
            Assert.That(MathR.Abs(contact.Normal.Z), Is.LessThan((Real)1e-4));
            // A vertical lift by clearance separates the box from both slopes.
            Assert.That(FirstDepth(contact), Is.LessThanOrEqualTo((Real)(clearance + 1e-4)));
        }
    }

    [TestCase(-20, 0)]
    [TestCase(15, 0)]
    [TestCase(-15, 0.0000002)]
    public void TiltedWheel_CenteredOnSplitRidge_KeepsAnEdgeContact(int camber, double offset)
    {
        using World world = new() { Gravity = JVector.Zero };
        // Keep the solver from changing the overlap before we inspect it.
        world.ContactSettings.BiasFactor = 0;
        Ground(world, Strip([new(-2, -1, 0), JVector.Zero, new(2, -1, 0)], [-2, 0, 2]));
        var wheel = world.CreateRigidBody();
        var cylinder = new CylinderShape((Real)0.4, (Real)0.47);
        wheel.AddShape(cylinder);
        wheel.Orientation = JQuaternion.CreateRotationY((Real)(10 * Math.PI / 180)) *
                            JQuaternion.CreateRotationZ((Real)((90 + camber) * Math.PI / 180));
        cylinder.SupportMap(JVector.ConjugatedTransform(-JVector.UnitY, wheel.Orientation), out var rim);
        // The lowest point lies at or very close to the ridge. A vertical normal
        // is stationary here, but the wheel separates sooner at an angle.
        JVector support = new((Real)offset, (Real)(-0.02), (Real)0.001);
        wheel.Position = support - JVector.Transform(rim, wheel.Orientation);
        wheel.Velocity = -JVector.UnitY;
        world.Step((Real)0.001, false);

        Assert.That(wheel.Contacts.Count, Is.Positive);
        foreach (var arbiter in wheel.Contacts)
        {
            ref var contact = ref arbiter.Handle.Data;
            Assert.That(MathR.Abs(contact.Normal.Z), Is.LessThan((Real)1e-4));
            Assert.That(FirstDepth(contact), Is.InRange((Real)0.019, (Real)0.02001));
        }
    }
}
