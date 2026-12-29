using System;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.Dynamics.Constraints;
using Jitter2.LinearMath;

namespace JitterDemo;

// Each wheel spins on a sprung upright. The contact solver supplies
// all tire forces, including reactions on loose obstacles and moving surfaces.
internal sealed class Buggy
{
    public const float Radius = 0.47f;
    public const float Width = 0.40f;
    public const float HalfTrack = 1.04f;
    public const float Wheelbase = 2.44f;
    private const float RideHeight = 0.49f;
    private const float Droop = 0.20f;
    private const float Dt = Playground.PhysicsTimestep;

    public RigidBody Chassis { get; }
    public RigidBody[] Wheels { get; } = new RigidBody[4];
    private readonly LinearAxisServo[] springs = new LinearAxisServo[4];
    private readonly AngularMotor[] motors = new AngularMotor[4];
    private readonly AngularMotor[] differentials = new AngularMotor[2];
    private readonly TwistServo[] steering = new TwistServo[2];
    private float steer, targetSteer;

    public Buggy(World world, JVector start)
    {
        Chassis = world.CreateRigidBody();
        Chassis.Position = start + JVector.UnitY * RideHeight;
        Chassis.AddShape(new TransformedShape(new BoxShape(1.06f, 0.26f, 3.14f), new JVector(0, -0.07f, 0)));
        Chassis.AddShape(new TransformedShape(new BoxShape(1.22f, 0.42f, 1.94f), new JVector(0, 0.21f, 0)));
        Chassis.AddShape(new TransformedShape(new BoxShape(0.90f, 0.38f, 1.12f), new JVector(0, 0.61f, -0.12f)));
        Chassis.AddShape(new TransformedShape(new BoxShape(1.95f, 0.11f, 0.60f), new JVector(0, 0.94f, 1.48f),
            JMatrix.CreateRotationX(-0.2f)));
        Chassis.SetMassInertia(16);
        Chassis.DeactivationTime = TimeSpan.MaxValue;
        Chassis.Tag = new RigidBodyTag();

        var filter = new Common.IgnoreCollisionBetweenFilter();
        world.BroadPhaseFilter = filter;

        for (int i = 0; i < Wheels.Length; i++)
        {
            bool front = i < 2;
            float x = i % 2 == 0 ? -HalfTrack : HalfTrack;
            JVector center = start + new JVector(x, Radius, (front ? -0.5f : 0.5f) * Wheelbase);
            RigidBody wheel = Wheels[i] = world.CreateRigidBody();
            wheel.Position = center;
            wheel.Orientation = JQuaternion.CreateRotationZ(-MathF.PI / 2);
            wheel.AddShape(new CylinderShape(Width, Radius));
            wheel.SetMassInertia(0.95f);
            wheel.Tag = new RigidBodyTag();
            foreach (var shape in Chassis.Shapes) filter.IgnoreCollisionBetween(shape, wheel.Shapes[0]);

            // The upright can travel vertically. Only the front pair can turn
            // about the strut axis. The hinge lets the wheel spin independently.
            var upright = world.CreateRigidBody();
            upright.Position = center;
            upright.SetMassInertia(JSymmetricMatrix.CreateScale(0.01f, 0.01f, 0.01f), 0.15f);
            var strut = new PrismaticJoint(world, Chassis, upright, center, JVector.UnitY,
                new LinearLimit(-Droop, 0.26f), JointDrive.Servo, pinned: !front);
            springs[i] = strut.Servo!;
            springs[i].TargetPosition = -Droop;
            springs[i].MaximumForce = 220;

            if (front)
            {
                strut.HingeAngle!.Limit = AngularLimit.FromDegree(-45, 45);
                steering[i] = world.CreateConstraint<TwistServo>(Chassis, upright);
                steering[i].Initialize(JVector.UnitY);
                steering[i].MaximumTorque = 20;
            }

            var hub = new HingeJoint(world, upright, wheel, center, JVector.UnitX, JointDrive.Motor);
            motors[i] = hub.Motor!;
        }

        for (int i = 0; i < 2; i++)
        {
            var diff = world.CreateConstraint<AngularMotor>(Wheels[2 * i], Wheels[2 * i + 1]);
            diff.Initialize(JVector.UnitX);
            differentials[i] = diff;
        }
    }

    public void Tune(float stiffness, float dampingRatio, float grip)
    {
        float quarterMass = Chassis.Mass / 4;
        float k = stiffness * quarterMass * 9.81f / Droop;
        float c = 2 * dampingRatio * MathF.Sqrt(k * quarterMass);
        // The servo scales bias by the inverse step and softness by the inverse substep.
        float softness = 1 / (c + k * Dt / Chassis.World.SubstepCount);
        for (int i = 0; i < Wheels.Length; i++)
        {
            springs[i].Softness = softness;
            springs[i].Bias = Dt * k * softness;
            var wheel = Wheels[i];
            if (wheel.Friction == grip) continue;
            wheel.Friction = grip;
            // Friction is combined when a contact is created. Apply tuning to tires
            // that are already on the ground, too.
            foreach (var contact in wheel.Contacts)
                contact.Handle.Data.Friction = MathF.Max(contact.Body1.Friction, contact.Body2.Friction);
        }
    }

    public void SetInput(float throttle, float turn, bool brake)
    {
        targetSteer = turn;
        float targetSpeed = throttle * (throttle < 0 ? 8 : 16);
        foreach (var motor in motors)
        {
            motor.TargetVelocity = brake ? 0 : -targetSpeed / Radius;
            motor.MaximumTorque = brake ? 32 : throttle == 0 ? 1.5f : 16;
        }
    }

    public float DiffLock;

    public void UpdateDrivetrain(TimeStep step)
    {
        // A viscous limited-slip differential per axle. The clutch can transfer
        // torque between wheels, but never supplies power of its own.
        foreach (var diff in differentials)
        {
            float left = Spin(diff.Body1), right = Spin(diff.Body2);
            diff.MaximumTorque = MathF.Min(12, DiffLock * MathF.Abs(left - right));
        }

        JVector forward = JVector.Transform(-JVector.UnitZ, Chassis.Orientation);
        float speed = JVector.Dot(Chassis.Velocity, forward);
        float travel = 3.5f * step.SubstepDt;
        steer += Math.Clamp(targetSteer - steer, -travel, travel);
        float curvature = MathF.Tan(steer * 0.56f / (1 + 0.0075f * speed * speed)) / Wheelbase;

        for (int i = 0; i < steering.Length; i++)
        {
            // Ackermann steering: both front wheels turn around the same point on the rear axle.
            float scale = 1 + (i == 0 ? -HalfTrack : HalfTrack) * curvature;
            float angle = MathF.Atan(Wheelbase * curvature / scale);
            steering[i].TargetAngle = JAngle.FromRadian(angle);
        }
    }

    private static float Spin(RigidBody wheel) =>
        JVector.Dot(wheel.AngularVelocity, JVector.Transform(JVector.UnitY, wheel.Orientation));
}
