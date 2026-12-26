namespace JitterTests.TriangleEdges;

internal static class MeshSetup
{
    internal static TriangleMesh Diamond(int left = 0, int right = 0, Real halfEdge = 2)
    {
        int[] a = [0, 1, 2], b = [1, 3, 2];
        return new TriangleMesh(
            [new JVector(-2, 0, 0), new JVector(0, 0, halfEdge), new JVector(0, 0, -halfEdge), new JVector(2, 0, 0)],
            [a[left], a[(left + 1) % 3], a[(left + 2) % 3], b[right], b[(right + 1) % 3], b[(right + 2) % 3]]);
    }

    // Both triangles meet along the Z axis. Negative heights form a ridge.
    internal static TriangleMesh Fold(double left, double right, Real span = 2) => new(
        [new(-span, (Real)left, 0), new(0, 0, span), new(0, 0, -span), new(span, (Real)right, 0)],
        [0, 1, 2, 1, 3, 2]);

    // Extrude a profile along Z. Splitting at z = 0 changes only the triangulation.
    internal static TriangleMesh Strip(JVector[] profile, Real[] rows, bool flip = false)
    {
        List<JTriangle> triangles = new();
        for (int i = 1; i < profile.Length; i++)
        for (int j = 1; j < rows.Length; j++)
        {
            JVector a = profile[i - 1] + rows[j - 1] * JVector.UnitZ;
            JVector b = profile[i] + rows[j - 1] * JVector.UnitZ;
            JVector c = profile[i - 1] + rows[j] * JVector.UnitZ;
            JVector d = profile[i] + rows[j] * JVector.UnitZ;
            triangles.Add(new JTriangle(a, c, flip ? d : b));
            triangles.Add(flip ? new JTriangle(a, d, b) : new JTriangle(b, c, d));
        }

        return new TriangleMesh(triangles);
    }

    internal static RigidBody Ground(World world, TriangleMesh mesh, bool firstOnly = false)
    {
        var ground = world.CreateRigidBody();
        ground.MotionType = MotionType.Static;
        if (firstOnly) ground.AddShape(new TriangleShape(mesh, 0), MassInertiaUpdateMode.Preserve);
        else ground.AddShapes(TriangleShape.CreateAllShapes(mesh), MassInertiaUpdateMode.Preserve);
        return ground;
    }

    internal static RigidBody FrictionlessGround(World world, TriangleMesh mesh, bool includeNeighbor = true)
    {
        var ground = Ground(world, mesh, firstOnly: !includeNeighbor);
        ground.Friction = 0;
        return ground;
    }

    internal static RigidBody DropSphere(World world, SphereShape sphere, in JVector position)
    {
        var ball = world.CreateRigidBody();
        ball.AddShape(sphere);
        ball.Friction = 0;
        ball.Position = position;
        ball.Velocity = -JVector.UnitY;
        return ball;
    }
}
