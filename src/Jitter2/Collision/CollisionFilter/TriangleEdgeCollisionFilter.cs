/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;

namespace Jitter2.Collision;

/// <summary>
/// Reduces snagging on shared edges of <see cref="TriangleShape"/> meshes.
/// </summary>
/// <remarks>
/// Resolves each pair independently using the mesh topology. A corrected face
/// normal requires a supporting contact on the finite triangle. At convex ridges
/// both triangles may contribute the same physical contact.
/// The filter assumes attached neighbors participate. Rejecting individual
/// triangles in an application callback does not change the mesh boundary.
/// Contacts directed into the back face within <see cref="AngleThreshold"/>
/// of the reversed triangle normal are discarded.
/// </remarks>
public class TriangleEdgeCollisionFilter : INarrowPhaseFilter
{
    /// <summary>
    /// Gets or sets the distance threshold for edge collision detection, in world units.
    /// </summary>
    /// <remarks>
    /// Larger values are more aggressive at filtering edges but may incorrectly affect
    /// legitimate collisions near triangle boundaries.
    /// </remarks>
    /// <value>The default value is 0.01 world units.</value>
    public Real EdgeThreshold { get; set; } = (Real)0.01;

    private Real cosAngle = (Real)0.999;

    /// <summary>
    /// Gets or sets whether dynamic triangle bodies receive edge filtering. Static and kinematic
    /// triangle geometry is always filtered. Defaults to <see langword="false"/>.
    /// </summary>
    public bool FilterDynamicBodies { get; set; }

    /// <summary>
    /// Gets or sets the minimum length of a projected normal for a sharp ridge contact.
    /// </summary>
    /// <remarks>
    /// Project the normal onto the plane perpendicular to the shared edge.
    /// A short projection indicates that the normal points along the edge.
    /// Higher values reject more of these contacts.
    /// </remarks>
    /// <value>The default value is 0.5.</value>
    public Real ProjectionThreshold { get; set; } = (Real)0.5;

    /// <summary>
    /// Gets or sets the angle tolerance for identifying face contacts, distinguishing
    /// sharp ridges from shallow ones and rejecting hits directed into a back face.
    /// </summary>
    /// <value>The default value is approximately 2.5 degrees.</value>
    public JAngle AngleThreshold
    {
        get => JAngle.FromRadian(StableMath.Acos(cosAngle));
        set => cosAngle = StableMath.Cos(value.Radian);
    }

    private const Real Epsilon = CollisionManifold.DistanceEpsilon;

    // Each edge is opposite the vertex with the same index. Clamp to the
    // endpoints so a world-space rounding error cannot miss both segments.
    private int FindEdge(ReadOnlySpan<JVector> face, in JVector point, out int corner)
    {
        int edge = -1;
        corner = -1;
        Real best = EdgeThreshold * EdgeThreshold;
        for (int i = 0; i < 3; i++)
        {
            int a = (i + 1) % 3, b = (i + 2) % 3;
            JVector delta = face[b] - face[a];
            Real t = JVector.Dot(point - face[a], delta) / delta.LengthSquared();
            JVector closest = t <= 0 ? face[a] : t >= 1 ? face[b] : face[a] + t * delta;
            Real distance = (point - closest).LengthSquared();
            if (distance > best) continue;
            best = distance;
            edge = i;
            corner = (closest - face[a]).LengthSquared() <= Epsilon * Epsilon ? a :
                (closest - face[b]).LengthSquared() <= Epsilon * Epsilon ? b : -1;
        }

        return edge;
    }

    private bool OnRidge(in JVector a, in JVector b, in JVector edge, in JVector normal)
    {
        // Only a convex fold can support a normal between the two faces.
        if (JVector.Dot(a % b, edge) <= 0) return false;
        Real along = JVector.Dot(normal, edge);
        if (JVector.Dot(a, b) <= cosAngle &&
            along * along > (1 - ProjectionThreshold * ProjectionThreshold) * edge.LengthSquared()) return false;
        return JVector.Dot(normal, a % edge) <= 0 && JVector.Dot(normal, edge % b) <= 0;
    }

    // The body may contain only part of this mesh.
    private static bool HasNeighbor(TriangleShape shape, int neighbor)
    {
        if (neighbor < 0) return false;
        var shapes = shape.RigidBody.Shapes;
        // CreateAllShapes normally puts mesh indices in body order.
        if (neighbor < shapes.Count && shapes[neighbor] is TriangleShape candidate &&
            candidate.Mesh == shape.Mesh && candidate.Index == neighbor) return true;

        foreach (var other in shapes)
        {
            if (other is TriangleShape t && t.Mesh == shape.Mesh && t.Index == neighbor) return true;
        }

        return false;
    }

    private static int Corner(in TriangleMesh.Triangle t, int vertex) =>
        t.IndexA == vertex ? 0 : t.IndexB == vertex ? 1 : 2;

