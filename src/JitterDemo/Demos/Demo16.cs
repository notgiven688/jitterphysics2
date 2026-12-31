using System.Collections.Generic;
using Jitter2;
using Jitter2.LinearMath;
using Jitter2.SoftBodies;
using JitterDemo.Renderer;

namespace JitterDemo;

public class Demo16 : IDemo
{
    public string Name => "Soft Body Cubes";
    public string Description => "A five-row pyramid of deformable cubes.";

    private readonly List<SoftBodyCube> cubes = new();
    private Playground playground = null!;
    private SoftBodySurface surface = null!;

    public void Build(Playground pg)
    {
        cubes.Clear();

        playground = pg;
        World world = pg.World;

        pg.AddFloor();

        world.DynamicTree.Filter = DynamicTreeCollisionFilter.Filter;
        world.BroadPhaseFilter = new BroadPhaseCollisionFilter(world);

        const int baseSize = 5;
        for (int row = 0; row < baseSize; row++)
        {
            int count = baseSize - row;
            for (int column = 0; column < count; column++)
            {
                float x = (column - (count - 1) * 0.5f) * 2.02f;
                cubes.Add(new SoftBodyCube(world, new JVector(x, 1 + 2 * row, 0)));
            }
        }

        // Match the exterior triangles of the five collision tetrahedra.
        TriangleVertexIndex[] faces =
        [
            new(0, 2, 1), new(0, 3, 2), new(4, 5, 7), new(5, 6, 7),
            new(0, 1, 5), new(0, 5, 4), new(2, 3, 7), new(2, 7, 6),
            new(3, 0, 7), new(0, 4, 7), new(1, 2, 5), new(2, 6, 5)
        ];
        surface = pg.GetDrawable<SoftBodySurface>();
        surface.Configure(cubes, faces, smooth: false);

        world.SolverIterations = (4, 2);
        world.SubstepCount = 4;
    }

    public void DrawUpdate()
    {
        bool wireframe = playground.SoftBodyWireframe;
        if (!wireframe) surface.Draw(cubes);

        var dr = playground.DebugRenderer;
        uint color = wireframe ? DebugDrawColors.Green : 0x18202880;
        foreach (var cube in cubes)
        {
            if (wireframe) dr.PushPoint(DebugRenderer.Color.White, Conversion.FromJitter(cube.Center.Position), 0.2f);
            foreach (var spring in SoftBodyCube.Edges)
            {
                dr.PushLine(color, Conversion.FromJitter(cube.Vertices[spring.Item1].Position),
                    Conversion.FromJitter(cube.Vertices[spring.Item2].Position));
            }
        }
    }

    public void CleanUp()
    {
        foreach (var cube in cubes) cube.Destroy();
    }
}
