using System;
using System.Diagnostics;
using Jitter2;
using Jitter2.Collision;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public class RigidBodyTag(bool doNotDraw = true)
{
    public bool DoNotDraw { get; set; } = doNotDraw;
    public Vector3? Color { get; set; }
}

// Built-in primitive drawables. Subclassing is the simplest way to key them in
// the RenderWindow's Type-based registry and to configure per-shape material bits.
public sealed class CubeDrawable() : InstancedDrawable(Mesh.Cube());
internal sealed class BeveledCubeDrawable() : InstancedDrawable(Mesh.Cube(bevel: true));
public sealed class SphereDrawable() : InstancedDrawable(Mesh.Sphere(32));
public sealed class ConeDrawable() : InstancedDrawable(Mesh.Cone());
public sealed class CylinderDrawable() : InstancedDrawable(Mesh.Cylinder());
public sealed class HalfSphereDrawable() : InstancedDrawable(Mesh.HalfSphere());

public sealed class FloorDrawable : InstancedDrawable
{
    public FloorDrawable() : base(Mesh.Quad(halfSize: 100, uvScale: 100))
    {
        Material = Material.Default;
        Material.Grid = true;
    }
}

public partial class Playground : RenderWindow
{
    private readonly World world;

    internal const float PhysicsTimestep = 1f / 100f;
    private const int MaxStepsPerFrame = 8;
    private double nextStepTime;
    private bool multiThread = true;
    private RigidBodyShape? floorShape;

    private CubeDrawable cubes = null!;
    private BeveledCubeDrawable beveledCubes = null!;
    private SphereDrawable spheres = null!;
    private ConeDrawable cones = null!;
    private CylinderDrawable cylinders = null!;
    private HalfSphereDrawable halfSpheres = null!;
    private FloorDrawable floor = null!;

    public CubeDrawable Cubes => cubes;
    public SphereDrawable Spheres => spheres;
    public ConeDrawable Cones => cones;
    public CylinderDrawable Cylinders => cylinders;
    public HalfSphereDrawable HalfSpheres => halfSpheres;
    public FloorDrawable Floor => floor;

    public Playground()
    {
        world = new World();
        world.NullBody.Tag = new RigidBodyTag();
        drawBox = DrawBox;
    }

    private void ResetScene()
    {
        nextStepTime = 0;
        worldLabels.Clear();
        floorShape = null;
        world.Clear();
        world.DynamicTree.Filter = World.DefaultDynamicTreeFilter;
        world.BroadPhaseFilter = null;
        world.NarrowPhaseFilter = new TriangleEdgeCollisionFilter();
        world.Gravity = new JVector(0, -9.81f, 0);
        world.SubstepCount = 1;
        world.SolverIterations = (8, 4);
        world.ContactSettings = ContactSettings.Default;
    }

    public void AddFloor()
    {
        RigidBody body = World.CreateRigidBody();
        floorShape = new BoxShape(200, 200, 200);
        body.Position = new JVector(0, -100, 0f);
        body.MotionType = MotionType.Static;
        body.AddShape(floorShape);
    }

    public override void Load()
    {
        base.Load();

        cubes = GetDrawable<CubeDrawable>();
        beveledCubes = GetDrawable<BeveledCubeDrawable>();
        spheres = GetDrawable<SphereDrawable>();
        cones = GetDrawable<ConeDrawable>();
        cylinders = GetDrawable<CylinderDrawable>();
        halfSpheres = GetDrawable<HalfSphereDrawable>();
        floor = GetDrawable<FloorDrawable>();

        VerticalSync = false;

        ConfigureGuiTheme();
        SwitchDemo(0);
    }

    public RigidBodyShape? FloorShape => floorShape;

    public World World => world;

    public void ShootPrimitive()
    {
        JVector origin = Conversion.ToJitterVector(Camera.Position);
        JVector direction = Conversion.ToJitterVector(Camera.Direction);

        // Keep the cube clear of the camera without passing through a nearby body.
        float distance = 3;
        if (World.DynamicTree.SweepCastBox(new JVector(0.5f), JQuaternion.Identity, origin, direction, distance,
                null, null, out _, out _, out _, out _, out float hit))
            distance = MathF.Max(0, hit - 0.01f);

        var cube = World.CreateRigidBody();
        cube.Position = origin + direction * distance;
        cube.Velocity = direction * 32;
        cube.AddShape(new BoxShape(1));
    }

