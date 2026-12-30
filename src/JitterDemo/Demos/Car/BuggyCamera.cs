using System;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

internal sealed class BuggyCamera(RigidBody body) : FreeCamera
{
    public bool Following { get; set; } = true;

    public override void Update(Keyboard keyboard, Mouse mouse, float aspect, float elapsed)
    {
        if (!Following)
        {
            base.Update(keyboard, mouse, aspect, elapsed);
            return;
        }

        if (!IgnoreMouseInput && mouse.IsButtonDown(Mouse.Button.Right))
            LookAround(mouse, true);
        else if (body.Velocity.LengthSquared() > 0.25f)
        {
            // Scale camera smoothing with elapsed time to keep the same response at lower frame rates.
            double ticks = elapsed / Playground.PhysicsTimestep;
            JVector back = JVector.Transform(JVector.UnitZ, body.Orientation);
            double turn = Math.Atan2(back.X, back.Z) - Phi;
            Phi += Math.Clamp(Math.Atan2(Math.Sin(turn), Math.Cos(turn)) * (1 - Math.Pow(0.93, ticks)),
                -0.04 * ticks, 0.04 * ticks);
            Theta += Math.Clamp((Math.PI / 2 + 0.30 - Theta) * (1 - Math.Pow(0.95, ticks)),
                -0.02 * ticks, 0.02 * ticks);
        }

        Theta = Math.Clamp(Theta, Math.PI / 2 + 0.05, Math.PI - 0.1);
    }

    // Place the camera against the same chassis pose that is about to be drawn.
    public void Follow(float aspect)
    {
        float speed = body.Velocity.Length();
        JVector target = body.Position + JVector.UnitY * 0.42f;
        JVector boom = new((float)(Math.Sin(Theta) * Math.Sin(Phi)), -(float)Math.Cos(Theta),
            (float)(Math.Sin(Theta) * Math.Cos(Phi)));
        float distance = 6.2f + MathF.Min(speed * 0.18f, 2.7f);
        // Flying crates should pass through the view without pushing the camera into the car.
        if (body.World.DynamicTree.SweepCastSphere(0.24f, target, boom, distance,
                static proxy => proxy is RigidBodyShape { RigidBody.MotionType: MotionType.Static }, null,
                out _, out _, out _, out _, out float hit))
            distance = MathF.Max(0, hit - 0.05f);
        Position = Conversion.FromJitter(target + boom * distance);
        UpdateMatrices(aspect);
    }
}