    private readonly struct Fan(TriangleMesh mesh, int vertex, int first, int count) : ISupportMappable
    {
        public int First => first;

        public void GetCenter(out JVector p)
        {
            ref readonly var t = ref mesh.Indices[first];
            p = (mesh.Vertices[t.IndexA] + mesh.Vertices[t.IndexB] + mesh.Vertices[t.IndexC]) * (Real)(1.0 / 3);
        }

        public void SupportMap(in JVector direction, out JVector result)
        {
            int index = first;
            result = mesh.Vertices[vertex];
            Real best = JVector.Dot(direction, result);
            for (int i = 0; i < count; i++)
            {
                ref readonly var t = ref mesh.Indices[index];
                int corner = Corner(t, vertex);
                // Each triangle after the first contributes one new vertex.
                for (int k = i == 0 ? 1 : 2; k <= 2; k++)
                {
                    var p = mesh.Vertices[t.Vertex((corner + k) % 3)];
                    Real dot = JVector.Dot(direction, p);
                    if (dot <= best) continue;
                    result = p;
                    best = dot;
                }
                index = t.Neighbor((corner + 1) % 3);
            }
        }
    }

    // A vertex belongs to the triangles connected around it, called its fan.
    // Walk in both directions. A closed fan can support the original hit at a
    // peak. At an open, flat corner we can query the surface without its seams.
    private static Fan? FindFan(TriangleShape shape, int corner, in JVector axis, out bool supported)
    {
        var mesh = shape.Mesh;
        ref readonly var face = ref mesh.Indices[shape.Index];
        int vertex = face.Vertex(corner);
        JVector origin = mesh.Vertices[vertex];
        JVector start = default, end = default;
        int first = shape.Index, count = 1;
        bool peak = false, convex = true;
        supported = true;

        for (int dir = 1; dir <= 2; dir++)
        {
            int index = shape.Index;
            JVector previous = default;
            while (true)
            {
                ref readonly var t = ref mesh.Indices[index];
                int local = Corner(t, vertex);
                int edge = (local + dir) % 3;
                JVector ray = mesh.Vertices[t.Vertex((local + 3 - dir) % 3)] - origin;
                Real height = JVector.Dot(ray, axis);
                supported &= height <= Epsilon;
                peak |= height < -Epsilon;

                // Check the turn at each outer vertex as well as the tip.
                // A convex hull across a concave notch would fill empty space.
                JVector side = ray - (mesh.Vertices[t.Vertex(edge)] - origin);
                JVector turn = dir == 1 ? previous % side : side % previous;
                convex &= MathR.Abs(JVector.Dot(ray, face.Normal)) <= Epsilon &&
                          JVector.Dot(turn, face.Normal) >= -Epsilon * JVector.MaxAbs(side);
                previous = side;

                int next = t.Neighbor(edge);
                if (next == shape.Index)
                {
                    supported &= peak;
                    return null;
                }
                if (!HasNeighbor(shape, next))
                {
                    if (dir == 1) end = ray;
                    else
                    {
                        first = index;
                        start = ray;
                    }
                    break;
                }

                // Stop at a non-manifold edge with no reciprocal link.
                ref readonly var neighbor = ref mesh.Indices[next];
                if (neighbor.Neighbor((Corner(neighbor, vertex) + 3 - dir) % 3) != index) return null;
                index = next;
                count++;
            }
        }

        return convex && JVector.Dot(start % end, face.Normal) >= -Epsilon * JVector.MaxAbs(start)
            ? new Fan(mesh, vertex, first, count) : null;
    }

    // A changed normal needs a matching pair of anchors, even when the world
    // registers a single contact. Keep the deepest point on the finite face.
    private static bool TryFace(ReadOnlySpan<JVector> face, in JVector axis, RigidBodyShape other,
        in JQuaternion rotation, in JVector offset, out JVector p, out JVector q)
    {
        Span<JVector> support = stackalloc JVector[ISupportFeature.MaxVertices];
        int count = CollisionManifold.GetFeature(other, rotation, offset, -axis, support);
        CollisionManifold manifold = default;
        manifold.BuildFace(face, support[..count], axis, axis, false);
        p = q = default;
        if (manifold.Count == 0) return false;
        int deepest = 0;
        for (int i = 1; i < manifold.Count; i++)
            if (JVector.Dot(manifold.ManifoldB[i] - manifold.ManifoldB[deepest], axis) < 0) deepest = i;
        p = manifold.ManifoldA[deepest];
        q = manifold.ManifoldB[deepest];
        return true;
    }

