using System;
using System.Collections.Generic;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;
using static JitterDemo.Renderer.OpenGL.MatrixHelper;

namespace JitterDemo;

// External four-slot Geneva mechanism. Both outlines are shared by the
// collision shapes and the renderer. The axles run along Y.
internal static class Geneva
{
    public const float Spacing = 5;
    public const float Width = 0.62f;
    public const float PinRadius = 0.24f;
    private const float LockRadius = 1.88f;
    private const int TipSegments = 6;
    private const float Clearance = 0.009f;
    // At entry and exit, the pin velocity is parallel to the slot.
    public static readonly float Throw = Spacing * MathF.Sin(MathF.PI / 4);
    public static readonly float HubRadius = Spacing - Throw - PinRadius - 0.04f;
    public static readonly float DiskRadius = Throw + 0.43f;
    public const float DiskHeight = 0.32f;
    public const float DiskY = -(Width + DiskHeight) / 2 - 0.1f;

    // A flat across the 90-degree arc facing the pin clears the moving lobes.
    public static readonly Vector3[] Lock = Arc(LockRadius, MathF.PI / 4, 7 * MathF.PI / 4, 144);
    public static readonly Vector3[] Lobe = CreateLobe();

    private static Vector3[] Arc(float radius, float from, float to, int steps)
    {
        var points = new Vector3[steps + 1];
        for (int i = 0; i <= steps; i++)
        {
            float angle = from + (to - from) * i / steps;
            points[i] = new Vector3(radius * MathF.Cos(angle), 0, -radius * MathF.Sin(angle));
        }
        return points;
    }

    private static Vector3[] CreateLobe()
    {
        // Intersect the outer circle with a pocket centered on the crank.
        // Leave half a slot on each side of the lobe for the drive pin.
        float pocket = LockRadius + Clearance;
        float x = (Spacing * Spacing + Throw * Throw - pocket * pocket) / (2 * Spacing);
        float tip = MathF.Acos(x / Throw);
        float end = MathF.PI / 4 - MathF.Asin((PinRadius + Clearance) / Throw);
        float sweep = MathF.Acos((Spacing - x) / pocket);
        var points = new List<Vector3> { new((PinRadius + Clearance) * MathF.Sqrt(2), 0, 0) };
        points.AddRange(Arc(Throw, -end, -tip, TipSegments));
        Vector3[] recess = Arc(pocket, -sweep, sweep, 24);
        for (int i = 1; i < recess.Length - 1; i++)
            points.Add(new Vector3(Spacing - recess[i].X, 0, recess[i].Z));
        points.AddRange(Arc(Throw, tip, end, TipSegments));
        return points.ToArray();
    }

    private static PointCloudShape Prism(ReadOnlySpan<Vector3> outline)
    {
        Span<JVector> vertices = stackalloc JVector[outline.Length * 2];
        JVector half = JVector.UnitY * (Width / 2);
        for (int i = 0; i < outline.Length; i++)
        {
            JVector p = Conversion.ToJitterVector(outline[i]);
            vertices[2 * i] = p - half;
            vertices[2 * i + 1] = p + half;
        }
        return new PointCloudShape(vertices);
    }

    public static RigidBody CreateCrank(World world, JVector center)
    {
        var crank = world.CreateRigidBody();
        crank.Position = center;
        crank.AddShapes([
            new TransformedShape(new CylinderShape(DiskHeight, DiskRadius), DiskY * JVector.UnitY),
            new TransformedShape(new CylinderShape(Width + 0.2f, PinRadius), Throw * JVector.UnitX),
            Prism(Lock)
        ]);
        crank.SetMassInertia(4);
        crank.Friction = 0;
        crank.Tag = new RigidBodyTag();
        return crank;
    }

    public static RigidBody CreateWheel(World world, JVector center)
    {
        // A convex hull over the whole lobe would fill in the locking pocket.
        // Each rounded tip is convex. Fan out from the root to each pocket edge.
        var shapes = new List<RigidBodyShape> { new CylinderShape(Width, HubRadius) };
        void AddWedge(int first, int last)
        {
            var wedge = Prism([Lobe[0], .. Lobe.AsSpan(first, last - first + 1)]);
            for (int j = 0; j < 4; j++)
                shapes.Add(new TransformedShape(wedge, JMatrix.CreateRotationY(j * MathF.PI / 2)));
        }

        int start = 1 + TipSegments;
        int end = Lobe.Length - 1 - TipSegments;
        AddWedge(1, start);
        for (int i = start; i < end; i++) AddWedge(i, i + 1);
        AddWedge(end, Lobe.Length - 1);

        var wheel = world.CreateRigidBody();
        wheel.Position = center;
        wheel.AddShapes(shapes);
        wheel.SetMassInertia(1.5f);
        wheel.Friction = 0;
        wheel.Tag = new RigidBodyTag();
        return wheel;
    }

