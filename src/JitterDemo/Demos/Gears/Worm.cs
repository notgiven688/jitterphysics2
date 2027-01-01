using System;
using System.Collections.Generic;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

internal static class Worm
{
    // A single start advances by one circular pitch per revolution.
    public const float Lead = MathF.PI * GearWheel.Module;
    public const float PitchRadius = 1;
    private const float Root = PitchRadius - 1.25f * GearWheel.Module;
    private const float Tip = PitchRadius + GearWheel.Module;
    private const int Turns = 6;
    private const int Slices = 32;
    private const int Count = Turns * Slices;
    private const float Length = Turns * Lead + 0.68f;

    // Sweep a trapezoidal rack tooth along X. Each pair of consecutive
    // sections bounds one convex piece of the compound collision shape.
    private static void Section(int i, Span<JVector> points)
    {
        float angle = i * MathF.Tau / Slices;
        JVector center = JVector.UnitX * (i * Lead / Slices);
        JVector radial = new(0, MathF.Sin(angle), -MathF.Cos(angle));
        float HalfWidth(float r) =>
            Lead / 4 - 0.008f - (r - PitchRadius) * MathF.Tan(GearWheel.PressureAngle);

        points[0] = center + Root * radial - HalfWidth(Root) * JVector.UnitX;
        points[1] = center + Tip * radial - HalfWidth(Tip) * JVector.UnitX;
        points[2] = center + Tip * radial + HalfWidth(Tip) * JVector.UnitX;
        points[3] = center + Root * radial + HalfWidth(Root) * JVector.UnitX;
    }

    public static RigidBody CreateBody(World world, JVector center)
    {
        Span<JVector> points = stackalloc JVector[8];
        Section(0, points);
        Section(1, points[4..]);
        var segment = new PointCloudShape(points);
        var shapes = new RigidBodyShape[Count + 1];
        shapes[0] = new TransformedShape(new CylinderShape(Length, Root), JMatrix.CreateRotationZ(MathF.PI / 2));
        for (int i = 0; i < Count; i++)
        {
            int step = i - Count / 2;
            shapes[i + 1] = new TransformedShape(segment, JVector.UnitX * (step * Lead / Slices),
                JMatrix.CreateRotationX(step * MathF.Tau / Slices));
        }

        var body = world.CreateRigidBody();
        body.Position = center;
        body.AddShapes(shapes);
        // A light shaft makes it easier to back-drive the 20:1 reduction by hand.
        body.SetMassInertia(2.5f);
        body.Friction = 0;
        body.Tag = new RigidBodyTag();
        return body;
    }

    public static Mesh CreateMesh()
    {
        var vertices = new List<Vertex>();
        var triangles = new List<TriangleVertexIndex>();
        // The tangent of the helix and the edge of the rack profile give
        // a smooth normal along each flank, with sharp edges at the crest.
        static Vertex Corner(JVector p, JVector edge, bool cap)
        {
            JVector tangent = new(Lead / MathF.Tau, -p.Z, p.Y);
            JVector normal = cap ? edge : JVector.Normalize(tangent % edge);
            return new Vertex(Conversion.FromJitter(p), Conversion.FromJitter(normal));
        }

        void Quad(JVector a, JVector b, JVector c, JVector d, bool cap = false)
        {
            int start = vertices.Count;
            JVector left = cap ? JVector.Normalize((b - a) % (d - a)) : d - a;
            JVector right = cap ? left : c - b;
            vertices.Add(Corner(a, left, cap));
            vertices.Add(Corner(b, right, cap));
            vertices.Add(Corner(c, right, cap));
            vertices.Add(Corner(d, left, cap));
            triangles.Add(new TriangleVertexIndex(start, start + 1, start + 2));
            triangles.Add(new TriangleVertexIndex(start, start + 2, start + 3));
        }

        Span<JVector> a = stackalloc JVector[4], b = stackalloc JVector[4];
        Section(-Count / 2, a);
        Quad(a[0], a[1], a[2], a[3], cap: true);
        for (int i = 1; i <= Count; i++)
        {
            Section(i - Count / 2, b);
            for (int j = 0; j < 3; j++) Quad(a[j], b[j], b[j + 1], a[j + 1]);
            b.CopyTo(a);
        }
        Quad(a[3], a[2], a[1], a[0], cap: true);
        return new Mesh(vertices.ToArray(), triangles.ToArray());
    }

    public static void Draw(Playground pg, RigidBody body, InstancedDrawable thread)
    {
        Matrix4 pose = Conversion.FromJitter(body);
        thread.Push(pose, new Vector3(0.91f, 0.48f, 0.15f));
        Matrix4 shaft = pose * MatrixHelper.CreateRotationZ(MathF.PI / 2);
        pg.Cylinders.Push(shaft.Scale(Root, Length, Root), new Vector3(0.69f, 0.31f, 0.09f));
        Vector3 steel = new(0.70f, 0.76f, 0.82f), dark = new(0.16f, 0.20f, 0.26f);
        pg.Cylinders.Push(shaft.Scale(0.35f, 7.8f, 0.35f), steel);

        // The bearing stands illustrate the fixed hinge. Only the core and
        // the thread take part in collision detection.
        Matrix4 center = MatrixHelper.CreateTranslation(Conversion.FromJitter(body.Position));
        for (int sign = -1; sign <= 1; sign += 2)
        {
            Matrix4 support = center * MatrixHelper.CreateTranslation(sign * 3.28f, 0, 0);
            Matrix4 bearing = support * MatrixHelper.CreateRotationZ(MathF.PI / 2);
            pg.Cylinders.Push(bearing.Scale(0.68f, 0.62f, 0.68f), dark);
            pg.Cylinders.Push(bearing.Scale(0.54f, 0.68f, 0.54f), steel);
            pg.Cylinders.Push(bearing.Scale(0.43f, 0.72f, 0.43f), dark);
            float height = body.Position.Y;
            pg.Cubes.Push((support * MatrixHelper.CreateTranslation(0, -height / 2, 0)).Scale(0.62f, height, 1.36f), dark);
            pg.Cubes.Push((support * MatrixHelper.CreateTranslation(0, 0.10f - height, 0)).Scale(0.92f, 0.20f, 1.94f), dark);

            Matrix4 mark = pose * MatrixHelper.CreateTranslation(sign * 3.905f, 0.16f, 0);
            pg.Cubes.Push(mark.Scale(0.02f, 0.28f, 0.08f), dark);
        }
    }
}