    /// <inheritdoc />
    public bool Filter(RigidBodyShape shapeA, RigidBodyShape shapeB,
        ref JVector pointA, ref JVector pointB, ref JVector normal, ref Real penetration)
    {
        if ((shapeA is TriangleShape) == (shapeB is TriangleShape)) return true;

        bool reverse = shapeB is TriangleShape;
        var shape = (TriangleShape)(reverse ? shapeB : shapeA);
        var other = reverse ? shapeA : shapeB;
        if (shape.RigidBody.MotionType == MotionType.Dynamic && !FilterDynamicBodies) return true;

        ref readonly var triangle = ref shape.Mesh.Indices[shape.Index];
        ref var body = ref shape.RigidBody.Data;
        JVector axis = JVector.ConjugatedTransform(reverse ? -normal : normal, body.Orientation);
        Real alignment = JVector.Dot(axis, triangle.Normal);
        if (alignment < -cosAngle) return false;

        // A sweep can have zero depth, and a discrete hit can round just below zero.
        bool sweep = shape.RigidBody.World.IsDiscoveringCcdContacts || penetration < -Epsilon;

        // A shallow MPR estimate can select an oblique axis at an exposed edge.
        if (!sweep && alignment < 1 - Epsilon && penetration <= NarrowPhase.EpaPenetrationThreshold)
        {
            ref var a = ref shapeA.RigidBody.Data;
            ref var b = ref shapeB.RigidBody.Data;
            if (!NarrowPhase.MprEpa(shapeA, shapeB, a.Orientation, b.Orientation, a.Position, b.Position,
                    out pointA, out pointB, out normal, out penetration, epaThreshold: 0)) return false;
            axis = JVector.ConjugatedTransform(reverse ? -normal : normal, body.Orientation);
            alignment = JVector.Dot(axis, triangle.Normal);
            if (alignment < -cosAngle) return false;
        }

        var vertices = shape.Mesh.Vertices;
        ReadOnlySpan<JVector> face = [vertices[triangle.IndexA], vertices[triangle.IndexB], vertices[triangle.IndexC]];
        JVector hit = JVector.ConjugatedTransform((reverse ? pointB : pointA) - body.Position, body.Orientation);
        int edge = FindEdge(face, hit, out int corner);
        if (edge < 0) return true;
        if (!HasNeighbor(shape, triangle.Neighbor(edge)))
        {
            // At a vertex the other incident edge may still have a neighbor.
            if (corner < 0) return true;
            edge = 3 - corner - edge;
            if (!HasNeighbor(shape, triangle.Neighbor(edge))) return true;
        }

        JVector adjacent = shape.Mesh.Indices[triangle.Neighbor(edge)].Normal;
        int from = (edge + 1) % 3, to = (edge + 2) % 3;
        JVector start = face[from], delta = face[to] - start;
        if (corner < 0 && OnRidge(triangle.Normal, adjacent, delta, axis)) return true;

        if (sweep)
        {
            axis = JVector.Dot(axis, adjacent) > alignment ? adjacent : triangle.Normal;
            normal = JVector.Transform(reverse ? -axis : axis, body.Orientation);
            return true;
        }

        ref var otherBody = ref other.RigidBody.Data;
        var rotation = JQuaternion.ConjugateMultiply(body.Orientation, otherBody.Orientation);
        var offset = JVector.ConjugatedTransform(otherBody.Position - body.Position, body.Orientation);
        if (alignment >= cosAngle && TryFace(face, triangle.Normal, other, rotation, offset, out var p, out var q))
        {
            axis = triangle.Normal;
        }
        else if (corner >= 0 || (triangle.Normal - adjacent).LengthSquared() <= Epsilon * Epsilon)
        {
            // At a split tip each triangle can point into the other. Test the
            // convex patch around the nearer endpoint, then keep the hit on
            // the triangle that actually contains the new contact point.
            int tip = (hit - start).LengthSquared() < (hit - face[to]).LengthSquared() ? from : to;
            var fan = FindFan(shape, tip, axis, out bool supported);
            if (!fan.HasValue || !NarrowPhase.MprEpa(fan.Value, other, rotation, offset,
                    out p, out q, out axis, out _, epaThreshold: 0))
                return corner >= 0 && supported;

            // Break a tie at the common tip by winding, independent of pair order.
            if ((p - face[tip]).LengthSquared() <= Epsilon * Epsilon)
            {
                if (shape.Index != fan.Value.First) return false;
            }
            else if (!CollisionManifold.OnFace(face, triangle.Normal, p)) return false;
        }
        else
        {
            // A shallow crest or a narrow valley can miss both face projections.
            // Use the bisector only if the opposing point bears on the finite edge.
            if (JVector.Dot(triangle.Normal, adjacent) <= 0) return false;
            axis = JVector.Normalize(triangle.Normal + adjacent);
            other.SupportMap(JVector.ConjugatedTransform(-axis, rotation), out JVector support);
            q = offset + JVector.Transform(support, rotation);
            Real t = JVector.Dot(q - start, delta) / delta.LengthSquared();
            if (t <= 0 || t >= 1) return false;
            p = start + t * delta;
            if (((p - q) % axis).LengthSquared() > Epsilon * Epsilon || JVector.Dot(p - q, axis) < 0) return false;
        }

        penetration = JVector.Dot(p - q, axis);
        normal = JVector.Transform(reverse ? -axis : axis, body.Orientation);
        pointA = body.Position + JVector.Transform(reverse ? q : p, body.Orientation);
        pointB = body.Position + JVector.Transform(reverse ? p : q, body.Orientation);
        return true;
    }
}
