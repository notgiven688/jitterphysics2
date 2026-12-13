/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.LinearMath;

namespace Jitter2.Collision.Shapes;

/// <summary>
/// Represents a three-dimensional box shape.
/// </summary>
public class BoxShape : RigidBodyShape
{
    private JVector halfSize;

    /// <inheritdoc/>
    protected internal override void DebugDrawLocal<TSink>(ref TSink triangleSink, in DebugDrawSettings settings)
    {
        ShapeDebugDraw.Box(ref triangleSink, halfSize);
    }

    /// <summary>
    /// Creates a box shape with specified dimensions.
    /// </summary>
    /// <param name="size">The full extents of the box in the local x-, y-, and z-directions.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when any component of <paramref name="size"/> is less than or equal to zero.
    /// </exception>
    public BoxShape(JVector size)
    {
        halfSize = (Real)0.5 * ArgumentCheck.PositiveComponents(size, nameof(size));
        UpdateWorldBoundingBox();
    }

    /// <summary>
    /// Gets or sets the full extents of the box in the local x-, y-, and z-directions.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when any component of <paramref name="value"/> is less than or equal to zero.
    /// </exception>
    public JVector Size
    {
        get => (Real)2.0 * halfSize;
        set
        {
            halfSize = ArgumentCheck.PositiveComponents(value, nameof(Size)) * (Real)0.5;
            UpdateWorldBoundingBox();
        }
    }

    /// <summary>
    /// Creates a cube shape with sides of equal length.
    /// </summary>
    /// <param name="size">The length of each side.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="size"/> is less than or equal to zero.
    /// </exception>
    public BoxShape(Real size)
    {
        halfSize = new JVector(ArgumentCheck.Positive(size, nameof(size)) * (Real)0.5);
        UpdateWorldBoundingBox();
    }

    /// <summary>
    /// Creates a box shape with the specified extents in the local x-, y-, and z-directions.
    /// </summary>
    /// <param name="sizeX">The full extent of the box in the local x-direction.</param>
    /// <param name="sizeY">The full extent of the box in the local y-direction.</param>
    /// <param name="sizeZ">The full extent of the box in the local z-direction.</param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="sizeX"/>, <paramref name="sizeY"/>, or <paramref name="sizeZ"/> is less than
    /// or equal to zero.
    /// </exception>
    public BoxShape(Real sizeX, Real sizeY, Real sizeZ)
    {
        halfSize = (Real)0.5 * new JVector(
            ArgumentCheck.Positive(sizeX, nameof(sizeX)),
            ArgumentCheck.Positive(sizeY, nameof(sizeY)),
            ArgumentCheck.Positive(sizeZ, nameof(sizeZ)));
        UpdateWorldBoundingBox();
    }

    /// <inheritdoc />
    public override void SupportMap(in JVector direction, out JVector result)
    {
        result.X = MathHelper.SignBit(direction.X) * halfSize.X;
        result.Y = MathHelper.SignBit(direction.Y) * halfSize.Y;
        result.Z = MathHelper.SignBit(direction.Z) * halfSize.Z;
    }

    /// <inheritdoc/>
    public override int SupportFeature(in JVector direction, Real tolerance, Span<JVector> vertices)
    {
        // A component close to zero leaves the box free along that axis: one such axis makes the
        // feature an edge, two make it a face. Bits 0, 1 and 2 mark free X, Y and Z.
        Real toleranceSq = tolerance * tolerance * direction.LengthSquared();
        int free = (direction.X * direction.X < toleranceSq ? 1 : 0)
                   | (direction.Y * direction.Y < toleranceSq ? 2 : 0)
                   | (direction.Z * direction.Z < toleranceSq ? 4 : 0);

        SupportMap(direction, out JVector v);
        JVector h = halfSize;

        switch (free)
        {
            case 0b011:
                vertices[0] = new JVector(h.X, h.Y, v.Z);
                vertices[1] = new JVector(-h.X, h.Y, v.Z);
                vertices[2] = new JVector(-h.X, -h.Y, v.Z);
                vertices[3] = new JVector(h.X, -h.Y, v.Z);
                return 4;
            case 0b101:
                vertices[0] = new JVector(h.X, v.Y, h.Z);
                vertices[1] = new JVector(-h.X, v.Y, h.Z);
                vertices[2] = new JVector(-h.X, v.Y, -h.Z);
                vertices[3] = new JVector(h.X, v.Y, -h.Z);
                return 4;
            case 0b110:
                vertices[0] = new JVector(v.X, h.Y, h.Z);
                vertices[1] = new JVector(v.X, -h.Y, h.Z);
                vertices[2] = new JVector(v.X, -h.Y, -h.Z);
                vertices[3] = new JVector(v.X, h.Y, -h.Z);
                return 4;
            case 0b001:
                vertices[0] = new JVector(h.X, v.Y, v.Z);
                vertices[1] = new JVector(-h.X, v.Y, v.Z);
                return 2;
            case 0b010:
                vertices[0] = new JVector(v.X, h.Y, v.Z);
                vertices[1] = new JVector(v.X, -h.Y, v.Z);
                return 2;
            case 0b100:
                vertices[0] = new JVector(v.X, v.Y, h.Z);
                vertices[1] = new JVector(v.X, v.Y, -h.Z);
                return 2;
            default:
                // No free axis, or a direction too short to decide one.
                vertices[0] = v;
                return 1;
        }
    }

