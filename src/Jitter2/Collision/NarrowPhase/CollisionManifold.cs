/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Jitter2.Collision.Shapes;
using Jitter2.LinearMath;

namespace Jitter2.Collision;

/// <summary>
/// Represents a contact manifold between two convex shapes.
/// </summary>
/// <remarks>
/// <para>
/// Each shape reports its outermost feature along the collision normal through
/// <see cref="ISupportFeature.SupportFeature"/>: a point, a segment or a polygon. The features
/// are clipped against each other in the contact plane and reduced to a small contact set
/// suitable for the solver. The narrow phase contributes the normal; its contact pair is kept
/// for a contact between faces and serves as the fallback when the features do not overlap.
/// </para>
/// <para>
/// Shapes that do not override the feature query are sampled through their support mapping by
/// <see cref="SupportFeatureSampler"/>.
/// </para>
/// </remarks>
public unsafe struct CollisionManifold
{
    // Two convex features intersect in at most as many points as they have vertices together,
    // before the solver-facing reduction step.
    private const int MaxFeaturePoints = ISupportFeature.MaxVertices;
    private const int MaxManifoldPoints = 2 * MaxFeaturePoints;
    private const int SolverContactLimit = 4;
    private const Real DuplicatePointDistanceSq = SupportFeatureSampler.DuplicatePointDistanceSq;

    // Layout: MaxManifoldPoints on shape A followed by the matching points on shape B.
    private fixed Real manifoldData[MaxManifoldPoints * 2 * 3];

    // Number of actual contact pairs written into manifoldData.
    private int manifoldCount;

    // Angle (its sine) within which directions share the feature a shape reports.
    private const Real Perturbation = (Real)0.01;

    /// <summary>
    /// Gets the contact points on shape A.
    /// </summary>
    public Span<JVector> ManifoldA => MemoryMarshal.CreateSpan(ref Unsafe.As<Real, JVector>(ref manifoldData[0]), manifoldCount);

    /// <summary>
    /// Gets the contact points on shape B.
    /// </summary>
    public Span<JVector> ManifoldB => MemoryMarshal.CreateSpan(ref Unsafe.As<Real, JVector>(ref manifoldData[MaxManifoldPoints * 3]), manifoldCount);

    /// <summary>
    /// Gets the number of contact points in the manifold.
    /// </summary>
    public readonly int Count => manifoldCount;

    // Ask a shape for the feature it touches with in the given world direction, and store its
    // vertices rotated into world orientation and shifted by the offset.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [SkipLocalsInit]
    internal static void GetFeature<T>(T shape, in JQuaternion orientation, in JVector offset,
        in JVector direction, Span<JVector> points, ref int count) where T : ISupportFeature
    {
        JVector.ConjugatedTransform(direction, orientation, out JVector localDirection);

        Span<JVector> vertices = stackalloc JVector[ISupportFeature.MaxVertices];
        int vertexCount = shape.SupportFeature(localDirection, Perturbation, vertices);

        for (int i = 0; i < vertexCount; i++)
        {
            JVector.Transform(vertices[i], orientation, out JVector point);
            SupportFeatureSampler.Push(points, ref count, point + offset);
        }
    }

    // A degenerate polygon is a segment: keep the two points farthest apart.
    private static void ReduceToSegment(Span<JVector> points, ref int count)
    {
        int first = 0;
        int second = 1;
        Real longest = (points[1] - points[0]).LengthSquared();

        for (int i = 0; i < count; i++)
        {
            for (int j = i + 1; j < count; j++)
            {
                Real lengthSq = (points[j] - points[i]).LengthSquared();
                if (lengthSq <= longest) continue;

                longest = lengthSq;
                first = i;
                second = j;
            }
        }

        JVector start = points[first];
        JVector end = points[second];
        points[0] = start;
        points[1] = end;
        count = longest < DuplicatePointDistanceSq ? 1 : 2;
    }

