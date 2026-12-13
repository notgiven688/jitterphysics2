/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.LinearMath;

namespace Jitter2.Collision.Shapes;

/// <summary>
/// Represents a sphere.
/// </summary>
public class SphereShape : RigidBodyShape
{
    private Real radius;

    /// <inheritdoc/>
    protected internal override void DebugDrawLocal<TSink>(ref TSink triangleSink, in DebugDrawSettings settings)
    {
        ShapeDebugDraw.Capsule(ref triangleSink, radius, 0, settings.Segments);
    }

    /// <summary>
    /// Gets or sets the radius of the sphere.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="value"/> is less than or equal to zero.
    /// </exception>
    public Real Radius
    {
        get => radius;
        set
        {
            radius = ArgumentCheck.Positive(value, nameof(Radius));
            UpdateWorldBoundingBox();
        }
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SphereShape"/> class.
    /// </summary>
    /// <param name="radius">The radius of the sphere. Defaults to 1.0.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="radius"/> is less than or equal to zero.
    /// </exception>
    public SphereShape(Real radius = (Real)1.0)
    {
        this.radius = ArgumentCheck.Positive(radius, nameof(radius));
        UpdateWorldBoundingBox();
    }

    /// <inheritdoc />
    public override void SupportMap(in JVector direction, out JVector result)
    {
        result = JVector.Normalize(direction);
        JVector.Multiply(result, radius, out result);
    }

    /// <inheritdoc/>
    public override int SupportFeature(in JVector direction, Real tolerance, Span<JVector> vertices)
    {
        // A sphere touches at a single point.
        SupportMap(direction, out vertices[0]);
        return 1;
    }

    /// <inheritdoc />
    public override void GetCenter(out JVector point)
    {
        point = JVector.Zero;
    }

    /// <inheritdoc />
    public override void CalculateBoundingBox(in JQuaternion orientation, in JVector position, out JBoundingBox box)
    {
        box.Min = new JVector(-radius);
        box.Max = new JVector(+radius);

        JVector.Add(box.Min, position, out box.Min);
        JVector.Add(box.Max, position, out box.Max);
    }

    /// <inheritdoc />
    public override bool LocalRayCast(in JVector origin, in JVector direction, out JVector normal, out Real lambda)
    {
        normal = JVector.Zero;
        lambda = (Real)0.0;

        Real dirSq = direction.LengthSquared();
        if (dirSq == 0) return false;

        Real radiusSq = radius * radius;
        Real originSq = origin.LengthSquared();
        if (originSq < radiusSq) return true;

        Real projection = -JVector.Dot(direction, origin);
        if (projection < 0) return false;
        if (originSq == radiusSq)
        {
            JVector.Normalize(origin, out normal);
            return true;
        }

        // Measure the chord at the closest point. Subtracting squared distances
        // from a distant origin can lose the entire radius to rounding.
        Real centerLambda = projection / dirSq;
        JVector closest = origin + centerLambda * direction;
        Real halfChordSq = radiusSq - closest.LengthSquared();
        if (halfChordSq < 0) return false;

        Real offset = MathR.Sqrt(halfChordSq / dirSq);
        lambda = MathR.Max(0, centerLambda - offset);
        JVector.Normalize(closest - offset * direction, out normal);
        return true;
    }

    /// <inheritdoc />
    public override void CalculateMassInertia(out JSymmetricMatrix inertia, out JVector com, out Real mass)
    {
        mass = (Real)(4.0 / 3.0) * MathR.PI * radius * radius * radius;

        // (0,0,0) is the center of mass
        inertia = JSymmetricMatrix.Identity;
        inertia.M11 = (Real)(2.0 / 5.0) * mass * radius * radius;
        inertia.M22 = (Real)(2.0 / 5.0) * mass * radius * radius;
        inertia.M33 = (Real)(2.0 / 5.0) * mass * radius * radius;

        com = JVector.Zero;
    }
}
