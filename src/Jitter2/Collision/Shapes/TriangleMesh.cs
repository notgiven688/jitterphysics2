/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Jitter2.DataStructures;
using Jitter2.LinearMath;

namespace Jitter2.Collision.Shapes;

/// <summary>
/// Represents a triangle mesh defined by a collection of vertices and triangle indices.
/// </summary>
public class TriangleMesh
{
    /// <summary>Thrown when mesh construction rejects a triangle with zero or nearly zero area.</summary>
    /// <remarks>A triangle is degenerate if the squared length of the cross product of its edges is below 1e-12.</remarks>
    public sealed class DegenerateTriangleException : Exception
    {
        public DegenerateTriangleException()
        {
        }

        public DegenerateTriangleException(string message)
            : base(message)
        {
        }

        public DegenerateTriangleException(string message, Exception innerException)
            : base(message, innerException)
        {
        }

        public DegenerateTriangleException(JTriangle triangle)
            : base($"Degenerate triangle found: {triangle}.")
        {
            Triangle = triangle;
        }

        /// <summary>Gets the rejected triangle in mesh coordinates, or the default value if none was supplied.</summary>
        public JTriangle Triangle { get; }
    }

    private readonly struct Edge(int indexA, int indexB) : IEquatable<Edge>
    {
        public readonly int IndexA = indexA;
        public readonly int IndexB = indexB;
        public bool Equals(Edge other) => IndexA == other.IndexA && IndexB == other.IndexB;
        public override bool Equals(object? obj) => obj is Edge other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(IndexA, IndexB);
    }

    /// <summary>Indices, neighbors, and local-space normal of one mesh triangle.</summary>
    public struct Triangle(int a, int b, int c)
    {
        /// <summary>Indices of the triangle's vertices in <see cref="Vertices"/>.</summary>
        public readonly int IndexA = a, IndexB = b, IndexC = c;
        /// <summary>Neighbor triangle indices opposite the corresponding vertices, or -1 at a boundary.</summary>
        public int NeighborA = -1, NeighborB = -1, NeighborC = -1;
        /// <summary>The triangle normal in mesh-local coordinates.</summary>
        public JVector Normal = default;

        internal readonly int Vertex(int i) => i == 0 ? IndexA : i == 1 ? IndexB : IndexC;
        internal readonly int Corner(int vertex) => IndexA == vertex ? 0 : IndexB == vertex ? 1 : 2;
        internal readonly int Neighbor(int i) => i == 0 ? NeighborA : i == 1 ? NeighborB : NeighborC;
    }

    private readonly JVector[] vertices = null!;
    private readonly Triangle[] indices = null!;

    /// <summary>
    /// Gets the vertices of the mesh.
    /// </summary>
    public ReadOnlySpan<JVector> Vertices => vertices;

    /// <summary>
    /// Gets the triangle indices of the mesh.
    /// </summary>
    public ReadOnlySpan<Triangle> Indices => indices;

    /// <summary>
    /// Creates a mesh from a "soup" of triangles. Vertices are automatically identified and deduplicated.
    /// </summary>
    /// <param name="soup">The triangles used to build the mesh.</param>
    /// <param name="ignoreDegenerated">If <see langword="true"/>, degenerate triangles are skipped.</param>
    /// <exception cref="DegenerateTriangleException">
    /// Thrown when a degenerate triangle is found and <paramref name="ignoreDegenerated"/> is <see langword="false"/>.
    /// </exception>
    public TriangleMesh(ReadOnlySpan<JTriangle> soup, bool ignoreDegenerated = false)
    {
        BuildFromSoup(soup, ignoreDegenerated);
    }

    /// <inheritdoc cref="TriangleMesh(ReadOnlySpan{JTriangle}, bool)"/>
    public TriangleMesh(IEnumerable<JTriangle> soup, bool ignoreDegenerated = false) :
        this(SpanHelper.AsReadOnlySpan(soup), ignoreDegenerated)
    {
    }

    /// <summary>
    /// Creates a mesh from existing vertices and indices.
    /// </summary>
    /// <param name="vertices">The vertex buffer.</param>
    /// <param name="indices">The index buffer (must be a multiple of 3).</param>
    /// <param name="ignoreDegenerated">If <see langword="true"/>, degenerate triangles are skipped.</param>
    /// <remarks>
    /// Vertices at exactly the same position are treated as connected, including duplicated vertices at mesh seams.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="indices"/> does not contain a multiple of three entries.
    /// </exception>
    /// <exception cref="IndexOutOfRangeException">
    /// Thrown when an index references an element outside <paramref name="vertices"/>.
    /// </exception>
    /// <exception cref="DegenerateTriangleException">
    /// Thrown when a degenerate triangle is found and <paramref name="ignoreDegenerated"/> is <see langword="false"/>.
    /// </exception>
    public TriangleMesh(ReadOnlySpan<JVector> vertices, ReadOnlySpan<int> indices, bool ignoreDegenerated = false)
    {
        BuildFromIndexed(vertices, indices, ignoreDegenerated);
    }

