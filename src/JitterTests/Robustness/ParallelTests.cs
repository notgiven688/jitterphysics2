using System.Diagnostics;
using Jitter2.Unmanaged;
using ReaderWriterLock = Jitter2.Parallelization.ReaderWriterLock;

namespace JitterTests.Robustness;

public class ParallelTests
{
    private static volatile int current;

    [Test]
    public void Parallelization_ExportsOnlyTheExecutorAndDefaultPool()
    {
        var executor = typeof(IParallelExecutor);
        var exported = executor.Assembly.GetExportedTypes().Where(type => type.Namespace == executor.Namespace);
        Assert.That(exported, Is.EquivalentTo(new[] { executor, typeof(JitterThreadPool) }));
    }

#pragma warning disable CS0649
    private struct BufferItem
    {
        public int InternalId;
        public int Value;
    }
#pragma warning restore CS0649

    [TestCase]
    public static void ReaderWriterLockTest()
    {
        ReaderWriterLock rwl = new();

        int[] test = new int[40];
        List<Task> tasks = new();

        // 4 readers
        for (int i = 0; i < 4; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                Stopwatch sw = Stopwatch.StartNew();
                while (true)
                {
                    if (sw.ElapsedMilliseconds > 1000) break;
                    rwl.EnterReadLock();
                    test[current]++;
                    rwl.ExitReadLock();
                }
            }));
        }

        // 1 writer
        tasks.Add(Task.Run(() =>
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                if (sw.ElapsedMilliseconds > 1000) break;
                Thread.Sleep(10);
                rwl.EnterWriteLock();
                test[current] = 0;
                current = (current + 1) % test.Length;
                rwl.ExitWriteLock();
            }
        }));

        Task.WaitAll(tasks.ToArray());
        test[current] = 0;

        for (int i = 0; i < test.Length; i++)
        {
            Assert.That(test[i], Is.EqualTo(0));
        }
    }

    [TestCase]
    public static void PartitionedBuffer_ResizePreservesHandlesAndReleasesLock()
    {
        using var buffer = new PartitionedBuffer<BufferItem>(1);

        var first = buffer.Allocate(active: true, clear: true);
        first.Data.Value = 17;

        var second = buffer.Allocate(active: false, clear: true);
        second.Data.Value = 23;

        Assert.That(buffer.Count, Is.EqualTo(2));
        Assert.That(buffer.Active.Length, Is.EqualTo(1));
        Assert.That(buffer.Inactive.Length, Is.EqualTo(1));
        Assert.That(first.Data.Value, Is.EqualTo(17));
        Assert.That(second.Data.Value, Is.EqualTo(23));
        Assert.That(buffer.IsActive(first), Is.True);
        Assert.That(buffer.IsActive(second), Is.False);

        buffer.EnterResizeReadLock();
        buffer.ExitResizeReadLock();
    }
}
