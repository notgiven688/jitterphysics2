namespace JitterTests.Api;

[NonParallelizable]
public class LoggerTests
{
    [Test]
    public void ResizeEventsFireAfterTheNewStorageIsInPlace()
    {
        var pairs = new PairHashSet();
        var tree = new DynamicTree((_, _) => false);
        var events = new List<(LogEvent Event, int Length)>();
        var previous = Logger.Listener;
        try
        {
            Logger.Listener = e => events.Add((e, pairs.Slots.Length));
            for (int i = 0; i < PairHashSet.MinimumSize; i++)
                pairs.Add(new PairHashSet.Pair(i, i + 1));

            Assert.That(events, Is.EqualTo(new[] { (LogEvent.PairHashSetResized, pairs.Slots.Length) }));
            events.Clear();

            pairs.Clear();
            pairs.Trim();
            Assert.That(events, Is.EqualTo(new[] { (LogEvent.PairHashSetResized, PairHashSet.MinimumSize) }));
            events.Clear();

            Logger.Listener = e => events.Add((e, tree.Nodes.Length));
            // A binary tree with n leaves uses 2n - 1 nodes.
            for (int i = 0; i <= DynamicTree.InitialSize / 2; i++)
                tree.AddProxy(new SphereShape(1));

            Assert.That(events, Is.EqualTo(new[] { (LogEvent.DynamicTreeResized, DynamicTree.InitialSize + 1) }));
        }
        finally
        {
            Logger.Listener = previous;
        }
    }
}
