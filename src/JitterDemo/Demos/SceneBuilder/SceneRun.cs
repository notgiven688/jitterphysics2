using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jitter2;
using Jitter2.Dynamics;
using Jitter2.Dynamics.Constraints;
using Jitter2.LinearMath;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.SceneBuilder;

// Measurements belong to one run. Restarting a plan discards the measurements
// and restores its original control targets.
internal sealed class SceneRun
{
    // Sleeping bodies retain their last velocities in Jitter, but aren't moving.
    private static JVector LinearVelocity(RigidBody body) => body.IsActive ? body.Velocity : JVector.Zero;
    private static JVector AngularVelocity(RigidBody body) => body.IsActive ? body.AngularVelocity : JVector.Zero;

    private sealed class Trace(string id, RigidBody body)
    {
        public readonly string Id = id;
        public readonly JVector Start = body.Position;
        public float PeakY = body.Position.Y;
        public float PeakSpeedSquared = LinearVelocity(body).LengthSquared();
        public float MaxDisplacementSquared;
        public readonly HashSet<string> Contacts = [];
    }

    private sealed class Drive(HingePlan plan, HingeJoint hinge)
    {
        public readonly HingePlan Plan = plan;
        public readonly HingeJoint Hinge = hinge;
        public float Target = plan.Servo?.Target ?? 0;
        public float PositiveSeconds, NegativeSeconds;
        public float PeakSpeed;

        // Free hinges and servos have no AngularMotor to supply a local axis.
        private readonly JVector localAxis = JVector.ConjugatedTransform(
            JVector.Normalize(ScenePlan.Vector(plan.Axis)), hinge.Body1.Orientation);

        public float Speed => JVector.Dot(AngularVelocity(Hinge.Body2) - AngularVelocity(Hinge.Body1),
            JVector.Transform(localAxis, Hinge.Body1.Orientation));
    }

    private sealed class SpringTrace(DistancePlan plan, DistanceLimit link)
    {
        public readonly DistancePlan Plan = plan;
        public readonly DistanceLimit Link = link;
        public float MinLength = link.Distance;
        public float MaxLength = link.Distance;
    }

    private readonly Dictionary<RigidBody, Trace> traces = [];
    private readonly List<string> initialFloorOverlaps = [];
    private readonly List<Drive> drives = [];
    private readonly List<SpringTrace> springs = [];
    public IReadOnlySet<Keyboard.Key> Keys { get; }
    public IReadOnlyList<(string Keys, string Label)> Controls { get; }
    public double Seconds { get; private set; }

    // Mirrored drives can reverse the same keys. Only the legend groups them.
    private static readonly SceneKey[] KeyOrder =
    [
        SceneKey.W, SceneKey.S, SceneKey.A, SceneKey.D, SceneKey.Up, SceneKey.Down,
        SceneKey.Left, SceneKey.Right, SceneKey.Q, SceneKey.E, SceneKey.Z, SceneKey.X
    ];

    public SceneRun(IEnumerable<HingePlan> hinges)
    {
        static (SceneKey, SceneKey) Binding(HingePlan h) =>
            Array.IndexOf(KeyOrder, h.PositiveKey) < Array.IndexOf(KeyOrder, h.NegativeKey)
                ? (h.PositiveKey, h.NegativeKey) : (h.NegativeKey, h.PositiveKey);

        var keys = new HashSet<Keyboard.Key>();
        var controls = new List<(string Keys, string Label)>();
        foreach (var group in hinges.Where(h => h.PositiveKey != SceneKey.None).GroupBy(Binding))
        {
            var (first, second) = group.Key;
            keys.Add((Keyboard.Key)first);
            keys.Add((Keyboard.Key)second);
            var labels = group.Select(h => h.ControlLabel.Trim()).Where(s => s.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase);
            string label = string.Join(", ", labels);
            if (label.Length == 0)
            {
                // Older scenes only have body IDs. Hide repetition suffixes like rear_1.
                var ids = group.Select(h => h.B == "world" ? h.A : h.B).ToHashSet();
                label = string.Join(", ", ids.Where(id =>
                {
                    int i = id.LastIndexOf('_');
                    return i < 0 || !int.TryParse(id.AsSpan(i + 1), out _) || !ids.Contains(id[..i]);
                }).Select(id => id.Replace('_', ' ')));
            }
            controls.Add(($"{first} / {second}", label));
        }
        Keys = keys;
        Controls = controls;
    }

    public void Track(string id, RigidBody body)
    {
        traces.Add(body, new Trace(id, body));
        // Check before the solver moves bodies apart. Allow a millimeter for rounding.
        foreach (var shape in body.Shapes)
        {
            if (shape.WorldBoundingBox.Min.Y >= -0.001f) continue;
            initialFloorOverlaps.Add(id);
            break;
        }
    }

    public void TrackSpring(DistancePlan plan, DistanceLimit link) => springs.Add(new SpringTrace(plan, link));

