using System;
using Jitter2.Collision.Shapes;
using Jitter2.LinearMath;

namespace JitterDemo;

public sealed class Demo41 : IDemo
{
    public string Name => "Single Cube";
    public string Description => "Drag the cube with the left mouse button or press Space to launch another cube at it.";

    public void Build(Playground pg)
    {
        pg.AddFloor();

        var cube = pg.World.CreateRigidBody();
        cube.Position = new JVector(0, 1, 0);
        cube.AddShape(new BoxShape(2));
    }
}
