using System;
using System.Collections.Generic;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

// The same involute profile defines the collision shapes and the visible rim.
internal sealed class GearWheel
{
    public const float Module = 0.25f;
    public const float PressureAngle = 20 * MathF.PI / 180;
    public const float Width = 0.72f;
    public int Teeth { get; }
    public float PitchRadius { get; }
    private readonly float rootRadius;
    private readonly JVector[] profile;
    private readonly float twistPerHeight;

    public GearWheel(int teeth, float helixSlope = 0)
    {
        Teeth = teeth;
        PitchRadius = Module * teeth / 2;
        twistPerHeight = helixSlope / PitchRadius;
        rootRadius = PitchRadius - 1.25f * Module;
        float baseRadius = PitchRadius * MathF.Cos(PressureAngle);
        float tipRadius = PitchRadius + Module;

        // An involute unrolls from the base circle. At the pitch circle each
        // tooth occupies half a pitch, less a little clearance for reversal.
        const float clearance = 0.008f;
        float halfAngle = MathF.PI / (2 * teeth) - clearance / PitchRadius;
        float baseAngle = halfAngle + MathF.Tan(PressureAngle) - PressureAngle;
        float end = MathF.Sqrt(tipRadius * tipRadius / (baseRadius * baseRadius) - 1);
        const int segments = 8;
        profile = new JVector[2 * (segments + 2)];

        void Flanks(int i, float radius, float angle)
        {
            float x = radius * MathF.Cos(angle), z = radius * MathF.Sin(angle);
            profile[i] = new JVector(x, 0, z);
            profile[^(i + 1)] = new JVector(x, 0, -z);
        }

        Flanks(0, rootRadius, baseAngle);
        for (int i = 0; i <= segments; i++)
        {
            float t = end * i / segments;
            Flanks(i + 1, baseRadius * MathF.Sqrt(1 + t * t), baseAngle - (t - MathF.Atan(t)));
        }
    }

    // For the worm wheel, offset the two faces to follow the thread at the pitch circle.
    private JVector Twist(JVector point) => twistPerHeight == 0 ? point :
        JVector.Transform(point, JMatrix.CreateRotationY(point.Y * twistPerHeight));

    public RigidBody CreateBody(World world, JVector center)
    {
        // One convex hull per tooth keeps the gaps open for the mating gear.
        var points = new JVector[2 * profile.Length];
        JVector offset = JVector.UnitY * (Width / 2);
        for (int i = 0; i < profile.Length; i++)
        {
            points[2 * i] = Twist(profile[i] - offset);
            points[2 * i + 1] = Twist(profile[i] + offset);
        }

        var tooth = new PointCloudShape(points.AsSpan());
        var shapes = new RigidBodyShape[Teeth + 1];
        shapes[0] = new CylinderShape(Width, rootRadius);
        for (int i = 0; i < Teeth; i++)
            shapes[i + 1] = new TransformedShape(tooth, JMatrix.CreateRotationY(i * MathF.Tau / Teeth));

        var body = world.CreateRigidBody();
        body.Position = center;
        body.AddShapes(shapes);
        body.Friction = 0;
        body.Tag = new RigidBodyTag();
        return body;
    }

    public Mesh CreateMesh()
    {
        var rim = new List<Vector3>(Teeth * profile.Length);
        for (int i = 0; i < Teeth; i++)
        {
            JMatrix rotation = JMatrix.CreateRotationY(i * MathF.Tau / Teeth);
            foreach (JVector point in profile)
                rim.Add(Conversion.FromJitter(JVector.Transform(point, rotation)));
        }

        Mesh mesh = BeveledPlate.Create(rim, Vector3.Zero, Width);
        if (twistPerHeight != 0)
        {
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var vertex = mesh.Vertices[i];
                Vector3 p = vertex.Position, n = vertex.Normal;
                n.Y -= twistPerHeight * (p.Z * n.X - p.X * n.Z);
                vertex.Position = Conversion.FromJitter(Twist(Conversion.ToJitterVector(p)));
                vertex.Normal = Vector3.Normalize(Conversion.FromJitter(JVector.Transform(
                    Conversion.ToJitterVector(n), JMatrix.CreateRotationY(p.Y * twistPerHeight))));
                mesh.Vertices[i] = vertex;
            }
        }

        return mesh;
    }

    public void Draw(Playground pg, RigidBody body, InstancedDrawable drawable, Vector3 color)
    {
        Matrix4 pose = Conversion.FromJitter(body);
        drawable.Push(pose, color);

        // The hub, fasteners and painted index mark are visual details only.
        Vector3 steel = new(0.67f, 0.72f, 0.76f), dark = new(0.16f, 0.20f, 0.26f);
        float radius = PitchRadius;
        float top = Width / 2;
        float hub = 0.3f * radius;
        pg.Cylinders.Push(pose.Scale(hub, 0.86f, hub), color * 0.65f);
        pg.Cylinders.Push(pose.Scale(hub * 0.93f, 0.92f, hub * 0.93f), color);
        pg.Cylinders.Push(pose.Scale(0.46f, 1.02f, 0.46f), steel);
        pg.Cylinders.Push(pose.Scale(0.33f, 1.12f, 0.33f), dark);
        pg.Cylinders.Push(pose.Scale(0.22f, 1.16f, 0.22f), steel);
        pg.Cylinders.Push((pose * MatrixHelper.CreateTranslation(0, -body.Position.Y / 2, 0)).Scale(0.42f, body.Position.Y, 0.42f), dark);

        int bolts = Teeth / 4;
        for (int i = 0; i < bolts; i++)
        {
            Matrix4 bolt = pose * MatrixHelper.CreateRotationY((i + 0.5f) * MathF.Tau / bolts) *
                           MatrixHelper.CreateTranslation(0.57f * radius, top, 0);
            pg.Cylinders.Push(bolt.Scale(0.16f, 0.04f, 0.16f), dark);
            pg.Cylinders.Push(bolt.Scale(0.12f, 0.105f, 0.12f), steel);
            pg.Cylinders.Push(bolt.Scale(0.056f, 0.11f, 0.056f), dark);
        }

        float length = radius - hub - 0.15f;
        Matrix4 mark = pose * MatrixHelper.CreateTranslation(hub + length / 2, top, 0);
        pg.Cubes.Push(mark.Scale(length, 0.02f, 0.13f), new Vector3(1, 0.96f, 0.84f));
    }
}