    /// <inheritdoc />
    public override bool LocalRayCast(in JVector origin, in JVector direction, out JVector normal, out Real lambda)
    {
        Real epsilon = (Real)1e-22;

        JVector min = -halfSize;
        JVector max = halfSize;

        normal = JVector.Zero;
        lambda = (Real)0.0;

        Real exit = Real.PositiveInfinity;

        if (MathR.Abs(direction.X) > epsilon)
        {
            Real ix = (Real)1.0 / direction.X;
            Real t0 = (min.X - origin.X) * ix;
            Real t1 = (max.X - origin.X) * ix;

            if (t0 > t1) (t0, t1) = (t1, t0);

            if (t0 > exit || t1 < lambda) return false;

            if (t0 > lambda)
            {
                lambda = t0;
                normal = direction.X < (Real)0.0 ? JVector.UnitX : -JVector.UnitX;
            }

            if (t1 < exit) exit = t1;
        }
        else if (origin.X < min.X || origin.X > max.X)
        {
            return false;
        }

        if (MathR.Abs(direction.Y) > epsilon)
        {
            Real iy = (Real)1.0 / direction.Y;
            Real t0 = (min.Y - origin.Y) * iy;
            Real t1 = (max.Y - origin.Y) * iy;

            if (t0 > t1) (t0, t1) = (t1, t0);

            if (t0 > exit || t1 < lambda) return false;

            if (t0 > lambda)
            {
                lambda = t0;
                normal = direction.Y < (Real)0.0 ? JVector.UnitY : -JVector.UnitY;
            }

            if (t1 < exit) exit = t1;
        }
        else if (origin.Y < min.Y || origin.Y > max.Y)
        {
            return false;
        }

        if (MathR.Abs(direction.Z) > epsilon)
        {
            Real iz = (Real)1.0 / direction.Z;
            Real t0 = (min.Z - origin.Z) * iz;
            Real t1 = (max.Z - origin.Z) * iz;

            if (t0 > t1) (t0, t1) = (t1, t0);

            if (t0 > exit || t1 < lambda) return false;

            if (t0 > lambda)
            {
                lambda = t0;
                normal = direction.Z < (Real)0.0 ? JVector.UnitZ : -JVector.UnitZ;
            }
        }
        else if (origin.Z < min.Z || origin.Z > max.Z)
        {
            return false;
        }

        return true;
    }

    /// <inheritdoc />
    public override void GetCenter(out JVector point)
    {
        point = JVector.Zero;
    }

    /// <inheritdoc />
    public override void CalculateBoundingBox(in JQuaternion orientation, in JVector position, out JBoundingBox box)
    {
        JMatrix.Absolute(JMatrix.CreateFromQuaternion(orientation), out JMatrix absm);
        var ths = JVector.Transform(halfSize, absm);
        box.Min = position - ths;
        box.Max = position + ths;
    }

    /// <inheritdoc />
    public override void CalculateMassInertia(out JSymmetricMatrix inertia, out JVector com, out Real mass)
    {
        JVector size = halfSize * (Real)2.0;
        mass = size.X * size.Y * size.Z;

        inertia = JSymmetricMatrix.Identity;
        inertia.M11 = (Real)(1.0 / 12.0) * mass * (size.Y * size.Y + size.Z * size.Z);
        inertia.M22 = (Real)(1.0 / 12.0) * mass * (size.X * size.X + size.Z * size.Z);
        inertia.M33 = (Real)(1.0 / 12.0) * mass * (size.X * size.X + size.Y * size.Y);

        com = JVector.Zero;
    }
}
