namespace JitterTests.Api;

[NonParallelizable]
public class LoggerTests
{
    [Test]
    public void ListenerDistinguishesPairAndTreeResizes()
    {
        var pairs = new PairHashSet();
        var tree = new DynamicTree((_, _) => false);
        var events = new List<LogEvent>();
        var previous = Logger.Listener;
        try
        {
            Logger.Listener = events.Add;
            for (int i = 0; i < PairHashSet.MinimumSize; i++)
                pairs.Add(new PairHashSet.Pair(i, i + 1));

            Assert.That(events, Is.EqualTo(new[] { LogEvent.PairHashSetResize }));
            events.Clear();

            // A binary tree with n leaves uses 2n - 1 nodes.
            for (int i = 0; i <= DynamicTree.InitialSize / 2; i++)
                tree.AddProxy(new SphereShape(1));

            Assert.That(events, Is.EqualTo(new[] { LogEvent.DynamicTreeResize }));
        }
        finally
        {
            Logger.Listener = previous;
        }
    }
}
