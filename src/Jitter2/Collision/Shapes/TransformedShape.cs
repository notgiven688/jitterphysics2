/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.DataStructures;
using Jitter2.LinearMath;

namespace Jitter2.Collision.Shapes;

/// <summary>
/// Applies translation, rotation, scaling, or shear to another shape in local coordinates.
/// </summary>
public class TransformedShape : RigidBodyShape
{
    private enum TransformationType
    {
        Identity,
        Rotation,
        General
    }

    private JVector translation;
    private JMatrix transformation;
    private TransformationType type;

    private struct TransformedSink<TSink>(TSink target, JMatrix transform, JVector offset) : ISink<JTriangle>
        where TSink : ISink<JTriangle>
    {
        public TSink Target = target;
        private readonly bool reverseWinding = transform.Determinant() < 0;

        public void Add(in JTriangle triangle)
        {
            JVector a = JVector.Transform(triangle.V0, transform) + offset;
            JVector b = JVector.Transform(triangle.V1, transform) + offset;
            JVector c = JVector.Transform(triangle.V2, transform) + offset;
            if (reverseWinding) (b, c) = (c, b);
            Target.Add(new JTriangle(a, b, c));
        }
    }

    /// <inheritdoc/>
    protected internal override void DebugDrawLocal<TSink>(ref TSink triangleSink, in DebugDrawSettings settings)
    {
        var sink = new TransformedSink<TSink>(triangleSink, transformation, translation);
        OriginalShape.DebugDrawLocal(ref sink, settings);
        triangleSink = sink.Target;
    }

    /// <summary>
    /// Creates a shape with a linear transformation followed by a translation.
    /// </summary>
    /// <param name="shape">The shape to transform.</param>
    /// <param name="translation">The translation component of the affine transform.</param>
    /// <param name="transform">The linear component of the affine transform.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="shape"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="translation"/> or <paramref name="transform"/> contains a non-finite value,
    /// or <paramref name="transform"/> is numerically singular or has a non-finite determinant.
    /// </exception>
    public TransformedShape(RigidBodyShape shape, in JVector translation, in JMatrix transform)
    {
        ArgumentNullException.ThrowIfNull(shape);

        OriginalShape = shape;
        this.translation = ArgumentCheck.Finite(translation, nameof(translation));
        SetTransformation(transform, nameof(transform));
    }

    /// <summary>
    /// Applies a translation to the shape, with no rotation or scaling.
    /// </summary>
    public TransformedShape(RigidBodyShape shape, JVector translation) :
        this(shape, translation, JMatrix.Identity)
    {
    }

    /// <summary>
    /// Creates a shape with rotation, scaling, or shear and no translation.
    /// </summary>
    /// <exception cref="ArgumentException">The transform is numerically singular or has a non-finite determinant.</exception>
    public TransformedShape(RigidBodyShape shape, JMatrix transform) :
        this(shape, JVector.Zero, transform)
    {
    }

    /// <summary>
    /// Gets the original shape that is being transformed.
    /// </summary>
    public RigidBodyShape OriginalShape { get; }

    /// <summary>
    /// Gets or sets the translation applied to the shape.
    /// </summary>
    public JVector Translation
    {
        get => translation;
        set
        {
            DebugCheck.IsFinite(value, nameof(value));
            translation = value;
            UpdateWorldBoundingBox();
        }
    }

    private void SetTransformation(in JMatrix transform, string paramName)
    {
        ArgumentCheck.Finite(transform, paramName);
        Real determinant = transform.Determinant();
        // The six products in Determinant can nearly cancel even for identical rows.
        // Bound rounding error relative to those terms so small scales remain valid.
        Real magnitude = MathR.Abs(transform.M11 * transform.M22 * transform.M33) +
                         MathR.Abs(transform.M12 * transform.M23 * transform.M31) +
                         MathR.Abs(transform.M13 * transform.M21 * transform.M32) +
                         MathR.Abs(transform.M31 * transform.M22 * transform.M13) +
                         MathR.Abs(transform.M32 * transform.M23 * transform.M11) +
                         MathR.Abs(transform.M33 * transform.M21 * transform.M12);
        Real tolerance = 8 * (Real.BitIncrement(1) - 1) * magnitude;
        if (!Real.IsFinite(determinant) || MathR.Abs(determinant) <= tolerance)
            throw new ArgumentException("The transformation must be numerically invertible.", paramName);

        transformation = transform;
        if (MathHelper.IsRotationMatrix(transformation))
        {
            JMatrix delta = transformation - JMatrix.Identity;
            type = MathHelper.UnsafeIsZero(ref delta) ? TransformationType.Identity : TransformationType.Rotation;
        }
        else
        {
            type = TransformationType.General;
        }

        UpdateWorldBoundingBox();
    }