    /// <inheritdoc cref="TriangleMesh(ReadOnlySpan{JVector}, ReadOnlySpan{int}, bool)"/>
    public TriangleMesh(ReadOnlySpan<JVector> vertices, ReadOnlySpan<ushort> indices, bool ignoreDegenerated = false)
    {
        // Convert ushort indices to int on the fly
        int[] intIndices = new int[indices.Length];
        for (int i = 0; i < indices.Length; i++) intIndices[i] = indices[i];

        BuildFromIndexed(vertices, intIndices, ignoreDegenerated);
    }

    /// <inheritdoc cref="TriangleMesh(ReadOnlySpan{JVector}, ReadOnlySpan{int}, bool)"/>
    public TriangleMesh(ReadOnlySpan<JVector> vertices, ReadOnlySpan<uint> indices, bool ignoreDegenerated = false)
    {
        int[] intIndices = new int[indices.Length];
        for (int i = 0; i < indices.Length; i++) intIndices[i] = (int)indices[i];

        BuildFromIndexed(vertices, intIndices, ignoreDegenerated);
    }

    /// <summary>
    /// Creates a mesh from custom vertices (e.g. System.Numerics.Vector3) and indices.
    /// </summary>
    /// <typeparam name="TVertex">The unmanaged vertex type. It must have the same size as <see cref="JVector"/>.</typeparam>
    /// <param name="vertices">The vertex buffer.</param>
    /// <param name="indices">The index buffer (must be a multiple of 3).</param>
    /// <param name="ignoreDegenerated">If <see langword="true"/>, degenerate triangles are skipped.</param>
    /// <exception cref="ArgumentException">
    /// Thrown when <typeparamref name="TVertex"/> does not have the same size as <see cref="JVector"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="indices"/> does not contain a multiple of three entries.
    /// </exception>
    /// <exception cref="IndexOutOfRangeException">
    /// Thrown when an index references an element outside <paramref name="vertices"/>.
    /// </exception>
    /// <exception cref="DegenerateTriangleException">
    /// Thrown when a degenerate triangle is found and <paramref name="ignoreDegenerated"/> is <see langword="false"/>.
    /// </exception>
    public static TriangleMesh Create<TVertex>(ReadOnlySpan<TVertex> vertices, ReadOnlySpan<int> indices,
        bool ignoreDegenerated = false) where TVertex : unmanaged
    {
        return new TriangleMesh(CastVertices(vertices, nameof(vertices)), indices, ignoreDegenerated);
    }

    /// <inheritdoc cref="Create{TVertex}(ReadOnlySpan{TVertex}, ReadOnlySpan{int}, bool)"/>
    public static TriangleMesh Create<TVertex>(ReadOnlySpan<TVertex> vertices, ReadOnlySpan<uint> indices,
        bool ignoreDegenerated = false) where TVertex : unmanaged
    {
        return new TriangleMesh(CastVertices(vertices, nameof(vertices)), indices, ignoreDegenerated);
    }

    /// <inheritdoc cref="Create{TVertex}(ReadOnlySpan{TVertex}, ReadOnlySpan{int}, bool)"/>
    public static TriangleMesh Create<TVertex>(ReadOnlySpan<TVertex> vertices, ReadOnlySpan<ushort> indices,
        bool ignoreDegenerated = false) where TVertex : unmanaged
    {
        return new TriangleMesh(CastVertices(vertices, nameof(vertices)), indices, ignoreDegenerated);
    }

    /// <summary>
    /// Clears the triangle's neighbor links and the matching links on its neighbors.
    /// </summary>
    /// <param name="index">The triangle index in <see cref="Indices"/>.</param>
    /// <remarks>
    /// The triangle remains in the mesh and all indices stay valid. To open a hole,
    /// also remove the corresponding <see cref="TriangleShape"/> from the body.
    /// This change affects every body sharing the mesh. Call only between simulation steps.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is outside the range of triangle indices.
    /// </exception>
    public void DisconnectTriangle(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, indices.Length);

        ref var triangle = ref indices[index];
        for (int edge = 0; edge < 3; edge++)
        {
            int next = triangle.Neighbor(edge);
            if (next < 0) continue;

            ref var neighbor = ref indices[next];
            if (neighbor.NeighborA == index) neighbor.NeighborA = -1;
            if (neighbor.NeighborB == index) neighbor.NeighborB = -1;
            if (neighbor.NeighborC == index) neighbor.NeighborC = -1;
        }

