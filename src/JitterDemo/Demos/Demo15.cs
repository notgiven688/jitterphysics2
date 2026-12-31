using System.Collections.Generic;
using Jitter2;
using Jitter2.LinearMath;
using Jitter2.SoftBodies;
using JitterDemo.Renderer;

namespace JitterDemo;

public class Demo15 : IDemo
{
    public string Name => "Pressurized Soft Bodies";
    public string Description => "Soft-body spheres using spring-connected particles and internal pressure.";

    private readonly List<SoftBodySphere> spheres = new();
    private Playground playground = null!;
    private SoftBodySurface surface = null!;

    public void Build(Playground pg)
    {
        spheres.Clear();

        playground = pg;
        World world = pg.World;

        pg.AddFloor();

        // Prepare Jitter to handle soft bodies.
        world.DynamicTree.Filter = DynamicTreeCollisionFilter.Filter;
        world.BroadPhaseFilter = new BroadPhaseCollisionFilter(world);

        for (int i = 0; i < 3; i++)
        {
            var sphere = new SoftBodySphere(world, new JVector(-3 + i * 3, 2, 0));
            sphere.Pressure = 300;
            spheres.Add(sphere);
        }

        surface = pg.GetDrawable<SoftBodySurface>();
        surface.Configure(spheres, spheres[0].Triangles, smooth: true);

        world.SolverIterations = (4, 2);
        world.SubstepCount = 3;
    }

    public void DrawUpdate()
    {
        bool wireframe = playground.SoftBodyWireframe;
        if (!wireframe) surface.Draw(spheres);

        var dr = playground.DebugRenderer;
        uint color = wireframe ? DebugDrawColors.Green : 0x18202832;
        foreach (var sphere in spheres)
        {
            foreach (var spring in sphere.Springs)
            {
                dr.PushLine(color, Conversion.FromJitter(spring.Body1.Position),
                    Conversion.FromJitter(spring.Body2.Position));
            }
        }
    }

    public void CleanUp()
    {
        spheres.ForEach(sphere => sphere.Destroy());
    }
}
