using Jitter2.Dynamics.Constraints;

namespace JitterTests.Behavior;

public class AddRemoveTests
{
    private World world = null!;

    [SetUp]
    public void Setup()
    {
        world = new World();
    }

    [TearDown]
    public void TearDown()
    {
        world.Dispose();
    }

    [TestCase]
    public void RemovingBodiesWhileEnumeratingRigidBodies_ThrowsInsteadOfSkipping()
    {
        for (int i = 0; i < 10; i++) world.CreateRigidBody();

        Assert.Throws<InvalidOperationException>(() =>
        {
            foreach (RigidBody body in world.RigidBodies)
            {
                if (body != world.NullBody) world.Remove(body);
            }
        });
    }

    private class FilterOut(IDynamicTreeProxy shape) : IBroadPhaseFilter
    {
        public bool Filter(IDynamicTreeProxy shapeA, IDynamicTreeProxy shapeB)
        {
            return shapeA != shape && shapeB != shape;
        }
    }

    [TestCase]
    public void DynamicTreeCalculateCost_ReturnsZeroForEmptyTree()
    {
        Assert.That(world.DynamicTree.CalculateCost(), Is.EqualTo(0.0d));

        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape());

        Assert.That(world.DynamicTree.CalculateCost(), Is.GreaterThan(0.0d));

        world.Remove(body);

        Assert.That(world.DynamicTree.CalculateCost(), Is.EqualTo(0.0d));
    }

    [TestCase]
    public void RemoveStaticShape1()
    {
        Shape staticShape = new BoxShape(1000);
        world.DynamicTree.AddProxy(staticShape);

        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape());

        world.BroadPhaseFilter = new FilterOut(staticShape);

        world.Step((Real)0.01);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 1);

        world.Clear();
        Assert.That(world.DynamicTree.HashSetInfo.Count == 0);
    }

    [TestCase]
    public void RemoveStaticShape0()
    {
        var staticShape = new BoxShape(1000);
        world.DynamicTree.AddProxy(staticShape);

        var body = world.CreateRigidBody();
        body.AddShape(new SphereShape());

        world.BroadPhaseFilter = new FilterOut(staticShape);

        world.Step((Real)0.01);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 1);

        world.Remove(body);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 0);
    }

    [TestCase]
    public void AddRemoveBodies()
    {
        void TinyStep() => world.Step((Real)1e-12);

        var bA = world.CreateRigidBody();
        bA.AddShape(new SphereShape());
        var bB = world.CreateRigidBody();
        bB.AddShape(new SphereShape());
        Assert.That(world.DynamicTree.HashSetInfo.Count == 1);
        var bC = world.CreateRigidBody();
        bC.AddShape(new SphereShape());
        Assert.That(world.DynamicTree.HashSetInfo.Count == 3);
        var bD = world.CreateRigidBody();
        bD.AddShape(new SphereShape());
        bD.AddShape(new SphereShape());
        Assert.That(world.DynamicTree.HashSetInfo.Count == 9);
        TinyStep();
        Assert.That(world.DynamicTree.HashSetInfo.Count == 9);
        world.Remove(bB);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 5);
        TinyStep();
        bD.RemoveShape(bD.Shapes[0]);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 3);
        TinyStep();
        world.Remove(bD);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 1);
        TinyStep();
        var nullShape = new SphereShape();
        world.NullBody.AddShape(nullShape);
        TinyStep();
        Assert.That(world.DynamicTree.HashSetInfo.Count == 3);
        TinyStep();
        // NullBody cannot be removed; remove the shape directly instead
        world.NullBody.RemoveShape(nullShape);
        Assert.That(world.DynamicTree.HashSetInfo.Count == 1);
        TinyStep();
    }

    [TestCase]
    public void RemoveBodyFromWrongWorld()
    {
        using World other = new World();
        var body = other.CreateRigidBody();

        Assert.Throws<ArgumentException>(() => world.Remove(body));
    }

    [Test]
    public void RemoveBodyTwice_ThrowsWithoutChangingWorld()
    {
        RigidBody body = world.CreateRigidBody();
        world.Remove(body);

        Assert.Throws<InvalidOperationException>(() => world.Remove(body));
        world.ParallelExecutor = null;
        Assert.DoesNotThrow(() => world.Step((Real)1.0 / 60));
    }

    [TestCase]
    public void RemoveConstraintFromWrongWorld()
    {
        using World other = new World();
        var b1 = other.CreateRigidBody();
        var b2 = other.CreateRigidBody();
        var constraint = other.CreateConstraint<BallSocket>(b1, b2);

        Assert.Throws<ArgumentException>(() => world.Remove(constraint));
    }

    [Test]
    public void RemoveConstraintTwice_ThrowsWithoutChangingWorld()
    {
        RigidBody body1 = world.CreateRigidBody();
        RigidBody body2 = world.CreateRigidBody();
        BallSocket constraint = world.CreateConstraint<BallSocket>(body1, body2);
        world.Remove(constraint);

        Assert.Throws<InvalidOperationException>(() => world.Remove(constraint));
        world.ParallelExecutor = null;
        Assert.DoesNotThrow(() => world.Step((Real)1.0 / 60));
    }

    [TestCase]
    public void CreateConstraintWithForeignBody()
    {
        using World other = new World();
        var local = world.CreateRigidBody();
        var foreign = other.CreateRigidBody();

        var body1 = Assert.Throws<ArgumentException>(() => world.CreateConstraint<BallSocket>(foreign, local));
        Assert.That(body1!.ParamName, Is.EqualTo("body1"));

        var body2 = Assert.Throws<ArgumentException>(() => world.CreateConstraint<BallSocket>(local, foreign));
        Assert.That(body2!.ParamName, Is.EqualTo("body2"));
    }
}
