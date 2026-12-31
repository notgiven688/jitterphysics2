using System.Collections.Generic;
using Jitter2;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public class DecomposedTeapot() : TriangleMeshDrawable("teapot_hull.obj", 0.03f)
{
    private readonly GpuBuffer hullColors = GpuBuffer.Vertex();

    public void SetHullColors(Playground pg, IReadOnlyList<RigidBody> bodies)
    {
        // The hulls follow OBJ group order. Store one row per hull, one color per teapot.
        var colors = new Vector3[Mesh.Groups.Length * bodies.Count];
        for (int hull = 0; hull < Mesh.Groups.Length; hull++)
        for (int i = 0; i < bodies.Count; i++)
            colors[hull * bodies.Count + i] = pg.GetShapeColor(bodies[i].Shapes[hull]);

        hullColors.Upload(colors);
    }

    public override void DrawLit(Shader shader)
    {
        if (InstanceCount == 0) return;

        ApplyMaterial(shader, Material);
        const int stride = 3 * sizeof(float);
        for (int i = 0; i < Mesh.Groups.Length; i++)
        {
            var group = Mesh.Groups[i];
            Vao.Attrib(7, hullColors, 3, AttribType.Float, stride, i * InstanceCount * stride, divisor: 1);
            GLDevice.DrawElementsInstanced(DrawMode.Triangles, (group.ToExclusive - group.FromInclusive) * 3,
                IndexType.UnsignedInt, group.FromInclusive * 3 * sizeof(uint), InstanceCount);
        }
    }
}

public class Demo00 : IDemo
{
    private ConvexDecomposition<DecomposedTeapot> teapotDecomp = null!;

    public string Name => "Convex Decomposition";
    public string Description => "Convex-decomposed teapot models with compound convex hull collision.";

    public void Build(Playground pg)
    {
        World world = pg.World;

        pg.AddFloor();

        teapotDecomp = new ConvexDecomposition<DecomposedTeapot>(world);
        teapotDecomp.Load();

        for (int i = 0; i < 6; i++)
        {
            teapotDecomp.Spawn(new JVector(0, 10 + i * 3, -14));
            teapotDecomp.Spawn(new JVector(0, 10 + i * 3, -6));
            teapotDecomp.Spawn(new JVector(5, 10 + i * 3, -14));
            teapotDecomp.Spawn(new JVector(5, 10 + i * 3, -6));
        }

        pg.GetDrawable<DecomposedTeapot>().SetHullColors(pg, teapotDecomp.Bodies);
        world.SolverIterations = (8, 4);
    }

    public void DrawUpdate()
    {
        teapotDecomp.PushMatrices();
    }
}
