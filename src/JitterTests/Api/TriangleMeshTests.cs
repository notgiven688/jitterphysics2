namespace JitterTests.Api;

public class TriangleMeshTests
{
    [Test]
    public void DisconnectTriangle_ClearsOnlyIncidentLinks()
    {
        // The three faces around face 0 of this tetrahedron link back via A, B and C respectively.
        var mesh = new TriangleMesh(
            [JVector.Zero, JVector.UnitX, JVector.UnitY, JVector.UnitZ],
            [0, 1, 2, 3, 2, 1, 2, 3, 0, 1, 0, 3]);
        var expected = mesh.Indices.ToArray();
        expected[0].NeighborA = expected[0].NeighborB = expected[0].NeighborC = -1;
        expected[1].NeighborA = expected[2].NeighborB = expected[3].NeighborC = -1;

        mesh.DisconnectTriangle(0);
        Assert.That(mesh.Indices.ToArray(), Is.EqualTo(expected));

        mesh.DisconnectTriangle(0);
        Assert.That(mesh.Indices.ToArray(), Is.EqualTo(expected));
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void DisconnectTriangle_InvalidIndex_Throws(int index)
    {
        var mesh = new TriangleMesh([JVector.Zero, JVector.UnitX, JVector.UnitY], [0, 1, 2]);
        var error = Assert.Throws<ArgumentOutOfRangeException>(() => mesh.DisconnectTriangle(index));
        Assert.That(error!.ParamName, Is.EqualTo("index"));
    }
}
