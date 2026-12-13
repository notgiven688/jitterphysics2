/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Jitter2.LinearMath;

/// <summary>
/// Represents a three-dimensional vector with components of type <see cref="Real"/>.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 3 * sizeof(Real))]
public partial struct JVector(Real x, Real y, Real z) : IEquatable<JVector>, IFormattable
{
    internal static JVector InternalZero;
    internal static JVector Arbitrary;

    [FieldOffset(0 * sizeof(Real))] public Real X = x;
    [FieldOffset(1 * sizeof(Real))] public Real Y = y;
    [FieldOffset(2 * sizeof(Real))] public Real Z = z;

    /// <summary>The zero vector (0, 0, 0).</summary>
    public static readonly JVector Zero;

    /// <summary>The unit vector along the X-axis (1, 0, 0).</summary>
    public static readonly JVector UnitX;

    /// <summary>The unit vector along the Y-axis (0, 1, 0).</summary>
    public static readonly JVector UnitY;

    /// <summary>The unit vector along the Z-axis (0, 0, 1).</summary>
    public static readonly JVector UnitZ;

    /// <summary>A vector with all components set to one (1, 1, 1).</summary>
    public static readonly JVector One;

    /// <summary>A vector with all components set to <see cref="Real.MinValue"/>.</summary>
    public static readonly JVector MinValue;

    /// <summary>A vector with all components set to <see cref="Real.MaxValue"/>.</summary>
    public static readonly JVector MaxValue;

    static JVector()
    {
        One = new JVector(1, 1, 1);
        Zero = new JVector(0, 0, 0);
        UnitX = new JVector(1, 0, 0);
        UnitY = new JVector(0, 1, 0);
        UnitZ = new JVector(0, 0, 1);
        MinValue = new JVector(Real.MinValue);
        MaxValue = new JVector(Real.MaxValue);
        Arbitrary = new JVector(1, 1, 1);
        InternalZero = Zero;
    }