    private void DrawShape(Shape shape, in Matrix4 mat, in Vector3 color)
    {
        switch (shape)
        {
            case BoxShape s:
                // Distant boxes and the voxel terrain use the simpler twelve-triangle mesh.
                Vector3 center = new(mat.M14, mat.M24, mat.M34);
                InstancedDrawable boxes = (center - Camera.Position).LengthSquared() < 36 * 36 ? beveledCubes : cubes;
                boxes.Push(mat.Scale(s.Size.X, s.Size.Y, s.Size.Z), color);
                break;
            case SphereShape s:
                spheres.Push(mat.Scale(s.Radius * 2, s.Radius * 2, s.Radius * 2), color);
                break;
            case CylinderShape s:
                cylinders.Push(mat.Scale(s.Radius, s.Height, s.Radius), color);
                break;
            case CapsuleShape s:
                cylinders.Push(mat.Scale(s.Radius, s.Length, s.Radius), color);
                Matrix4 ms = MatrixHelper.CreateTranslation(0, 0.5f * s.Length, 0) * MatrixHelper.CreateScale(s.Radius * 2);
                halfSpheres.Push(mat * ms, color);
                halfSpheres.Push(mat * MatrixHelper.CreateRotationX(MathF.PI) * ms, color);
                break;
            case ConeShape s:
                cones.Push(mat.Scale(s.Radius * 2, s.Height, s.Radius * 2), color);
                break;
        }
    }

    public override void Draw()
    {
        UpdateFrameRate();
        if (Camera is BuggyCamera { Following: true } chase) chase.Follow(ViewAspect);
        foreach (RigidBody body in world.RigidBodies)
        {
            if (body.Tag is RigidBodyTag { DoNotDraw: true }) continue;

            Matrix4 mat = Conversion.FromJitter(body);

            foreach (var shape in body.Shapes)
            {
                if (shape == floorShape)
                {
                    floor.Push(Matrix4.Identity);
                    continue;
                }

                Vector3? bodyColor = (body.Tag as RigidBodyTag)?.Color;
                var color = bodyColor ?? ColorGenerator.GetColor(shape.GetHashCode());
                if (!bodyColor.HasValue && !shape.RigidBody.Data.IsActive)
                    color = color * 0.85f + new Vector3(0.15f, 0.15f, 0.15f);

                if (shape is TransformedShape ts)
                {
                    Matrix4 tmat = mat * MatrixHelper.CreateTranslation(Conversion.FromJitter(ts.Translation)) *
                                   Conversion.FromJitter(ts.Transformation);
                    DrawShape(ts.OriginalShape, tmat, color);
                }
                else
                {
                    DrawShape(shape, mat, color);
                }
            }
        }

        CurrentScene.Demo.DrawUpdate();

        DebugDraw();

        base.Draw();

        // Scene changes are requested by the overlay. Finish submitting all draws
        // before clearing the world or replacing any of the demo's resources.
        if (requestedScene is int index)
        {
            requestedScene = null;
            SwitchDemo(index);
            return;
        }

        // Step while the GPU renders the frame.
        GLDevice.Flush();
        if (paused || CurrentScene.Demo is not Demo40)
        {
            nextStepTime = 0;
            if (!paused || singleStep) StepPhysics();
            return;
        }

        // Keep the buggy running at 100 Hz even when rendering falls behind.
        // Ignore time spent loading a scene or paused.
        if (nextStepTime == 0) nextStepTime = Time;
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < MaxStepsPerFrame && nextStepTime <= Time; i++)
        {
            StepPhysics();
            nextStepTime += PhysicsTimestep;
            // Limit catch-up work to one frame budget.
            if (Stopwatch.GetElapsedTime(start).TotalSeconds >= PhysicsTimestep) break;
        }

        // Drop excess time after a long stall instead of building up a backlog.
        if (nextStepTime <= Time) nextStepTime = Time + PhysicsTimestep;
    }

    private void StepPhysics()
    {
        CurrentScene.Demo.BeforeStep();
        world.Step(PhysicsTimestep, multiThread);
        SamplePhysics();
        singleStep = false;
    }
}
