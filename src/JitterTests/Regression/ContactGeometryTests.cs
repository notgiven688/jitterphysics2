namespace JitterTests.Regression;

public class ContactGeometryTests
{
    // At this angle the box reports a whole face. Its height still changes by
    // almost 8 mm per metre, even with an exactly vertical collision normal.
    private const Real Tilt = (Real)0.008;
    private const Real Depth = (Real)0.005;

    private static JVector Center(Real halfWidth) =>
        new(halfWidth / 2, halfWidth * MathR.Sin(Tilt) + MathR.Cos(Tilt) / 2 - Depth, 0);

    [TestCase(1, false)]
    [TestCase(1, true)]
    [TestCase(5, false)]
    [TestCase(5, true)]
    public void TiltedOverhang_AnchorsLieOnBothFiniteFaces(int halfWidth, bool swap)
    {
        BoxShape lower = new(2 * halfWidth, 1, 2);
        BoxShape upper = new(2 * halfWidth, 1, 4);
        JQuaternion rot = JQuaternion.CreateRotationZ(Tilt);
        JVector floor = new(0, (Real)(-0.5), 0);
        JVector center = Center(halfWidth);

        Assert.That(NarrowPhase.MprEpa(lower, upper, JQuaternion.Identity, rot, floor, center,
            out var p, out var q, out var n, out _), Is.True);

        CollisionManifold manifold = default;
        if (swap) manifold.BuildManifold(upper, lower, rot, JQuaternion.Identity, center, floor, q, p, -n);
        else manifold.BuildManifold(lower, upper, JQuaternion.Identity, rot, floor, center, p, q, n);

        const Real error = (Real)1e-5;
        Assert.That(manifold.Count, Is.InRange(2, 4));
        Real deepest = 0;
        for (int i = 0; i < manifold.Count; i++)
        {
            JVector a = swap ? manifold.ManifoldB[i] : manifold.ManifoldA[i];
            JVector b = swap ? manifold.ManifoldA[i] : manifold.ManifoldB[i];
            JVector local = JVector.ConjugatedTransform(b - center, rot);
            Assert.That(MathR.Abs(a.Y), Is.LessThan(error));
            Assert.That(MathR.Abs(a.X), Is.LessThanOrEqualTo(halfWidth + error));
            Assert.That(MathR.Abs(a.Z), Is.LessThanOrEqualTo(1 + error));
            Assert.That(local.Y, Is.EqualTo((Real)(-0.5)).Within(error));
            Assert.That(MathR.Abs(local.X), Is.LessThanOrEqualTo(halfWidth + error));
            Assert.That(MathR.Abs(local.Z), Is.LessThanOrEqualTo(2 + error));
            Assert.That(((a - b) % n).Length(), Is.LessThan(error));
            Assert.That(b.Y, Is.LessThanOrEqualTo(error));
            deepest = MathR.Max(deepest, a.Y - b.Y);
        }
        Assert.That(deepest, Is.EqualTo(Depth).Within(error));
    }

    [Test]
    public void TiltedOverhang_AllSupportIsLeftOfTheCenterOfMass()
    {
        using World world = new() { Gravity = JVector.Zero, SolverIterations = (16, 4) };
        var floor = world.CreateRigidBody();
        floor.AddShape(new BoxShape(2, 1, 2));
        floor.MotionType = MotionType.Static;
        floor.Position = new JVector(0, (Real)(-0.5), 0);
        var body = world.CreateRigidBody();
        body.AddShape(new BoxShape(2, 1, 4));
        body.Orientation = JQuaternion.CreateRotationZ(Tilt);
        body.Position = Center(1);
        body.Velocity = -JVector.UnitY;
        floor.Friction = body.Friction = 0;

        world.Step((Real)0.001, false);

        Assert.That(body.AngularVelocity.Z, Is.LessThan((Real)(-0.5)));
        Assert.That(MathR.Abs(body.AngularVelocity.X), Is.LessThan((Real)0.01));
    }

