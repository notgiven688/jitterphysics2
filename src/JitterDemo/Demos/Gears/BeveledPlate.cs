using System.Collections.Generic;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

internal static class BeveledPlate
{
    // The center must see the whole rim so the caps can be triangle fans.
    public static Mesh Create(IReadOnlyList<Vector3> rim, Vector3 center, float width)
    {
        // A narrow bevel catches the light along the rim.
        const float bevel = 0.024f;
        var sides = new Vector3[rim.Count];
        var inset = new Vector3[rim.Count];
        for (int i = 0; i < rim.Count; i++)
        {
            Vector3 edge = rim[(i + 1) % rim.Count] - rim[i];
            sides[i] = Vector3.Normalize(Vector3.Cross(edge, Vector3.UnitY));
        }
        for (int i = 0; i < rim.Count; i++)
        {
            Vector3 prev = sides[(i + rim.Count - 1) % rim.Count];
            inset[i] = rim[i] - (prev + sides[i]) * (bevel / (1 + Vector3.Dot(prev, sides[i])));
        }

        var vertices = new List<Vertex>();
        var triangles = new List<TriangleVertexIndex>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal)
        {
            int start = vertices.Count;
            vertices.Add(new Vertex(a, normal));
            vertices.Add(new Vertex(b, normal));
            vertices.Add(new Vertex(c, normal));
            vertices.Add(new Vertex(d, normal));
            triangles.Add(new TriangleVertexIndex(start, start + 1, start + 2));
            triangles.Add(new TriangleVertexIndex(start, start + 2, start + 3));
        }

        // Draw the whole outline as one extrusion to avoid overlapping caps.
        Vector3 top = Vector3.UnitY * (width / 2);
        Vector3 lip = Vector3.UnitY * (width / 2 - bevel);
        for (int i = 0; i < rim.Count; i++)
        {
            int j = (i + 1) % rim.Count;
            Vector3 a = rim[i], b = rim[j], c = inset[j], d = inset[i];
            Quad(a - lip, b - lip, b + lip, a + lip, sides[i]);
            Quad(a + lip, b + lip, c + top, d + top, Vector3.Normalize(sides[i] + Vector3.UnitY));
            Quad(d - top, c - top, b - lip, a - lip, Vector3.Normalize(sides[i] - Vector3.UnitY));
            int cap = vertices.Count;
            vertices.Add(new Vertex(d + top, Vector3.UnitY));
            vertices.Add(new Vertex(c + top, Vector3.UnitY));
            vertices.Add(new Vertex(center + top, Vector3.UnitY));
            vertices.Add(new Vertex(c - top, -Vector3.UnitY));
            vertices.Add(new Vertex(d - top, -Vector3.UnitY));
            vertices.Add(new Vertex(center - top, -Vector3.UnitY));
            triangles.Add(new TriangleVertexIndex(cap, cap + 1, cap + 2));
            triangles.Add(new TriangleVertexIndex(cap + 3, cap + 4, cap + 5));
        }

        return new Mesh(vertices.ToArray(), triangles.ToArray());
    }
}
