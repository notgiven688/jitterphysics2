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
        using World world = new();
        Ground(world, Peak((Real)(-0.04)));
        var box = world.CreateRigidBody();
        box.AddShape(new BoxShape(1));
        box.Position = new JVector(0, (Real)0.496, 0);
        world.Step((Real)0.01, false);
        Assert.That(box.Contacts, Is.Not.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SphereAtSixTrianglePeak_KeepsOneRadialContact(bool sphereFirst)
    {
        using World world = new();
        var sphere = sphereFirst ? new SphereShape((Real)0.5) : null;
        Ground(world, Peak((Real)(-0.5)));
        var ball = world.CreateRigidBody();
        ball.AddShape(sphere ?? new SphereShape((Real)0.5));
        ball.Position = new JVector(0, (Real)0.496, 0);
        ball.Velocity = -JVector.UnitY;

        for (int i = 0; i < 10; i++)
        {
            world.Step((Real)0.01, sphereFirst);
            Assert.That(ball.Contacts.Count, Is.EqualTo(1));
            Assert.That(MathR.Abs(ball.Velocity.X) + MathR.Abs(ball.Velocity.Z), Is.LessThan((Real)1e-5));
        }
    }

    [Test]
    public void WeldedVertex_KeepsDisconnectedFansSeparate()
    {
        using World world = new();
        JVector x = JVector.UnitX, z = JVector.UnitZ;
        var mesh = new TriangleMesh(new List<JTriangle>
        {
            new(JVector.Zero, z, z + x), new(JVector.Zero, z + x, x),
            new(JVector.Zero, -z, -z - x), new(JVector.Zero, -z - x, -x)
        });
        var ground = Ground(world, mesh);

        Assert.That(mesh.Indices[0].IndexA, Is.EqualTo(mesh.Indices[2].IndexA));
        for (int i = 0; i < 4; i++)
        {
            var fan = GetFan((TriangleShape)ground.Shapes[i], 0);
            Assert.That(fan.Count, Is.EqualTo(2));
            Assert.That(fan.Owner, Is.EqualTo(i < 2 ? 0 : 2));
            Assert.That(fan.Closed, Is.False);
            Assert.That(fan.Flat, Is.True);
            Assert.That(fan.Boundary.Tolerance, Is.Positive);
        }
    }

    [Test]
    public void SharedMesh_RemovingATriangleOpensOnlyTheAttachedFan()
    {
        using World world = new();
        var mesh = new TriangleMesh(
            [JVector.Zero, JVector.UnitZ, JVector.UnitX, -JVector.UnitZ, -JVector.UnitX],
            [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 1]);
        var full = Ground(world, mesh);
        var partial = Ground(world, mesh);
        var t = (TriangleShape)partial.Shapes[0];
        var removed = partial.Shapes[1];
        partial.RemoveShape(removed, MassInertiaUpdateMode.Preserve);
        partial.AddShape(new BoxShape(1), MassInertiaUpdateMode.Preserve);

        // The remaining run wraps from triangle 3 to triangle 0.
        var open = GetFan(t, 0);
        Assert.That(open.Closed, Is.False);
        Assert.That(open.Count, Is.EqualTo(3));
        Assert.That(open.Owner, Is.EqualTo(2));
        Assert.That(open.Last, Is.Zero);
        Assert.That(GetEdgeKind(t, 1), Is.EqualTo(EdgeKind.Boundary));
        Assert.That(GetFan((TriangleShape)full.Shapes[0], 0).Closed, Is.True);

        partial.AddShape(removed, MassInertiaUpdateMode.Preserve);
        Assert.That(GetFan(t, 0).Closed, Is.True);
        Assert.That(GetEdgeKind(t, 1), Is.EqualTo(EdgeKind.Flat));
    }

    [Test]
    public void NonReciprocalNeighbor_DoesNotJoinAnUnrelatedFan()
    {
        using World world = new();
        var mesh = new TriangleMesh(
            [JVector.Zero, JVector.UnitZ, JVector.UnitX, -JVector.UnitX, JVector.UnitX - JVector.UnitY],
            [0, 1, 2, 1, 0, 3, 0, 1, 4]);
        var ground = Ground(world, mesh);
        var extra = (TriangleShape)ground.Shapes[2];

        // Both 0 and 2 have a reverse edge on 1, but 1 links back only to 0.
        Assert.That(mesh.Indices[2].NeighborC, Is.EqualTo(1));
        Assert.That(GetEdgeKind(extra, 2), Is.EqualTo(EdgeKind.Boundary));
        Assert.That(GetFan(extra, 0).Count, Is.EqualTo(1));
        Assert.That(GetFan((TriangleShape)ground.Shapes[0], 0).Count, Is.EqualTo(2));
    }

    [Test]
    public void SharedMesh_ExposedTipOnOneBodyIsInteriorOnAnother()
    {
        using World world = new() { Gravity = JVector.Zero };
        JVector x = JVector.UnitX, z = JVector.UnitZ;
        var mesh = new TriangleMesh(
            [JVector.Zero, z, z + x, x, -z, -x],
            [0, 1, 2, 0, 2, 3, 0, 3, 4, 0, 4, 5, 0, 5, 1]);
        var full = Ground(world, mesh);
        full.Position = 4 * x;
        var cut = world.CreateRigidBody();
        cut.MotionType = MotionType.Static;
        cut.AddShape(new TriangleShape(mesh, 1), MassInertiaUpdateMode.Preserve);
        cut.AddShape(new TriangleShape(mesh, 0), MassInertiaUpdateMode.Preserve);

        JVector offset = new((Real)(-0.03), (Real)0.496, (Real)(-0.04));
        var onTip = world.CreateRigidBody();
        var onPlane = world.CreateRigidBody();
        onTip.AddShape(new SphereShape((Real)0.5));
        onPlane.AddShape(new SphereShape((Real)0.5));
        onTip.Position = offset;
        onPlane.Position = full.Position + offset;
        onTip.Velocity = onPlane.Velocity = -JVector.UnitY;
        world.Step((Real)0.001, true);

        var tip = onTip.Contacts.Single().Handle.Data.Normal;
        var plane = onPlane.Contacts.Single().Handle.Data.Normal;
        Assert.That(JVector.MaxAbs(tip - JVector.Normalize(offset)), Is.LessThan((Real)1e-5));
        Assert.That(JVector.MaxAbs(plane - JVector.UnitY), Is.LessThan((Real)1e-5));
    }
}
