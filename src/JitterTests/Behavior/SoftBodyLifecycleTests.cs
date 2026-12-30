using Jitter2.SoftBodies;

namespace JitterTests.Behavior;

public class SoftBodyLifecycleTests
{
    private static SoftBody CreateSoftBody(World world)
    {
        var softBody = new SoftBody(world);
        var v1 = world.CreateRigidBody();
        var v2 = world.CreateRigidBody();
        var v3 = world.CreateRigidBody();
        v1.Position = JVector.Zero;
        v2.Position = JVector.UnitX;
        v3.Position = JVector.UnitY;

        softBody.Vertices.AddRange([v1, v2, v3]);

        var spring = world.CreateConstraint<SpringConstraint>(v1, v2);
        spring.Initialize(v1.Position, v2.Position);
        softBody.AddSpring(spring);
        softBody.AddShape(new SoftBodyTriangle(softBody, v1, v2, v3));

        return softBody;
    }

    [Test]
    public void PinnedFirstVertexKeepsMovingSegmentInBroadPhase()
    {
        using var world = new World();
        var softBody = new SoftBody(world);
        var pinned = world.CreateRigidBody();
        pinned.MotionType = MotionType.Static;
        var moving = world.CreateRigidBody();
        moving.Position = JVector.UnitX;
        softBody.Vertices.AddRange([pinned, moving]);
        var segment = new SoftBodySegment(softBody, pinned, moving);
        softBody.AddShape(segment);

        for (int i = 0; i < 30; i++) world.Step((Real)0.01, multiThread: false);

        Assert.That(pinned.IsActive, Is.False);
        Assert.That(moving.IsActive, Is.True);
        Assert.That(softBody.IsActive, Is.True);
        Assert.That(world.DynamicTree.IsActive(segment), Is.True);
        Assert.That(segment.WorldBoundingBox.Contains(moving.Position), Is.True);

        world.ForceSleepIsland(moving.Island);
        world.Step((Real)0.01, multiThread: false);
        Assert.That(softBody.IsActive, Is.False);
        Assert.That(world.DynamicTree.IsActive(segment), Is.False);

        moving.Velocity = JVector.UnitX;
        world.Step((Real)0.01, multiThread: false);
        Assert.That(softBody.IsActive, Is.True);
        Assert.That(world.DynamicTree.IsActive(segment), Is.True);
    }

    [Test]
    public void AddShape_ToSleepingBodyKeepsProxyInactiveUntilWake()
    {
        using var world = new World();
        world.DynamicTree.Filter = DynamicTreeCollisionFilter.Filter;
        SoftBody softBody = CreateSoftBody(world);
        world.Step((Real)0.01, multiThread: false);
        foreach (var vertex in softBody.Vertices) world.ForceSleepIsland(vertex.Island);
        world.Step((Real)0.01, multiThread: false);
        Assert.That(softBody.IsActive, Is.False);

        var segment = new SoftBodySegment(softBody, softBody.Vertices[0], softBody.Vertices[1]);
        softBody.AddShape(segment);
        Assert.That(world.DynamicTree.IsActive(segment), Is.False);

        softBody.Vertices[0].Velocity = JVector.UnitX;
        world.Step((Real)0.01, multiThread: false);
        Assert.That(world.DynamicTree.IsActive(segment), Is.True);
    }

    [Test]
    public void DestroyAfterWorldClear_IsSafeAndIdempotent()
    {
        using var world = new World();
        SoftBody softBody = CreateSoftBody(world);

        world.Clear();

        Assert.That(softBody.IsActive, Is.False);
        Assert.DoesNotThrow(softBody.Destroy);
        Assert.DoesNotThrow(softBody.Destroy);
        Assert.That(softBody.Vertices, Is.Empty);
        Assert.That(softBody.Springs, Is.Empty);
        Assert.That(softBody.Shapes, Is.Empty);
    }

    [Test]
    public void StepAfterWorldClear_CleansUpSoftBody()
    {
        using var world = new World();
        SoftBody softBody = CreateSoftBody(world);

        world.Clear();
        world.Step((Real)1.0 / 60, multiThread: false);

        Assert.That(softBody.Vertices, Is.Empty);
        Assert.That(softBody.Springs, Is.Empty);
        Assert.That(softBody.Shapes, Is.Empty);
    }

    [Test]
    public void DestroyAfterWorldDispose_ClearsReferences()
    {
        var world = new World();
        SoftBody softBody = CreateSoftBody(world);

        world.Dispose();

        Assert.That(softBody.IsActive, Is.False);
        Assert.DoesNotThrow(softBody.Destroy);
        Assert.That(softBody.Vertices, Is.Empty);
        Assert.That(softBody.Springs, Is.Empty);
        Assert.That(softBody.Shapes, Is.Empty);
    }

    [Test]
    public void TriangleThickness_UpdatesBoundsAndRejectsNegativeValues()
    {
        using var world = new World();
        SoftBody softBody = CreateSoftBody(world);
        var triangle = (SoftBodyTriangle)softBody.Shapes[0];

        triangle.Thickness = (Real)4.0;

        Assert.That(triangle.WorldBoundingBox.Min.Z, Is.EqualTo((Real)(-2.0)));
        Assert.That(triangle.WorldBoundingBox.Max.Z, Is.EqualTo((Real)2.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => triangle.Thickness = (Real)(-1.0));
        Assert.That(triangle.Thickness, Is.EqualTo((Real)4.0));

        softBody.Destroy();
    }

    [Test]
    public void AddShape_DuplicateRegistrationDoesNotChangeShapeList()
    {
        using var world = new World();
        SoftBody softBody = CreateSoftBody(world);
        SoftBodyShape shape = softBody.Shapes[0];

        Assert.Throws<ArgumentException>(() => softBody.AddShape(shape));
        Assert.That(softBody.Shapes, Has.Count.EqualTo(1));
        Assert.That(softBody.Shapes[0], Is.SameAs(shape));

        softBody.Destroy();
    }
}
