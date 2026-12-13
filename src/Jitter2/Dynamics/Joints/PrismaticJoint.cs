/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.LinearMath;

namespace Jitter2.Dynamics.Constraints;

/// <summary>
/// Allows two bodies to slide along an axis, with optional distance limits and a motor or servo.
/// Relative rotation can be locked or allowed around the sliding axis.
/// </summary>
public class PrismaticJoint : Joint
{
    /// <summary>The first body connected by the joint.</summary>
    public RigidBody Body1 { get; private set; }
    /// <summary>The second body connected by the joint.</summary>
    public RigidBody Body2 { get; private set; }

    /// <summary>Constrains the anchors to slide along the joint axis within the specified limits.</summary>
    public PointOnLine Slider { get; }

    /// <summary>Locks relative rotation for a pinned joint. Otherwise null.</summary>
    public FixedAngle? FixedAngle { get; }
    /// <summary>Allows rotation about the sliding axis for an unpinned joint. Otherwise null.</summary>
    public HingeAngle? HingeAngle { get; }
    /// <summary>Drives relative velocity when <see cref="JointDrive.Motor"/> is selected. Otherwise null.</summary>
    public LinearMotor? Motor { get; }
    /// <summary>Drives the joint toward its target when <see cref="JointDrive.Servo"/> is selected. Otherwise null.</summary>
    public LinearAxisServo? Servo { get; }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis) :
        this(world, body1, body2, center, axis, LinearLimit.Full, JointDrive.None)
    {
    }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis,
        bool pinned) : this(world, body1, body2, center, axis, LinearLimit.Full, JointDrive.None, pinned)
    {
    }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis,
        LinearLimit limit) : this(world, body1, body2, center, axis, limit, JointDrive.None)
    {
    }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis,
        LinearLimit limit, bool pinned) : this(world, body1, body2, center, axis, limit, JointDrive.None, pinned)
    {
    }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis,
        JointDrive drive, bool pinned = true) : this(world, body1, body2, center, axis, LinearLimit.Full, drive, pinned)
    {
    }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    [Obsolete("Use the overload accepting JointDrive instead of hasMotor.")]
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis,
        bool pinned = true, bool hasMotor = false) :
        this(world, body1, body2, center, axis, LinearLimit.Full,
            hasMotor ? JointDrive.Motor : JointDrive.None, pinned)
    {
    }

    /// <inheritdoc cref="PrismaticJoint(World, RigidBody, RigidBody, JVector, JVector, LinearLimit, JointDrive, bool)"/>
    [Obsolete("Use the overload accepting JointDrive instead of hasMotor.")]
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis, LinearLimit limit,
        bool pinned = true, bool hasMotor = false) :
        this(world, body1, body2, center, axis, limit,
            hasMotor ? JointDrive.Motor : JointDrive.None, pinned)
    {
    }

    /// <summary>
    /// Initializes a new prismatic joint.
    /// </summary>
    /// <param name="world">The world containing both bodies.</param>
    /// <param name="body1">The first body.</param>
    /// <param name="body2">The second body.</param>
    /// <param name="center">The joint center in world space.</param>
    /// <param name="axis">The sliding axis in world space.</param>
    /// <param name="limit">Allowed displacement along the sliding axis.</param>
    /// <param name="pinned">If true, locks relative rotation; otherwise allows rotation around the sliding axis.</param>
    /// <param name="drive">The optional drive. Motor and servo force default to zero.</param>
    /// <exception cref="ArgumentOutOfRangeException">The drive selection is invalid.</exception>
    /// <exception cref="ArgumentException">
    /// The anchor is non-finite or a limit is NaN.
    /// The axis must have a finite squared length greater than 1e-12.
    /// The bodies must be distinct and belong to <paramref name="world"/>.
    /// </exception>
    public PrismaticJoint(World world, RigidBody body1, RigidBody body2, JVector center, JVector axis, LinearLimit limit,
        JointDrive drive, bool pinned = true)
    {
        Body1 = body1;
        Body2 = body2;

        ArgumentCheck.Finite(center, nameof(center));
        ArgumentCheck.NonZero(axis, nameof(axis));
        ArgumentCheck.NotNaN(limit.From, nameof(limit.From));
        ArgumentCheck.NotNaN(limit.To, nameof(limit.To));
        if (drive is not (JointDrive.None or JointDrive.Motor or JointDrive.Servo))
            throw new ArgumentOutOfRangeException(nameof(drive));

        JVector.NormalizeInPlace(ref axis);

        Slider = world.CreateConstraint<PointOnLine>(body1, body2);
        Slider.Initialize(axis, center, center, limit);
        Register(Slider);

        if (pinned)
        {
            FixedAngle = world.CreateConstraint<FixedAngle>(body1, body2);
            FixedAngle.Initialize();
            Register(FixedAngle);
        }
        else
        {
            HingeAngle = world.CreateConstraint<HingeAngle>(body1, body2);
            HingeAngle.Initialize(axis, AngularLimit.Full);
            Register(HingeAngle);
        }

        if (drive == JointDrive.Motor)
        {
            Motor = world.CreateConstraint<LinearMotor>(body1, body2);
            Motor.Initialize(axis, axis);
            Register(Motor);
        }
        else if (drive == JointDrive.Servo)
        {
            Servo = world.CreateConstraint<LinearAxisServo>(body1, body2);
            Servo.Initialize(axis, center, center);
            Register(Servo);
        }
    }
}
