/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;
using Jitter2.DataStructures;
using Jitter2.LinearMath;

namespace Jitter2.Collision.Shapes;

/// <summary>
/// Describes the convex hull of a set of vertices through its support points.
/// </summary>
public struct VertexSupportMap : ISupportFeature, IEquatable<VertexSupportMap>
{
    private readonly Real[] xvalues, yvalues, zvalues;
    private JVector center;

    /// <summary>
    /// Initializes a new support map from a set of vertices.
    /// </summary>
    /// <param name="vertices">The vertices defining the convex hull.</param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="vertices"/> is empty.
    /// </exception>
    public VertexSupportMap(ReadOnlySpan<JVector> vertices)
    {
        if (vertices.Length == 0)
        {
            throw new ArgumentException("Vertex set must contain at least one vertex.", nameof(vertices));
        }

        int length = vertices.Length;

        xvalues = new Real[length];
        yvalues = new Real[length];
        zvalues = new Real[length];

        for (int i = 0; i < length; i++)
        {
            xvalues[i] = vertices[i].X;
            yvalues[i] = vertices[i].Y;
            zvalues[i] = vertices[i].Z;

            center.X += vertices[i].X;
            center.Y += vertices[i].Y;
            center.Z += vertices[i].Z;
        }

        center *= (Real)1.0 / length;
    }

    /// <inheritdoc cref="VertexSupportMap(ReadOnlySpan{JVector})"/>
    public VertexSupportMap(IEnumerable<JVector> vertices) :
        this(SpanHelper.AsReadOnlySpan(vertices))
    {

    }

    /// <inheritdoc />
    public readonly void SupportMap(in JVector direction, out JVector result)
    {
        if (Vector.IsHardwareAccelerated) SupportMapAccelerated(direction, out result);
        else SupportMapScalar(direction, out result);
    }

    internal readonly void SupportMapAcceleratedForTests(in JVector direction, out JVector result)
        => SupportMapAccelerated(direction, out result);

    internal readonly void SupportMapScalarForTests(in JVector direction, out JVector result)
        => SupportMapScalar(direction, out result);

    private readonly void SupportMapAccelerated(in JVector direction, out JVector result)
    {
        Real maxDotProduct = Real.MinValue;
        int length = xvalues.Length;
        int index = 0;

        var dirX = Vector.Create(direction.X);
        var dirY = Vector.Create(direction.Y);
        var dirZ = Vector.Create(direction.Z);

        int i = 0;
        for (; i <= length - 4; i += 4)
        {
            var vx = Vector.LoadUnsafe(ref xvalues[i]);
            var vy = Vector.LoadUnsafe(ref yvalues[i]);
            var vz = Vector.LoadUnsafe(ref zvalues[i]);

            var dx = Vector.Multiply(vx, dirX);
            var dy = Vector.Multiply(vy, dirY);
            var dz = Vector.Multiply(vz, dirZ);

            var sum = Vector.Add(dx, Vector.Add(dy, dz));

            Real d0 = sum.GetElement(0);
            Real d1 = sum.GetElement(1);
            Real d2 = sum.GetElement(2);
            Real d3 = sum.GetElement(3);

            // Use the same "last maximum wins" tie-break as the scalar path.
            if (d0 >= maxDotProduct) { maxDotProduct = d0; index = i + 0; }
            if (d1 >= maxDotProduct) { maxDotProduct = d1; index = i + 1; }
            if (d2 >= maxDotProduct) { maxDotProduct = d2; index = i + 2; }
            if (d3 >= maxDotProduct) { maxDotProduct = d3; index = i + 3; }
        }

        for (; i < length; i++)
        {
            Real dx = xvalues[i] * direction.X;
            Real dy = yvalues[i] * direction.Y;
            Real dz = zvalues[i] * direction.Z;

            Real dotProduct = dx + (dy + dz);

            if (dotProduct < maxDotProduct) continue;
            maxDotProduct = dotProduct;
            index = i;
        }

        result = new JVector(xvalues[index], yvalues[index], zvalues[index]);
    }

    private readonly void SupportMapScalar(in JVector direction, out JVector result)
    {
        Real maxDotProduct = Real.MinValue;
        int length = xvalues.Length;
        int index = 0;

        for (int i = 0; i < length; i++)
        {
            Real dx = xvalues[i] * direction.X;
            Real dy = yvalues[i] * direction.Y;
            Real dz = zvalues[i] * direction.Z;

            Real dotProduct = dx + (dy + dz);

            if (dotProduct < maxDotProduct) continue;
            maxDotProduct = dotProduct;
            index = i;
        }

        result = new JVector(xvalues[index], yvalues[index], zvalues[index]);
    }

    /// <inheritdoc />
    public readonly void GetCenter(out JVector point) => point = center;

    /// <inheritdoc/>
    public readonly int SupportFeature(in JVector direction, Real tolerance, Span<JVector> vertices) =>
        SupportFeatureSampler.Sample(this, direction, tolerance, vertices);

    public readonly bool Equals(VertexSupportMap other) => xvalues.Equals(other.xvalues) &&
                                                  yvalues.Equals(other.yvalues) &&
                                                  zvalues.Equals(other.zvalues);

    public readonly override bool Equals(object? obj) => obj is VertexSupportMap other && Equals(other);

    public readonly override int GetHashCode() => HashCode.Combine(xvalues, yvalues, zvalues);

    public static bool operator ==(VertexSupportMap left, VertexSupportMap right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(VertexSupportMap left, VertexSupportMap right)
    {
        return !(left == right);
    }
}
