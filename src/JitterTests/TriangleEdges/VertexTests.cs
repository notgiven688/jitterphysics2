using static Jitter2.Collision.TriangleEdgeCollisionFilter;
using static JitterTests.TriangleEdges.MeshSetup;

namespace JitterTests.TriangleEdges;

public class VertexTests
{
    private static TriangleMesh Peak(Real y) => new(
        [JVector.Zero, new(2, y, 0), new(1, y, -2), new(-1, y, -2), new(-2, y, 0), new(-1, y, 2), new(1, y, 2)],
        [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5, 0, 5, 6, 0, 6, 1]);

    [Test]
    public void BoxOnShallowPeak_KeepsTheVertexContact()
    {
        using World world = new(null);
        Ground(world, Peak((Real)(-0.04)));
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(1));
        box.Position = new JVector(0, (Real)0.496, 0);
        world.Step((Real)0.01);
        Assert.That(box.Contacts, Is.Not.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SphereAtSixTrianglePeak_KeepsOneRadialContact(bool sphereFirst)
    {
        using World world = new(sphereFirst ? JitterThreadPool.Shared : null);
        var sphere = sphereFirst ? new SphereShape((Real)0.5) : null;
        Ground(world, Peak((Real)(-0.5)));
        var ball = world.CreateRigidBody();
        ball.AddShape(sphere ?? new SphereShape((Real)0.5));
        ball.Position = new JVector(0, (Real)0.496, 0);
        ball.Velocity = -JVector.UnitY;

        for (int i = 0; i < 10; i++)
        {
            world.Step((Real)0.01);
            Assert.That(ball.Contacts.Count, Is.EqualTo(1));
            Assert.That(MathR.Abs(ball.Velocity.X) + MathR.Abs(ball.Velocity.Z), Is.LessThan((Real)1e-5));
        }
    }

    [Test]
    public void SweptSphere_HitsPeakWithoutDeflectingDownOneFace()
    {
        using World world = new(null) { Gravity = JVector.Zero, SubstepCount = 1 };
        FrictionlessGround(world, Peak((Real)(-0.5)));
        var ball = DropSphere(world, new SphereShape((Real)0.5), JVector.UnitY);
        ball.Velocity = -200 * JVector.UnitY;
        ball.EnableCcd = true;

        world.Step((Real)0.01);

        Assert.That(ball.Position.Y, Is.GreaterThanOrEqualTo((Real)0.5));
        Assert.That(MathR.Abs(ball.Velocity.X) + MathR.Abs(ball.Velocity.Z), Is.LessThan((Real)3));
    }

    [Test]
    public void WeldedVertex_KeepsDisconnectedFansSeparate()
    {
        JVector x = JVector.UnitX, z = JVector.UnitZ;
        var mesh = new TriangleMesh(new List<JTriangle>
        {
            new(JVector.Zero, z, z + x), new(JVector.Zero, z + x, x),
            new(JVector.Zero, -z, -z - x), new(JVector.Zero, -z - x, -x)
        });
        Assert.That(mesh.Indices[0].IndexA, Is.EqualTo(mesh.Indices[2].IndexA));
        for (int i = 0; i < 4; i++)
        {
            var fan = GetFan(mesh, i, 0);
            Assert.That(fan.Count, Is.EqualTo(2));
            Assert.That(fan.Owner, Is.EqualTo(i < 2 ? 0 : 2));
            Assert.That(fan.Closed, Is.False);
            Assert.That(fan.Flat, Is.True);
            var inward = i < 2 ? x + z : -x - z;
            Assert.That(fan.Supports(JVector.Normalize(JVector.UnitY - inward)), Is.True);
            Assert.That(fan.Supports(JVector.Normalize(JVector.UnitY + inward)), Is.False);
        }
    }

    [Test]
    public void DisconnectTriangle_OpensTheFanAtTheGap()
    {
        var mesh = new TriangleMesh(
            [JVector.Zero, JVector.UnitZ, JVector.UnitX, -JVector.UnitZ, -JVector.UnitX],
            [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1]);
        Assert.That(GetFan(mesh, 0, 0).Closed, Is.True);
        Assert.That(GetEdgeKind(mesh, 0, 1), Is.EqualTo(EdgeKind.Flat));

        mesh.DisconnectTriangle(1);

        // The remaining fan wraps from triangle 3 to triangle 0.
        var open = GetFan(mesh, 0, 0);
        Assert.That(open.Closed, Is.False);
        Assert.That(open.Count, Is.EqualTo(3));
        Assert.That(open.Owner, Is.EqualTo(2));
        Assert.That(open.Last, Is.Zero);
        Assert.That(GetEdgeKind(mesh, 0, 1), Is.EqualTo(EdgeKind.Boundary));
        Assert.That(GetFan(mesh, 1, 0).Count, Is.EqualTo(1));
    }

    [Test]
    public void NonReciprocalNeighbor_DoesNotJoinAnUnrelatedFan()
    {
        var mesh = new TriangleMesh(
            [JVector.Zero, JVector.UnitZ, JVector.UnitX, -JVector.UnitX, JVector.UnitX - JVector.UnitY],
            [0, 1, 2, 1, 0, 3, 0, 1, 4]);

        // Both 0 and 2 have a reverse edge on 1, but 1 links back only to 0.
        Assert.That(mesh.Indices[2].NeighborC, Is.EqualTo(1));
        Assert.That(GetEdgeKind(mesh, 2, 2), Is.EqualTo(EdgeKind.Boundary));
        Assert.That(GetFan(mesh, 2, 0).Count, Is.EqualTo(1));

        mesh.DisconnectTriangle(2);
        Assert.That(mesh.Indices[1].NeighborC, Is.Zero);
        Assert.That(GetFan(mesh, 0, 0).Count, Is.EqualTo(2));
    }

    [Test]
    public void VertexContact_UsesRadialNormalAtTipAndFaceNormalOnPlane()
    {
        using World world = new() { Gravity = JVector.Zero };
        JVector x = JVector.UnitX, z = JVector.UnitZ;
        JVector[] vertices = [JVector.Zero, z, z + x, x, -z, -x];
        var full = Ground(world, new TriangleMesh(vertices, [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5, 0, 5, 1]));
        full.Position = 4 * x;
        Ground(world, new TriangleMesh(vertices, [0, 2, 3, 0, 1, 2]));

        JVector offset = new((Real)(-0.03), (Real)0.496, (Real)(-0.04));
        var onTip = world.CreateRigidBody();
        var onPlane = world.CreateRigidBody();
        onTip.AddShape(new SphereShape((Real)0.5));
        onPlane.AddShape(new SphereShape((Real)0.5));
        onTip.Position = offset;
        onPlane.Position = full.Position + offset;
        onTip.Velocity = onPlane.Velocity = -JVector.UnitY;
        world.Step((Real)0.001);

        var tip = onTip.Contacts.Single().Handle.Data.Normal;
        var plane = onPlane.Contacts.Single().Handle.Data.Normal;
        Assert.That(JVector.MaxAbs(tip - JVector.Normalize(offset)), Is.LessThan((Real)1e-5));
        Assert.That(JVector.MaxAbs(plane - JVector.UnitY), Is.LessThan((Real)1e-5));
    }
}
