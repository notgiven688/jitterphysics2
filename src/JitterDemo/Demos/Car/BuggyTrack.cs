using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

internal sealed class BuggyTrack : TriangleMeshDrawable
{
    private const float Radius = 18, HalfWidth = 6;
    private const float Far = -52, Near = 20;
    private const int Columns = 7;
    private static readonly Mesh Road = BuildRoad();
    private static readonly TriangleMesh CollisionMesh = new(
        Road.Vertices.Select(v => Conversion.ToJitterVector(v.Position)).ToArray(),
        MemoryMarshal.Cast<TriangleVertexIndex, int>(Road.Indices));
    private static readonly Vector3 PipeColor = new(0.06f, 0.066f, 0.077f);
    private static readonly Vector3 BasePosition = new(-18, -0.08f, -19);
    private sealed class Infield() : InstancedDrawable(Mesh.Quad(halfSize: 0.5f, uvScale: 10));

    public BuggyTrack() : base(Road)
    {
        Material.Texture = ClayTexture();
        Material.TextureWeight = 1;
        Material.Specular = Vector3.Zero;
        Groups = [new MaterialSlot(0, Material.Default with { Tint = PipeColor, VertexColorWeight = 0 })];
    }

    public static void Draw(Playground pg)
    {
        var track = pg.GetDrawable<BuggyTrack>();
        track.Push(Matrix4.Identity);
        var ground = pg.GetDrawable<Infield>();
        ground.Material = track.Material;
        ground.Material.TextureWeight = 0.55f;
        ground.Push(MatrixHelper.CreateTranslation(BasePosition).Scale(106, 1, 140), new Vector3(0.26f, 0.13f, 0.07f));
    }