    [Obsolete($"Do not use any longer.", true)]
    public void Set(Real x, Real y, Real z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    /// <summary>
    /// Creates a vector with all components set to the same value.
    /// </summary>
    /// <param name="xyz">The value for X, Y, and Z components.</param>
    public JVector(Real xyz) : this(xyz, xyz, xyz)
    {
    }

    /// <summary>Returns a writable reference to a component of this vector.</summary>
    /// <param name="index">Use 0 for X, 1 for Y, or 2 for Z.</param>
    /// <remarks>
    /// The index is unchecked. An invalid index can access memory outside the vector.
    /// Use the reference only while the vector's storage remains valid.
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public unsafe ref Real UnsafeGet(int index)
    {
        Real* ptr = (Real*)Unsafe.AsPointer(ref this);
        return ref ptr[index];
    }

    /// <summary>Gets or sets a component without checking the index.</summary>
    /// <param name="i">Use 0 for X, 1 for Y, or 2 for Z.</param>
    /// <remarks>Any other index can read or overwrite memory outside the vector.</remarks>
    public unsafe Real this[int i]
    {
        get
        {
            fixed (Real* ptr = &X)
            {
                return ptr[i];
            }
        }
        set
        {
            fixed (Real* ptr = &X)
            {
                ptr[i] = value;
            }
        }
    }

    /// <summary>
    /// Returns a string representation of the <see cref="JVector"/>.
    /// </summary>
    public readonly override string ToString() => ToString(null, null);

    /// <summary>Formats the components using the specified numeric format and the current culture.</summary>
    public readonly string ToString(string? format) => ToString(format, null);

    /// <summary>Formats the components using the specified numeric format and culture.</summary>
    /// <param name="format">A numeric format string, or null or empty to use the general format.</param>
    /// <param name="formatProvider">The format provider, or null to use the current culture.</param>
    public readonly string ToString(string? format, IFormatProvider? formatProvider)
    {
        return $"X={X.ToString(format, formatProvider)}, Y={Y.ToString(format, formatProvider)}, Z={Z.ToString(format, formatProvider)}";
    }

    public readonly override bool Equals(object? obj)
    {
        return obj is JVector other && Equals(other);
    }

    public static bool operator ==(JVector value1, JVector value2)
    {
        return value1.X == value2.X && value1.Y == value2.Y && value1.Z == value2.Z;
    }

    public static bool operator !=(JVector value1, JVector value2)
    {
        if (value1.X == value2.X && value1.Y == value2.Y)
        {
            return value1.Z != value2.Z;
        }

        return true;
    }

    /// <summary>
    /// Returns a vector containing the minimum components of the specified vectors.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <returns>A vector with the minimum of each component.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Min(in JVector value1, in JVector value2)
    {
        Min(value1, value2, out JVector result);
        return result;
    }

    /// <summary>
    /// Returns a vector containing the minimum components of the specified vectors.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <param name="result">Output: A vector with the minimum of each component.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Min(in JVector value1, in JVector value2, out JVector result)
    {
        result.X = value1.X < value2.X ? value1.X : value2.X;
        result.Y = value1.Y < value2.Y ? value1.Y : value2.Y;
        result.Z = value1.Z < value2.Z ? value1.Z : value2.Z;
    }

    /// <summary>
    /// Returns a vector containing the maximum components of the specified vectors.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <returns>A vector with the maximum of each component.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Max(in JVector value1, in JVector value2)
    {
        Max(value1, value2, out JVector result);
        return result;
    }

    /// <summary>
    /// Returns a vector containing the maximum components of the specified vectors.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <param name="result">Output: A vector with the maximum of each component.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Max(in JVector value1, in JVector value2, out JVector result)
    {
        result.X = value1.X > value2.X ? value1.X : value2.X;
        result.Y = value1.Y > value2.Y ? value1.Y : value2.Y;
        result.Z = value1.Z > value2.Z ? value1.Z : value2.Z;
    }

    /// <summary>
    /// Returns a vector containing the absolute values of the components of the specified vector.
    /// </summary>
    /// <param name="value1">The input vector.</param>
    /// <returns>A vector with absolute values of each component.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Abs(in JVector value1)
    {
        return new JVector(MathR.Abs(value1.X), MathR.Abs(value1.Y), MathR.Abs(value1.Z));
    }

    /// <summary>
    /// Returns the maximum absolute value among the vector's components.
    /// </summary>
    /// <param name="value1">The input vector.</param>
    /// <returns>The maximum of |X|, |Y|, and |Z|.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Real MaxAbs(in JVector value1)
    {
        JVector abs = Abs(value1);
        return MathR.Max(MathR.Max(abs.X, abs.Y), abs.Z);
    }

    /// <summary>
    /// Calculates <c>matrix * vector</c> (multiplying matrix by column vector).
    /// </summary>
    /// <param name="vector">The column vector.</param>
    /// <param name="matrix">The matrix.</param>
    /// <returns>The transformed vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Transform(in JVector vector, in JMatrix matrix)
    {
        Transform(vector, matrix, out JVector result);
        return result;
    }

    /// <summary>
    /// Calculates <c>matrix * vector</c> using a symmetric matrix without expanding its storage.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Transform(in JVector vector, in JSymmetricMatrix matrix)
    {
        Transform(vector, matrix, out JVector result);
        return result;
    }

    /// <summary>
    /// Calculates <c>matrix * vector</c> using a symmetric matrix without expanding its storage.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transform(in JVector vector, in JSymmetricMatrix matrix, out JVector result)
    {
        Real x = vector.X * matrix.M11 + vector.Y * matrix.M12 + vector.Z * matrix.M13;
        Real y = vector.X * matrix.M12 + vector.Y * matrix.M22 + vector.Z * matrix.M23;
        Real z = vector.X * matrix.M13 + vector.Y * matrix.M23 + vector.Z * matrix.M33;

        result.X = x;
        result.Y = y;
        result.Z = z;
    }

    /// <summary>
    /// Transforms the vector by a quaternion rotation.
    /// </summary>
    /// <param name="vector">The vector to transform.</param>
    /// <param name="quat">The unit quaternion representing the rotation.</param>
    /// <returns>The rotated vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Transform(in JVector vector, in JQuaternion quat)
    {
        Transform(vector, quat, out JVector result);
        return result;
    }

    /// <summary>
    /// Calculates <c>matrixᵀ * vector</c> (multiplying transposed matrix by column vector).
    /// </summary>
    /// <param name="vector">The column vector.</param>
    /// <param name="matrix">The matrix (transposed during operation).</param>
    /// <returns>The transformed vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector TransposedTransform(in JVector vector, in JMatrix matrix)
    {
        TransposedTransform(vector, matrix, out JVector result);
        return result;
    }

    /// <summary>
    /// Transforms the vector by the conjugate of a quaternion (inverse rotation for unit quaternions).
    /// </summary>
    /// <param name="vector">The vector to transform.</param>
    /// <param name="quat">The quaternion (conjugated during operation).</param>
    /// <returns>The inversely rotated vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector ConjugatedTransform(in JVector vector, in JQuaternion quat)
    {
        ConjugatedTransform(vector, quat, out JVector result);
        return result;
    }

    /// <summary>
    /// Calculates <c>matrix * vector</c> (multiplying matrix by column vector).
    /// </summary>
    /// <param name="vector">The column vector.</param>
    /// <param name="matrix">The matrix.</param>
    /// <param name="result">Output: The transformed vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transform(in JVector vector, in JMatrix matrix, out JVector result)
    {
        Real num0 = vector.X * matrix.M11 + vector.Y * matrix.M12 + vector.Z * matrix.M13;
        Real num1 = vector.X * matrix.M21 + vector.Y * matrix.M22 + vector.Z * matrix.M23;
        Real num2 = vector.X * matrix.M31 + vector.Y * matrix.M32 + vector.Z * matrix.M33;

        result.X = num0;
        result.Y = num1;
        result.Z = num2;
    }

    /// <summary>
    /// Calculates <c>matrixᵀ * vector</c> (multiplying transposed matrix by column vector).
    /// </summary>
    /// <param name="vector">The column vector.</param>
    /// <param name="matrix">The matrix (transposed during operation).</param>
    /// <param name="result">Output: The transformed vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void TransposedTransform(in JVector vector, in JMatrix matrix, out JVector result)
    {
        Real num0 = vector.X * matrix.M11 + vector.Y * matrix.M21 + vector.Z * matrix.M31;
        Real num1 = vector.X * matrix.M12 + vector.Y * matrix.M22 + vector.Z * matrix.M32;
        Real num2 = vector.X * matrix.M13 + vector.Y * matrix.M23 + vector.Z * matrix.M33;

        result.X = num0;
        result.Y = num1;
        result.Z = num2;
    }

    /// <summary>
    /// Transforms the vector by a quaternion rotation.
    /// </summary>
    /// <param name="vector">The vector to transform.</param>
    /// <param name="quaternion">The unit quaternion representing the rotation.</param>
    /// <param name="result">Output: The rotated vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Transform(in JVector vector, in JQuaternion quaternion, out JVector result)
    {
        Real num0 = (Real)2.0 * (quaternion.Y * vector.Z - quaternion.Z * vector.Y);
        Real num1 = (Real)2.0 * (quaternion.Z * vector.X - quaternion.X * vector.Z);
        Real num2 = (Real)2.0 * (quaternion.X * vector.Y - quaternion.Y * vector.X);

        Real num00 = quaternion.Y * num2 - quaternion.Z * num1;
        Real num11 = quaternion.Z * num0 - quaternion.X * num2;
        Real num22 = quaternion.X * num1 - quaternion.Y * num0;

        result.X = vector.X + quaternion.W * num0 + num00;
        result.Y = vector.Y + quaternion.W * num1 + num11;
        result.Z = vector.Z + quaternion.W * num2 + num22;
    }

    /// <summary>
    /// Transforms the vector by the conjugate of a unit quaternion (inverse rotation).
    /// </summary>
    /// <param name="vector">The vector to transform.</param>
    /// <param name="quaternion">The quaternion (conjugated during operation).</param>
    /// <param name="result">Output: The inversely rotated vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void ConjugatedTransform(in JVector vector, in JQuaternion quaternion, out JVector result)
    {
        Real num0 = (Real)2.0 * (quaternion.Z * vector.Y - quaternion.Y * vector.Z);
        Real num1 = (Real)2.0 * (quaternion.X * vector.Z - quaternion.Z * vector.X);
        Real num2 = (Real)2.0 * (quaternion.Y * vector.X - quaternion.X * vector.Y);

        Real num00 = quaternion.Z * num1 - quaternion.Y * num2;
        Real num11 = quaternion.X * num2 - quaternion.Z * num0;
        Real num22 = quaternion.Y * num0 - quaternion.X * num1;

        result.X = vector.X + quaternion.W * num0 + num00;
        result.Y = vector.Y + quaternion.W * num1 + num11;
        result.Z = vector.Z + quaternion.W * num2 + num22;
    }

    /// <summary>
    /// Calculates the outer product (tensor product) of two vectors.
    /// </summary>
    /// <remarks>
    /// Result is the matrix <c>u * vᵀ</c>.
    /// </remarks>
    /// <param name="u">The first vector.</param>
    /// <param name="v">The second vector.</param>
    /// <returns>A 3x3 matrix representing the outer product.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JMatrix Outer(in JVector u, in JVector v)
    {
        JMatrix result;
        result.M11 = u.X * v.X;
        result.M12 = u.X * v.Y;
        result.M13 = u.X * v.Z;
        result.M21 = u.Y * v.X;
        result.M22 = u.Y * v.Y;
        result.M23 = u.Y * v.Z;
        result.M31 = u.Z * v.X;
        result.M32 = u.Z * v.Y;
        result.M33 = u.Z * v.Z;
        return result;
    }

    /// <summary>
    /// Calculates the dot product of two vectors (<c>u · v</c>).
    /// </summary>
    /// <param name="vector1">The first vector.</param>
    /// <param name="vector2">The second vector.</param>
    /// <returns>The dot product.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Real Dot(in JVector vector1, in JVector vector2)
    {
        return vector1.X * vector2.X + vector1.Y * vector2.Y + vector1.Z * vector2.Z;
    }

    /// <summary>
    /// Adds two vectors.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <returns>The sum of the two vectors.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Add(in JVector value1, in JVector value2)
    {
        Add(value1, value2, out JVector result);
        return result;
    }

    /// <summary>
    /// Adds two vectors.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <param name="result">Output: The sum of the two vectors.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Add(in JVector value1, in JVector value2, out JVector result)
    {
        result.X = value1.X + value2.X;
        result.Y = value1.Y + value2.Y;
        result.Z = value1.Z + value2.Z;
    }

    /// <summary>
    /// Subtracts the second vector from the first.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <returns>The difference of the two vectors.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Subtract(JVector value1, JVector value2)
    {
        Subtract(value1, value2, out JVector result);
        return result;
    }

    /// <summary>
    /// Subtracts the second vector from the first.
    /// </summary>
    /// <param name="value1">The first vector.</param>
    /// <param name="value2">The second vector.</param>
    /// <param name="result">Output: The difference of the two vectors.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Subtract(in JVector value1, in JVector value2, out JVector result)
    {
        Real num0 = value1.X - value2.X;
        Real num1 = value1.Y - value2.Y;
        Real num2 = value1.Z - value2.Z;

        result.X = num0;
        result.Y = num1;
        result.Z = num2;
    }

    /// <summary>
    /// Calculates the cross product of two vectors (<c>u × v</c>).
    /// </summary>
    /// <param name="vector1">The first vector.</param>
    /// <param name="vector2">The second vector.</param>
    /// <returns>The cross product.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Cross(in JVector vector1, in JVector vector2)
    {
        Cross(vector1, vector2, out JVector result);
        return result;
    }

    /// <summary>
    /// Calculates the cross product of two vectors (<c>u × v</c>).
    /// </summary>
    /// <param name="vector1">The first vector.</param>
    /// <param name="vector2">The second vector.</param>
    /// <param name="result">Output: The cross product.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Cross(in JVector vector1, in JVector vector2, out JVector result)
    {
        Real num0 = vector1.Y * vector2.Z - vector1.Z * vector2.Y;
        Real num1 = vector1.Z * vector2.X - vector1.X * vector2.Z;
        Real num2 = vector1.X * vector2.Y - vector1.Y * vector2.X;

        result.X = num0;
        result.Y = num1;
        result.Z = num2;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly override int GetHashCode() => HashCode.Combine(X, Y, Z);

    [Obsolete($"Use static {nameof(NegateInPlace)} instead.", true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Negate()
    {
        X = -X;
        Y = -Y;
        Z = -Z;
    }

    /// <summary>
    /// Negates the vector in-place.
    /// </summary>
    /// <param name="vector">The vector to negate.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void NegateInPlace(ref JVector vector)
    {
        vector.X = -vector.X;
        vector.Y = -vector.Y;
        vector.Z = -vector.Z;
    }

    /// <summary>
    /// Returns a negated copy of the vector.
    /// </summary>
    /// <param name="value">The vector to negate.</param>
    /// <returns>The negated vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Negate(in JVector value)
    {
        Negate(value, out JVector result);
        return result;
    }

    /// <summary>
    /// Returns a negated copy of the vector.
    /// </summary>
    /// <param name="value">The vector to negate.</param>
    /// <param name="result">Output: The negated vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Negate(in JVector value, out JVector result)
    {
        Real num0 = -value.X;
        Real num1 = -value.Y;
        Real num2 = -value.Z;

        result.X = num0;
        result.Y = num1;
        result.Z = num2;
    }

    /// <summary>
    /// Returns a normalized unit vector.
    /// </summary>
    /// <param name="value">The vector to normalize.</param>
    /// <returns>The normalized unit vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Normalize(in JVector value)
    {
        Normalize(value, out JVector result);
        return result;
    }

    /// <summary>
    /// Normalizes <paramref name="value"/>; returns <see cref="JVector.Zero"/> when its squared-length is below <paramref name="epsilonSquared"/>.
    /// </summary>
    /// <param name="value">Vector to normalize.</param>
    /// <param name="epsilonSquared">Cut-off for <c>‖value‖²</c>; default is <c>1 × 10⁻¹⁶</c>.</param>
    /// <returns>Unit vector or zero.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector NormalizeSafe(in JVector value, Real epsilonSquared = (Real)1e-16)
    {
        Real len2 = value.X * value.X + value.Y * value.Y + value.Z * value.Z;
        if (len2 < epsilonSquared) return JVector.Zero;

        return ((Real)1.0 / MathR.Sqrt(len2)) * value;
    }

    [Obsolete($"In-place Normalize() is deprecated; " +
              $"use the static {nameof(JVector.Normalize)} method or {nameof(JVector.NormalizeInPlace)}.", true)]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void Normalize()
    {
        Real lengthSquared = X * X + Y * Y + Z * Z;
        Real invLength = (Real)1.0 / MathR.Sqrt(lengthSquared);
        X *= invLength;
        Y *= invLength;
        Z *= invLength;
    }

    /// <summary>
    /// Normalizes the vector in-place.
    /// </summary>
    /// <param name="toNormalize">The vector to normalize.</param>
    public static void NormalizeInPlace(ref JVector toNormalize)
    {
        Real lengthSquared = toNormalize.LengthSquared();
        Real invLength = (Real)1.0 / MathR.Sqrt(lengthSquared);
        toNormalize.X *= invLength;
        toNormalize.Y *= invLength;
        toNormalize.Z *= invLength;
    }

    /// <summary>
    /// Returns a normalized unit vector.
    /// </summary>
    /// <param name="value">The vector to normalize.</param>
    /// <param name="result">Output: The normalized unit vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Normalize(in JVector value, out JVector result)
    {
        Real num2 = value.X * value.X + value.Y * value.Y + value.Z * value.Z;
        Real num = (Real)1.0 / MathR.Sqrt(num2);
        result.X = value.X * num;
        result.Y = value.Y * num;
        result.Z = value.Z * num;
    }

    /// <summary>
    /// Calculates the squared length of the vector (<c>‖v‖²</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly Real LengthSquared()
    {
        return X * X + Y * Y + Z * Z;
    }

    /// <summary>
    /// Calculates the length of the vector (<c>‖v‖</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly Real Length()
    {
        return MathR.Sqrt(X * X + Y * Y + Z * Z);
    }

    /// <summary>
    /// Swaps the values of two vectors.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Swap(ref JVector vector1, ref JVector vector2)
    {
        (vector2, vector1) = (vector1, vector2);
    }

    /// <summary>
    /// Multiplies a vector by a scalar.
    /// </summary>
    /// <param name="value1">The vector.</param>
    /// <param name="scaleFactor">The scalar factor.</param>
    /// <returns>The scaled vector.</returns>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Multiply(in JVector value1, Real scaleFactor)
    {
        Multiply(value1, scaleFactor, out JVector result);
        return result;
    }

    /// <summary>Multiplies two vectors component-wise.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector Multiply(in JVector value1, in JVector value2)
    {
        return new JVector(value1.X * value2.X, value1.Y * value2.Y, value1.Z * value2.Z);
    }

    /// <summary>
    /// Multiplies a vector by a scalar.
    /// </summary>
    /// <param name="value1">The vector.</param>
    /// <param name="scaleFactor">The scalar factor.</param>
    /// <param name="result">Output: The scaled vector.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Multiply(in JVector value1, Real scaleFactor, out JVector result)
    {
        result.X = value1.X * scaleFactor;
        result.Y = value1.Y * scaleFactor;
        result.Z = value1.Z * scaleFactor;
    }

    /// <summary>
    /// Calculates the cross product of two vectors (<c>u × v</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator %(in JVector vector1, in JVector vector2)
    {
        JVector result;
        result.X = vector1.Y * vector2.Z - vector1.Z * vector2.Y;
        result.Y = vector1.Z * vector2.X - vector1.X * vector2.Z;
        result.Z = vector1.X * vector2.Y - vector1.Y * vector2.X;
        return result;
    }

    /// <summary>
    /// Calculates the dot product of two vectors (<c>u · v</c>).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Real operator *(in JVector vector1, in JVector vector2)
    {
        return vector1.X * vector2.X + vector1.Y * vector2.Y + vector1.Z * vector2.Z;
    }

    /// <summary>
    /// Multiplies a vector by a scalar.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator *(in JVector value1, Real value2)
    {
        JVector result;
        result.X = value1.X * value2;
        result.Y = value1.Y * value2;
        result.Z = value1.Z * value2;
        return result;
    }

    /// <summary>
    /// Multiplies a vector by a scalar.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator *(Real value1, in JVector value2)
    {
        JVector result;
        result.X = value2.X * value1;
        result.Y = value2.Y * value1;
        result.Z = value2.Z * value1;
        return result;
    }

    /// <summary>
    /// Subtracts the second vector from the first.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator -(in JVector value1, in JVector value2)
    {
        JVector result;
        result.X = value1.X - value2.X;
        result.Y = value1.Y - value2.Y;
        result.Z = value1.Z - value2.Z;
        return result;
    }

    /// <summary>
    /// Negates the vector.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator -(in JVector left)
    {
        return Multiply(left, -(Real)1.0);
    }

    /// <summary>
    /// Returns the vector itself.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator +(in JVector left)
    {
        return left;
    }

    /// <summary>
    /// Adds two vectors.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static JVector operator +(in JVector value1, in JVector value2)
    {
        JVector result;
        result.X = value1.X + value2.X;
        result.Y = value1.Y + value2.Y;
        result.Z = value1.Z + value2.Z;

        return result;
    }

    public readonly bool Equals(JVector other)
    {
        return X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
    }
}
