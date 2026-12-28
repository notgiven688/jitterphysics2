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
/// suitable for the solver. The narrow phase contributes the normal; its contact pair can fill a
/// spare slot between faces and serves as the fallback when the features do not overlap.
/// </para>
/// <para>
/// Shapes that do not override the feature query are sampled through their support mapping by
/// <see cref="SupportFeatureSampler"/>.
/// </para>
/// </remarks>
public unsafe struct CollisionManifold
{
    private const int SolverContactLimit = 4;
    private const int MaxFeaturePoints = ISupportFeature.MaxVertices;

    // Clipping two convex polygons produces at most N + M vertices. Cutting the
    // result by the reference plane can add one more at the limit of contact.
    private const int MaxClipPoints = 2 * MaxFeaturePoints + 1;

    // Sine of the angular tolerance for finding a feature, and a distance for
    // roundoff in the geometric predicates. Neither is the solver's merge radius.
    private const Real Perturbation = (Real)0.01;
    internal const Real DistanceEpsilon = (Real)1e-6;
    private const Real DistanceEpsilonSq = DistanceEpsilon * DistanceEpsilon;

    private fixed Real manifoldData[SolverContactLimit * 2 * 3];
    private int manifoldCount;

    /// <summary>Gets the contact points on shape A.</summary>
    public Span<JVector> ManifoldA => MemoryMarshal.CreateSpan(ref Unsafe.As<Real, JVector>(ref manifoldData[0]), manifoldCount);

    /// <summary>Gets the contact points on shape B.</summary>
    public Span<JVector> ManifoldB => MemoryMarshal.CreateSpan(ref Unsafe.As<Real, JVector>(ref manifoldData[SolverContactLimit * 3]), manifoldCount);

    /// <summary>Gets the number of contact points in the manifold.</summary>
    public readonly int Count => manifoldCount;