        triangle.NeighborA = triangle.NeighborB = triangle.NeighborC = -1;
    }

    // Helper to keep the casting logic in one place
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ReadOnlySpan<JVector> CastVertices<TVertex>(ReadOnlySpan<TVertex> vertices, string paramName)
        where TVertex : unmanaged
    {
        if (Unsafe.SizeOf<TVertex>() != Unsafe.SizeOf<JVector>())
        {
            throw new ArgumentException($"Size mismatch: {typeof(TVertex).Name} ({Unsafe.SizeOf<TVertex>()} bytes) " +
                                        $"does not match JVector ({Unsafe.SizeOf<JVector>()} bytes).", paramName);
        }

        return MemoryMarshal.Cast<TVertex, JVector>(vertices);
    }

    private void BuildFromSoup(ReadOnlySpan<JTriangle> triangles, bool ignoreDegenerated)
    {
        int maxVertexCount = triangles.Length * 3;
        var vertexMap = new Dictionary<JVector, int>(maxVertexCount);
        var vertexList = new List<JVector>(maxVertexCount);
        var triangleList = new List<Triangle>(triangles.Length);

        // Helper to deduplicate vertices
        int GetOrAddVertex(JVector v)
        {
            if (!vertexMap.TryGetValue(v, out int index))
            {
                index = vertexList.Count;
                vertexMap[v] = index;
                vertexList.Add(v);
            }
            return index;
        }

        foreach (ref readonly var tri in triangles)
        {
            JVector normal = (tri.V1 - tri.V0) % (tri.V2 - tri.V0);

            if (MathHelper.CloseToZero(normal, (Real)1e-12))
            {
                if (ignoreDegenerated) continue;
                throw new DegenerateTriangleException(tri);
            }

            // Deduplicate
            int a = GetOrAddVertex(tri.V0);
            int b = GetOrAddVertex(tri.V1);
            int c = GetOrAddVertex(tri.V2);

            var internalTri = new Triangle(a, b, c);
            JVector.Normalize(normal, out internalTri.Normal);
            triangleList.Add(internalTri);
        }

        Unsafe.AsRef(in vertices) = vertexList.ToArray();
        Unsafe.AsRef(in indices) = triangleList.ToArray();

        AssignNeighbors();
    }

    private void BuildFromIndexed(ReadOnlySpan<JVector> vertices, ReadOnlySpan<int> indices, bool ignoreDegenerated)
    {
        if (indices.Length % 3 != 0) throw new ArgumentException("Indices must be a multiple of 3.", nameof(indices));

        var deduplicatedVertices = new List<JVector>(vertices.Length);
        var vertexMap = new Dictionary<JVector, int>(vertices.Length);
        int[] remap = new int[vertices.Length];

        for (int i = 0; i < vertices.Length; i++)
        {
            JVector vertex = vertices[i];

            if (!vertexMap.TryGetValue(vertex, out int canonicalIndex))
            {
                canonicalIndex = deduplicatedVertices.Count;
                vertexMap[vertex] = canonicalIndex;
                deduplicatedVertices.Add(vertex);
            }

            remap[i] = canonicalIndex;
        }

        Unsafe.AsRef(in this.vertices) = deduplicatedVertices.ToArray();

        var triangleList = new List<Triangle>(indices.Length / 3);

        for (int i = 0; i < indices.Length; i += 3)
        {
            int inputI0 = indices[i];
            int inputI1 = indices[i + 1];
            int inputI2 = indices[i + 2];

            // Safety check for bounds
            if ((uint)inputI0 >= vertices.Length || (uint)inputI1 >= vertices.Length || (uint)inputI2 >= vertices.Length)
                throw new IndexOutOfRangeException($"Indices {inputI0},{inputI1},{inputI2} out of bounds.");

            int i0 = remap[inputI0];
            int i1 = remap[inputI1];
            int i2 = remap[inputI2];

            JVector v0 = this.vertices[i0];
            JVector v1 = this.vertices[i1];
            JVector v2 = this.vertices[i2];

            JVector normal = (v1 - v0) % (v2 - v0);

            if (MathHelper.CloseToZero(normal, (Real)1e-12))
            {
                if (ignoreDegenerated) continue;
                throw new DegenerateTriangleException(new JTriangle(v0, v1, v2));
            }

            var tri = new Triangle(i0, i1, i2);
            JVector.Normalize(normal, out tri.Normal);
            triangleList.Add(tri);
        }

        Unsafe.AsRef(in this.indices) = triangleList.ToArray();
        AssignNeighbors();
    }

    private void AssignNeighbors()
    {
        var edgeToTriangle = new Dictionary<Edge, int>(indices.Length * 3);

        for (int i = 0; i < indices.Length; i++)
        {
            var tri = indices[i];
            edgeToTriangle.TryAdd(new Edge(tri.IndexA, tri.IndexB), i);
            edgeToTriangle.TryAdd(new Edge(tri.IndexB, tri.IndexC), i);
            edgeToTriangle.TryAdd(new Edge(tri.IndexC, tri.IndexA), i);
        }

        for (int i = 0; i < indices.Length; i++)
        {
            ref var tri = ref indices[i];
            tri.NeighborA = edgeToTriangle.GetValueOrDefault(new Edge(tri.IndexC, tri.IndexB), -1);
            tri.NeighborB = edgeToTriangle.GetValueOrDefault(new Edge(tri.IndexA, tri.IndexC), -1);
            tri.NeighborC = edgeToTriangle.GetValueOrDefault(new Edge(tri.IndexB, tri.IndexA), -1);
        }
    }
}
