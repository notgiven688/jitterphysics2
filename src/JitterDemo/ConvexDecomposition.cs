using System.Collections.Generic;
using Jitter2;
using Jitter2.Collision;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public class ConvexDecomposition<T> where T : TriangleMeshDrawable, new()
{
    private readonly World world;
    private readonly List<RigidBody> bodies = new();
    public IReadOnlyList<RigidBody> Bodies => bodies;
    private JVector com = JVector.Zero;

    private readonly List<ConvexHullShape> shapesToAdd = new();

    public ConvexDecomposition(World world)
    {
        this.world = world;
    }

    public RigidBody Spawn(JVector position)
    {
        RigidBody body = world.CreateRigidBody();
        body.Position = position;
        // PushMatrices submits the whole mesh, so skip the default per-shape draw.
        body.Tag = new RigidBodyTag();

        foreach (ConvexHullShape s in shapesToAdd)
        {
            body.AddShape(s.Clone(), MassInertiaUpdateMode.Preserve);
        }

        body.SetMassInertia();
        bodies.Add(body);

        return body;
    }

    public void Load()
    {
        var drawable = RenderWindow.Instance.GetDrawable<T>();
        Mesh mesh = drawable.Mesh;

        float totalMass = 0f;

        foreach (var group in mesh.Groups)
        {
            List<JTriangle> hullTriangles = new();

            for (int i = group.FromInclusive; i < group.ToExclusive; i++)
            {
                ref TriangleVertexIndex tvi = ref mesh.Indices[i];

                JTriangle jt = new()
                {
                    V0 = Conversion.ToJitterVector(mesh.Vertices[tvi.T1].Position),
                    V1 = Conversion.ToJitterVector(mesh.Vertices[tvi.T2].Position),
                    V2 = Conversion.ToJitterVector(mesh.Vertices[tvi.T3].Position)
                };

                hullTriangles.Add(jt);
            }

            ConvexHullShape chs = new(hullTriangles);
            chs.CalculateMassInertia(out _, out var cvhCom, out var cvhMass);

            com += cvhCom * cvhMass;
            totalMass += cvhMass;
            shapesToAdd.Add(chs);
        }

        com *= 1f / totalMass;

        foreach (ConvexHullShape s in shapesToAdd)
        {
            s.Shift = -com;
        }
    }

    public void Clear()
    {
        bodies.Clear();
    }

    public void PushMatrices()
    {
        var drawable = RenderWindow.Instance.GetDrawable<T>();

        foreach (RigidBody body in bodies)
        {
            var mat = Conversion.FromJitter(body);
            drawable.Push(mat * MatrixHelper.CreateTranslation(Conversion.FromJitter(-com)), Vector3.Zero);
        }
    }
}
