/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using Jitter2.LinearMath;

namespace Jitter2.Dynamics.Constraints;

/// <summary>
/// Connects two bodies at a shared anchor, allowing relative rotation around one axis.
/// Supports angular limits and an optional motor or servo.
/// </summary>
public class HingeJoint : Joint
{
    /// <summary>The first body connected by the joint.</summary>
    public RigidBody Body1 { get; private set; }
    /// <summary>The second body connected by the joint.</summary>
    public RigidBody Body2 { get; private set; }

    /// <summary>Constrains rotation to the hinge axis and enforces the angular limits.</summary>
    public HingeAngle HingeAngle { get; }
    /// <summary>Keeps the two anchor points together.</summary>
    public BallSocket BallSocket { get; }
    /// <summary>Drives relative velocity when <see cref="JointDrive.Motor"/> is selected. Otherwise null.</summary>
    public AngularMotor? Motor { get; }
    /// <summary>Drives the joint toward its target when <see cref="JointDrive.Servo"/> is selected. Otherwise null.</summary>
    public TwistServo? Servo { get; }

    /// <inheritdoc cref="HingeJoint(World, RigidBody, RigidBody, JVector, JVector, AngularLimit, JointDrive)"/>
    public HingeJoint(World world, RigidBody body1, RigidBody body2, JVector hingeCenter, JVector hingeAxis,
        JointDrive drive = JointDrive.None) :
        this(world, body1, body2, hingeCenter, hingeAxis, AngularLimit.Full, drive)
    {
    }

    /// <summary>
    /// Initializes a new hinge joint.
    /// </summary>
    /// <param name="world">The world containing both bodies.</param>
    /// <param name="body1">The first body.</param>
    /// <param name="body2">The second body.</param>
    /// <param name="hingeCenter">The shared anchor point in world space.</param>
    /// <param name="hingeAxis">The rotation axis in world space.</param>
    /// <param name="angle">Allowed rotation relative to the initial pose.</param>
    /// <param name="drive">The optional drive. Motor and servo torque default to zero.</param>
    /// <exception cref="ArgumentOutOfRangeException">The drive selection is invalid.</exception>
    /// <exception cref="ArgumentException">
    /// The anchor or an angular limit is non-finite.
    /// The axis must have a finite squared length greater than 1e-12.
    /// The bodies must be distinct and belong to <paramref name="world"/>.
    /// </exception>
    public HingeJoint(World world, RigidBody body1, RigidBody body2, JVector hingeCenter, JVector hingeAxis,
        AngularLimit angle, JointDrive drive = JointDrive.None)
    {
        Body1 = body1;
        Body2 = body2;

        ArgumentCheck.Finite(hingeCenter, nameof(hingeCenter));
        ArgumentCheck.NonZero(hingeAxis, nameof(hingeAxis));
        ArgumentCheck.Finite(angle.From, nameof(angle));
        ArgumentCheck.Finite(angle.To, nameof(angle));
        if (drive is not (JointDrive.None or JointDrive.Motor or JointDrive.Servo))
            throw new ArgumentOutOfRangeException(nameof(drive));

        JVector.NormalizeInPlace(ref hingeAxis);

        HingeAngle = world.CreateConstraint<HingeAngle>(body1, body2);
        HingeAngle.Initialize(hingeAxis, angle);
        Register(HingeAngle);

        BallSocket = world.CreateConstraint<BallSocket>(body1, body2);
        BallSocket.Initialize(hingeCenter);
        Register(BallSocket);

        if (drive == JointDrive.Motor)
        {
            Motor = world.CreateConstraint<AngularMotor>(body1, body2);
            Motor.Initialize(hingeAxis);
            Register(Motor);
        }
        else if (drive == JointDrive.Servo)
        {
            Servo = world.CreateConstraint<TwistServo>(body1, body2);
            Servo.Initialize(hingeAxis);
            Register(Servo);
        }
    }

    /// <inheritdoc cref="HingeJoint(World, RigidBody, RigidBody, JVector, JVector, AngularLimit, JointDrive)"/>
    [Obsolete("Use the overload accepting JointDrive instead of hasMotor.")]
    public HingeJoint(World world, RigidBody body1, RigidBody body2, JVector hingeCenter, JVector hingeAxis,
        AngularLimit angle, bool hasMotor) :
        this(world, body1, body2, hingeCenter, hingeAxis, angle, hasMotor ? JointDrive.Motor : JointDrive.None)
    {
    }

    /// <inheritdoc cref="HingeJoint(World, RigidBody, RigidBody, JVector, JVector, AngularLimit, JointDrive)"/>
    [Obsolete("Use the overload accepting JointDrive instead of hasMotor.")]
    public HingeJoint(World world, RigidBody body1, RigidBody body2, JVector hingeCenter, JVector hingeAxis,
        bool hasMotor) :
        this(world, body1, body2, hingeCenter, hingeAxis, AngularLimit.Full,
            hasMotor ? JointDrive.Motor : JointDrive.None)
    {
    }
}
