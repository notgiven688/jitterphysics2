/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections.Generic;
using Jitter2.Dynamics;
using Jitter2.LinearMath;

namespace Jitter2.Collision.Shapes;

/// <summary>
/// Represents a triangle shape defined by a reference to a <see cref="TriangleMesh"/> and an index.
/// </summary>
public class TriangleShape : RigidBodyShape
{
    /// <summary>
    /// The triangle mesh to which this triangle belongs.
    /// </summary>
    public readonly TriangleMesh Mesh;

    /// <summary>
    /// The index representing the position of the triangle within the mesh.
    /// </summary>
    public readonly int Index;

    /// <inheritdoc/>
    protected internal override void DebugDrawLocal<TSink>(ref TSink triangleSink, in DebugDrawSettings settings)
    {
        ref readonly var triangle = ref Mesh.Indices[Index];
        triangleSink.Add(new JTriangle(Mesh.Vertices[triangle.IndexA],
            Mesh.Vertices[triangle.IndexB], Mesh.Vertices[triangle.IndexC]));
    }

    /// <summary>
    /// Initializes a new instance of the TriangleShape class.
    /// </summary>
    /// <param name="mesh">The triangle mesh to which this triangle belongs.</param>
    /// <param name="index">The index representing the position of the triangle within the mesh.</param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="mesh"/> is <c>null</c>.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="index"/> is negative or greater than or equal to the number of triangles in the mesh.
    /// </exception>
    public TriangleShape(TriangleMesh mesh, int index)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, mesh.Indices.Length);

        Mesh = mesh;
        Index = index;

        UpdateWorldBoundingBox();
    }

    /// <summary>
    /// Creates one shape for each triangle in the mesh.
    /// </summary>
    public static IEnumerable<TriangleShape> CreateAllShapes(TriangleMesh mesh)
    {
        for (int index = 0; index < mesh.Indices.Length; index++)
        {
            yield return new TriangleShape(mesh, index);
        }
    }

    /// <exception cref="NotSupportedException">
    /// Always thrown because a triangle has no volume and therefore no mass properties.
    /// </exception>
    public override void CalculateMassInertia(out JSymmetricMatrix inertia, out JVector com, out Real mass)
    {
        throw new NotSupportedException($"{nameof(TriangleShape)} has no mass properties. " +
                                        $"If you encounter this while calling RigidBody.AddShape, " +
                                        $"call AddShape with massInertiaMode set to {nameof(MassInertiaUpdateMode.Preserve)}.");
    }

    /// <summary>
    /// Gets the vertices transformed by the attached rigid body. If the shape is unattached,
    /// returns the mesh vertices without a world transform.
    /// </summary>
    /// <param name="a">The transformed coordinate of the first vertex.</param>
    /// <param name="b">The transformed coordinate of the second vertex.</param>
    /// <param name="c">The transformed coordinate of the third vertex.</param>
    public void GetWorldVertices(out JVector a, out JVector b, out JVector c)
    {
        ref readonly var triangle = ref Mesh.Indices[Index];
        a = Mesh.Vertices[triangle.IndexA];
        b = Mesh.Vertices[triangle.IndexB];
        c = Mesh.Vertices[triangle.IndexC];

        if (RigidBody == null) return;

        ref JQuaternion orientation = ref RigidBody.Data.Orientation;
        ref JVector position = ref RigidBody.Data.Position;

        JVector.Transform(a, orientation, out a);
        JVector.Transform(b, orientation, out b);
        JVector.Transform(c, orientation, out c);

        a += position;
        b += position;
        c += position;
    }

    /// <inheritdoc/>
    public override void CalculateBoundingBox(in JQuaternion orientation, in JVector position, out JBoundingBox box)
    {
        const Real extraMargin = (Real)0.01;

        ref readonly var triangle = ref Mesh.Indices[Index];
        var a = Mesh.Vertices[triangle.IndexA];
        var b = Mesh.Vertices[triangle.IndexB];
        var c = Mesh.Vertices[triangle.IndexC];

        JVector.Transform(a, orientation, out a);
        JVector.Transform(b, orientation, out b);
        JVector.Transform(c, orientation, out c);

        box = JBoundingBox.SmallBox;

        JBoundingBox.AddPointInPlace(ref box, a);
        JBoundingBox.AddPointInPlace(ref box, b);
        JBoundingBox.AddPointInPlace(ref box, c);

        // prevent a degenerate bounding box
        JVector extra = new JVector(extraMargin);
        box.Min += position - extra;
        box.Max += position + extra;
    }

    /// <inheritdoc/>
    /// <remarks>Back-facing triangles are culled.</remarks>
    public override bool LocalRayCast(in JVector origin, in JVector direction, out JVector normal, out Real lambda)
    {
        ref readonly var meshTriangle = ref Mesh.Indices[Index];

        var triangle = new JTriangle(Mesh.Vertices[meshTriangle.IndexA],
            Mesh.Vertices[meshTriangle.IndexB], Mesh.Vertices[meshTriangle.IndexC]);

        if (triangle.RayIntersect(origin, direction, JTriangle.CullMode.BackFacing, out normal, out lambda) &&
            lambda >= (Real)0.0) return true;

        // RayIntersect tests the whole line, so a hit behind the origin is a miss for a ray.
        normal = JVector.Zero;
        lambda = Real.MaxValue;
        return false;
    }

    /// <inheritdoc/>
    public override void GetCenter(out JVector point)
    {
        ref readonly var triangle = ref Mesh.Indices[Index];

        JVector a = Mesh.Vertices[triangle.IndexA];
        JVector b = Mesh.Vertices[triangle.IndexB];
        JVector c = Mesh.Vertices[triangle.IndexC];

        point = (Real)(1.0 / 3.0) * (a + b + c);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Returns the face near either face normal, otherwise the supporting edge requiring
    /// the least tilt within the tolerance, or just the highest vertex.
    /// </remarks>
    public override int SupportFeature(in JVector direction, Real tolerance, Span<JVector> vertices)
    {
        ref readonly var triangle = ref Mesh.Indices[Index];

        JVector a = Mesh.Vertices[triangle.IndexA];
        JVector b = Mesh.Vertices[triangle.IndexB];
        JVector c = Mesh.Vertices[triangle.IndexC];

        // On a thin triangle both long edges can be nearly perpendicular to the
        // direction even when the face is far from perpendicular.
        Real toleranceSq = tolerance * tolerance * direction.LengthSquared();
        if ((triangle.Normal % direction).LengthSquared() <= toleranceSq)
        {
            vertices[0] = a;
            vertices[1] = b;
            vertices[2] = c;
            return 3;
        }

        // Put the highest vertex first, then compare the tilt to its two incident edges.
        Real db = JVector.Dot(b - a, direction);
        Real dc = JVector.Dot(c - a, direction);
        if (db > 0 && db >= dc) (a, b) = (b, a);
        else if (dc > 0) (a, c) = (c, a);

        vertices[0] = a;
        Real ab = ProjectionSquared(b - a, direction);
        Real ac = ProjectionSquared(c - a, direction);
        if (MathR.Min(ab, ac) > toleranceSq) return 1;

        vertices[1] = ab <= ac ? b : c;
        return 2;

        static Real ProjectionSquared(in JVector edge, in JVector direction)
        {
            Real dot = JVector.Dot(edge, direction);
            return dot * dot / edge.LengthSquared();
        }
    }

    /// <inheritdoc/>
    public override void SupportMap(in JVector direction, out JVector result)
    {
        ref readonly var triangle = ref Mesh.Indices[Index];

        JVector a = Mesh.Vertices[triangle.IndexA];
        JVector b = Mesh.Vertices[triangle.IndexB];
        JVector c = Mesh.Vertices[triangle.IndexC];

        Real min = JVector.Dot(a, direction);
        Real dot = JVector.Dot(b, direction);

        result = a;

        if (dot > min)
        {
            min = dot;
            result = b;
        }

        dot = JVector.Dot(c, direction);

        if (dot > min)
        {
            result = c;
        }
    }
}
