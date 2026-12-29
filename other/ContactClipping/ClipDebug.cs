using System;
using System.Collections.Generic;
using System.Numerics;
using Jitter2.Collision;
using Jitter2.LinearMath;
#if USE_DOUBLE_PRECISION
using Real = System.Double;
#else
using Real = System.Single;
#endif

namespace JitterClipVisualizer;

internal sealed record ClipPreset(string Name, string Description, Func<float, ClipFrame> BuildFrame);

internal sealed record ClipFrame(JVector[] A, JVector[] B, float? ZeroDepthX = null);

internal sealed record ClipStep(string Title, string Summary, JVector[] Input, JVector[] Output,
    (JVector Start, JVector End)? Edge = null);

internal sealed record ClipSnapshot(ClipFrame Frame, string Status, JVector[] Candidates,
    JVector[] Result, ClipStep[] Steps);

internal static class ClipDebug
{
    private static readonly Vector2[] PolygonA =
    [
        new(100, 0), new(50, 86), new(-50, 86),
        new(-100, 0), new(-50, -86), new(50, -86)
    ];

    private static readonly Vector2[] PolygonB =
    [
        new(118, 0), new(36, 110), new(-96, 68), new(-96, -68), new(36, -110)
    ];

    public static IReadOnlyList<ClipPreset> Presets { get; } =
    [
        new("Polygon vs polygon",
            "Two flat faces overlap. Follow the cuts that turn their overlap into four contacts.",
            time => Faces(time)),
        new("Segment vs polygon",
            "A segment can cross a face even when both endpoints lie outside it.",
            SegmentAndFace),
        new("Segment vs segment",
            "Two collinear segments slide past each other. Watch the ends of their overlap.",
            Segments),
        new("Tilted faces",
            "The dashed line marks zero depth. The faces separate to its right.",
            time => Faces(time, 12 + 40 * MathF.Sin(time * 0.6f)))
    ];

    private static ClipFrame Faces(float time, float? zeroDepthX = null)
    {
        Vector2 drift = new(32 * MathF.Sin(time * 0.85f), 26 * MathF.Cos(time * 0.55f));
        var a = Transform(PolygonA, drift, 0.45f + time * 0.55f, new Vector2(1.20f, 0.82f));
        var b = Transform(PolygonB, new Vector2(12, -10), -0.42f, new Vector2(1, 0.96f));

        // The view looks along the contact normal. B lies at z = 0 and
        // positive z on A means penetration. Tilt A about the dashed line.
        if (zeroDepthX is float x)
        {
            for (int i = 0; i < a.Length; i++) a[i].Z = (x - a[i].X) * 0.006f;
        }

        return new ClipFrame(a, b, zeroDepthX);
    }

    private static ClipFrame SegmentAndFace(float time)
    {
        Vector2 drift = new(48 * MathF.Sin(time * 1.15f), 72 * MathF.Sin(time * 0.63f));
        float angle = -0.22f + 0.35f * MathF.Sin(time * 0.7f);
        var a = Transform([new(-165, 0), new(165, 0)], drift, angle, Vector2.One);
        var b = Transform(PolygonB, Vector2.Zero, -0.36f, new Vector2(0.95f, 0.78f));
        return new ClipFrame(a, b);
    }

    private static ClipFrame Segments(float time)
    {
        float xA = 35 * MathF.Sin(time * 0.9f);
        float xB = 85 * MathF.Sin(time * 0.55f);
        float y = 25 * MathF.Sin(time * 0.5f);
        return new ClipFrame([new(xA - 165, y, 0), new(xA + 165, y, 0)],
            [new(xB - 130, y, 0), new(xB + 130, y, 0)]);
    }

    private static JVector[] Transform(ReadOnlySpan<Vector2> points, Vector2 offset, float angle, Vector2 scale)
    {
        var result = new JVector[points.Length];
        var (sin, cos) = MathF.SinCos(angle);
        for (int i = 0; i < points.Length; i++)
        {
            Vector2 p = points[i] * scale;
            result[i] = new JVector(p.X * cos - p.Y * sin + offset.X, p.X * sin + p.Y * cos + offset.Y, 0);
        }
        return result;
    }

    // The presets already describe support features viewed along +Z. Give them
    // directly to BuildManifold so the solver panel uses the engine's contacts.
    private readonly struct Feature(JVector[] points) : ISupportFeature
    {
        public int SupportFeature(in JVector direction, Real tolerance, Span<JVector> vertices)
        {
            points.CopyTo(vertices);
            return points.Length;
        }

        public void SupportMap(in JVector direction, out JVector result)
        {
            result = points[0];
            foreach (var point in points)
                if (JVector.Dot(point, direction) > JVector.Dot(result, direction)) result = point;
        }

        public void GetCenter(out JVector point)
        {
            point = default;
            foreach (var vertex in points) point += vertex;
            point *= 1f / points.Length;
        }
    }