    // Determine the winding sign of a sampled polygon relative to the contact normal.
    // If the area is near zero, the sample degenerated to a segment or point.
    private static bool TryGetPolygonSign(ReadOnlySpan<JVector> polygon, int count, in JVector normal, out Real sign)
    {
        const Real epsilon = (Real)1e-6;

        Real area = (Real)0.0;
        JVector previous = polygon[count - 1];

        for (int i = 0; i < count; i++)
        {
            JVector current = polygon[i];
            area += JVector.Dot(previous % current, normal);
            previous = current;
        }

        if (MathR.Abs(area) <= epsilon)
        {
            sign = (Real)0.0;
            return false;
        }

        sign = area < (Real)0.0 ? -(Real)1.0 : (Real)1.0;
        return true;
    }

    // Standard convex point-in-polygon test, evaluated directly in 3D via the contact normal.
    private static bool ContainsPoint(ReadOnlySpan<JVector> polygon, int count, in JVector point,
        in JVector normal, Real sign)
    {
        const Real epsilon = (Real)1e-3;

        JVector previous = polygon[count - 1];

        for (int i = 0; i < count; i++)
        {
            JVector current = polygon[i];
            Real side = sign * JVector.Dot((current - previous) % (point - previous), normal);

            if (side < -epsilon) return false;

            previous = current;
        }

        return true;
    }

    // Test the point against the finite segment in the contact plane. Correct small
    // lateral errors directly, preserving the point's coordinate along the edge.
    // Interpolating from a distant endpoint can introduce enough error to affect rolling speed.
    private static bool ClipPointToSegment(in JVector point, in JVector start, in JVector end,
        in JVector normal, out JVector clipped)
    {
        JVector side = (end - start) % normal;
        JVector offset = point - start;
        Real lengthSq = side.LengthSquared();
        // The two in-plane axes have the same length as the projected segment.
        Real along = JVector.Dot(offset, normal % side);
        Real across = JVector.Dot(offset, side);
        if (along < 0 || along > lengthSq || across * across >= DuplicatePointDistanceSq * lengthSq)
        {
            clipped = default;
            return false;
        }

        clipped = point - (across / lengthSq) * side;
        return true;
    }

