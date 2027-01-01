using System;
using Jitter2;
using Jitter2.Dynamics;
using Jitter2.Dynamics.Constraints;
using Jitter2.LinearMath;
using Vellum;

namespace JitterDemo;

// Only the input hinge has a motor. The output is free to turn in either direction.
internal sealed class GearDrive
{
    private const float RpmPerRadSec = 60 / MathF.Tau;
    private readonly RigidBody driver, follower;
    private readonly AngularMotor motor;
    private readonly JVector axis;
    private readonly float torque;
    private float targetRpm;
    public bool Powered { get; private set; } = true;

    public GearDrive(RigidBody driver, JVector axis, RigidBody follower, float rpm, float torque)
    {
        this.driver = driver;
        this.follower = follower;
        this.axis = axis;
        this.torque = torque;
        targetRpm = rpm;
        motor = Mount(driver, axis, JointDrive.Motor).Motor!;
        Mount(follower, JVector.UnitY, JointDrive.None);
        UpdateMotor();
    }

    private static HingeJoint Mount(RigidBody body, JVector axis, JointDrive drive)
    {
        World world = body.World;
        var hinge = new HingeJoint(world, world.NullBody, body, body.Position, axis, drive);
        hinge.BallSocket.Softness = 0;
        hinge.HingeAngle.Softness = 0;
        return hinge;
    }

    private void UpdateMotor()
    {
        motor.TargetVelocity = targetRpm / RpmPerRadSec;
        motor.MaximumTorque = Powered ? torque : 0;
    }

    public void DrawGui(Ui ui, string input, string output, float maxRpm)
    {
        static float Speed(RigidBody body, JVector axis) =>
            body.IsActive ? JVector.Dot(body.AngularVelocity, axis) * RpmPerRadSec : 0;
        ui.Label($"{input}    {Speed(driver, axis):0.0} rpm");
        ui.Label($"{output}    {Speed(follower, JVector.UnitY):0.0} rpm");
        bool changed = ui.Slider("Motor (rpm)", ref targetRpm, -maxRpm, maxRpm, ui.AvailableWidth).Changed;
        using (ui.Row())
        {
            if (ui.Button("Reverse").Activated)
            {
                targetRpm = -targetRpm;
                changed = true;
            }
            if (ui.Button(Powered ? "Disconnect motor" : "Connect motor").Activated)
            {
                Powered = !Powered;
                changed = true;
            }
        }
        if (changed) UpdateMotor();
    }
}