    // Transform every vertex of an analytic feature. In particular, a short
    // resting line still has two ends. Only the sampler merges noisy probes.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int GetFeature<T>(T shape, in JQuaternion orientation, in JVector offset,
        in JVector direction, Span<JVector> points) where T : ISupportFeature
    {
        JVector.ConjugatedTransform(direction, orientation, out JVector localDirection);
        int count = shape.SupportFeature(localDirection, Perturbation, points);

        for (int i = 0; i < count; i++)
            points[i] = JVector.Transform(points[i], orientation) + offset;
        return count;
    }

    // Compute the actual plane of the feature, even when the solver normal
    // is only approximately perpendicular to it. Work relative to one vertex.
    private static JVector FaceNormal(Span<JVector> points, ref int count, in JVector normal)
    {
        if (count < 3) return default;

        JVector area = default;
        JVector prev = points[1] - points[0];
        Real extent = JVector.MaxAbs(prev);
        for (int i = 2; i < count; i++)
        {
            JVector next = points[i] - points[0];
            extent = MathR.Max(extent, JVector.MaxAbs(next));
            area += prev % next;
            prev = next;
        }

        Real projection = JVector.Dot(area, normal);
        if (projection * projection > (Real)0.25 * area.LengthSquared())
        {
            // An outline sampled from a rounded hull can span several faces.
            // It can be clipped as an incident feature but cannot define a plane.
            if (count > 3)
            {
                // Rotating a large, flat face can move a vertex off its plane
                // by several units of roundoff at the scale of the whole face.
                Real roundoff = 8 * (Real.BitIncrement(1) - 1) * extent;
                Real tolerance = MathR.Max(DistanceEpsilon, roundoff) * JVector.MaxAbs(area);
                for (int i = 1; i < count; i++)
                {
                    if (MathR.Abs(JVector.Dot(points[i] - points[0], area)) > tolerance)
                        return default;
                }
            }

            return area;
        }

        // A degenerate outline has no usable plane. Keep its longest segment.
        int first = 0, last = 0;
        Real longest = 0;
        for (int i = 0; i < count; i++)
        {
            for (int j = i + 1; j < count; j++)
            {
                Real distanceSq = (points[i] - points[j]).LengthSquared();
                if (distanceSq <= longest) continue;
                longest = distanceSq;
                first = i;
                last = j;
            }
        }

        points[0] = points[first];
        points[1] = points[last];
        count = longest <= DistanceEpsilonSq ? 1 : 2;
        return default;
    }

    // All half-spaces use unnormalized inward normals. Scale the roundoff
    // allowance with the normal so a short edge cannot admit a distant point.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Real Side(in JVector p, in JVector origin, in JVector inward, Real tolerance)
    {
        Real distance = JVector.Dot(p - origin, inward);
        return MathR.Abs(distance) <= tolerance ? 0 : distance;
    }

    // Sutherland-Hodgman clipping. Only interpolate on a strict crossing,
    // otherwise a point already on the plane would be emitted twice.
    private static int Clip(ReadOnlySpan<JVector> input, Span<JVector> output,
        in JVector origin, in JVector inward)
    {
        Real tolerance = DistanceEpsilon * JVector.MaxAbs(inward);
        JVector previous = input.Length > 2 ? input[^1] : input[0];
        Real a = Side(previous, origin, inward, tolerance);
        int count = 0;
        for (int i = 0; i < input.Length; i++)
        {
            JVector current = input[i];
            Real b = Side(current, origin, inward, tolerance);
            if ((a < 0 && b > 0) || (a > 0 && b < 0))
            {
                if (count == output.Length) return 0; // Non-convex sample.
                output[count++] = previous + (a / (a - b)) * (current - previous);
            }
            if (b >= 0)
            {
                if (count == output.Length) return 0;
                output[count++] = current;
            }
            previous = current;
            a = b;
        }
        return count;
    }

    // Clip an open segment (also a point) without walking its closing edge.
    private static int ClipSegmentAgainstPolygon(in JVector start, in JVector end,
        ReadOnlySpan<JVector> polygon, in JVector axis, Span<JVector> clipped)
    {
        Real enter = 0, exit = 1;
        JVector previous = polygon[^1];

        foreach (ref readonly JVector vertex in polygon)
        {
            JVector inward = axis % (vertex - previous);
            Real tolerance = DistanceEpsilon * JVector.MaxAbs(inward);
            Real a = Side(start, previous, inward, tolerance);
            Real b = Side(end, previous, inward, tolerance);
            if (a < 0 && b < 0) return 0;
            if (a < 0) enter = MathR.Max(enter, a / (a - b));
            if (b < 0) exit = MathR.Min(exit, a / (a - b));
            if (exit < enter) return 0;
            previous = vertex;
        }

        JVector delta = end - start;
        clipped[0] = enter == 0 ? start : start + enter * delta;
        clipped[1] = exit == 1 ? end : start + exit * delta;
        return (clipped[1] - clipped[0]).LengthSquared() <= DistanceEpsilonSq ? 1 : 2;
    }

    // When several samples have the same depth or radius, prefer a geometric
    // tie breaker over the first vertex in a possibly rotated winding.
    private static bool Earlier(in JVector a, in JVector b) =>
        a.X != b.X ? a.X < b.X : a.Y != b.Y ? a.Y < b.Y : a.Z < b.Z;

    // Keep the deepest point, span the patch, then maximize the areas of the
    // resulting triangle and quadrilateral. All areas are in the tangent plane.
    private static void Reduce(ReadOnlySpan<JVector> points, in JVector normal,
        in JVector plane, Span<int> indices)
    {
        int first = 0;
        for (int i = 1; i < points.Length; i++)
        {
            Real extraDepth = JVector.Dot(points[first] - points[i], plane);
            if (extraDepth > DistanceEpsilon ||
                (MathR.Abs(extraDepth) <= DistanceEpsilon && Earlier(points[i], points[first]))) first = i;
        }

        int second = first;
        Real longest = 0;
        JVector a = points[first];
        for (int i = 0; i < points.Length; i++)
        {
            Real lengthSq = ((points[i] - a) % normal).LengthSquared();
            if (lengthSq > longest || (lengthSq == longest && Earlier(points[i], points[second])))
            {
                longest = lengthSq;
                second = i;
            }
        }

        JVector b = points[second];
        JVector ab = normal % (b - a);
        int third = -1;
        Real largest = -1;
        for (int i = 0; i < points.Length; i++)
        {
            if (i == first || i == second) continue;
            Real area = MathR.Abs(JVector.Dot(points[i] - a, ab));
            if (area > largest || (area == largest && Earlier(points[i], points[third])))
            {
                largest = area;
                third = i;
            }
        }

        // The extra area beyond a triangle is half the excess of the three
        // unsigned sub-areas over its own area, which is constant here.
        JVector c = points[third];
        JVector bc = normal % (c - b), ca = normal % (a - c);
        int fourth = -1;
        largest = -1;
        for (int i = 0; i < points.Length; i++)
        {
            if (i == first || i == second || i == third) continue;
            Real area = MathR.Abs(JVector.Dot(points[i] - a, ab)) +
                        MathR.Abs(JVector.Dot(points[i] - b, bc)) +
                        MathR.Abs(JVector.Dot(points[i] - c, ca));
            if (area > largest || (area == largest && Earlier(points[i], points[fourth])))
            {
                largest = area;
                fourth = i;
            }
        }

        indices[0] = first;
        indices[1] = second;
        indices[2] = third;
        indices[3] = fourth;
    }

    // Clip the incident feature to the reference footprint along the contact
    // normal, then to the actual reference plane. Reconstruct the other anchor
    // by intersecting the line through the retained point with that plane.
    [SkipLocalsInit]
    internal void BuildFace(scoped ReadOnlySpan<JVector> face, scoped ReadOnlySpan<JVector> incident,
        in JVector faceNormal, in JVector normal, bool referenceIsB)
    {
        manifoldCount = 0;
        Real projection = JVector.Dot(faceNormal, normal);
        JVector axis = projection > 0 ? normal : -normal;
        JVector plane = faceNormal * ((Real)1.0 / projection);

        Span<JVector> points = stackalloc JVector[MaxClipPoints];
        int count;
        if (incident.Length <= 2)
        {
            count = ClipSegmentAgainstPolygon(incident[0], incident[^1], face, axis, points);
            if (count == 0) return;

            Real a = Side(face[0], points[0], plane, DistanceEpsilon);
            Real b = Side(face[0], points[count - 1], plane, DistanceEpsilon);
            if (a < 0 && b < 0) return;
            if (a < 0 || b < 0)
            {
                int outside = a < b ? 0 : 1;
                points[outside] = points[0] + (a / (a - b)) * (points[1] - points[0]);
                if ((points[0] - points[1]).LengthSquared() <= DistanceEpsilonSq) count = 1;
            }
        }
        else
        {
            Span<JVector> temp = stackalloc JVector[MaxClipPoints];
            scoped ReadOnlySpan<JVector> input = incident;
            JVector previous = face[^1];
            for (int i = 0; i < face.Length; i++)
            {
                JVector inward = axis % (face[i] - previous);
                Span<JVector> output = (i & 1) == 0 ? temp : points;
                count = Clip(input, output, previous, inward);
                if (count == 0) return;
                input = output[..count];
                previous = face[i];
            }

            if ((face.Length & 1) == 0) points = temp;
            count = Clip(input, points, face[0], -plane);
            if (count == 0) return;
        }

        Span<int> indices = stackalloc int[SolverContactLimit];
        if (count > SolverContactLimit) Reduce(points[..count], normal, plane, indices);

        manifoldCount = Math.Min(count, SolverContactLimit);
        Span<JVector> onFace = referenceIsB ? ManifoldB : ManifoldA;
        Span<JVector> onIncident = referenceIsB ? ManifoldA : ManifoldB;
        for (int i = 0; i < manifoldCount; i++)
        {
            JVector p = points[count <= SolverContactLimit ? i : indices[i]];
            Real depth = JVector.Dot(face[0] - p, plane);
            onIncident[i] = p;
            onFace[i] = p + depth * normal;
        }
    }

    private void AddPair(in JVector a, in JVector b, in JVector normal)
    {
        if (JVector.Dot(a - b, normal) < -DistanceEpsilon) return;
        for (int i = 0; i < manifoldCount; i++)
        {
            if ((ManifoldA[i] - a).LengthSquared() <= DistanceEpsilonSq ||
                (ManifoldB[i] - b).LengthSquared() <= DistanceEpsilonSq) return;
        }

        int index = manifoldCount++;
        ManifoldA[index] = a;
        ManifoldB[index] = b;
    }

    // A small lateral error of a curved support point is correctable, but
    // extending the edge along its length changes where it can support a load.
    private void PointOnSegment(in JVector point, in JVector start, in JVector end,
        in JVector normal, bool pointIsA)
    {
        const Real lateralTolerance = (Real)0.001;
        JVector edge = end - start;
        JVector side = edge % normal;
        Real lengthSq = side.LengthSquared();
        if (lengthSq <= DistanceEpsilonSq) return;

        JVector offset = point - start;
        Real along = JVector.Dot(offset, normal % side);
        Real across = JVector.Dot(offset, side);
        if (along < 0 || along > lengthSq || across * across > lateralTolerance * lateralTolerance * lengthSq)
            return;

        // Correct only the lateral error. This preserves the along-edge
        // coordinate even on very long edges.
        JVector p = point - (across / lengthSq) * side;
        Real height = JVector.Dot(start - p, normal) + along / lengthSq * JVector.Dot(edge, normal);
        JVector q = p + height * normal;
        if (pointIsA) AddPair(p, q, normal);
        else AddPair(q, p, normal);
    }

    private void IntersectSegments(in JVector a, in JVector endA, in JVector b, in JVector endB, in JVector normal)
    {
        JVector u = endA - a, v = endB - b, offset = b - a;
        JVector sideA = normal % u, sideB = normal % v;
        Real lengthA = sideA.LengthSquared(), lengthB = sideB.LengthSquared();
        if (lengthA <= DistanceEpsilonSq || lengthB <= DistanceEpsilonSq) return;

        const Real angularEpsilon = (Real)1e-6;
        Real cross = JVector.Dot(sideA, v);
        if (cross * cross > angularEpsilon * angularEpsilon * lengthA * lengthB)
        {
            Real s = -JVector.Dot(offset, sideB) / cross;
            Real t = -JVector.Dot(offset, sideA) / cross;
            if (s < 0 || s > 1 || t < 0 || t > 1) return;
            AddPair(a + s * u, b + t * v, normal);
            return;
        }

        // Collinear overlap in the tangent plane. Interpolate each segment
        // independently because their heights along the normal can differ.
        Real separation = JVector.Dot(offset, sideA);
        if (separation * separation > DistanceEpsilonSq * lengthA) return;
        JVector axis = sideA % normal;
        Real start = JVector.Dot(offset, axis) / lengthA;
        Real finish = JVector.Dot(endB - a, axis) / lengthA;
        Real enter = MathR.Max(0, MathR.Min(start, finish));
        Real exit = MathR.Min(1, MathR.Max(start, finish));
        if (exit < enter || start == finish) return;
        AddPair(a + enter * u, b + ((enter - start) / (finish - start)) * v, normal);
        AddPair(a + exit * u, b + ((exit - start) / (finish - start)) * v, normal);
    }

    // Keep an extra witness for a face patch only when it lies on the finite
    // feature. In particular a midpoint produced by a changed normal may not.
    internal static bool OnFace(ReadOnlySpan<JVector> face, in JVector area, in JVector point)
    {
        Real tolerance = DistanceEpsilon * JVector.MaxAbs(area);
        if (MathR.Abs(JVector.Dot(point - face[0], area)) > tolerance) return false;
        JVector previous = face[^1];
        foreach (ref readonly JVector current in face)
        {
            JVector inward = area % (current - previous);
            if (JVector.Dot(point - previous, inward) < -DistanceEpsilon * JVector.MaxAbs(inward)) return false;
            previous = current;
        }
        return true;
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
        manifoldCount = 0;
        // Use the same nearby origin in both shape orders. A tiny difference in
        // height can move the zero-depth intersection a long way on a shallow slope.
        JVector origin = Earlier(positionA, positionB) ? positionA : positionB;
        Span<JVector> left = stackalloc JVector[MaxFeaturePoints];
        Span<JVector> right = stackalloc JVector[MaxFeaturePoints];
        int leftCount = GetFeature(shapeA, quaternionA, positionA - origin, normal, left);
        int rightCount = GetFeature(shapeB, quaternionB, positionB - origin, -normal, right);

        JVector areaA = FaceNormal(left, ref leftCount, normal);
        JVector areaB = FaceNormal(right, ref rightCount, normal);
        left = left[..leftCount];
        right = right[..rightCount];

        if (leftCount >= 3 || rightCount >= 3)
        {
            // Prefer the face most closely aligned with the normal. On a tie
            // use the larger one to avoid clipping long edges to a tiny patch.
            Real sizeA = areaA.LengthSquared(), sizeB = areaB.LengthSquared();
            bool useB = sizeA == 0;
            if (sizeA > 0 && sizeB > 0)
            {
                Real tiltA = (areaA % normal).LengthSquared() * sizeB;
                Real tiltB = (areaB % normal).LengthSquared() * sizeA;
                useB = tiltB < tiltA || (tiltA == tiltB &&
                    (sizeB > sizeA || (sizeB == sizeA && Earlier(positionB, positionA))));
            }

            if (useB && sizeB > 0) BuildFace(right, left, areaB, -normal, true);
            else if (sizeA > 0) BuildFace(left, right, areaA, normal, false);

            // A resting point or line spans the contact by itself. Retaining
            // MPR's wandering point there leaves contacts behind a rolling body.
            if (manifoldCount is > 0 and < SolverContactLimit && sizeA > 0 && sizeB > 0)
            {
                JVector a = pA - origin, b = pB - origin;
                if (OnFace(left, areaA, a) && OnFace(right, areaB, b)) AddPair(a, b, normal);
            }
        }
        else if (leftCount == 2 && rightCount == 2)
        {
            IntersectSegments(left[0], left[1], right[0], right[1], normal);
        }
        else if (leftCount == 2)
        {
            PointOnSegment(right[0], left[0], left[1], normal, false);
        }
        else if (rightCount == 2)
        {
            PointOnSegment(left[0], right[0], right[1], normal, true);
        }
        else if (((left[0] - right[0]) % normal).LengthSquared() <= DistanceEpsilonSq)
        {
            AddPair(left[0], right[0], normal);
        }

        if (manifoldCount == 0)
        {
            // The public query is seeded with a narrow-phase hit. If its
            // features do not intersect, preserve that hit exactly.
            manifoldCount = 1;
            ManifoldA[0] = pA;
            ManifoldB[0] = pB;
            return;
        }

        for (int i = 0; i < manifoldCount; i++)
        {
            ManifoldA[i] += origin;
            ManifoldB[i] += origin;
        }
    }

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
