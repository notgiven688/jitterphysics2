/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Runtime.CompilerServices;
using Jitter2.Collision.Shapes;
using Jitter2.DataStructures;
using Jitter2.Dynamics;
using Jitter2.LinearMath;

namespace Jitter2.Collision;

/// <summary>
/// Reduces snagging on shared edges of <see cref="TriangleShape"/> meshes.
/// </summary>
/// <remarks>
/// Adjusts or discards contacts near shared edges using the mesh's neighboring triangles.
/// When a face normal replaces the collision normal, point and line contacts are clipped
/// to the supporting triangle. Boundary edges are left unchanged. Contacts directed
/// into the back face within <see cref="AngleThreshold"/> of the reversed triangle
/// normal are discarded.
/// </remarks>
public class TriangleEdgeCollisionFilter : INarrowPhaseFilter
{
    private enum EdgeContactEvaluation
    {
        Keep,
        Discard,
        Edge
    }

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
    /// Gets or sets the minimum length of the projected collision normal required to keep the contact.
    /// </summary>
    /// <remarks>
    /// When the collision normal is projected onto the plane formed by the triangle normal and its
    /// neighbor's normal, a very short projection indicates the collision is occurring along the
    /// edge crease itself and is discarded. Lower values allow more edge collisions through;
    /// higher values are more aggressive at filtering.
    /// </remarks>
    /// <value>The default value is 0.5.</value>
    public Real ProjectionThreshold { get; set; } = (Real)0.5;