    // Sample one strip around the circuit. The renderer, collision triangles and
    // pipe barriers all use these same cross sections, including the banked turns.
    private static Mesh BuildRoad()
    {
        List<Vertex> vertices = [];
        List<TriangleVertexIndex> triangles = [];
        float distance = 0;
        Vector3 last = Vector3.Zero;

        void Row(float z, float xDir, float zDir, float height, float bank)
        {
            Vector3 outward = new(xDir, 0, zDir);
            Vector3 center = new Vector3(-Radius, height, z) + Radius * outward;
            if (vertices.Count > 0) distance += (center - last).Length();
            last = center;
            for (int j = 0; j < Columns; j++)
            {
                float across = j == 0 ? -9 : j == Columns - 1 ? 9 :
                    HalfWidth * (2f * (j - 1) / (Columns - 3) - 1);
                Vector3 p = center + across * outward;
                p.Y = j == 0 || j == Columns - 1 ? -0.10f : height + (across + HalfWidth) * bank;
                vertices.Add(new Vertex(p, Vector3.Zero, new Vector2(across / 12 + 0.5f, distance / 12)));
            }
        }

        // Ease the camber in over the approach, reaching full bank 10 m into the turn.
        static float Bank(float intoTurn) =>
            0.14f * (1 + MathF.Sin(Math.Clamp(intoTurn * 0.1f, -1, 1) * MathF.PI / 2));

        void Bend(float z, int sign)
        {
            const int slices = 32;
            for (int i = 10; i >= 0; i -= 5) Row(z + sign * i, sign, 0, 0, Bank(-i));
            for (int i = 1; i < slices; i++)
            {
                float angle = i * MathF.PI / slices;
                float bank = Bank(Radius * MathF.Min(angle, MathF.PI - angle));
                Row(z, sign * MathF.Cos(angle), -sign * MathF.Sin(angle), 0, bank);
            }
            for (int i = 0; i <= 10; i += 5) Row(z + sign * i, -sign, 0, 0, Bank(-i));
        }

        Row(Near - 10, 1, 0, 0, 0);
        Row(-16, 1, 0, 0, 0);
        Row(-22.5f, 1, 0, 1.5f, 0);
        Row(-27, 1, 0, 0, 0);
        Bend(Far, 1);
        Row(-37, -1, 0, 1.1f, 0);
        Row(-32, -1, 0, 0, 0);
        Row(-29, -1, 0, 0.85f, 0);
        Row(-26, -1, 0, 0.90f, 0);
        Row(-20, -1, 0, 0, 0);
        Row(-14, -1, 0, 0, 0);
        Row(-7, -1, 0, 1.75f, 0);
        Row(-2, -1, 0, 1.75f, 0);
        Row(9, -1, 0, 0, 0);
        Bend(Near, -1);

        const int sides = 10;
        int rows = vertices.Count / Columns - 1; // The last road row repeats the first for the texture seam.
        Vertex[] road = new Vertex[vertices.Count + 2 * rows * sides];
        vertices.CopyTo(road);
        void Face(int a, int b, int c)
        {
            triangles.Add(new TriangleVertexIndex(a, b, c));
            Vector3 n = Vector3.Normalize(Vector3.Cross(road[b].Position - road[a].Position,
                road[c].Position - road[a].Position));
            road[a].Normal += n;
            road[b].Normal += n;
            road[c].Normal += n;
        }
        for (int i = 0; i + Columns < vertices.Count; i++)
        {
            if (i % Columns == Columns - 1) continue;
            Face(i, i + 1, i + Columns);
            Face(i + 1, i + Columns + 1, i + Columns);
        }
        foreach (ref var v in road.AsSpan(0, vertices.Count)) v.Normal = Vector3.Normalize(v.Normal);

        // Share each ring between adjacent segments, including the closing seam.
        // The material changes here, but drawing and collision use the same triangles.
        int firstPipe = triangles.Count;
        AddPipe(1, vertices.Count);
        AddPipe(Columns - 2, vertices.Count + rows * sides);
        return new Mesh(road, triangles.ToArray(),
            [new MeshGroup { Name = "Pipes", FromInclusive = firstPipe, ToExclusive = triangles.Count }]);

        void AddPipe(int edge, int start)
        {
            Vector3 Point(int row) => road[row * Columns + edge].Position;
            for (int i = 0; i < rows; i++)
            {
                Vector3 p = Point(i);
                Vector3 incoming = Vector3.Normalize(p - Point((i + rows - 1) % rows));
                Vector3 outgoing = Vector3.Normalize(Point(i + 1) - p);
                Vector3 tangent = Vector3.Normalize(incoming + outgoing);
                Vector3 side = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, tangent));
                Vector3 up = Vector3.Cross(tangent, side);
                Vector3 center = p + 0.07f * Vector3.UnitY;

                int ring = start + i * sides, next = start + (i + 1) % rows * sides;
                for (int j = 0; j < sides; j++)
                {
                    float angle = j * MathF.Tau / sides;
                    Vector3 normal = MathF.Cos(angle) * up + MathF.Sin(angle) * side;
                    road[ring + j] = new Vertex(center + 0.15f * normal, normal);
                    int k = (j + 1) % sides;
                    triangles.Add(new TriangleVertexIndex(ring + j, next + j, ring + k));
                    triangles.Add(new TriangleVertexIndex(ring + k, next + j, next + k));
                }
            }
        }
    }

    public static void Build(World world)
    {
        var track = world.CreateRigidBody();
        track.MotionType = MotionType.Static;
        track.AddShapes(TriangleShape.CreateAllShapes(CollisionMesh), MassInertiaUpdateMode.Preserve);
        track.Tag = new RigidBodyTag();

        void Fixed(RigidBodyShape shape, JVector center, JQuaternion orientation, Vector3? color)
        {
            var body = world.CreateRigidBody();
            body.AddShape(shape);
            body.Position = center;
            body.Orientation = orientation;
            body.MotionType = MotionType.Static;
            body.Tag = new RigidBodyTag(color == null) { Color = color };
        }

        Fixed(new BoxShape(106, 4, 140), Conversion.ToJitterVector(BasePosition) - 2 * JVector.UnitY,
            JQuaternion.Identity, null);
        for (int side = -1; side <= 1; side += 2)
        {
            Fixed(new BoxShape(1, 2, 140), new(-18 + 53 * side, 0.9f, -19), JQuaternion.Identity, PipeColor);
            Fixed(new BoxShape(106, 2, 1), new(-18, 0.9f, -19 + 70 * side), JQuaternion.Identity, PipeColor);
        }

        // A paired bump on approach, then staggered bumps for the individual wheels.
        void Bump(float x, float z) =>
            Fixed(new CylinderShape(2.5f, 1.15f), new(x, -0.95f, z),
                JQuaternion.CreateRotationZ(MathF.PI / 2), new(0.41f, 0.19f, 0.09f));

        Bump(-1.35f, 2);
        Bump(1.35f, 2);
        Bump(1.35f, -2.5f);
        Bump(-1.35f, -4.6f);
        Bump(-1.35f, -7);
        Bump(1.35f, -9.1f);

        for (int row = 0; row < 3; row++)
            for (int i = 0; i < 3 - row; i++)
            {
                var crate = world.CreateRigidBody();
                crate.AddShape(new BoxShape(0.8f));
                crate.Position = new JVector(3.2f + (i + row * 0.5f) * 0.82f, 0.4f + row * 0.8f, -40);
                crate.Tag = new RigidBodyTag(false) { Color = new Vector3(0.94f, 0.60f, 0.12f) };
            }
    }

    private static unsafe Texture2D ClayTexture()
    {
        const int size = 512;
        var random = new Random(87);
        byte[] pixels = new byte[size * size * 4];
        // The clay is packed smoother along the usual tire paths.
        for (int x = 0; x < size; x++)
        {
            float across = HalfWidth * (2f * x / size - 1);
            float rut = MathF.Abs(across) - Buggy.HalfTrack;
            float wear = MathF.Exp(-rut * rut * 0.75f);
            float stripe = wear * random.Next(-12, 0);
            for (int y = 0; y < size; y++)
            {
                int i = 4 * (y * size + x);
                int grain = (int)(stripe + (1 - 0.35f * wear) * (random.Next(-19, 20) + random.Next(-15, 16)));
                pixels[i] = (byte)(40 + grain / 2);
                pixels[i + 1] = (byte)(64 + grain * 2 / 3);
                pixels[i + 2] = (byte)(127 + grain);
                pixels[i + 3] = 255;
            }
        }
        Texture2D texture = new();
        fixed (byte* data = pixels) texture.LoadImage((IntPtr)data, size, size);
        texture.SetWrap(TextureWrap.Repeat);
        texture.SetAnisotropy(Anisotropy.X8);
        return texture;
    }
}
