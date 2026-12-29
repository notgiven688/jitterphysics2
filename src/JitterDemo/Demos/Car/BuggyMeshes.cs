using System;
using System.Collections.Generic;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

// A thermoformed shell with a narrow nose, raised cab and flared side pods.
internal sealed class BuggyShell : TriangleMeshDrawable
{
    public BuggyShell() : base(Build())
    {
        Material.Shininess = 32;
        Material.Specular = new Vector3(0.35f, 0.50f, 0.72f);
    }

    private static Mesh Build()
    {
        ReadOnlySpan<(float z, float width, float shoulder, float roof, float height)> sections =
        [
            (-1.38f, 0.21f, 0.04f, 0.13f, 0.13f),
            (-1.05f, 0.32f, 0.13f, 0.20f, 0.28f),
            (-0.86f, 0.51f, 0.21f, 0.25f, 0.36f),
            (-0.68f, 0.61f, 0.28f, 0.32f, 0.54f),
            (-0.39f, 0.65f, 0.32f, 0.38f, 0.79f),
            (-0.24f, 0.65f, 0.33f, 0.39f, 0.83f),
            ( 0.17f, 0.65f, 0.33f, 0.39f, 0.79f),
            ( 0.56f, 0.65f, 0.30f, 0.33f, 0.57f),
            ( 0.84f, 0.58f, 0.26f, 0.30f, 0.43f),
            ( 1.16f, 0.32f, 0.12f, 0.22f, 0.28f)
        ];
        List<Vertex> vertices = [];
        List<TriangleVertexIndex> triangles = [];

        void Face(Vector3 a, Vector3 b, Vector3 c, bool flip)
        {
            if (flip) (b, c) = (c, b);
            Vector3 normal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            int i = vertices.Count;
            vertices.Add(new Vertex(a, normal));
            vertices.Add(new Vertex(b, normal));
            vertices.Add(new Vertex(c, normal));
            triangles.Add(new TriangleVertexIndex(i, i + 1, i + 2));
        }

        for (int side = -1; side <= 1; side += 2)
        {
            Vector3[] previous = [];
            for (int i = 0; i < sections.Length; i++)
            {
                var (z, w, shoulder, roof, h) = sections[i];
                w *= side;
                roof *= side;
                Vector3[] current =
                [
                    new(0, -0.14f, z), new(w * 0.88f, -0.14f, z), new(w, -0.025f, z),
                    new(w * 0.94f, shoulder, z), new(w * 0.81f, shoulder + 0.035f, z),
                    new(roof, h - 0.055f, z), new(roof * 0.83f, h - 0.018f, z), new(0, h, z)
                ];
                for (int j = 0; j + 1 < current.Length; j++)
                {
                    if (i > 0)
                    {
                        Face(previous[j], previous[j + 1], current[j], side < 0);
                        Face(current[j], previous[j + 1], current[j + 1], side < 0);
                    }
                    if (i == 0 || i == sections.Length - 1)
                        Face(new Vector3(0, 0, z), current[j], current[j + 1], (i == 0) == (side > 0));
                }
                previous = current;
            }
        }
        return new Mesh(vertices.ToArray(), triangles.ToArray());
    }
}

internal sealed class BuggyTire() : TriangleMeshDrawable(Build())
{
    private static Mesh Build()
    {
        // Revolve the shoulder profile around the wheel axle.
        ReadOnlySpan<(float y, float radius)> profile =
        [
            (-0.20f, 0.32f), (-0.20f, 0.38f), (-0.19f, 0.42f), (-0.17f, 0.445f),
            (-0.135f, 0.46f), (0.135f, 0.46f), (0.17f, 0.445f), (0.19f, 0.42f),
            (0.20f, 0.38f), (0.20f, 0.32f)
        ];
        const int slices = 48;
        Vertex[] vertices = new Vertex[profile.Length * slices];
        TriangleVertexIndex[] indices = new TriangleVertexIndex[2 * (profile.Length - 1) * slices];
        for (int i = 0; i < profile.Length; i++)
        {
            var prev = profile[Math.Max(0, i - 1)];
            var next = profile[Math.Min(profile.Length - 1, i + 1)];
            for (int j = 0; j < slices; j++)
            {
                float angle = j * MathF.Tau / slices;
                Vector3 radial = new(MathF.Cos(angle), 0, MathF.Sin(angle));
                Vector3 normal = (next.y - prev.y) * radial + (prev.radius - next.radius) * Vector3.UnitY;
                int a = i * slices + j, b = i * slices + (j + 1) % slices;
                vertices[a] = new Vertex(profile[i].radius * radial + profile[i].y * Vector3.UnitY,
                    Vector3.Normalize(normal));
                if (i == profile.Length - 1) continue;
                indices[2 * a] = new TriangleVertexIndex(a, a + slices, b);
                indices[2 * a + 1] = new TriangleVertexIndex(a + slices, b + slices, b);
            }
        }
        return new Mesh(vertices, indices);
    }
}

// A single instanced helix. Scaling along local Y follows the length of each shock.
internal sealed class BuggySpring() : TriangleMeshDrawable(Build())
{
    private static Mesh Build()
    {
        const int turns = 7, segments = 16 * turns, sides = 6;
        Vertex[] vertices = new Vertex[(segments + 1) * sides];
        TriangleVertexIndex[] indices = new TriangleVertexIndex[2 * segments * sides];
        for (int i = 0; i <= segments; i++)
        {
            float t = (float)i / segments;
            float theta = t * turns * MathF.Tau;
            Vector3 radial = new(MathF.Cos(theta), 0, MathF.Sin(theta));
            Vector3 center = radial * 0.085f + Vector3.UnitY * (t - 0.5f);
            for (int j = 0; j < sides; j++)
            {
                float angle = j * MathF.Tau / sides;
                Vector3 normal = radial * MathF.Cos(angle) + Vector3.UnitY * MathF.Sin(angle);
                int a = i * sides + j, b = i * sides + (j + 1) % sides;
                vertices[a] = new Vertex(center + normal * 0.014f, normal);
                if (i == segments) continue;
                indices[2 * a] = new TriangleVertexIndex(a, b, a + sides);
                indices[2 * a + 1] = new TriangleVertexIndex(a + sides, b, b + sides);
            }
        }
        return new Mesh(vertices, indices);
    }
}
