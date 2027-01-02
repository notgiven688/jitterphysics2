using Jitter2.Collision;

namespace JitterTests.Behavior;

public class DynamicTreeFilterTests
{
    private sealed class Proxy(int x) : IDynamicTreeProxy
    {
        public int NodePtr { get; set; } = DynamicTree.NullNode;
        public int SetIndex { get; set; } = -1;
        public JVector Velocity => JVector.Zero;
        public JBoundingBox WorldBoundingBox { get; set; } = Box(x);
    }

    private static JBoundingBox Box(int x) => new(new JVector(x), new JVector(x + 1));

    [Test]
    public void FailedScanRetriesMovedLeavesWithoutFurtherMotion([Values] bool multiThread)
    {
        using var pool = multiThread ? new JitterThreadPool(4) : null;
        var failure = new InvalidOperationException("Filter failed.");
        Proxy? rejected = null;
        var tree = new DynamicTree((a, _) => ReferenceEquals(a, rejected) ? throw failure : true);

        // Each moved leaf has one stationary partner, so no other scan can add its pair.
        const int count = 96;
        var moving = new Proxy[count];
        for (int i = 0; i < count; i++)
        {
            tree.AddProxy(new Proxy(i * 8));
            moving[i] = new Proxy(i * 8 + 4);
            tree.AddProxy(moving[i]);
            moving[i].WorldBoundingBox = Box(i * 8);
        }

        rejected = moving[1];
        Assert.That(Assert.Throws<InvalidOperationException>(() => tree.Update(0, pool)), Is.SameAs(failure));
        tree.DeactivateProxy(moving[1]);
        rejected = null;
        tree.Update(0, pool);
        Assert.That(tree.HashSetInfo.Count, Is.EqualTo(count));
        Assert.That(tree.IsActive(moving[1]), Is.False);
        tree.Update(0, pool);
        Assert.That(tree.UpdatedProxyCount, Is.Zero);
    }

    [Test]
    public void FailedSingleUpdateRetriesOnNextTreeUpdate([Values] bool active)
    {
        bool fail = false;
        var tree = new DynamicTree((_, _) => fail ? throw new InvalidOperationException() : true);
        var moving = new Proxy(8);
        tree.AddProxy(new Proxy(0));
        tree.AddProxy(moving, active);
        moving.WorldBoundingBox = Box(0);

        fail = true;
        Assert.Throws<InvalidOperationException>(() => tree.Update(moving));
        Assert.Throws<InvalidOperationException>(() => tree.Update(0));
        fail = false;
        tree.Update(0);

        Assert.That(tree.HashSetInfo.Count, Is.EqualTo(1));
        Assert.That(tree.IsActive(moving), Is.EqualTo(active));
    }

    [Test]
    public void RemoveProxyDoesNotConsultFilter()
    {
        bool fail = false;
        var tree = new DynamicTree((_, _) => fail ? throw new InvalidOperationException() : true);
        var proxy = new Proxy(0);
        tree.AddProxy(new Proxy(0));
        tree.AddProxy(proxy);

        fail = true;
        tree.RemoveProxy(proxy);
        Assert.That(tree.HashSetInfo.Count, Is.Zero);
    }

    [Test]
    public void ChangingFilterUpdatesPairsForStationaryProxies()
    {
        var tree = new DynamicTree((_, _) => false);
        tree.AddProxy(new SphereShape(1));
        tree.AddProxy(new SphereShape(1));

        Assert.That(tree.HashSetInfo.Count, Is.Zero);

        tree.Filter = (_, _) => true;

        int overlapCount = 0;
        tree.EnumerateOverlaps((_, _) => overlapCount++);
        Assert.That(tree.HashSetInfo.Count, Is.EqualTo(1));
        Assert.That(overlapCount, Is.EqualTo(1));

        tree.Filter = (_, _) => false;

        Assert.That(tree.HashSetInfo.Count, Is.Zero);
    }

    [Test]
    public void ThrowingReplacementFilterPreservesExistingPairs()
    {
        var tree = new DynamicTree((_, _) => true);
        tree.AddProxy(new SphereShape(1));
        tree.AddProxy(new SphereShape(1));
        tree.AddProxy(new SphereShape(1));
        var originalFilter = tree.Filter;
        int filterCalls = 0;

        Assert.Throws<InvalidOperationException>(() =>
            tree.Filter = (_, _) => ++filterCalls == 1
                ? true
                : throw new InvalidOperationException());

        Assert.That(tree.Filter, Is.SameAs(originalFilter));
        Assert.That(tree.HashSetInfo.Count, Is.EqualTo(3));

        int overlapCount = 0;
        tree.EnumerateOverlaps((_, _) => overlapCount++);
        Assert.That(overlapCount, Is.EqualTo(3));
    }
}
