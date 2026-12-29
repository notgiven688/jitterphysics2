using System;
using Jitter2.LinearMath;
using JitterDemo.Renderer.OpenGL;
using static JitterDemo.Renderer.OpenGL.MatrixHelper;

namespace JitterDemo;

internal static class BuggyRenderer
{
    private static readonly Vector3 Blue = new(0.014f, 0.36f, 0.72f);
    private static readonly Vector3 Frame = new(0.045f, 0.055f, 0.077f);
    private static readonly Vector3 Rubber = new(0.030f, 0.031f, 0.038f);
    private static readonly Vector3 Alloy = new(0.57f, 0.61f, 0.64f);
    private static readonly Vector3 White = new(0.91f, 0.93f, 0.94f);

    public static void Draw(Playground pg, Buggy buggy)
    {
        var boxes = pg.GetDrawable<BeveledCubeDrawable>();
        var cylinders = pg.Cylinders;
        var tires = pg.GetDrawable<BuggyTire>();
        var springs = pg.GetDrawable<BuggySpring>();
        var chassis = buggy.Chassis;
        Matrix4 frame = Conversion.FromJitter(chassis);
        pg.GetDrawable<BuggyShell>().Push(frame, Blue);

        void Panel(float x, float y, float z, float w, float h, float d, float pitch = 0)
        {
            Matrix4 pose = frame * CreateTranslation(x, y, z) * CreateRotationX(pitch);
            boxes.Push(pose.Scale(w, h, d), Frame);
        }

        // Local Y runs from one attachment to the other.
        Matrix4 Link(JVector start, JVector end)
        {
            JVector axis = end - start;
            float length = axis.Length();
            var rotation = JQuaternion.CreateFromToRotation(JVector.UnitY, axis * (1 / length));
            Matrix4 pose = frame * CreateTranslation(Conversion.FromJitter((start + end) * 0.5f)) *
                           Conversion.FromJitter(JMatrix.CreateFromQuaternion(rotation));
            return pose.Scale(1, length, 1);
        }

        void Rod(JVector start, JVector end, float radius, Vector3 color) =>
            cylinders.Push(Link(start, end).Scale(radius, 1, radius), color);

        // Chassis tray, front bumper and shock towers.
        Panel(0, -0.17f, 0, 1.08f, 0.085f, 2.45f);
        Panel(0, -0.13f, -1.53f, 0.63f, 0.13f, 0.26f, 0.2f);
        for (int end = -1; end <= 1; end += 2)
        {
            float z = end * Buggy.Wheelbase / 2;
            Panel(0, 0.018f, z, 0.39f, 0.34f, 0.42f);
            Panel(0, 0.50f, z, 0.83f, 0.11f, 0.09f);
            for (int side = -1; side <= 1; side += 2)
            {
                Rod(new(side * 0.13f, 0.10f, z), new(side * 0.30f, 0.50f, z), 0.052f, Alloy);
                Rod(new(side * 0.33f, 0.50f, z - 0.16f), new(side * 0.33f, 0.50f, z + 0.06f), 0.04f, Alloy);
                Rod(new(side * 0.19f, -0.09f, z + end * 0.23f), new(side * 0.11f, 0.15f, z + end * 0.19f),
                    0.042f, Alloy);
            }
        }

        // Raised rear wing with end plates and two shorter fences.
        Panel(0, 0.94f, 1.48f, 1.99f, 0.052f, 0.62f, -0.2f);
        Panel(0, 1.03f, 1.78f, 1.99f, 0.095f, 0.048f, -0.2f);
        for (int side = -1; side <= 1; side += 2)
        {
            float x = side * 0.31f;
            Panel(side * 0.98f, 1.04f, 1.48f, 0.047f, 0.31f, 0.64f, -0.2f);
            Panel(x, 1.02f, 1.51f, 0.035f, 0.18f, 0.56f, -0.2f);
            Rod(new(x, 0.48f, 1.22f), new(x, 0.94f, 1.55f), 0.046f, Frame);
            Rod(new(x, 0.48f, 1.22f), new(x, 0.91f, 1.27f), 0.032f, Frame);
        }

        for (int i = 0; i < buggy.Wheels.Length; i++)
        {
            var wheel = buggy.Wheels[i];
            int side = i % 2 == 0 ? -1 : 1;
            float z = (i < 2 ? -0.5f : 0.5f) * Buggy.Wheelbase;

            // The spindle follows the steering and suspension but not tire spin.
            JVector axle = JVector.Transform(JVector.UnitY, wheel.Orientation);
            JVector hub = wheel.Position - axle * (side * Buggy.Width / 2);
            hub = JVector.ConjugatedTransform(hub - chassis.Position, chassis.Orientation);
            JVector lower = hub - JVector.UnitY * 0.105f, upper = hub + JVector.UnitY * 0.105f;
            Rod(lower, upper, 0.055f, Frame);
            Rod(new(side * 0.18f, -0.13f, z - 0.20f), lower, 0.043f, Frame);
            Rod(new(side * 0.18f, -0.13f, z + 0.20f), lower, 0.043f, Frame);
            Rod(new(side * 0.20f, 0.13f, z), upper, 0.032f, Alloy);
            Rod(new(side * 0.18f, 0, z - 0.12f), hub, 0.022f, Alloy);

            JVector mount = new(side * 0.33f, 0.50f, z - 0.075f);
            JVector foot = lower + new JVector(-0.09f * side, 0, -0.075f);
            Matrix4 shock = Link(mount, foot);
            cylinders.Push(shock.Scale(0.041f, 1, 0.041f), Alloy);
            cylinders.Push((shock * CreateTranslation(0, -0.19f, 0)).Scale(0.065f, 0.62f, 0.065f), Frame);
            springs.Push(shock.Scale(1, 0.83f, 1), White);
            for (int end = -1; end <= 1; end += 2)
                cylinders.Push((shock * CreateTranslation(0, end * 0.445f, 0)).Scale(0.106f, 0.08f, 0.106f), Frame);

            Matrix4 pose = Conversion.FromJitter(wheel);
            tires.Push(pose, Rubber);
            cylinders.Push(pose.Scale(0.33f, Buggy.Width - 0.015f, 0.33f), White);
            for (int j = 0; j < 32; j++)
            {
                Matrix4 tread = pose * CreateRotationY(j * MathF.Tau / 32) * CreateTranslation(0, 0, Buggy.Radius - 0.01f);
                boxes.Push(tread.Scale(0.048f, 0.245f, 0.02f), Rubber);
            }

            Matrix4 rim = pose * CreateTranslation(0, side * Buggy.Width / 2, 0);
            cylinders.Push(rim.Scale(0.338f, 0.018f, 0.338f), White);
            cylinders.Push(rim.Scale(0.10f, 0.042f, 0.10f), Alloy);
            cylinders.Push(rim.Scale(0.067f, 0.061f, 0.067f), Frame);
            cylinders.Push(rim.Scale(0.041f, 0.077f, 0.041f), Alloy);
        }
    }
}