    // Rotate the whole scene. The resting line stays parallel to the floor
    // and a normal impact at its center should produce no torque.
    [TestCase(20, 0.07, false)]
    [TestCase(20, 0.07, true)]
    [TestCase(40, 0.02, false)]
    [TestCase(40, 0.02, true)]
    public void RotatedFloor_SupportsBothEndsOfCylinder(int side, double angle, bool wheelFirst)
    {
        using World world = new() { Gravity = JVector.Zero, SolverIterations = (16, 4) };
        var floor = world.CreateRigidBody();
        var wheel = world.CreateRigidBody();
        floor.MotionType = MotionType.Static;
        if (wheelFirst) wheel.AddShape(new CylinderShape(1, (Real)0.5));
        floor.AddShape(new BoxShape(side, 1, side));
        if (!wheelFirst) wheel.AddShape(new CylinderShape(1, (Real)0.5));
        JQuaternion q = JQuaternion.CreateRotationZ((Real)angle) * JQuaternion.CreateRotationX((Real)0.3);
        JVector normal = JVector.Transform(JVector.UnitY, q);
        floor.Orientation = q;
        wheel.Orientation = q * JQuaternion.CreateRotationZ(MathR.PI / 2);
        wheel.Position = (1 - Depth) * normal;
        wheel.Velocity = -normal;
        wheel.Damping = (0, 0);
        wheel.Friction = wheel.Restitution = floor.Friction = floor.Restitution = 0;

        world.Step((Real)0.001, false);

        uint solved = wheel.Contacts.Single().Handle.Data.UsageMask >> 4;
        Assert.That(System.Numerics.BitOperations.PopCount(solved), Is.EqualTo(2));
        Assert.That(wheel.AngularVelocity.Length(), Is.LessThan((Real)0.001));
    }

    [TestCase(0.02)]
    [TestCase(0.031)]
    [TestCase(0.032)]
    public void ThinWheel_BothEndsOfTheRestingLineSurvive(double width)
    {
        var floor = new BoxShape(20, 1, 20);
        var wheel = new CylinderShape((Real)width, (Real)0.5);
        var rot = JQuaternion.CreateRotationZ(MathR.PI / 2);
        JVector a = new(0, (Real)(-0.5), 0);
        JVector b = new(0, (Real)0.5 - Depth, 0);
        CollisionManifold manifold = default;
        manifold.BuildManifold(floor, wheel, JQuaternion.Identity, rot, a, b,
            JVector.Zero, -Depth * JVector.UnitY, JVector.UnitY);

        Assert.That(manifold.Count, Is.EqualTo(2));
        Assert.That(MathR.Abs(manifold.ManifoldA[0].X - manifold.ManifoldA[1].X),
            Is.EqualTo((Real)width).Within((Real)1e-6));
    }

    [TestCase(-0.001)]
    [TestCase(0.001)]
    public void TiltedCylinderCap_ReductionPreservesDeepestSampleInBothOrders(double spin)
    {
        BoxShape floor = new(20, 1, 20);
        CylinderShape cap = new(1, 1);
        var rot = JQuaternion.CreateRotationZ(Tilt) * JQuaternion.CreateRotationY((Real)spin);
        JVector a = new(0, (Real)(-0.5), 0);
        JVector b = new(0, MathR.Sin(Tilt) + MathR.Cos(Tilt) / 2 - (Real)0.02, 0);
        Assert.That(NarrowPhase.MprEpa(floor, cap, JQuaternion.Identity, rot, a, b,
            out var p, out var q, out var n, out _), Is.True);

        CollisionManifold forward = default, reverse = default;
        forward.BuildManifold(floor, cap, JQuaternion.Identity, rot, a, b, p, q, n);
        reverse.BuildManifold(cap, floor, rot, JQuaternion.Identity, b, a, q, p, -n);
        Assert.That(forward.Count, Is.EqualTo(4));
        Assert.That(reverse.Count, Is.EqualTo(4));
        var points = forward.ManifoldB.ToArray();
        Assert.That(points.Min(v => v.Y), Is.EqualTo((Real)(-0.02)).Within((Real)1e-5));
        foreach (var vertex in reverse.ManifoldA)
        {
            Assert.That(points.Min(v => (v - vertex).Length()), Is.LessThan((Real)1e-5));
        }
    }

    [Test]
    public void SampledRestingLine_DoesNotCollapseToOneEnd()
    {
        VertexSupportMap wedge = new([
            new JVector((Real)(-0.01), 0, 0), new JVector((Real)0.01, 0, 0),
            new JVector(0, 1, -1), new JVector(0, 1, 1)
        ]);
        Span<JVector> vertices = stackalloc JVector[ISupportFeature.MaxVertices];
        int count = wedge.SupportFeature(-JVector.UnitY, (Real)0.01, vertices);

        Assert.That(count, Is.EqualTo(2));
        Assert.That((vertices[1] - vertices[0]).Length(), Is.EqualTo((Real)0.02).Within((Real)1e-6));
    }
}
