/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using Jitter2.Parallelization;

namespace Jitter2.Collision;

/// <summary>
/// A narrow phase filter that can defer discrete contacts until all overlapping
/// pairs have been tested. Assign it to <see cref="World.NarrowPhaseFilter"/>.
/// </summary>
/// <remarks>
/// <para>
/// For each discrete hit, <see cref="INarrowPhaseFilter.Filter"/> can return
/// <see langword="true"/> for normal registration or save the hit and return
/// <see langword="false"/>. Register saved contacts in <see cref="Flush"/>
/// using <c>World.RegisterContact</c> with the original shape IDs and body order.
/// </para>
/// <para>
/// The world calls <see cref="Begin"/> and <see cref="Flush"/> on the stepping
/// thread. Filter calls between them may run concurrently. Swept contacts are
/// filtered after <see cref="Flush"/> and require an immediate decision.
/// Keep separate state for each world if the collector is shared.
/// </para>
/// </remarks>
public interface INarrowPhaseCollector : INarrowPhaseFilter
{
    /// <summary>
    /// Starts a discrete collision pass. Prepare an empty buffer for this world.
    /// </summary>
    /// <param name="world">The world being stepped.</param>
    /// <param name="executor">The executor for this pass, or <see langword="null"/> for serial execution.</param>
    [CallbackThread(ThreadContext.MainThread)]
    void Begin(World world, IParallelExecutor? executor);

    /// <summary>
    /// Called once after all discrete filter calls have finished, even if there
    /// were no hits. Finish registering contacts before returning.
    /// </summary>
    /// <param name="world">The world being stepped.</param>
    [CallbackThread(ThreadContext.MainThread)]
    void Flush(World world);

    /// <summary>
    /// Discards pending contacts after an interrupted pass or releases cached
    /// storage when <see cref="World.Trim"/> is called. The default does nothing.
    /// Implementations should avoid throwing so the original exception is preserved.
    /// </summary>
    /// <param name="world">The world whose state should be discarded.</param>
    [CallbackThread(ThreadContext.MainThread)]
    void Reset(World world) { }
}
