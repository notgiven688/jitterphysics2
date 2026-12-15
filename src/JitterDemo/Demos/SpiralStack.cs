using System;
using Jitter2.Collision.Shapes;
using Jitter2.LinearMath;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

/// <summary>A small, initially stable stack for experimenting with picking and impacts.</summary>
public sealed class SpiralStack : IDemo
{
    public string Name => "Spiral Stack";
    public string Description => "Pull a block from the tower or launch a cube to test its balance.";

    public void Build(Playground pg)
    {
        pg.AddFloor();
        pg.World.SubstepCount = 2;

        const float height = 0.55f;
        const int layers = 16;
        Vector3[] colors =
        [
            new(0.20f, 0.32f, 0.59f), new(0.24f, 0.47f, 0.82f),
            new(0.38f, 0.68f, 0.94f), new(0.75f, 0.87f, 0.96f),
            new(1f, 0.91f, 0.75f), new(1f, 0.70f, 0.25f),
            new(1f, 0.48f, 0.11f), new(1f, 0.32f, 0.09f)
        ];

        for (int layer = 0; layer < layers; layer++)
        {
            JQuaternion rotation = JQuaternion.CreateRotationY(layer * (MathF.PI / 2 + 0.13f));
            for (int i = -2; i <= 2; i++)
            {
                var body = pg.World.CreateRigidBody();
                body.Orientation = rotation;
                body.Position = JVector.Transform(new JVector(0, (layer + 0.5f) * height, i), rotation);
                body.AddShape(new BoxShape(4.98f, height, 0.98f));
                body.SetMassInertia(0.18f);
                body.Tag = new RigidBodyTag(false) { Color = colors[layer / 2] * (1f - 0.035f * (i + 2)) };
            }
        }

        // Loose pieces around the base can be dragged or rolled into the stack.
        void Piece(float x, float z, float size, int color, float? angle = null)
        {
            var body = pg.World.CreateRigidBody();
            body.Position = new JVector(x, size * 0.5f, z);
            body.Orientation = JQuaternion.CreateRotationY(angle ?? 0);
            body.AddShape(angle.HasValue ? new BoxShape(size) : new SphereShape(size * 0.5f));
            body.Tag = new RigidBodyTag(false) { Color = colors[color] };
        }

        Piece(-4.4f, 2.3f, 1.65f, 6);
        Piece(-3.8f, 4.1f, 0.95f, 3, 0.4f);
        Piece(-1.5f, 4.7f, 0.7f, 2);
        Piece(4.1f, -2.6f, 1.3f, 1, -0.3f);
        Piece(5.3f, -0.7f, 1.1f, 4);
        Piece(4.6f, 2.4f, 1.1f, 6, 0.2f);
        Piece(3.1f, 4.2f, 1.65f, 1);
    }
}
