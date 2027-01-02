/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Diagnostics;

namespace Jitter2.Parallelization;

/// <summary>
/// Divides index ranges into batches.
/// </summary>
internal static class Parallel
{
    /// <summary>
    /// An index range that includes <see cref="Start"/> and excludes <see cref="End"/>.
    /// </summary>
    internal readonly struct Batch(int start, int end)
    {
        /// <summary>Returns a string representation of the batch.</summary>
        public override string ToString()
        {
            return $"Batch(Start: {Start}, End: {End})";
        }

        /// <summary>The inclusive start index of the batch.</summary>
        public readonly int Start = start;

        /// <summary>The exclusive end index of the batch.</summary>
        public readonly int End = end;
    }

    /// <summary>
    /// Computes the start and end indices for a specific part of an evenly divided range.
    /// </summary>
    /// <param name="numElements">The total number of elements to divide.</param>
    /// <param name="numDivisions">The number of divisions (parts).</param>
    /// <param name="part">The zero-based index of the part.</param>
    /// <param name="start">The inclusive start index for the specified part.</param>
    /// <param name="end">The exclusive end index for the specified part.</param>
    /// <remarks>
    /// Distributes remainder elements across the first parts. For example, with 14 elements
    /// and 4 divisions: part 0 gets [0,4), part 1 gets [4,8), part 2 gets [8,11), part 3 gets [11,14).
    /// </remarks>
    internal static void GetBounds(int numElements, int numDivisions, int part, out int start, out int end)
    {
        Debug.Assert(part < numDivisions);

        int div = Math.DivRem(numElements, numDivisions, out int mod);

        start = div * part + Math.Min(part, mod);
        end = start + div + (part < mod ? 1 : 0);
    }
}

// Reuse the indexed callback and its range across synchronous dispatches. Each owner
// (world, tree or collector) uses its own runner, so different worlds can run concurrently.
internal sealed class BatchRunner
{
    private readonly Action<int> runJob;
    private Action<Parallel.Batch>? action;
    private int count, jobCount;

    public BatchRunner() => runJob = RunJob;

    public void RunBatches(IParallelExecutor? executor, int count, int threshold, Action<Parallel.Batch> action)
    {
        if (executor == null) action(new Parallel.Batch(0, count));
        else Run(executor, count, Math.Min(executor.ThreadCount, count / threshold + 1), action);
    }

    public void Run(IParallelExecutor executor, int count, int jobCount, Action<Parallel.Batch> action)
    {
        if (jobCount == 1)
        {
            action(new Parallel.Batch(0, count));
            return;
        }

        if (this.action != null) throw new InvalidOperationException("A batch is already running.");
        this.count = count;
        this.jobCount = jobCount;
        this.action = action;
        try
        {
            executor.DispatchJobs(jobCount, runJob);
        }
        finally
        {
            this.action = null;
        }
    }

    private void RunJob(int index)
    {
        Parallel.GetBounds(count, jobCount, index, out int start, out int end);
        action!(new Parallel.Batch(start, end));
    }
}
