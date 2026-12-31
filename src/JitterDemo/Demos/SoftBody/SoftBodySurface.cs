using System.Collections.Generic;
using Jitter2.SoftBodies;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

/// <summary>Batch deforming bodies with the same topology into one streamed mesh.</summary>
internal sealed class SoftBodySurface : MutableMeshDrawable
{
    private int[] particleIndices = [];

    public void Configure(IReadOnlyList<SoftBody> bodies, IReadOnlyList<TriangleVertexIndex> faces, bool smooth)
    {
        // A shared vertex averages its face normals. Give flat faces their own
        // vertices so the creases remain visible as the particles move.
        int bodyCount = bodies.Count;
        int vertexCount = smooth ? bodies[0].Vertices.Count : faces.Count * 3;
        particleIndices = new int[vertexCount];
        if (smooth)
        {
            for (int i = 0; i < vertexCount; i++) particleIndices[i] = i;
        }
        else
        {
            for (int i = 0; i < faces.Count; i++)
            {
                particleIndices[3 * i] = (int)faces[i].T1;
                particleIndices[3 * i + 1] = (int)faces[i].T2;
                particleIndices[3 * i + 2] = (int)faces[i].T3;
            }
        }

        var triangles = new TriangleVertexIndex[bodyCount * faces.Count];
        var groups = new MeshGroup[bodyCount];
        var materials = new MaterialSlot[bodyCount];
        for (int i = 0; i < bodyCount; i++)
        {
            int start = i * faces.Count;
            groups[i] = new MeshGroup { FromInclusive = start, ToExclusive = start + faces.Count };
            Material material = Material.Default;
            material.Tint = ColorGenerator.NextColor();
            material.VertexColorWeight = 0;
            materials[i] = new MaterialSlot(i, material);

            uint offset = (uint)(i * vertexCount);
            for (int j = 0; j < faces.Count; j++)
            {
                var face = smooth ? faces[j] : new TriangleVertexIndex(3 * j, 3 * j + 1, 3 * j + 2);
                triangles[start + j] = new TriangleVertexIndex(face.T1 + offset, face.T2 + offset, face.T3 + offset);
            }
        }

        SetTriangles(triangles);
        Mesh.Groups = groups;
        Groups = materials;
        TwoSided = false;
        ShadowsDoubleSided = false;
    }

    public void Draw(IReadOnlyList<SoftBody> bodies)
    {
        int index = 0;
        for (int i = 0; i < bodies.Count; i++)
        {
            var particles = bodies[i].Vertices;
            foreach (int particle in particleIndices)
                Mesh.Vertices[index++].Position = Conversion.FromJitter(particles[particle].Position);
        }
        RefreshGeometry();
        Push(Matrix4.Identity);
    }
}