    /// <summary>
    /// Gets or sets the angle tolerance for treating neighboring triangles as coplanar
    /// and for rejecting contacts directed into a triangle's back face.
    /// </summary>
    /// <value>The default value is approximately 2.5 degrees.</value>
    public JAngle AngleThreshold
    {
        get => JAngle.FromRadian(StableMath.Acos(cosAngle));
        set => cosAngle = StableMath.Cos(value.Radian);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void ProjectPointOnPlane(ref JVector point, in JVector a, in JVector b, in JVector c)
    {
        var ab = b - a;
        var ac = c - a;
        var normal = JVector.Cross(ab, ac);
        JVector.NormalizeInPlace(ref normal);

        var ap = point - a;
        var distance = JVector.Dot(ap, normal);
        point -= distance * normal;
    }

    private EdgeContactEvaluation EvaluateTriangleContact(TriangleShape triangleShape, bool triangleIsShapeB,
        in JVector contactPoint, in JVector normal, out JVector triangleNormal, out JVector neighborNormal,
        out int neighborIndex)
    {
        neighborIndex = -1;
        ref readonly var triangle = ref triangleShape.Mesh.Indices[triangleShape.Index];

        triangleNormal = triangle.Normal;
        triangleNormal = JVector.Transform(triangleNormal, triangleShape.RigidBody.Data.Orientation);
        neighborNormal = default;

        if (triangleIsShapeB) JVector.NegateInPlace(ref triangleNormal);

        // Make triangles penetrable from one side.
        if (JVector.Dot(normal, triangleNormal) < -cosAngle) return EdgeContactEvaluation.Discard;

        triangleShape.GetWorldVertices(out JVector a, out JVector b, out JVector c);

        JVector projectedContactPoint = contactPoint;
        ProjectPointOnPlane(ref projectedContactPoint, a, b, c);

        var n = b - a;
        var pma = projectedContactPoint - a;
        var d0 = (pma - JVector.Dot(pma, n) * n * ((Real)1.0 / n.LengthSquared())).LengthSquared();

        n = c - a;
        pma = projectedContactPoint - a;
        var d1 = (pma - JVector.Dot(pma, n) * n * ((Real)1.0 / n.LengthSquared())).LengthSquared();

        n = c - b;
        pma = projectedContactPoint - b;
        var d2 = (pma - JVector.Dot(pma, n) * n * ((Real)1.0 / n.LengthSquared())).LengthSquared();

        if (MathR.Min(MathR.Min(d0, d1), d2) > EdgeThreshold * EdgeThreshold)
        {
            return EdgeContactEvaluation.Keep;
        }

        neighborIndex = d0 < d1 && d0 < d2 ? triangle.NeighborC :
            d1 < d2 ? triangle.NeighborB : triangle.NeighborA;
        if (neighborIndex < 0) return EdgeContactEvaluation.Keep;

        neighborNormal = JVector.Transform(triangleShape.Mesh.Indices[neighborIndex].Normal,
            triangleShape.RigidBody.Data.Orientation);

        if (triangleIsShapeB) JVector.NegateInPlace(ref neighborNormal);

        return EdgeContactEvaluation.Edge;
    }

    private struct NeighborQuery(TriangleShape shape, int index) : ISink<IDynamicTreeProxy>
    {
        public bool Found;

        public void Add(in IDynamicTreeProxy item)
        {
            if (item is TriangleShape t && t.Mesh == shape.Mesh && t.Index == index && t.RigidBody == shape.RigidBody)
                Found = true;
        }
    }

    private static bool HasNeighbor(TriangleShape shape, int index)
    {
        // CreateAllShapes normally puts mesh indices in body order. For a compound
        // or a subset, check the tree at the neighbor's center instead of scanning the mesh.
        var body = shape.RigidBody;
        var shapes = body.Shapes;
        if (shapes.Count == 1) return false;
        if (index < shapes.Count && shapes[index] is TriangleShape t && t.Mesh == shape.Mesh && t.Index == index)
            return true;

        ref readonly var neighbor = ref shape.Mesh.Indices[index];
        var v = shape.Mesh.Vertices;
        JVector center = (v[neighbor.IndexA] + v[neighbor.IndexB] + v[neighbor.IndexC]) * (Real)(1.0 / 3.0);
        center = body.Position + JVector.Transform(center, body.Orientation);
        var query = new NeighborQuery(shape, index);
        body.World.DynamicTree.Query(ref query, new JBoundingBox(center, center));
        return query.Found;
    }

    // A very shallow crest or a narrow valley can put both support features just
    // across the shared edge. Use the same lateral tolerance as point/edge clipping
    // and constrain the anchor to the finite edge, including its endpoints.
    private static bool TryEdgePoint(ReadOnlySpan<JVector> support, in JVector start, in JVector edge,
        in JVector normal, out JVector point)
    {
        JVector inward = normal % edge;
        point = support[0];
        if (support.Length == 2 && JVector.Dot(support[1] - point, inward) > 0) point = support[1];
        if (JVector.Dot(point - start, inward) >= 0) return false;

        Real t = Math.Clamp(JVector.Dot(point - start, edge) / edge.LengthSquared(), (Real)0, (Real)1);
        JVector onEdge = start + t * edge;
        JVector shift = onEdge - point;
        if ((shift % normal).LengthSquared() >= SupportFeatureSampler.DuplicatePointDistanceSq) return false;

        point = onEdge - JVector.Dot(shift, normal) * normal;
        return true;
    }

    private static EdgeContactEvaluation ClipToFace(TriangleShape shape, int neighborIndex, RigidBodyShape other,
        ref JVector facePoint, ref JVector otherPoint, ref Real penetration)
    {
        // Work in mesh coordinates with the same support tolerance and clipping rules as the manifold.
        ref readonly var triangle = ref shape.Mesh.Indices[shape.Index];
        ref var meshBody = ref shape.RigidBody.Data;
        ref var otherBody = ref other.RigidBody.Data;
        var rotation = JQuaternion.ConjugateMultiply(meshBody.Orientation, otherBody.Orientation);
        var offset = JVector.ConjugatedTransform(otherBody.Position - meshBody.Position, meshBody.Orientation);
        Span<JVector> support = stackalloc JVector[ISupportFeature.MaxVertices];
        int count = 0;
        CollisionManifold.GetFeature(other, rotation, offset, -triangle.Normal, support, ref count);

        // Face/face patches keep the existing edge correction.
        if (count > 2) return EdgeContactEvaluation.Edge;

        var vertices = shape.Mesh.Vertices;
        ReadOnlySpan<JVector> face = [vertices[triangle.IndexA], vertices[triangle.IndexB], vertices[triangle.IndexC]];
        Span<JVector> clipped = stackalloc JVector[2];
        int clippedCount = CollisionManifold.ClipSegmentAgainstPolygon(support[0], support[count - 1],
            face, 3, triangle.Normal, 1, clipped);
        if (clippedCount == 0)
        {
            // Topological adjacency does not guarantee both triangles are attached.
            if (!HasNeighbor(shape, neighborIndex)) return EdgeContactEvaluation.Edge;

            JVector adjacent = shape.Mesh.Indices[neighborIndex].Normal;
            if (adjacent == triangle.Normal) return EdgeContactEvaluation.Discard;

            // Keep an edge point only if both faces place their support beyond this edge.
            int i = neighborIndex == triangle.NeighborA ? 0 : neighborIndex == triangle.NeighborB ? 1 : 2;
            JVector start = face[(i + 1) % 3];
            JVector edge = face[(i + 2) % 3] - start;
            if (!TryEdgePoint(support[..count], start, edge, triangle.Normal, out clipped[0]))
                return EdgeContactEvaluation.Discard;

            count = 0;
            CollisionManifold.GetFeature(other, rotation, offset, -adjacent, support, ref count);
            JVector inward = edge % adjacent;
            for (int j = 0; j < count; j++)
            {
                if (JVector.Dot(support[j] - start, inward) >= 0) return EdgeContactEvaluation.Discard;
            }
        }

        // Even when auxiliary contacts are disabled we need one supported pair.
        JVector point = clipped[0];
        if (clippedCount == 2 && JVector.Dot(clipped[1] - point, triangle.Normal) < 0) point = clipped[1];
        penetration = JVector.Dot(face[0] - point, triangle.Normal);
        if (penetration < 0) return EdgeContactEvaluation.Discard;

        otherPoint = meshBody.Position + JVector.Transform(point, meshBody.Orientation);
        facePoint = otherPoint + penetration * JVector.Transform(triangle.Normal, meshBody.Orientation);
        return EdgeContactEvaluation.Keep;
    }

    /// <inheritdoc />
    public bool Filter(RigidBodyShape shapeA, RigidBodyShape shapeB,
        ref JVector pointA, ref JVector pointB, ref JVector normal, ref Real penetration)
    {
        TriangleShape? ts1 = shapeA as TriangleShape;
        TriangleShape? ts2 = shapeB as TriangleShape;

        bool c1 = ts1 != null;
        bool c2 = ts2 != null;

        // both shapes are triangles or both of them are not -> return
        if (c1 == c2) return true;

        TriangleShape triangleShape;

        if (c1)
        {
            triangleShape = ts1!;
        }
        else
        {
            triangleShape = ts2!;
        }

        if (triangleShape.RigidBody.MotionType == MotionType.Dynamic && !FilterDynamicBodies) return true;

        EdgeContactEvaluation evaluation = EvaluateTriangleContact(triangleShape, c2,
            c1 ? pointA : pointB, normal, out JVector triangleNormal, out JVector neighborNormal,
            out int neighborIndex);

        if (evaluation == EdgeContactEvaluation.Discard) return false;
        if (evaluation == EdgeContactEvaluation.Keep) return true;

        ref var b1Data = ref shapeA.RigidBody.Data;
        ref var b2Data = ref shapeB.RigidBody.Data;

        bool isSeparated = penetration < (Real)0.0;

        if (!isSeparated)
        {
            // Check collision again (for overlapping contacts),
            // but with zero epa threshold parameter. This is necessary since
            // MPR is not exact for flat shapes, like triangles.

            bool result = NarrowPhase.MprEpa(shapeA, shapeB,
                b1Data.Orientation, b2Data.Orientation,
                b1Data.Position, b2Data.Position,
                out pointA, out pointB, out normal, out penetration,
                epaThreshold: (Real)0.0);

            if (!result)
            {
                // MPR refinement failed; reject the contact.
                return false;
            }

            evaluation = EvaluateTriangleContact(triangleShape, c2,
                c1 ? pointA : pointB, normal, out triangleNormal, out neighborNormal, out neighborIndex);

            if (evaluation == EdgeContactEvaluation.Discard) return false;
            if (evaluation == EdgeContactEvaluation.Keep) return true;
        }

        // Keep a genuine edge or vertex contact if its normal lies between the faces.
        // The triple products ignore the component along the shared edge.
        bool sharp = JVector.Dot(triangleNormal, neighborNormal) <= cosAngle;
        JVector cross = neighborNormal % triangleNormal;
        Real lengthSq = cross.LengthSquared();
        if (lengthSq > 0 && (sharp || !isSeparated))
        {
            JVector projected = normal;
            if (sharp)
            {
                projected -= (cross * normal / lengthSq) * cross;
                if (projected.LengthSquared() < ProjectionThreshold * ProjectionThreshold) return false;
            }

            if (projected % neighborNormal * cross <= 0 && projected % triangleNormal * cross >= 0)
                return true;
        }

        if (!isSeparated)
        {
            // Snapping a normal changes the supporting feature. An old point on the
            // edge can now be far ahead of the resting line of a rolling cylinder.
            evaluation = c1
                ? ClipToFace(triangleShape, neighborIndex, shapeB, ref pointA, ref pointB, ref penetration)
                : ClipToFace(triangleShape, neighborIndex, shapeA, ref pointB, ref pointA, ref penetration);
            if (evaluation == EdgeContactEvaluation.Discard) return false;
            if (evaluation == EdgeContactEvaluation.Keep)
            {
                normal = triangleNormal;
                return true;
            }

            penetration = 0;
            pointA = pointB = (Real)0.5 * (pointA + pointB);
        }

        // Preserve the anchors and separation supplied by a sweep.
        normal = JVector.Dot(normal, neighborNormal) > JVector.Dot(normal, triangleNormal)
            ? neighborNormal : triangleNormal;
        return true;
    }
}