    private sealed class LobeDrawable() : InstancedDrawable(BeveledPlate.Create(Lobe, Vector3.UnitX, Width));
    private sealed class LockDrawable() : InstancedDrawable(BeveledPlate.Create(Lock, -Vector3.UnitX, Width));
    private sealed class DiskDrawable() : InstancedDrawable(Mesh.Cylinder(128));

    public static void Draw(Playground pg, RigidBody crank, RigidBody wheel)
    {
        Matrix4 driver = Conversion.FromJitter(crank);
        Matrix4 follower = Conversion.FromJitter(wheel);
        Vector3 blue = new(0.24f, 0.52f, 0.78f), orange = new(0.92f, 0.48f, 0.14f);
        Vector3 dark = new(0.16f, 0.2f, 0.26f), steel = new(0.72f, 0.77f, 0.82f);
        Vector3 ivory = new(1, 0.96f, 0.84f);

        void Cylinder(Matrix4 pose, float radius, float height, Vector3 color) =>
            pg.Cylinders.Push(pose.Scale(radius, height, radius), color);

        void Shaft(Matrix4 pose)
        {
            Cylinder(pose * CreateTranslation(0, -0.65f, 0), 0.48f, 1.3f, dark);
            Cylinder(pose, 0.68f, 0.79f, dark);
            Cylinder(pose, 0.55f, 0.86f, steel);
            Cylinder(pose, 0.37f, 0.93f, dark);
            Cylinder(pose, 0.25f, 1, steel);
        }

        var disk = pg.GetDrawable<DiskDrawable>();
        Matrix4 basePlate = driver * CreateTranslation(0, DiskY, 0);
        disk.Push(basePlate.Scale(DiskRadius, DiskHeight, DiskRadius), new Vector3(0.49f, 0.24f, 0.1f));
        disk.Push(basePlate.Scale(DiskRadius - 0.09f, DiskHeight + 0.04f, DiskRadius - 0.09f),
            new Vector3(0.75f, 0.36f, 0.12f));
        pg.Cubes.Push((driver * CreateTranslation(2.57f, DiskY + DiskHeight / 2 + 0.02f, 0))
            .Scale(1.48f, 0.02f, 0.12f), ivory);
        pg.GetDrawable<LockDrawable>().Push(driver, orange);
        Matrix4 pin = driver * CreateTranslation(Throw, 0, 0);
        Cylinder(pin, PinRadius, Width + 0.2f, steel);
        Cylinder(pin, PinRadius * 0.77f, Width + 0.24f, dark);
        Cylinder(pin, PinRadius * 0.51f, Width + 0.28f, ivory);
        for (int i = -1; i <= 1; i++)
        {
            Matrix4 bolt = driver * CreateRotationY(1.5f * i) * CreateTranslation(-1.32f, 0, 0);
            Cylinder(bolt, 0.16f, Width + 0.04f, dark);
            Cylinder(bolt, 0.11f, Width + 0.07f, steel);
        }
        Shaft(driver);

        disk.Push(follower.Scale(HubRadius, Width + 0.03f, HubRadius), blue);
        var lobe = pg.GetDrawable<LobeDrawable>();
        for (int i = 0; i < 4; i++)
        {
            Matrix4 arm = follower * CreateRotationY(i * MathF.PI / 2);
            lobe.Push(arm, blue);
            Matrix4 bolt = arm * CreateTranslation(1.61f, 0, 0);
            Cylinder(bolt, 0.18f, Width + 0.04f, dark);
            Cylinder(bolt, 0.13f, Width + 0.09f, steel);
            Cylinder(bolt, 0.06f, Width + 0.1f, dark);
        }
        pg.Cubes.Push((follower * CreateTranslation(2.11f, Width / 2, 0)).Scale(1.69f, 0.02f, 0.2f), ivory);
        Shaft(follower);
    }
}
