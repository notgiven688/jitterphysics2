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
/// Through <see cref="INarrowPhaseCollector"/>, this filter collects discrete hits for each shape against a triangle body.
/// Supporting faces take priority over contacts on their edges and vertices.
/// Direct calls to <see cref="Filter"/> and CCD sweeps evaluate one pair at a time.
/// The <see cref="TriangleMesh"/> defines the surface boundary. Removing a
/// shape from a body or rejecting a pair does not change the mesh topology.
/// </remarks>
public partial class TriangleEdgeCollisionFilter : INarrowPhaseCollector
{
    /// <summary>
    /// Gets or sets how close a point must be to an edge for local correction, in world units.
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
    /// Gets or sets the angular tolerance for sharp ridges, radial corrections at
    /// vertices and back-face rejection. The collector tests face support within one degree.
    /// </summary>
    /// <value>The default value is approximately 2.5 degrees.</value>
    public JAngle AngleThreshold
    {
        get => JAngle.FromRadian(StableMath.Acos(cosAngle));
        set => cosAngle = StableMath.Cos(value.Radian);
    }

    private const Real Epsilon = CollisionManifold.DistanceEpsilon;

    private static void CopyFace(TriangleMesh mesh, int index, Span<JVector> face)
    {
        ref readonly var triangle = ref mesh.Indices[index];
        var vertices = mesh.Vertices;
        face[0] = vertices[triangle.IndexA];
        face[1] = vertices[triangle.IndexB];
        face[2] = vertices[triangle.IndexC];
    }