    // Clip a segment against the half-spaces of a convex polygon.
    // This is the polygon/segment fallback when one sampled feature collapses to a line.
    internal static int ClipSegmentAgainstPolygon(in JVector start, in JVector end,
        ReadOnlySpan<JVector> polygon, int polygonCount, in JVector normal, Real sign, Span<JVector> clipped)
    {
        const Real epsilon = (Real)1e-3;

        Real enter = (Real)0.0;
        Real exit = (Real)1.0;
        JVector delta = end - start;

        for (int i = 0; i < polygonCount; i++)
        {
            JVector edgeStart = polygon[i];
            JVector edgeEnd = polygon[(i + 1) % polygonCount];

            Real startSide = sign * JVector.Dot((edgeEnd - edgeStart) % (start - edgeStart), normal);
            Real endSide = sign * JVector.Dot((edgeEnd - edgeStart) % (end - edgeStart), normal);

            bool startInside = startSide >= -epsilon;
            bool endInside = endSide >= -epsilon;

            if (!startInside && !endInside) return 0;
            if (startInside && endInside) continue;

            Real denominator = startSide - endSide;
            if (MathR.Abs(denominator) <= epsilon) return 0;

            Real t = Math.Clamp(startSide / denominator, (Real)0.0, (Real)1.0);

            if (!startInside)
            {
                enter = MathR.Max(enter, t);
            }
            else
            {
                exit = MathR.Min(exit, t);
            }

            if (exit < enter) return 0;
        }

        clipped[0] = start + enter * delta;

        if ((start + exit * delta - clipped[0]).LengthSquared() < epsilon)
        {
            return 1;
        }

        clipped[1] = start + exit * delta;
        return 2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    // Signed scalar 2D cross product after projecting along the contact normal.
    private static Real CrossAlongNormal(in JVector left, in JVector right, in JVector normal)
    {
        return JVector.Dot(left % right, normal);
    }

    // Intersect two segments in the contact plane.
    // Handles both the normal crossing case and parallel collinear overlap.
    private static int IntersectSegments(in JVector startA, in JVector endA,
        in JVector startB, in JVector endB, in JVector normal,
        Span<JVector> clippedA, Span<JVector> clippedB)
    {
        const Real epsilon = (Real)1e-3;

        JVector deltaA = endA - startA;
        JVector deltaB = endB - startB;
        JVector offset = startB - startA;

        Real cross = CrossAlongNormal(deltaA, deltaB, normal);

        if (MathR.Abs(cross) <= epsilon)
        {
            if (MathR.Abs(CrossAlongNormal(offset, deltaA, normal)) > epsilon) return 0;

            Real lengthASquared = deltaA.LengthSquared();
            Real lengthBSquared = deltaB.LengthSquared();

            if (lengthASquared <= epsilon || lengthBSquared <= epsilon) return 0;

            Real parameterB0 = JVector.Dot(startB - startA, deltaA) / lengthASquared;
            Real parameterB1 = JVector.Dot(endB - startA, deltaA) / lengthASquared;

            Real enter = MathR.Max((Real)0.0, MathR.Min(parameterB0, parameterB1));
            Real exit = MathR.Min((Real)1.0, MathR.Max(parameterB0, parameterB1));

            if (exit < enter - epsilon) return 0;

            clippedA[0] = startA + enter * deltaA;

            Real parameterA0 = Math.Clamp(JVector.Dot(clippedA[0] - startB, deltaB) / lengthBSquared, (Real)0.0, (Real)1.0);
            clippedB[0] = startB + parameterA0 * deltaB;

            clippedA[1] = startA + exit * deltaA;

            if ((clippedA[1] - clippedA[0]).LengthSquared() <= epsilon) return 1;

            Real parameterA1 = Math.Clamp(JVector.Dot(clippedA[1] - startB, deltaB) / lengthBSquared, (Real)0.0, (Real)1.0);
            clippedB[1] = startB + parameterA1 * deltaB;

            return 2;
        }

        Real t = CrossAlongNormal(offset, deltaB, normal) / cross;
        Real u = CrossAlongNormal(offset, deltaA, normal) / cross;

        if (t < -epsilon || t > (Real)1.0 + epsilon ||
            u < -epsilon || u > (Real)1.0 + epsilon)
        {
            return 0;
        }

        t = Math.Clamp(t, (Real)0.0, (Real)1.0);
        u = Math.Clamp(u, (Real)0.0, (Real)1.0);

        clippedA[0] = startA + t * deltaA;
        clippedB[0] = startB + u * deltaB;

        return 1;
    }

    // Avoid inserting the same contact multiple times from overlapping collection paths.
    private static bool IsDuplicatePoint(ReadOnlySpan<JVector> manifold, int count, in JVector point)
    {
        for (int i = 0; i < count; i++)
        {
            if ((manifold[i] - point).LengthSquared() < DuplicatePointDistanceSq) return true;
        }

        return false;
    }

    // Register a contact whose geometric anchor came from shape A.
    // The matching point on B is reconstructed by sliding along the collision normal.
    private static void AddPointOnA(Span<JVector> manifoldA, Span<JVector> manifoldB, ref int manifoldCount,
        in JVector point, in JVector pB, in JVector normal)
    {
        if (manifoldCount == MaxManifoldPoints) return;

        Real diff = JVector.Dot(point - pB, normal);
        if (diff < (Real)0.0) return;
        if (IsDuplicatePoint(manifoldA, manifoldCount, point)) return;

        manifoldA[manifoldCount] = point;
        manifoldB[manifoldCount++] = point - diff * normal;
    }

    // Register a contact whose geometric anchor came from shape B.
    private static void AddPointOnB(Span<JVector> manifoldA, Span<JVector> manifoldB, ref int manifoldCount,
        in JVector point, in JVector pA, in JVector normal)
    {
        if (manifoldCount == MaxManifoldPoints) return;

        Real diff = JVector.Dot(point - pA, normal);
        if (diff > (Real)0.0) return;
        if (IsDuplicatePoint(manifoldB, manifoldCount, point)) return;

        manifoldB[manifoldCount] = point;
        manifoldA[manifoldCount++] = point - diff * normal;
    }

    // Register a contact where both sides came from an explicit intersection computation.
    private static void AddPointPair(Span<JVector> manifoldA, Span<JVector> manifoldB, ref int manifoldCount,
        in JVector pointA, in JVector pointB, in JVector normal)
    {
        if (manifoldCount == MaxManifoldPoints) return;
        if (JVector.Dot(pointA - pointB, normal) < (Real)0.0) return;
        if (IsDuplicatePoint(manifoldA, manifoldCount, pointA)) return;
        if (IsDuplicatePoint(manifoldB, manifoldCount, pointB)) return;

        manifoldA[manifoldCount] = pointA;
        manifoldB[manifoldCount++] = pointB;
    }

    // The solver only wants four contacts. We sort the points around the centroid and
    // keep four evenly distributed samples so the retained set covers the contact patch.
    [SkipLocalsInit]
    private static void ReduceManifold(Span<JVector> manifoldA, Span<JVector> manifoldB, ref int manifoldCount, in JVector normal)
    {
        if (manifoldCount <= SolverContactLimit) return;

        JVector centroid = JVector.Zero;

        for (int i = 0; i < manifoldCount; i++)
        {
            centroid += manifoldA[i];
        }

        centroid *= (Real)(1.0 / manifoldCount);

        JVector tangent1 = MathHelper.CreateOrthonormal(normal);
        JVector tangent2 = normal % tangent1;

        Span<double> angles = stackalloc double[MaxManifoldPoints];
        Span<int> order = stackalloc int[MaxManifoldPoints];

        for (int i = 0; i < manifoldCount; i++)
        {
            JVector delta = manifoldA[i] - centroid;
            angles[i] = StableMath.Atan2(JVector.Dot(delta, tangent2), JVector.Dot(delta, tangent1));
            order[i] = i;
        }

        for (int i = 1; i < manifoldCount; i++)
        {
            int current = order[i];
            double currentAngle = angles[current];
            int j = i - 1;

            while (j >= 0 && angles[order[j]] > currentAngle)
            {
                order[j + 1] = order[j];
                j--;
            }

            order[j + 1] = current;
        }

        Span<JVector> reducedA = stackalloc JVector[SolverContactLimit];
        Span<JVector> reducedB = stackalloc JVector[SolverContactLimit];

        for (int i = 0; i < SolverContactLimit; i++)
        {
            int selected = order[((2 * i + 1) * manifoldCount) / (2 * SolverContactLimit)];
            reducedA[i] = manifoldA[selected];
            reducedB[i] = manifoldB[selected];
        }

        reducedA.CopyTo(manifoldA);
        reducedB.CopyTo(manifoldB);
        manifoldCount = SolverContactLimit;
    }

    /// <summary>
    /// Builds the contact manifold between two shapes given their transforms and initial contact.
    /// </summary>
    /// <typeparam name="Ta">The type of support shape A.</typeparam>
    /// <typeparam name="Tb">The type of support shape B.</typeparam>
    /// <param name="shapeA">The first shape.</param>
    /// <param name="shapeB">The second shape.</param>
    /// <param name="quaternionA">Orientation of shape A.</param>
    /// <param name="quaternionB">Orientation of shape B.</param>
    /// <param name="positionA">Position of shape A.</param>
    /// <param name="positionB">Position of shape B.</param>
    /// <param name="pA">Initial contact point on shape A.</param>
    /// <param name="pB">Initial contact point on shape B.</param>
    /// <param name="normal">The unit collision normal from A to B.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [SkipLocalsInit]
    public void BuildManifold<Ta, Tb>(Ta shapeA, Tb shapeB, in JQuaternion quaternionA, in JQuaternion quaternionB,
        in JVector positionA, in JVector positionB, in JVector pA, in JVector pB, in JVector normal)
        where Ta : ISupportFeature where Tb : ISupportFeature
    {
        // Reset
        manifoldCount = 0;
        // Number of feature vertices collected for each shape.
        int leftCount = 0, rightCount = 0;

        // Operate in a frame translated by -positionA so intermediates stay near the origin.
        // Absolute epsilons in the clipping helpers are scaled to shape size, not world offset.
        JVector relPosB = positionB - positionA;
        JVector pAloc = pA - positionA;
        JVector pBloc = pB - positionA;

        Span<JVector> left = stackalloc JVector[MaxFeaturePoints];
        Span<JVector> right = stackalloc JVector[MaxFeaturePoints];

        // Each shape contributes the feature it touches with: a point, a segment or a polygon.
        // Shape B is looked at along the negated normal.
        JVector.Negate(normal, out JVector negatedNormal);

        GetFeature(shapeA, quaternionA, JVector.Zero, normal, left, ref leftCount);
        GetFeature(shapeB, quaternionB, relPosB, negatedNormal, right, ref rightCount);

        // A side resting on a point or a line (a vertex, an edge, a sphere, a lying capsule)
        // spans the contact with its feature alone.
        bool restsOnPointOrLine = leftCount <= 2 || rightCount <= 2;

        Span<JVector> mA = MemoryMarshal.CreateSpan(ref Unsafe.As<Real, JVector>(ref manifoldData[0]), MaxManifoldPoints);
        Span<JVector> mB = MemoryMarshal.CreateSpan(ref Unsafe.As<Real, JVector>(ref manifoldData[MaxManifoldPoints * 3]), MaxManifoldPoints);

        // If a feature loop has non-zero signed area, treat it as a polygon; otherwise it is
        // effectively a line or point and handled by the dedicated fallback cases below.
        Real leftSign = (Real)0.0;
        Real rightSign = (Real)0.0;
        bool leftPolygon = leftCount > 2 && TryGetPolygonSign(left, leftCount, normal, out leftSign);
        bool rightPolygon = rightCount > 2 && TryGetPolygonSign(right, rightCount, normal, out rightSign);

        if (leftCount > 2 && !leftPolygon) ReduceToSegment(left, ref leftCount);
        if (rightCount > 2 && !rightPolygon) ReduceToSegment(right, ref rightCount);

        // Polygon/point and polygon/segment cases with shape A contributing the polygon.
        if (leftPolygon)
        {
            for (int e = 0; e < rightCount; e++)
            {
                JVector p = right[e];
                if (!ContainsPoint(left, leftCount, p, normal, leftSign)) continue;

                AddPointOnB(mA, mB, ref manifoldCount, p, pAloc, normal);
                if (manifoldCount == MaxManifoldPoints) goto Finalize;
            }

            if (rightCount == 2)
            {
                Span<JVector> clipped = stackalloc JVector[2];
                int clippedCount = ClipSegmentAgainstPolygon(right[0], right[1], left, leftCount, normal, leftSign, clipped);

                for (int i = 0; i < clippedCount; i++)
                {
                    AddPointOnB(mA, mB, ref manifoldCount, clipped[i], pAloc, normal);
                    if (manifoldCount == MaxManifoldPoints) goto Finalize;
                }
            }
        }

        // Same logic with the roles reversed so we also pick anchors contributed by shape A.
        if (rightPolygon)
        {
            for (int e = 0; e < leftCount; e++)
            {
                JVector p = left[e];
                if (!ContainsPoint(right, rightCount, p, normal, rightSign)) continue;

                AddPointOnA(mA, mB, ref manifoldCount, p, pBloc, normal);
                if (manifoldCount == MaxManifoldPoints) goto Finalize;
            }

            if (leftCount == 2)
            {
                Span<JVector> clipped = stackalloc JVector[2];
                int clippedCount = ClipSegmentAgainstPolygon(left[0], left[1], right, rightCount, normal, rightSign, clipped);

                for (int i = 0; i < clippedCount; i++)
                {
                    AddPointOnA(mA, mB, ref manifoldCount, clipped[i], pBloc, normal);
                    if (manifoldCount == MaxManifoldPoints) goto Finalize;
                }
            }
        }

        // Pure segment/segment manifold. This is needed because neither side produced a polygon.
        if (leftCount == 2 && rightCount == 2)
        {
            Span<JVector> clippedA = stackalloc JVector[2];
            Span<JVector> clippedB = stackalloc JVector[2];
            int clippedCount = IntersectSegments(left[0], left[1], right[0], right[1], normal, clippedA, clippedB);

            for (int i = 0; i < clippedCount; i++)
            {
                AddPointPair(mA, mB, ref manifoldCount, clippedA[i], clippedB[i], normal);
                if (manifoldCount == MaxManifoldPoints) goto Finalize;
            }
        }

        // Polygon/polygon case: in addition to inside vertices, also collect explicit edge intersections.
        if (leftPolygon && rightPolygon)
        {
            Span<JVector> clippedA = stackalloc JVector[2];
            Span<JVector> clippedB = stackalloc JVector[2];

            for (int i = 0; i < leftCount; i++)
            {
                JVector startA = left[i];
                JVector endA = left[(i + 1) % leftCount];

                for (int j = 0; j < rightCount; j++)
                {
                    JVector startB = right[j];
                    JVector endB = right[(j + 1) % rightCount];

                    int clippedCount = IntersectSegments(startA, endA, startB, endB, normal, clippedA, clippedB);

                    for (int k = 0; k < clippedCount; k++)
                    {
                        AddPointPair(mA, mB, ref manifoldCount, clippedA[k], clippedB[k], normal);
                        if (manifoldCount == MaxManifoldPoints) goto Finalize;
                    }
                }
            }
        }

        // A support point must meet the other feature in the contact plane. In particular,
        // a normal corrected at a mesh edge can move it well outside the triangle. Polygon
        // cases have already been clipped above.
        if (leftCount == 1 && rightCount == 1 &&
            ((left[0] - right[0]) % normal).LengthSquared() < DuplicatePointDistanceSq)
        {
            AddPointPair(mA, mB, ref manifoldCount, left[0], right[0], normal);
        }
        else if (leftCount == 1 && rightCount == 2 &&
                 ClipPointToSegment(left[0], right[0], right[1], normal, out var onA))
        {
            AddPointOnA(mA, mB, ref manifoldCount, onA, pBloc, normal);
        }
        else if (rightCount == 1 && leftCount == 2 &&
                 ClipPointToSegment(right[0], left[0], left[1], normal, out var onB))
        {
            AddPointOnB(mA, mB, ref manifoldCount, onB, pAloc, normal);
        }

        // Features that do not overlap within the contact plane leave the narrow phase's pair.
        if (manifoldCount == 0)
        {
            mA[0] = pAloc;
            mB[0] = pBloc;
            manifoldCount = 1;
        }
        else if (manifoldCount < SolverContactLimit && !restsOnPointOrLine)
        {
            // Support sampling can also offset a small contact patch. If a solver slot is
            // free, keep the original pair last without dropping any sampled contacts.
            // Not when a side rests on a point or a line: its points already span the contact,
            // and the deepest point of MPR is off along a curved surface and wanders along a
            // resting line from step to step, which would leave a cached contact behind a
            // rolling body.
            mA[manifoldCount] = pAloc;
            mB[manifoldCount] = pBloc;
            manifoldCount++;
        }

    Finalize:
        // Final reduction from raw manifold candidates to the solver-facing contact set.
        ReduceManifold(mA, mB, ref manifoldCount, normal);

        // Lift the surviving contacts back into world space.
        for (int i = 0; i < manifoldCount; i++)
        {
            mA[i] += positionA;
            mB[i] += positionA;
        }
    } // BuildManifold

    /// <summary>
    /// Builds the contact manifold between two rigid body shapes using their current transforms.
    /// </summary>
    /// <typeparam name="Ta">The type of shape A.</typeparam>
    /// <typeparam name="Tb">The type of shape B.</typeparam>
    /// <param name="shapeA">The first rigid body shape.</param>
    /// <param name="shapeB">The second rigid body shape.</param>
    /// <param name="pA">Initial contact point on shape A.</param>
    /// <param name="pB">Initial contact point on shape B.</param>
    /// <param name="normal">The unit collision normal from A to B.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    [SkipLocalsInit]
    public void BuildManifold<Ta, Tb>(Ta shapeA, Tb shapeB,
        in JVector pA, in JVector pB, in JVector normal) where Ta : RigidBodyShape where Tb : RigidBodyShape
    {
        BuildManifold(shapeA, shapeB, shapeA.RigidBody.Orientation, shapeB.RigidBody.Orientation,
            shapeA.RigidBody.Position, shapeB.RigidBody.Position, pA, pB, normal);
    }
}
