using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public class Dust() : TriangleMeshDrawable("level.obj", 0.8f);

public class Demo05 : IDemo
{
    public string Name => "Level Geometry";
    public string Description => "A stack of blocks on a triangle-mesh level loaded from an OBJ file.";

    private Dust tm = null!;

    private RigidBody level = null!;

    public IEnumerable<RigidBodyShape> CreateShapes()
    {
        var indices = MemoryMarshal.Cast<TriangleVertexIndex, int>(tm.Mesh.Indices);
        var vertices = tm.Mesh.Vertices.Select(vertex => Conversion.ToJitterVector(vertex.Position)).ToArray();

        var jtm = new Jitter2.Collision.Shapes.TriangleMesh(vertices, indices);
        return TriangleShape.CreateAllShapes(jtm);
    }

    public void Build(Playground pg)
    {
        World world = pg.World;

        tm = pg.GetDrawable<Dust>();

        pg.AddFloor();

        level = world.CreateRigidBody();
        level.AddShapes(CreateShapes(), MassInertiaUpdateMode.Preserve);
        level.Tag = new RigidBodyTag();
        level.MotionType = MotionType.Static;

        Common.BuildJenga(world, new JVector(-2, 6, 24), 20, rigidBody => rigidBody.Friction = 0.3f);
    }

    public void DrawUpdate()
    {
        tm.Push(Conversion.FromJitter(level), new Vector3(0.62f, 0.61f, 0.59f));
    }
}
