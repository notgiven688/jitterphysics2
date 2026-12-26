/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.Collision.Shapes;
using Jitter2.LinearMath;

namespace Jitter2.Collision;

public partial class TriangleEdgeCollisionFilter
{
    internal enum EdgeKind { Boundary, Flat, Convex, Concave }

    // CreateAllShapes normally puts mesh indices in body order. A body can
    // also contain just part of the mesh, in any order, alongside other shapes.
    private static bool IsAttached(TriangleShape shape, int index)
    {
        var shapes = shape.RigidBody.Shapes;
        if (index < shapes.Count && shapes[index] is TriangleShape t &&
            t.Index == index && t.Mesh == shape.Mesh) return true;

        foreach (var other in shapes)
        {
            if (other is TriangleShape candidate && candidate.Mesh == shape.Mesh && candidate.Index == index)
                return true;
        }

        return false;
    }

    // Follow only reciprocal links. On a non-manifold edge more than one
    // triangle can point to the same neighbor, but only one can walk back.
    private static int Neighbor(TriangleShape shape, int index, int edge)
    {
        var triangles = shape.Mesh.Indices;
        ref readonly var face = ref triangles[index];
        int next = face.Neighbor(edge);
        if (next < 0 || !IsAttached(shape, next)) return -1;

        ref readonly var other = ref triangles[next];
        int vertex = face.Vertex((edge + 1) % 3);
        int reverse = (other.Corner(vertex) + 1) % 3;
        return other.Neighbor(reverse) == index ? next : -1;
    }

    internal static EdgeKind GetEdgeKind(TriangleShape shape, int edge)
    {
        int next = Neighbor(shape, shape.Index, edge);
        if (next < 0) return EdgeKind.Boundary;

        var mesh = shape.Mesh;
        ref readonly var face = ref mesh.Indices[shape.Index];
        JVector adjacent = mesh.Indices[next].Normal;
        if ((face.Normal - adjacent).LengthSquared() <= Epsilon * Epsilon) return EdgeKind.Flat;

        int a = face.Vertex((edge + 1) % 3), b = face.Vertex((edge + 2) % 3);
        return JVector.Dot(face.Normal % adjacent, mesh.Vertices[b] - mesh.Vertices[a]) > 0
            ? EdgeKind.Convex : EdgeKind.Concave;
    }

    // The two exterior rays of a flat fan. Opposite rays form a straight
    // edge. A reflex corner has no single supporting boundary across the gap.
    internal readonly struct Boundary
    {
        public readonly JVector Start, End, Bisector;
        public readonly Real Tolerance;
        public bool Exists => Start.LengthSquared() > 0;
        public bool IsCorner => Tolerance > 0;

        public Boundary(in JVector start, in JVector end, in JVector normal)
        {
            JVector a = JVector.Normalize(start), b = JVector.Normalize(end);
            if (JVector.Dot(a % b, normal) < -Epsilon) return;
            Start = start;
            End = end;
            JVector sum = a + b;
            if (sum.LengthSquared() <= Epsilon * Epsilon) return;
            // cos(half the opening angle) selects an opposing support feature.
            Tolerance = sum.Length() * (Real)0.5;
            Bisector = ((Real)0.5 / Tolerance) * sum;
        }
    }

    // Only the triangles reachable through edges at this vertex form a fan.
    // Other parts of the mesh may share the same vertex index.
    internal readonly struct Fan(TriangleMesh mesh, int vertex, int first, int last,
        int count, bool closed, bool flat, Boundary boundary)
    {
        public readonly int Count = count;
        public readonly bool Closed = closed, Flat = flat;
        public readonly int Owner = first, Last = last;
        public readonly Boundary Boundary = boundary;
        public int RayCount => Closed ? Count : Count + 1;

        // Start at Owner. An open fan contributes one extra ray on its far edge.
        public JVector NextRay(ref int index, out JVector normal)
        {
            ref readonly var face = ref mesh.Indices[index < 0 ? Last : index];
            normal = face.Normal;
            int k = (face.Corner(vertex) + (index < 0 ? 2 : 1)) % 3;
            index = !Closed && index == Last ? -1 : face.Neighbor(k);
            return mesh.Vertices[face.Vertex(k)] - mesh.Vertices[vertex];
        }

        public bool Supports(in JVector axis)
        {
            if (Closed && Flat) return false;
            bool peak = false;
            int current = Owner;
            int rays = Boundary.IsCorner ? 2 : RayCount;
            for (int i = 0; i < rays; ++i)
            {
                JVector ray = Boundary.IsCorner
                    ? (i == 0 ? Boundary.Start : Boundary.End)
                    : NextRay(ref current, out _);
                Real height = JVector.Dot(ray, axis);
                // Allow about 0.26 degrees of angular error at exposed edges.
                // A closed fan must have at least one ray below the tip.
                const Real sinToleranceSq = (Real)2e-5;
                if (height > Epsilon && (Closed || height * height > sinToleranceSq * ray.LengthSquared())) return false;
                peak |= height < -Epsilon;
            }
            return !Closed || peak;
        }
    }

    internal static Fan GetFan(TriangleShape shape, int corner)
    {
        var mesh = shape.Mesh;
        int vertex = mesh.Indices[shape.Index].Vertex(corner);
        int owner = shape.Index, last = shape.Index, count = 1;
        JVector start = default, end = default;
        bool flat = true;

        // A closed fan needs just one walk. Pick its lowest index for ties.
        // For an open fan walk both ways and start at the first exposed edge.
        for (int direction = 1; direction <= 2; direction++)
        {
            int index = shape.Index;
            while (true)
            {
                ref readonly var face = ref mesh.Indices[index];
                int local = face.Corner(vertex);
                int edge = (local + direction) % 3;
                int next = Neighbor(shape, index, edge);
                if (next < 0)
                {
                    JVector ray = mesh.Vertices[face.Vertex(3 - local - edge)] - mesh.Vertices[vertex];
                    if (direction == 1) { end = ray; last = index; }
                    else { start = ray; owner = index; }
                    break;
                }

                flat &= (face.Normal - mesh.Indices[next].Normal).LengthSquared() <= Epsilon * Epsilon;
                if (next == shape.Index) return new Fan(mesh, vertex, owner, last, count, true, flat, default);
                owner = Math.Min(next, owner);
                index = next;
                count++;
            }
        }

        Boundary boundary = flat ? new Boundary(start, end, mesh.Indices[owner].Normal) : default;
        return new Fan(mesh, vertex, owner, last, count, false, flat, boundary);
    }
}