    // Each edge is opposite the vertex with the same index. Clamp to the
    // endpoints so a world-space rounding error cannot miss both segments.
    private static int FindEdge(ReadOnlySpan<JVector> face, in JVector point, Real maxDistance,
        Real cornerTolerance, out int corner)
    {
        int edge = -1;
        corner = -1;
        Real best = maxDistance * maxDistance;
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
            corner = (closest - face[a]).LengthSquared() <= cornerTolerance * cornerTolerance ? a :
                (closest - face[b]).LengthSquared() <= cornerTolerance * cornerTolerance ? b : -1;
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

    private readonly record struct LocalContact(JVector MeshPoint, JVector OtherPoint, JVector Normal)
    {
        public Real Depth => JVector.Dot(MeshPoint - OtherPoint, Normal);
        public bool Valid => Normal.LengthSquared() > 0;
    }

    // Query the opposing body in mesh space.
    private readonly struct IncidentShape(RigidBodyShape shape, JQuaternion rotation, JVector offset, Real cosAngle)
    {
        public JVector Support(in JVector normal)
        {
            shape.SupportMap(JVector.ConjugatedTransform(-normal, rotation), out JVector support);
            return offset + JVector.Transform(support, rotation);
        }

        public JVector Center
        {
            get
            {
                shape.GetCenter(out var center);
                return offset + JVector.Transform(center, rotation);
            }
        }

        public bool HasFace(in JVector axis)
        {
            Span<JVector> points = stackalloc JVector[ISupportFeature.MaxVertices];
            return shape.SupportFeature(JVector.ConjugatedTransform(-axis, rotation), Epsilon, points) >= 3;
        }

        // For a sphere on a tip the center gives the exact normal. Check the
        // support point so this is also safe for other shapes.
        public bool TryRadial(in JVector tip, in JVector axis, Real depth, out LocalContact hit)
        {
            hit = default;
            JVector v = Center - tip;
            if (JVector.Dot(v, axis) <= Epsilon) return false;
            JVector n = JVector.Normalize(v);
            if (JVector.Dot(n, axis) < cosAngle) return false;
            hit = new LocalContact(tip, Support(n), n);
            return ((hit.OtherPoint - tip) % n).LengthSquared() <= Epsilon * Epsilon &&
                   hit.Depth >= -Epsilon && hit.Depth <= depth + SupportTolerance;
        }

        // Bisect the arc between the two outward normals. A change of sign
        // brackets the point on the shape directly opposite the finite edge.
        private bool TryEdge(in JVector start, in JVector edge, JVector a, JVector b,
            out LocalContact hit)
        {
            hit = default;
            JVector left = Support(a) - start;
            JVector right = Support(b - Epsilon * a) - start;
            for (int i = 0; i < 20; i++)
            {
                JVector axis = JVector.Normalize(a + b);
                JVector q = Support(axis) - start;
                Real d = -JVector.Dot(q, axis);
                if (d < -Epsilon) return false;
                JVector tangent = edge % axis;
                Real side = JVector.Dot(q, tangent);
                if (side > 0) { a = axis; left = q; }
                else { b = axis; right = q; }

                JVector other = side > 0 ? right : left;
                Real opposite = JVector.Dot(other, tangent);
                if (side * opposite > 0) return false;
                if (side != 0)
                {
                    if (JVector.Dot(other - q, axis) > SupportTolerance) continue;
                    q += side / (side - opposite) * (other - q);
                }

                Real t = JVector.Dot(q, edge) / edge.LengthSquared();
                if (t < 0 || t > 1) return false;
                hit = new LocalContact(start + t * edge, start + q, axis);
                return true;
            }
            return false;
        }

        // Internal flat and concave edges cannot supply a separating normal.
        public bool CheckEdges(TriangleMesh mesh, int index, ref LocalContact contact, int sharedEdge = -1,
            RigidBody? chunkBody = null)
        {
            ref readonly var triangle = ref mesh.Indices[index];
            var vertices = mesh.Vertices;
            bool found = false;
            for (int i = 0; i < 3; i++)
            {
                if (i == sharedEdge) continue;
                var kind = GetEdgeKind(mesh, index, i);
                if (kind is not (EdgeKind.Boundary or EdgeKind.Convex)) continue;
                var start = vertices[triangle.Vertex((i + 1) % 3)];
                var end = vertices[triangle.Vertex((i + 2) % 3)];
                var edge = end - start;
                var adjacent = kind == EdgeKind.Boundary
                    ? JVector.Normalize(edge % triangle.Normal)
                    : mesh.Indices[triangle.Neighbor(i)].Normal;
                if (!TryEdge(start, edge, triangle.Normal, adjacent, out var hit)) continue;
                if (contact.Valid && hit.Depth >= contact.Depth) continue;
                if (kind == EdgeKind.Boundary && chunkBody != null &&
                    ContinuesAcrossChunks(chunkBody, mesh, start, end, triangle.Normal)) continue;
                contact = hit;
                found = true;
            }
            return found;
        }

        public void BuildFace(ReadOnlySpan<JVector> face, in JVector normal, bool reverse, ref CollisionManifold manifold)
        {
            Span<JVector> support = stackalloc JVector[ISupportFeature.MaxVertices];
            int count = CollisionManifold.GetFeature(shape, rotation, offset, -normal, support);
            manifold.BuildFace(face, support[..count], normal, normal, reverse);
        }

        public LocalContact FaceContact(ReadOnlySpan<JVector> face, in JVector normal)
        {
            CollisionManifold manifold = default;
            BuildFace(face, normal, false, ref manifold);
            if (manifold.Count == 0) return default;
            int deepest = 0;
            for (int i = 1; i < manifold.Count; i++)
                if (JVector.Dot(manifold.ManifoldB[i] - manifold.ManifoldB[deepest], normal) < 0) deepest = i;
            return new LocalContact(manifold.ManifoldA[deepest], manifold.ManifoldB[deepest], normal);
        }
    }

    private bool IsBackFace(Real alignment) => alignment < -cosAngle;

    private IncidentShape GetIncidentShape(in TriangleHit hit)
    {
        ref var body = ref hit.Triangle.RigidBody.Data;
        ref var otherBody = ref hit.Other.RigidBody.Data;
        var rotation = JQuaternion.ConjugateMultiply(body.Orientation, otherBody.Orientation);
        var offset = JVector.ConjugatedTransform(otherBody.Position - body.Position, body.Orientation);
        return new IncidentShape(hit.Other, rotation, offset, cosAngle);
    }

    /// <summary>
    /// Evaluates a single pair without registering or buffering a contact.
    /// A derived filter can still modify or reject the result of <c>base.Filter</c>.
    /// </summary>
    /// <inheritdoc cref="INarrowPhaseFilter.Filter"/>
    public bool Filter(RigidBodyShape shapeA, RigidBodyShape shapeB,
        ref JVector pointA, ref JVector pointB, ref JVector normal, ref Real penetration) =>
        FilterCore(shapeA, shapeB, ref pointA, ref pointB, ref normal, ref penetration, collect: false);

    bool INarrowPhaseFilter.Filter(RigidBodyShape shapeA, RigidBodyShape shapeB,
        ref JVector pointA, ref JVector pointB, ref JVector normal, ref Real penetration) =>
        FilterCore(shapeA, shapeB, ref pointA, ref pointB, ref normal, ref penetration, collect: true);

    private bool FilterCore(RigidBodyShape shapeA, RigidBodyShape shapeB,
        ref JVector pointA, ref JVector pointB, ref JVector normal, ref Real penetration, bool collect)
    {
        if ((shapeA is TriangleShape) == (shapeB is TriangleShape)) return true;
        var shape = (shapeA as TriangleShape) ?? (TriangleShape)shapeB;
        if (shape.RigidBody.MotionType == MotionType.Dynamic && !FilterDynamicBodies) return true;

        bool reverse = shape == shapeB;
        var hit = new TriangleHit(shape, reverse ? shapeA : shapeB, reverse, pointA, pointB, normal, penetration);
        if (collect && collections.TryGetValue(shape.RigidBody.World, out var collection) && collection.Filter != null)
        {
            const Real faceCosine = (Real)0.999848; // One degree
            Real alignment = JVector.Dot(hit.LocalNormal(shape.RigidBody.Orientation), hit.FaceNormal);
            if (IsBackFace(alignment)) return false;
            if (alignment > faceCosine) hit.RegisterFace(GetIncidentShape(hit));
            collection.Add(hit);
            return false; // The collector handles registration, either now or during Flush.
        }

        Span<JVector> face = stackalloc JVector[3];
        hit.GetFace(face);
        var decision = FilterContact(ref hit, GetIncidentShape(hit), face);
        (pointA, pointB, normal, penetration) = (hit.PointA, hit.PointB, hit.Normal, hit.Depth);
        return decision == Decision.Keep;
    }

    // Only the collector can reconsider a deferred hit if no neighbor provides support.
    private enum Decision { Keep, Reject, Defer }

    private Decision FilterContact(ref TriangleHit hit, in IncidentShape local, ReadOnlySpan<JVector> face)
    {
        var mesh = hit.Triangle.Mesh;
        int index = hit.Triangle.Index;
        ref readonly var triangle = ref mesh.Indices[index];
        ref var body = ref hit.Triangle.RigidBody.Data;

        // A sweep returns the anchors at the initial poses and the normal at impact.
        Real time = hit.Triangle.RigidBody.World.CcdImpactTime.GetValueOrDefault();
        bool sweep = time > 0 || hit.Depth < -Epsilon;
        JQuaternion frame = body.Orientation;
        if (time > 0 && body.AngularVelocity != JVector.Zero)
            frame = MathHelper.RotationQuaternion(body.AngularVelocity, time) * frame;

        JVector axis, point;
        Real alignment;
        int edge, corner;
        Fan fan;
        bool refine = !sweep && hit.Depth <= NarrowPhase.EpaPenetrationThreshold;
        while (true)
        {
            axis = hit.LocalNormal(frame);
            alignment = JVector.Dot(axis, triangle.Normal);
            if (IsBackFace(alignment)) return Decision.Reject;

            point = hit.LocalPoint();
            edge = FindEdge(face, point, EdgeThreshold, Epsilon, out corner);
            fan = corner >= 0 ? GetFan(mesh, index, corner) : default;
            if (corner >= 0)
            {
                if (!sweep && local.TryRadial(face[corner], axis, hit.Depth, out var radial) && fan.Supports(radial.Normal))
                {
                    if (IsBackFace(JVector.Dot(radial.Normal, triangle.Normal))) return Decision.Reject;
                    hit.Apply(radial);
                    return Decision.Keep;
                }

                // A peak may support the original normal even when neither face does.
                if (fan.Supports(axis) && (!refine || local.HasFace(axis))) return Decision.Keep;
            }

            // Refine a shallow oblique hit once, then classify the new witness.
            if (!refine || alignment >= 1 - Epsilon) break;
            if (!hit.Refine()) return Decision.Reject;
            refine = false;
        }

        // Even a face-interior sweep can return a slightly off-center witness.
        if (edge < 0 && (time <= 0 || alignment < 1 - Epsilon)) return Decision.Keep;

        var adjacent = triangle.Normal;
        EdgeKind kind = EdgeKind.Boundary;
        if (edge >= 0)
        {
            kind = GetEdgeKind(mesh, index, edge);
            // At a vertex the other incident edge may still have a neighbor.
            if (kind == EdgeKind.Boundary && corner >= 0)
            {
                edge = 3 - corner - edge;
                kind = GetEdgeKind(mesh, index, edge);
            }
            if (kind == EdgeKind.Boundary) return Decision.Keep;

            adjacent = mesh.Indices[triangle.Neighbor(edge)].Normal;
            var delta = face[(edge + 2) % 3] - face[(edge + 1) % 3];
            if (corner < 0 && kind == EdgeKind.Convex && OnRidge(triangle.Normal, adjacent, delta, axis))
                return Decision.Keep;
        }

        if (sweep)
        {
            var impact = new Sweep(time, frame, point, axis);
            bool canSkip = kind != EdgeKind.Concave && (corner < 0 || fan.Closed);
            return impact.Filter(ref hit, local, face, edge, adjacent, canSkip);
        }

        // Projecting onto the far side of a fold can turn a shallow hit into a
        // deep contact. At a fold only keep the face if it separates as soon.
        bool fold = corner >= 0 ? !fan.Flat : kind == EdgeKind.Convex;
        var contact = hit.ClipFace(local, face, (edge + 1) % 3);
        if (fold && contact.Depth > hit.Depth + SupportTolerance) contact = default;

        // A flat diagonal can hide a shorter exit on either triangle. Leave
        // the contact to the neighbor if it owns that exit.
        local.CheckEdges(mesh, index, ref contact);
        if (!contact.Valid || (kind == EdgeKind.Flat && local.CheckEdges(mesh, triangle.Neighbor(edge), ref contact)))
            return Decision.Defer;

        hit.Apply(contact);
        return Decision.Keep;
    }

    // The point is in the initial mesh frame. The axis is in the frame at impact.
    private readonly struct Sweep(Real time, JQuaternion frame, JVector point, JVector axis)
    {
        public Decision Filter(ref TriangleHit hit, in IncidentShape local, ReadOnlySpan<JVector> face,
            int edge, in JVector adjacent, bool canSkip)
        {
            ref var body = ref hit.Triangle.RigidBody.Data;
            var up = hit.FaceNormal;
            var corrected = JVector.Dot(axis, adjacent) > JVector.Dot(axis, up) ? adjacent : up;
            var velocity = JVector.ConjugatedTransform(hit.Other.RigidBody.Velocity - body.Velocity, frame);
            if (body.AngularVelocity != JVector.Zero)
                velocity -= JVector.ConjugatedTransform(body.AngularVelocity, frame) % point;

            // Ignore wheel spin when deciding whether translation crosses a seam.
            Real speed = JVector.Dot(velocity, corrected);
            bool crossing = edge >= 0 && JVector.Dot(velocity, axis) < MathR.Min(0, speed);

            // Redundant seam hits can exhaust the CCD passes before a real obstacle.
            if (crossing && speed >= 0 && canSkip &&
                JVector.Dot(local.Support(adjacent) - face[(edge + 1) % 3], adjacent) <= NarrowPhase.SweepTolerance)
                return Decision.Reject;

            if (time > 0)
            {
                bool aligned = TryAlign(ref hit, face, corrected, speed, crossing);
                if (edge < 0 && !aligned) return Decision.Keep;
            }

            hit.Normal = JVector.Transform(hit.Reverse ? -corrected : corrected, frame);
            return Decision.Keep;
        }

        // Sweeps return anchors at the initial poses. Undo the rotation to
        // find the feature facing the corrected normal at impact.
        private bool TryAlign(ref TriangleHit hit, ReadOnlySpan<JVector> face, in JVector corrected,
            Real speed, bool crossing)
        {
            ref var body = ref hit.Other.RigidBody.Data;
            ref var anchor = ref (hit.Reverse ? ref hit.PointA : ref hit.PointB);
            JVector arm = anchor - body.Position;
            var turn = MathHelper.RotationQuaternion(body.AngularVelocity, time);
            JVector direction = JVector.ConjugatedTransform(JVector.Transform(-corrected, frame), turn);
            Span<JVector> feature = stackalloc JVector[ISupportFeature.MaxVertices];
            int count = CollisionManifold.GetFeature(hit.Other, body.Orientation, JVector.Zero, direction, feature);
            // A face already supplies a contact patch. Keep the sweep's witness there.
            if (count > 2) return false;

            JVector support = feature[0], target = point;
            if (count == 2)
            {
                JVector line = feature[1] - support;
                Real lengthSq = line.LengthSquared();
                if (lengthSq <= Epsilon * Epsilon) return false;

                // Preserve the position along a tilted tread. For a level one,
                // prefer the point under the center of mass to avoid tipping it.
                Real t = Math.Clamp(JVector.Dot(arm - support, line) / lengthSq, 0, 1);
                Real tilt = JVector.Dot(line, direction);
                if (tilt * tilt <= Epsilon * Epsilon * lengthSq)
                {
                    Real center = Math.Clamp(-JVector.Dot(support, line) / lengthSq, 0, 1);
                    JVector shift = JVector.Transform((center - t) * line, turn);
                    JVector candidate = point + JVector.ConjugatedTransform(shift, frame);
                    if (SupportsCenter(hit.Triangle, face, corrected, candidate))
                    {
                        target = candidate;
                        t = center;
                    }
                }
                support += t * line;
            }

            // If translation dominates spin, only move the witness for a radial impulse.
            bool radialOnly = !crossing && (body.AngularVelocity % arm).LengthSquared() <= speed * speed;
            if (radialOnly && (support % direction).LengthSquared() > Epsilon * Epsilon) return false;
            if ((arm - support).LengthSquared() <= Epsilon * Epsilon) return false;
            anchor = body.Position + support;
            if (target != point)
            {
                ref var mesh = ref hit.Triangle.RigidBody.Data;
                ref var meshPoint = ref (hit.Reverse ? ref hit.PointB : ref hit.PointA);
                meshPoint = mesh.Position + JVector.Transform(target, mesh.Orientation);
            }
            return true;
        }

        // A straight contact line may cross a diagonal. Only center the impulse
        // if the tread is supported there, including across a shared vertex.
        private static bool SupportsCenter(TriangleShape shape, ReadOnlySpan<JVector> face, in JVector axis,
            in JVector target)
        {
            var mesh = shape.Mesh;
            if (CollisionManifold.OnFace(face, mesh.Indices[shape.Index].Normal, target)) return true;

            int corner = 0;
            for (int i = 1; i < 3; i++)
                if ((face[i] - target).LengthSquared() < (face[corner] - target).LengthSquared()) corner = i;

            var fan = GetFan(mesh, shape.Index, corner);
            Span<JVector> candidate = stackalloc JVector[3];
            int index = fan.Owner;
            for (int i = 0; i < fan.Count; i++)
            {
                var normal = mesh.Indices[index].Normal;
                if (index != shape.Index && JVector.Dot(normal, axis) >= 1 - Epsilon)
                {
                    CopyFace(mesh, index, candidate);
                    if (CollisionManifold.OnFace(candidate, normal, target)) return true;
                }
                fan.NextVertex(ref index);
            }
            return false;
        }
    }
}
