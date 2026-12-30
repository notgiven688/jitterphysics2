using System.Reflection;
using Jitter2.Collision;
using Jitter2.DataStructures;
using Jitter2.Unmanaged;

namespace JitterTests.Robustness;

public class WorldTrimTests
{
    [Test]
    public void Trim_ReducesWorldStorageAndKeepsRemainingObjectsValid()
    {
        using var world = new World();
        var bodies = new List<RigidBody>();

        for (int i = 0; i < 1100; i++)
        {
            RigidBody body = world.CreateRigidBody();
            bodies.Add(body);
        }

        var rigidBodyBuffer = GetField<PartitionedBuffer<RigidBodyData>>(world, "memRigidBodies");
        var bodySet = GetField<PartitionedSet<RigidBody>>(world, "bodies");
        var islandSet = GetField<PartitionedSet<Island>>(world, "islands");

        Assert.That(bodySet.Capacity, Is.GreaterThan(1024));
        Assert.That(islandSet.Capacity, Is.GreaterThan(1024));
        Assert.That(GetPartitionedBufferCapacity(rigidBodyBuffer), Is.GreaterThan(1024));

        RigidBody body1 = bodies[0];
        RigidBody body2 = bodies[1];

        for (int i = bodies.Count - 1; i >= 2; i--)
        {
            world.Remove(bodies[i]);
        }

        int beforeBodySet = bodySet.Capacity;
        int beforeIslandSet = islandSet.Capacity;
        int beforeRigidBodies = GetPartitionedBufferCapacity(rigidBodyBuffer);

        world.Trim();

        Assert.That(bodySet.Capacity, Is.LessThan(beforeBodySet));
        Assert.That(islandSet.Capacity, Is.LessThan(beforeIslandSet));
        Assert.That(GetPartitionedBufferCapacity(rigidBodyBuffer), Is.EqualTo(beforeRigidBodies));

        Assert.That(bodySet.Capacity, Is.EqualTo(1024));
        Assert.That(islandSet.Capacity, Is.EqualTo(1024));
        Assert.That(world.RigidBodies.Count, Is.EqualTo(3));
        Assert.That(body1.IsValid, Is.True);
        Assert.That(body2.IsValid, Is.True);
        Assert.That(world.NullBody.IsValid, Is.True);
    }

    [Test]
    public void Trim_ReleasesContactSortingBuffersAndAllowsFurtherSteps()
    {
        using var world = new World { Gravity = JVector.Zero };
        world.CreateRigidBody().AddShape(new BoxShape(1));
        var body = world.CreateRigidBody();
        body.Position = new JVector(0, (Real)0.9, 0);
        body.AddShape(new BoxShape(1));

        var coloring = GetField<ContactColoring>(world, "contactColoring");
        string[] buffers = ["sortKeys", "key1", "key2", "order", "scratch"];

        void StepBothModes()
        {
            world.SolveMode = SolveMode.Deterministic;
            world.Step((Real)0.01, false);
            world.SolveMode = SolveMode.Regular;
            world.Step((Real)0.01, false);
            foreach (string name in buffers) Assert.That(GetField<Array>(coloring, name), Is.Not.Empty, name);
        }

        StepBothModes();
        world.Trim();
        foreach (string name in buffers) Assert.That(GetField<Array>(coloring, name), Is.Empty, name);
        StepBothModes();
    }

    [Test]
    public void Trim_ReleasesCcdBuffersAndPreservesLiveContacts()
    {
        using var world = new World { Gravity = JVector.Zero };
        const int pairs = 8;
        for (int i = 0; i < pairs; i++)
        {
            var mover = world.CreateRigidBody();
            mover.AddShape(new SphereShape((Real)0.25));
            mover.Position = new JVector(0, 0, i * 4);
            mover.Velocity = new JVector(100, 0, 0);
            mover.EnableCcd = true;
            var target = world.CreateRigidBody();
            target.AddShape(new SphereShape((Real)0.25));
            target.Position = new JVector(1, 0, i * 4);
            target.MotionType = MotionType.Static;
        }

        world.Step((Real)0.01, multiThread: false);
        var shapes = GetField<List<RigidBodyShape>>(world, "ccdShapes");
        var contacts = GetField<List<Arbiter>>(world, "ccdContacts");
        var lookup = GetField<Dictionary<ArbiterKey, Arbiter>>(world, "ccdPairs");
        Assert.That(shapes.Capacity, Is.GreaterThanOrEqualTo(pairs));
        Assert.That(contacts.Capacity, Is.GreaterThanOrEqualTo(pairs));
        Assert.That(lookup.EnsureCapacity(0), Is.GreaterThanOrEqualTo(pairs));

        world.Trim();

        Assert.That(shapes.Capacity, Is.Zero);
        Assert.That(contacts.Capacity, Is.Zero);
        Assert.That(lookup.EnsureCapacity(0), Is.LessThan(pairs));
        Assert.That(world.RawData.Contacts.Length, Is.EqualTo(pairs));
        world.Step((Real)0.01, multiThread: false);
    }

    [Test]
    public void Trim_OnDisposedWorld_Throws()
    {
        var world = new World();
        world.Dispose();

        Assert.Throws<ObjectDisposedException>(() => world.Trim());
    }

    private static T GetField<T>(object instance, string name)
    {
        return (T)instance.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(instance)!;
    }

    private static int GetPartitionedBufferCapacity<T>(PartitionedBuffer<T> buffer) where T : unmanaged
    {
        return GetField<int>(buffer, "size");
    }
}
