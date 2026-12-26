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
/// both triangles may contribute the same physical contact. At a vertex the
/// filter tests the incident rays without combining triangles into a convex shape.
/// The <see cref="TriangleMesh"/> defines the surface boundary. Removing a
/// shape from a body or rejecting a pair does not change the mesh topology.
/// Contacts directed into the back face within <see cref="AngleThreshold"/>
/// of the reversed triangle normal are discarded.
/// </remarks>
public partial class TriangleEdgeCollisionFilter : INarrowPhaseFilter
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
        Real along = JVector.Dot(normal, edge);
        if (JVector.Dot(a, b) <= cosAngle &&
            along * along > (1 - ProjectionThreshold * ProjectionThreshold) * edge.LengthSquared()) return false;
        return JVector.Dot(normal, a % edge) <= 0 && JVector.Dot(normal, edge % b) <= 0;
    }

    // The same distance tolerance used by the discrete narrow phase.
    private const Real SupportTolerance = (Real)1e-5;

    private readonly struct Hit(JVector meshPoint, JVector otherPoint, JVector normal)
    {
        public readonly JVector MeshPoint = meshPoint;
        public readonly JVector OtherPoint = otherPoint;
        public readonly JVector Normal = normal;
        public Real Depth => JVector.Dot(MeshPoint - OtherPoint, Normal);
        public bool Valid => Normal.LengthSquared() > 0;

        public bool Apply(in RigidBodyData body, bool reverse, out JVector pointA, out JVector pointB,
            out JVector normal, out Real penetration)
        {
            penetration = Depth;
            normal = JVector.Transform(reverse ? -Normal : Normal, body.Orientation);
            pointA = body.Position + JVector.Transform(reverse ? OtherPoint : MeshPoint, body.Orientation);
            pointB = body.Position + JVector.Transform(reverse ? MeshPoint : OtherPoint, body.Orientation);
            return true;
        }
    }

    // Query the opposing body in mesh space.
    private readonly struct IncidentShape(RigidBodyShape shape, JQuaternion rotation, JVector offset, Real cosAngle)
    {
        private JVector Support(in JVector normal)
        {
            shape.SupportMap(JVector.ConjugatedTransform(-normal, rotation), out JVector support);
            return offset + JVector.Transform(support, rotation);
        }

        private Real Depth(in JVector origin, in JVector normal) => JVector.Dot(origin - Support(normal), normal);

        // A radial contact (e.g. a sphere on a peak) can be reconstructed by any
        // triangle at the vertex. Only break ties when that construction agrees.
        public bool TryRadial(in JVector tip, in JVector axis, Real depth, out Hit hit)
        {
            hit = default;
            shape.GetCenter(out JVector center);
            JVector v = offset + JVector.Transform(center, rotation) - tip;
            if (JVector.Dot(v, axis) <= Epsilon) return false;
            JVector n = JVector.Normalize(v);
            if (JVector.Dot(n, axis) < cosAngle) return false;
            hit = new Hit(tip, Support(n), n);
            return ((hit.OtherPoint - tip) % n).LengthSquared() <= Epsilon * Epsilon &&
                   hit.Depth >= -Epsilon && hit.Depth <= depth + SupportTolerance;
        }

        // Do not turn a shallow hit on top of a ledge into a deep hit on its wall.
        public bool Occluded(in JVector normal, in JVector adjacent, in JVector origin, in JVector point)
        {
            Real depth = JVector.Dot(origin - point, normal) - Epsilon;
            if (depth <= JVector.Dot(origin - point, adjacent)) return false;
            JVector edge = normal % adjacent;
            return edge.LengthSquared() > Epsilon * Epsilon &&
                   EdgeDepth(origin, edge, normal, adjacent, out _, depth) < depth;
        }

        public bool Occluded(in Fan fan, in JVector up, in JVector origin, in JVector point)
        {
            int current = fan.Owner;
            for (int i = 0; i < fan.RayCount; i++)
                if (JVector.Dot(fan.NextRay(ref current, out var n), up) < -Epsilon &&
                    Occluded(up, n, origin, point)) return true;
            return false;
        }

        // The normal of an edge contact lies in its perpendicular cross section.
        // Bisect the arc until the opposing support points straddle the contact
        // on the same support plane. Interpolate both anchors on finite features.
        public bool TryEdge(in JVector start, in JVector edge, JVector a, JVector b, out Hit hit)
        {
            EdgeDepth(start, edge, a, b, out hit);
            return hit.Valid;
        }

        // For an occlusion test any smaller depth is sufficient. A contact
        // also needs two matching anchors on the finite edge.
        private Real EdgeDepth(in JVector start, in JVector edge, JVector a, JVector b, out Hit hit,
            Real limit = -Epsilon)
        {
            hit = default;
            Real lengthSq = edge.LengthSquared();
            JVector left = Support(a) - start;
            // Sample just beyond the outer limit so a contact exactly at b
            // can still bracket the far end of a support line.
            JVector right = Support(b - Epsilon * a) - start;
            Real best = MathR.Min(-JVector.Dot(left, a), -JVector.Dot(right, b));
            for (int i = 0; i < 20 && best >= limit; i++)
            {
                JVector axis = JVector.Normalize(a + b);
                JVector q = Support(axis) - start;
                Real depth = -JVector.Dot(q, axis);
                if (depth < limit) return depth;
                best = MathR.Min(best, depth);
                JVector tangent = edge % axis;
                Real side = JVector.Dot(q, tangent);
                // An almost centered witness can be a maximum. When the
                // distance to the edge agrees with the projected depth within
                // tolerance, use the shallower endpoint to choose the half.
                bool stationary = depth > best + SupportTolerance &&
                                  side * side <= 2 * depth * SupportTolerance * lengthSq;
                bool advanceLeft = stationary ? JVector.Dot(left, a) <= JVector.Dot(right, b) : side > 0;
                if (advanceLeft) { a = axis; left = q; }
                else { b = axis; right = q; }
                if (stationary) continue;

                if (side != 0)
                {
                    JVector other = side > 0 ? right : left;
                    Real opposite = JVector.Dot(other, tangent);
                    // Both witnesses on the same side exclude a contact on
                    // the remaining half of the arc.
                    if (side * opposite > 0) break;
                    if (JVector.Dot(other - q, axis) > SupportTolerance) continue;
                    q += side / (side - opposite) * (other - q);
                }

                Real t = JVector.Dot(q, edge) / lengthSq;
                if (t >= 0 && t <= 1 && depth >= -Epsilon && depth <= best + SupportTolerance)
                    hit = new Hit(start + t * edge, start + q, axis);
                break;
            }

            return best;
        }

        // Ask for the opposing feature facing the opening. The half angle of
        // the normal cone only selects candidates. Validate their actual support.
        public bool TryBoundary(in Boundary vertex, in JVector tip, in JVector up, out Hit hit)
        {
            Real limit = Depth(tip, up);
            if (!vertex.IsCorner)
            {
                JVector span = vertex.Start - vertex.End;
                return TryEdge(tip + vertex.End, span, up, JVector.Normalize(span % up), out hit) &&
                       (hit.Depth < limit || hit.Depth <= limit + SupportTolerance &&
                           JVector.Dot(hit.Normal, up) > cosAngle);
            }

            hit = default;
            Span<JVector> points = stackalloc JVector[ISupportFeature.MaxVertices];
            JVector direction = JVector.ConjugatedTransform(vertex.Bisector, rotation);
            int count = shape.SupportFeature(direction, vertex.Tolerance, points);
            for (int i = 0; i < count; i++) points[i] = offset + JVector.Transform(points[i], rotation);

            // A vertex against a support face can separate sooner than either edge.
            JVector area = count >= 3 ? (points[1] - points[0]) % (points[2] - points[0]) : default;
            if (area.LengthSquared() > Epsilon * Epsilon)
            {
                JVector n = JVector.Normalize(JVector.Dot(area, vertex.Bisector) > 0 ? -area : area);
                Real d = JVector.Dot(tip - points[0], n);
                JVector q = tip - d * n;
                if (d >= 0 && d + Epsilon < limit && JVector.Dot(vertex.Start, n) <= Epsilon &&
                    JVector.Dot(vertex.End, n) <= Epsilon && CollisionManifold.OnFace(points[..count], area, q) &&
                    JVector.Dot(points[0] - Support(n), n) <= Epsilon)
                    hit = new Hit(tip, q, n);
            }

            // An almost parallel edge can have the same depth as the
            // supporting plane even when the bottom misses the finite face.
            Real depth = hit.Valid ? hit.Depth : limit + SupportTolerance;
            for (int j = 0; j < 2; j++)
            {
                JVector edge = j == 0 ? vertex.Start : -vertex.End;
                JVector start = j == 0 ? tip : tip + vertex.End;
                if (TryEdge(start, edge, up, JVector.Normalize(edge % up), out var candidate) &&
                    candidate.Depth + Epsilon < depth)
                {
                    hit = candidate;
                    depth = hit.Depth;
                }
            }

            return hit.Valid;
        }

        public bool TryFace(ReadOnlySpan<JVector> face, in JVector normal, in JVector incident, out Hit hit)
        {
            Span<JVector> support = stackalloc JVector[ISupportFeature.MaxVertices];
            int count = CollisionManifold.GetFeature(shape, rotation, offset, -incident, support);
            CollisionManifold manifold = default;
            manifold.BuildFace(face, support[..count], normal, normal, false);
            hit = default;
            if (manifold.Count == 0) return false;
            int deepest = 0;
            for (int i = 1; i < manifold.Count; i++)
                if (JVector.Dot(manifold.ManifoldB[i] - manifold.ManifoldB[deepest], normal) < 0) deepest = i;
            hit = new Hit(manifold.ManifoldA[deepest], manifold.ManifoldB[deepest], normal);
            return true;
        }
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

        var mesh = shape.Mesh;
        int index = shape.Index;
        ref readonly var triangle = ref mesh.Indices[index];
        ref var body = ref shape.RigidBody.Data;

        // A sweep can have zero depth, and a discrete hit can round just below zero.
        bool sweep = shape.RigidBody.World.IsDiscoveringCcdContacts || penetration < -Epsilon;

        ref var otherBody = ref other.RigidBody.Data;
        var rotation = JQuaternion.ConjugateMultiply(body.Orientation, otherBody.Orientation);
        var offset = JVector.ConjugatedTransform(otherBody.Position - body.Position, body.Orientation);
        var local = new IncidentShape(other, rotation, offset, cosAngle);

        var vertices = mesh.Vertices;
        ReadOnlySpan<JVector> face = [vertices[triangle.IndexA], vertices[triangle.IndexB], vertices[triangle.IndexC]];
        JVector hit, axis;
        Real alignment;
        int edge, corner;
        bool refine = !sweep && penetration <= NarrowPhase.EpaPenetrationThreshold;
        while (true)
        {
            axis = JVector.ConjugatedTransform(reverse ? -normal : normal, body.Orientation);
            alignment = JVector.Dot(axis, triangle.Normal);
            if (alignment < -cosAngle) return false;

            hit = JVector.ConjugatedTransform((reverse ? pointB : pointA) - body.Position, body.Orientation);
            edge = FindEdge(face, hit, out corner);
            if (!sweep && corner >= 0 && local.TryRadial(face[corner], axis, penetration, out var radial))
            {
                var vertex = GetFan(mesh, index, corner);
                if (vertex.Supports(radial.Normal))
                    return index == vertex.Owner &&
                           radial.Apply(body, reverse, out pointA, out pointB, out normal, out penetration);
                if (vertex.Closed && vertex.Flat) break;
            }

            if (!refine || alignment >= 1 - Epsilon) break;

            // Refine a shallow oblique hit once, on the original pair only.
            refine = false;
            ref var a = ref shapeA.RigidBody.Data;
            ref var b = ref shapeB.RigidBody.Data;
            if (!NarrowPhase.MprEpa(shapeA, shapeB, a.Orientation, b.Orientation, a.Position, b.Position,
                    out pointA, out pointB, out normal, out penetration, epaThreshold: 0)) return false;
        }

        if (edge < 0) return true;
        var kind = GetEdgeKind(mesh, index, edge);

        // At a vertex the other incident edge may still have a neighbor.
        if (kind == EdgeKind.Boundary && corner >= 0)
        {
            edge = 3 - corner - edge;
            kind = GetEdgeKind(mesh, index, edge);
        }
        if (kind == EdgeKind.Boundary) return true;

        JVector adjacent = mesh.Indices[triangle.Neighbor(edge)].Normal;
        int from = (edge + 1) % 3, to = (edge + 2) % 3;
        JVector start = face[from], delta = face[to] - start;
        if (corner < 0 && kind == EdgeKind.Convex && OnRidge(triangle.Normal, adjacent, delta, axis)) return true;

        if (sweep)
        {
            axis = JVector.Dot(axis, adjacent) > alignment ? adjacent : triangle.Normal;
            normal = JVector.Transform(reverse ? -axis : axis, body.Orientation);
            return true;
        }

        JVector up = triangle.Normal;
        bool flat = kind == EdgeKind.Flat;
        bool ridge = kind == EdgeKind.Convex;

        // A very oblique hit can still have a valid support point on this face.
        // In a valley the lowest point may project past both triangles. Clip the
        // original incident feature against this face in that case.
        bool onFace = local.TryFace(face, up, up, out var contact);
        if (onFace && ridge && local.Occluded(up, adjacent, start, contact.OtherPoint)) onFace = false;
        if (!onFace && kind == EdgeKind.Concave) onFace = local.TryFace(face, up, axis, out contact);

        int tip = (hit - start).LengthSquared() < (hit - face[to]).LengthSquared() ? from : to;
        JVector origin = face[tip];
        bool atVertex = corner >= 0 &&
                        (!onFace || !flat || (alignment < cosAngle && penetration + Epsilon < contact.Depth));
        bool testBoundary = flat && (!onFace || alignment < cosAngle);

        // A flat seam can terminate at an exposed edge or a ridge. Consult
        // only the connected triangles around its nearer endpoint.
        var fan = atVertex || testBoundary ? GetFan(mesh, index, tip) : default;
        bool supported = atVertex && fan.Supports(axis);
        if (onFace && fan.Count > 0 && !fan.Flat && local.Occluded(fan, up, origin, contact.OtherPoint))
            onFace = false;

        bool exposed = testBoundary && fan.Boundary.Exists;
        if (exposed && !onFace)
        {
            if (alignment >= 1 - Epsilon) return true;
            // Only the two outer triangles can own a boundary edge.
            if (!supported && index != fan.Owner && index != fan.Last) return false;
        }

        if (exposed && local.TryBoundary(fan.Boundary, origin, up, out var boundary) &&
            (!supported || boundary.Depth <= penetration + SupportTolerance))
        {
            bool atTip = (boundary.MeshPoint - origin).LengthSquared() <= Epsilon * Epsilon;
            bool ownsContact = atTip ? index == fan.Owner : CollisionManifold.OnFace(face, up, boundary.MeshPoint);
            if (!ownsContact) return false;
            contact = boundary;
        }
        else if (supported) return true;
        else if (!onFace)
        {
            // The nearest edge may be a flat diagonal ending on a real ridge.
            int fold = edge;
            if (!ridge)
            {
                if (!flat || fan.Flat) return false;
                fold = 3 - tip - edge;
                if (GetEdgeKind(mesh, index, fold) != EdgeKind.Convex) return false;
            }

            JVector a = face[(fold + 1) % 3], b = face[(fold + 2) % 3];
            JVector neighbor = mesh.Indices[triangle.Neighbor(fold)].Normal;
            if (!local.TryEdge(a, b - a, up, neighbor, out contact)) return false;
        }

        return contact.Apply(body, reverse, out pointA, out pointB, out normal, out penetration);
    }
}
