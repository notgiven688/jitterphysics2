/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;

namespace Jitter2.Parallelization;

/// <summary>
/// Executes independent jobs and cooperating workers for a <see cref="World"/>.
/// </summary>
/// <remarks>
/// Both dispatches are synchronous. Each index is invoked exactly once on success.
/// Finish all started callbacks before returning or propagating an exception, and do
/// not retain callbacks. Jitter reuses the data they access after each dispatch.
/// An executor shared by concurrently stepped worlds must handle concurrent calls,
/// including overlapping <see cref="BeginStep"/> and <see cref="EndStep"/> pairs.
/// </remarks>
public interface IParallelExecutor
{
    /// <summary>
    /// The largest number of cooperating workers the executor can provide, including the
    /// caller if it participates. Must be positive and stable throughout a step.
    /// </summary>
    int ThreadCount { get; }

    /// <summary>
    /// Called before a multithreaded step or stabilization. Each successful call has a
    /// matching <see cref="EndStep"/> on the same thread, even if the simulation throws.
    /// </summary>
    void BeginStep() { }

    /// <summary>
    /// Invokes <paramref name="job"/> for each index in [0, <paramref name="jobCount"/>)
    /// and waits for completion. Jobs are independent and may run in any order, even
    /// sequentially. There may be more jobs than <see cref="ThreadCount"/>.
    /// </summary>
    void DispatchJobs(int jobCount, Action<int> job);

    /// <summary>
    /// Invokes <paramref name="worker"/> once for each index in [0, <paramref name="workerCount"/>)
    /// and waits for completion. All workers must be able to make progress while others
    /// are waiting at a barrier.
    /// </summary>
    /// <remarks>
    /// The count is between one and <see cref="ThreadCount"/> inclusive. Once one worker
    /// starts, all must run. A queue with a concurrency limit alone cannot guarantee this.
    /// The callback is responsible for releasing its own barriers on failure.
    /// </remarks>
    void DispatchWorkers(int workerCount, Action<int> worker);

    /// <summary>Called after a multithreaded step or stabilization has finished.</summary>
    void EndStep() { }
}