    /// <summary>
    /// Gets or sets the linear transformation (rotation, scale, or shear) applied to the shape.
    /// </summary>
    /// <exception cref="ArgumentException">The transform is numerically singular or has a non-finite determinant.</exception>
    public JMatrix Transformation
    {
        get => transformation;
        set => SetTransformation(value, nameof(value));
    }

    /// <inheritdoc/>
    public override void SupportMap(in JVector direction, out JVector result)
    {
        if (type == TransformationType.Identity)
        {
            OriginalShape.SupportMap(direction, out result);
            result += translation;
        }
        else
        {
            JVector.TransposedTransform(direction, transformation, out JVector dir);
            OriginalShape.SupportMap(dir, out JVector sm);
            JVector.Transform(sm, transformation, out result);
            result += translation;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Forwards to the original shape. Under a scaling transformation the tolerance applies to the
    /// angle in the original shape's frame.
    /// </remarks>
    public override int SupportFeature(in JVector direction, Real tolerance, Span<JVector> vertices)
    {
        if (type == TransformationType.Identity)
        {
            int identityCount = OriginalShape.SupportFeature(direction, tolerance, vertices);
            for (int i = 0; i < identityCount; i++) vertices[i] += translation;
            return identityCount;
        }

        JVector.TransposedTransform(direction, transformation, out JVector dir);
        int count = OriginalShape.SupportFeature(dir, tolerance, vertices);

        for (int i = 0; i < count; i++)
        {
            JVector.Transform(vertices[i], transformation, out JVector transformed);
            vertices[i] = transformed + translation;
        }

        return count;
    }

    /// <inheritdoc/>
    public override void CalculateBoundingBox(in JQuaternion orientation, in JVector position, out JBoundingBox box)
    {
        if (type == TransformationType.General)
        {
            // just get the bounding box from the support map
            base.CalculateBoundingBox(orientation, position, out box);
        }
        else
        {
            JQuaternion quat = JQuaternion.CreateFromMatrix(transformation);
            OriginalShape.CalculateBoundingBox(orientation * quat,
                JVector.Transform(translation, orientation) + position, out box);
        }
    }

    /// <inheritdoc/>
    public override void GetCenter(out JVector point)
    {
        OriginalShape.GetCenter(out point);
        point = JVector.Transform(point, transformation) + translation;
    }

    /// <inheritdoc/>
    public override void CalculateMassInertia(out JSymmetricMatrix inertia, out JVector com, out Real mass)
    {
        OriginalShape.CalculateMassInertia(out JSymmetricMatrix originalInertia, out JVector originalCom, out mass);

        // The source inertia is about its local origin. Move it to the center of mass
        // before transforming, so an existing offset is not counted a second time.
        JSymmetricMatrix originalParallelAxis = mass *
            (JSymmetricMatrix.Identity * originalCom.LengthSquared() - JSymmetricMatrix.Outer(originalCom));
        JSymmetricMatrix centralInertia = originalInertia - originalParallelAxis;

        com = JVector.Transform(originalCom, transformation) + translation;

        Real det = MathR.Abs(transformation.Determinant());
        mass *= det;

        // The inertia tensor I is related to the second moment matrix C by: I = trace(C)·E - C
        // Under transformation T, the central second moment transforms as: C' = |det(T)| · T · C · Tᵀ
        // We recover C from I: C = (trace(I)/2)·E - I
        Real halfTrace = centralInertia.Trace() * (Real)0.5;
        JSymmetricMatrix secondMoment = halfTrace * JSymmetricMatrix.Identity - centralInertia;

        // Transform second moment matrix
        JSymmetricMatrix transformedSecondMoment = det * JSymmetricMatrix.Transform(secondMoment, transformation);

        // Convert back to inertia tensor
        inertia = transformedSecondMoment.Trace() * JSymmetricMatrix.Identity - transformedSecondMoment;

        // Move the transformed inertia from its center of mass to the local origin.
        JSymmetricMatrix pat = mass * (JSymmetricMatrix.Identity * com.LengthSquared() - JSymmetricMatrix.Outer(com));
        inertia += pat;
    }
}