    public void Track(HingePlan plan, HingeJoint hinge)
    {
        drives.Add(new Drive(plan, hinge));
        bool manual = plan.PositiveKey != SceneKey.None;
        if (manual || hinge.Servo != null)
        {
            // A small angular deflection at the base of an arm becomes a
            // large displacement at its tip. Keep the driven axle aligned.
            hinge.HingeAngle.Softness = 0;
            hinge.BallSocket.Softness = 0;
        }
        if (hinge.Servo is { } servo)
        {
            servo.Softness = 0.0001f;
            servo.TargetAngle = JAngle.FromDegree(plan.Servo!.Target);
            servo.MaximumTorque = plan.MaxTorque;
        }
        else if (hinge.Motor is { } motor)
        {
            motor.TargetVelocity = manual ? 0 : plan.MotorSpeed;
            motor.MaximumTorque = plan.MaxTorque;
        }
    }

    public void ApplyControls(float dt, Func<Keyboard.Key, bool> down)
    {
        foreach (var drive in drives)
        {
            var h = drive.Plan;
            if (h.PositiveKey == SceneKey.None) continue;
            int input = (down((Keyboard.Key)h.PositiveKey) ? 1 : 0) - (down((Keyboard.Key)h.NegativeKey) ? 1 : 0);
            if (input > 0) drive.PositiveSeconds += dt;
            if (input < 0) drive.NegativeSeconds += dt;
            float speed = input * h.MotorSpeed;
            if (h.Servo is { } range)
            {
                float target = Math.Clamp(drive.Target + speed * dt * (180 / MathF.PI), range.Min, range.Max);
                if (target == drive.Target) continue;
                drive.Target = target;
                drive.Hinge.Servo!.TargetAngle = JAngle.FromDegree(target);
            }
            else drive.Hinge.Motor!.TargetVelocity = speed;
        }
    }

    public void Observe(TimeStep step)
    {
        Seconds += step.StepDt;
        foreach (var drive in drives)
            drive.PeakSpeed = MathF.Max(drive.PeakSpeed, MathF.Abs(drive.Speed));
        foreach (var spring in springs)
        {
            float length = spring.Link.Distance;
            spring.MinLength = MathF.Min(spring.MinLength, length);
            spring.MaxLength = MathF.Max(spring.MaxLength, length);
        }
        foreach (var (body, trace) in traces)
        {
            if (body.MotionType == MotionType.Static) continue;
            trace.PeakY = MathF.Max(trace.PeakY, body.Position.Y);
            trace.PeakSpeedSquared = MathF.Max(trace.PeakSpeedSquared, LinearVelocity(body).LengthSquared());
            trace.MaxDisplacementSquared = MathF.Max(trace.MaxDisplacementSquared,
                (body.Position - trace.Start).LengthSquared());
            if (trace.Contacts.Count >= 8) continue;
            foreach (var contact in body.Contacts)
            {
                var other = contact.Body1 == body ? contact.Body2 : contact.Body1;
                if (traces.TryGetValue(other, out var hit)) trace.Contacts.Add(hit.Id);
                if (trace.Contacts.Count >= 8) break;
            }
        }
    }

    // Only scene bodies and simulated state go into the report. Never include
    // raw keyboard events, API settings, file paths or text field contents.
    public string Report()
    {
        static float? Round(float n) => float.IsFinite(n) ? MathF.Round(n, 3) : null;
        static float?[] Vec(JVector v) => [Round(v.X), Round(v.Y), Round(v.Z)];
        return JsonSerializer.Serialize(new
        {
            seconds = Math.Round(Seconds, 3),
            initialFloorOverlaps,
            bodies = traces.Where(t => t.Key.MotionType != MotionType.Static).Select(t => new
            {
                id = t.Value.Id, initialCenterOfMass = Vec(t.Value.Start), centerOfMass = Vec(t.Key.Position),
                velocity = Vec(LinearVelocity(t.Key)), angularVelocity = Vec(AngularVelocity(t.Key)),
                up = Vec(JVector.Transform(JVector.UnitY, t.Key.Orientation)),
                peakY = Round(t.Value.PeakY), peakSpeed = Round(MathF.Sqrt(t.Value.PeakSpeedSquared)),
                maxDisplacement = Round(MathF.Sqrt(t.Value.MaxDisplacementSquared)), touched = t.Value.Contacts
            }),
            springs = springs.Select(s => new
            {
                a = s.Plan.A, b = s.Plan.B, length = Round(s.Link.Distance),
                minLength = Round(s.MinLength), maxLength = Round(s.MaxLength)
            }),
            hinges = drives.Select(d => new
            {
                a = d.Plan.A, b = d.Plan.B,
                angleDegrees = Round((d.Hinge.Servo?.Angle ?? d.Hinge.HingeAngle.Angle).Degree),
                targetDegrees = d.Hinge.Servo == null ? null : Round(d.Target),
                targetRadPerSec = d.Hinge.Motor == null ? null : Round(d.Hinge.Motor.TargetVelocity),
                measuredRadPerSec = Round(d.Speed), peakAbsRadPerSec = Round(d.PeakSpeed),
                positiveSeconds = Round(d.PositiveSeconds), negativeSeconds = Round(d.NegativeSeconds)
            })
        });
    }
}
