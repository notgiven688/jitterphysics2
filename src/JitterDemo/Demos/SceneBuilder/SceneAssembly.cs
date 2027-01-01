using System;
using System.Collections.Generic;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.Dynamics.Constraints;
using Jitter2.LinearMath;
using JitterDemo.Renderer.OpenGL;
using static JitterDemo.SceneBuilder.ScenePlan;

namespace JitterDemo.SceneBuilder;

internal sealed class SceneAssembly
{
    private sealed class Coil(DistanceLimit link, float radius)
    {
        public readonly DistanceLimit Link = link;
        public readonly float Radius = radius;
        public JVector Reference = JVector.UnitX;
    }

    private readonly List<Coil> coils = [];
    private readonly List<DistanceLimit> links = [];
    public JBoundingBox Bounds { get; }
    public SceneRun Run { get; }

    private static RigidBodyShape Shape(Primitive kind, float[] size) => kind switch
    {
        Primitive.Box => new BoxShape(Vector(size)),
        Primitive.Sphere => new SphereShape(size[0]),
        Primitive.Cylinder => new CylinderShape(size[1], size[0]),
        Primitive.Capsule => new CapsuleShape(size[0], size[1]),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static JQuaternion Rotation(JVector degrees)
    {
        var angle = degrees * (MathF.PI / 180);
        return JQuaternion.CreateRotationZ(angle.Z) * JQuaternion.CreateRotationY(angle.Y) *
               JQuaternion.CreateRotationX(angle.X);
    }

    private static void AddGeometry(RigidBody body, BodyPlan item)
    {
        var root = Shape(item.Shape, item.Size);
        if (item.Parts.Length == 0)
        {
            body.AddShape(root, MassInertiaUpdateMode.Preserve);
            return;
        }

        var shapes = new List<TransformedShape> { new(root, JVector.Zero) };
        foreach (var part in item.Parts)
        {
            var rotation = Rotation(Vector(part.Rotation));
            for (int i = 0; i < part.Count; i++)
            {
                var turn = Rotation(Vector(part.RotationStep) * i);
                var offset = JVector.Transform(Vector(part.Offset), turn);
                shapes.Add(new TransformedShape(Shape(part.Shape, part.Size), offset,
                    JMatrix.CreateFromQuaternion(turn * rotation)));
            }
        }

        // Jitter uses the body origin as its center of mass. Recenter the shapes
        // at uniform density while preserving every requested world-space pose.
        JVector center = JVector.Zero;
        float mass = 0;
        foreach (var shape in shapes)
        {
            shape.CalculateMassInertia(out _, out var offset, out var weight);
            center += offset * weight;
            mass += weight;
        }
        center *= 1 / mass;
        body.Position += JVector.Transform(center, body.Orientation);
        foreach (var shape in shapes) shape.Translation -= center;
        body.AddShapes(shapes, MassInertiaUpdateMode.Preserve);
    }

    public SceneAssembly(World world, ScenePlan plan, float stepDt)
    {
        Run = new SceneRun(plan.Hinges);
        world.Gravity = Vector(plan.Gravity);
        world.SubstepCount = 4;
        var bounds = JBoundingBox.SmallBox;
        var bodies = new Dictionary<string, RigidBody> { ["world"] = world.NullBody };
        foreach (var item in plan.Bodies)
        {
            var body = world.CreateRigidBody();
            body.Position = Vector(item.Position);
            body.Orientation = Rotation(Vector(item.Rotation));
            AddGeometry(body, item);
            body.Friction = item.Friction;
            body.Restitution = item.Restitution;
            body.Tag = new RigidBodyTag(false) { Color = Tint(item.Color) };
            if (item.Mass == 0) body.MotionType = MotionType.Static;
            else
            {
                body.SetMassInertia(item.Mass);
                body.Velocity = Vector(item.Velocity);
                body.AngularVelocity = Vector(item.AngularVelocity);
            }
            bodies.Add(item.Id, body);
            Run.Track(item.Id, body);
            foreach (var shape in body.Shapes)
                bounds = JBoundingBox.CreateMerged(bounds, shape.WorldBoundingBox);
        }

        Common.IgnoreCollisionBetweenFilter? filter = null;
        foreach (var h in plan.Hinges)
        {
            var anchor = Vector(h.Anchor);
            var a = bodies[h.A];
            var b = bodies[h.B];
            if (h.IgnoreCollision && a != world.NullBody && b != world.NullBody)
            {
                filter ??= new Common.IgnoreCollisionBetweenFilter();
                foreach (var first in a.Shapes)
                foreach (var second in b.Shapes)
                    filter.IgnoreCollisionBetween(first, second);
            }
            var drive = h.Servo != null ? JointDrive.Servo : h.MaxTorque > 0 ? JointDrive.Motor : JointDrive.None;
            Run.Track(h, new HingeJoint(world, a, b, anchor, Vector(h.Axis), drive));
            JBoundingBox.AddPointInPlace(ref bounds, anchor);
        }
        if (filter != null) world.BroadPhaseFilter = filter;
        foreach (var d in plan.Distances)
        {
            var link = world.CreateConstraint<DistanceLimit>(bodies[d.A], bodies[d.B]);
            link.Initialize(Vector(d.AnchorA), Vector(d.AnchorB));
            if (d.Spring is { } spring)
            {
                // DistanceLimit applies torque at offset anchors. Its bias uses the full step
                // while the solver scales softness by the inverse substep duration.
                float hk = stepDt * spring.Stiffness;
                link.TargetDistance = spring.RestLength;
                link.Softness = 1 / (spring.Damping + hk);
                link.Bias = hk * link.Softness;
                Run.TrackSpring(d, link);
            }
            if (d.Spring is { Stiffness: > 0 })
                coils.Add(new Coil(link, Math.Clamp(link.Distance * 0.06f, 0.035f, 0.2f)));
            else links.Add(link);
            JBoundingBox.AddPointInPlace(ref bounds, link.Anchor1);
            JBoundingBox.AddPointInPlace(ref bounds, link.Anchor2);
        }
        Bounds = bounds;
    }

    public void Draw(Playground pg)
    {
        foreach (var coil in coils)
            pg.DebugRenderer.DrawSpring(coil.Link.Anchor1, coil.Link.Anchor2, ref coil.Reference, coil.Radius, 0xFFD074FF);

        // Distance constraints are otherwise invisible (e.g. pendulum rods).
        foreach (var link in links)
        {
            JVector delta = link.Anchor2 - link.Anchor1;
            float length = delta.Length();
            if (length < 0.001f) continue;
            var rotation = JQuaternion.CreateFromToRotation(JVector.UnitY, delta * (1 / length));
            var pose = MatrixHelper.CreateTranslation(Conversion.FromJitter((link.Anchor1 + link.Anchor2) * 0.5f)) *
                       Conversion.FromJitter(JMatrix.CreateFromQuaternion(rotation));
            pg.Cylinders.Push(pose.Scale(0.045f, length, 0.045f), new Vector3(0.69f, 0.75f, 0.81f));
        }
    }
}
