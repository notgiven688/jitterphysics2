namespace JitterTests.Behavior;

public class StackingTests
{
    private World world = null!;

    [SetUp]
    public void Setup()
    {
        world = new World()
        {
            AllowDeactivation = false
        };
    }

    [TearDown]
    public void TearDown()
    {
        world.Dispose();
    }

    [TestCase]
    public void SimpleStack()
    {
        world.SolverIterations = (4, 4);

        RigidBody last = Helper.BuildSimpleStack(world);

        Real stackHeight = last.Position.Y;
        Helper.AdvanceWorld(world, 10, (Real)(1.0 / 100.0));
        Real delta = MathR.Abs(stackHeight - last.Position.Y);

        Assert.That(delta, Is.LessThan(1));
    }

    [TestCase(0, 0, 0, true)]
    [TestCase(0, 0, 0, false)]
    [TestCase(1, 0, 0, true)]
    public void PyramidStack(int x, int y, int z, bool multiThread)
    {
        world.ParallelExecutor = multiThread ? JitterThreadPool.Shared : null;
        world.SolverIterations = (4, 4);

        RigidBody last = Helper.BuildPyramidBox(world, new JVector(x, y, z));

        Real stackHeight = last.Position.Y;
        Helper.AdvanceWorld(world, 10, (Real)(1.0 / 100.0));
        Real delta = MathR.Abs(stackHeight - last.Position.Y);

        Assert.That(delta, Is.LessThan(1f));
    }

    [TestCase(0, 0, 0, true)]
    [TestCase(1000, 1000, 1000, true)]
    public void PyramidStackCylinder(int x, int y, int z, bool multiThread)
    {
        world.ParallelExecutor = multiThread ? JitterThreadPool.Shared : null;
        world.SolverIterations = (4, 4);

        RigidBody last = Helper.BuildPyramidCylinder(world, new JVector(x, y, z));

        Real stackHeight = last.Position.Y;
        Helper.AdvanceWorld(world, 6, (Real)(1.0 / 100.0));
        Real delta = MathR.Abs(stackHeight - last.Position.Y);

        Assert.That(delta, Is.LessThan(1f));
    }

    [TestCase(true)]
    public void TowerStack(bool multiThread)
    {
        world.ParallelExecutor = multiThread ? JitterThreadPool.Shared : null;
        world.SolverIterations = (8, 4);

        RigidBody last = Helper.BuildTower(world, JVector.Zero, 30);

        Real stackHeight = last.Position.Y;
        Helper.AdvanceWorld(world, 8, (Real)(1.0 / 100.0));
        Real delta = MathR.Abs(stackHeight - last.Position.Y);

        Assert.That(delta, Is.LessThan(1f));
    }
}
