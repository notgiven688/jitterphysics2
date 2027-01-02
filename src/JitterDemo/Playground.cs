using System;
using System.Collections.Generic;
using Jitter2;
using Jitter2.Collision;
using Jitter2.Collision.Shapes;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using Jitter2.Parallelization;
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
public sealed class SphereDrawable() : InstancedDrawable(Mesh.Sphere(32));
public sealed class ConeDrawable() : InstancedDrawable(Mesh.Cone());
public sealed class CylinderDrawable() : InstancedDrawable(Mesh.Cylinder());
public sealed class HalfSphereDrawable() : InstancedDrawable(Mesh.HalfSphere());

public sealed class FloorDrawable : InstancedDrawable
{
    public FloorDrawable() : base(Mesh.Quad(halfSize: 100))
    {
        Material = Material.Default;
        Material.Grid = true;
        Material.Tint = new Vector3(0.20f, 0.225f, 0.25f);
    }
}

public partial class Playground : RenderWindow
{
    private readonly World world;
    private readonly Dictionary<ulong, Vector3> shapeColors = new();

    internal const float PhysicsTimestep = 1f / 100f;
    private RigidBodyShape? floorShape;

    private CubeDrawable cubes = null!;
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
        worldLabels.Clear();
        shapeColors.Clear();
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

    private bool Multithreading
    {
        get => world.ParallelExecutor != null;
        set => world.ParallelExecutor = value ? JitterThreadPool.Shared : null;
    }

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

    // Choose once per shape, including each part of a compound body.
    internal Vector3 GetShapeColor(RigidBodyShape shape)
    {
        if (!shapeColors.TryGetValue(shape.ShapeId, out var color))
        {
            color = ColorGenerator.NextColor();
            shapeColors.Add(shape.ShapeId, color);
        }

        return color;
    }

    private void DrawShape(Shape shape, in Matrix4 mat, in Vector3 color)
    {
        switch (shape)
        {
            case BoxShape s:
                cubes.Push(mat.Scale(s.Size.X, s.Size.Y, s.Size.Z), color);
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
            var tag = body.Tag as RigidBodyTag;
            if (tag is { DoNotDraw: true }) continue;

            Matrix4 mat = Conversion.FromJitter(body);

            foreach (var shape in body.Shapes)
            {
                if (shape == floorShape)
                {
                    floor.Push(Matrix4.Identity);
                    continue;
                }

                var color = tag?.Color ?? GetShapeColor(shape);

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
        if (!paused || singleStep)
        {
            CurrentScene.Demo.BeforeStep();
            world.Step(PhysicsTimestep);
            SamplePhysics();
            singleStep = false;
        }
    }
}