    private static JVector[] Solve(ClipFrame frame, JVector seed)
    {
        CollisionManifold manifold = default;
        manifold.BuildManifold(new Feature(frame.A), new Feature(frame.B), JQuaternion.Identity, JQuaternion.Identity,
            JVector.Zero, JVector.Zero, seed, new JVector(seed.X, seed.Y, 0), JVector.UnitZ);
        return manifold.ManifoldA.ToArray();
    }

    public static ClipSnapshot BuildSnapshot(ClipFrame frame)
    {
        List<ClipStep> steps = [];

        // Both horizontal segments in this preset always overlap at x = 0.
        if (frame.B.Length == 2)
        {
            var overlap = Solve(frame, new JVector(0, frame.A[0].Y, 0));
            steps.Add(new("Project onto A", "Find where the endpoints of B fall along A.",
                frame.B, [], (frame.A[0], frame.A[1])));
            steps.Add(new("Keep the overlap", "Use the two ends of the interval shared by A and B.",
                frame.B, overlap));
            return new ClipSnapshot(frame, "Each end of the overlap gives one contact.",
                overlap, overlap, steps.ToArray());
        }

        var patch = TraceFace(frame, steps);
        if (patch.Length == 0)
        {
            steps.Add(new("No overlap", "No feature contact remains. A narrow phase hit would supply the fallback.",
                [], []));
            return new ClipSnapshot(frame, "These features have no common contact patch.", [], [], steps.ToArray());
        }

        // Seed the query with a point already in the patch so a spare slot
        // cannot introduce an arbitrary extra contact between two faces.
        var result = Solve(frame, patch[0]);
        if (patch.Length > 4)
        {
            // BuildManifold returns contacts in the order selected by Reduce.
            steps.Add(new("Deepest point", frame.ZeroDepthX.HasValue
                ? "Keep the point with the greatest penetration."
                : "All depths tie. Start at the smallest X, then the smallest Y.", patch, result[..1]));
            steps.Add(new("Widest span", "Pick the point farthest from the first in the contact plane.",
                patch, result[..2]));
            steps.Add(new("Largest triangle", "Choose the third point that covers the most area with the first two.",
                patch, result[..3]));
            steps.Add(new("Fourth contact", "Choose the point that adds the most area to the triangle.",
                patch, result));
        }
        else
        {
            steps.Add(new("Keep the whole patch", "All points fit within the four-contact limit.", patch, result));
        }

        string status = patch.Length > 4
            ? "Keep the deepest point, then spread the other three across the contact patch."
            : "Keep every point that survives clipping against the sides and plane of B.";
        return new ClipSnapshot(frame, status, patch, result, steps.ToArray());
    }

    // B is the larger parallel face or the only face aligned with the normal
    // in these presets. Replay the intermediate cuts for the step panel.
    private static JVector[] TraceFace(ClipFrame frame, List<ClipStep> steps)
    {
        var patch = frame.A;
        var face = frame.B;
        steps.Add(new("Reference face B", patch.Length == 2
            ? "Clip the segment to the part inside each edge of B."
            : "Clip A against the sides of B, then check depth against its plane.", [], patch));

        JVector previous = face[^1];
        for (int i = 0; i < face.Length; i++)
        {
            var input = patch;
            JVector inward = JVector.UnitZ % (face[i] - previous);
            patch = Clip(input, previous, inward);
            steps.Add(new($"Side {i + 1} of {face.Length}",
                "Keep the part inside the red edge. Add a point at each crossing.",
                input, patch, (previous, face[i])));
            if (patch.Length == 0) return patch;
            previous = face[i];
        }

        var contacts = Clip(patch, JVector.Zero, JVector.UnitZ);
        steps.Add(new("Reference plane", frame.ZeroDepthX.HasValue
            ? "Cut at zero depth. The part to the right of the dashed line is above B."
            : "All remaining points touch the plane of B. This cut keeps the entire patch.", patch, contacts));
        return contacts;
    }

    // One half-space at a time for the visual trace. A segment has no closing edge.
    private static JVector[] Clip(JVector[] input, JVector origin, JVector inward)
    {
        Real tolerance = (Real)1e-6 * JVector.MaxAbs(inward);
        Real Side(JVector p)
        {
            Real d = JVector.Dot(p - origin, inward);
            return Real.Abs(d) <= tolerance ? 0 : d;
        }

        List<JVector> output = [];
        JVector previous = input.Length > 2 ? input[^1] : input[0];
        Real a = Side(previous);
        foreach (JVector current in input)
        {
            Real b = Side(current);
            if ((a < 0 && b > 0) || (a > 0 && b < 0))
                output.Add(previous + (a / (a - b)) * (current - previous));
            if (b >= 0) output.Add(current);
            previous = current;
            a = b;
        }
        return output.ToArray();
    }
}
