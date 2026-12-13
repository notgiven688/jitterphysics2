/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Jitter2.DataStructures;
using Jitter2.LinearMath;
using Jitter2.Parallelization;

namespace Jitter2.Collision;

/// <summary>
/// Tracks objects by their bounding boxes to find potential collisions and answer spatial queries.
/// </summary>
/// <remarks>Supports moving objects and automatically improves the tree during updates.</remarks>
public partial class DynamicTree
{
    private struct OverlapEnumerationParam
    {
        public Action<IDynamicTreeProxy, IDynamicTreeProxy> Action;
        public Parallel.Batch Batch;
    }

    private readonly PartitionedSet<IDynamicTreeProxy> proxies = [];

    private readonly SlimBag<int> movedLeaves = [];
    private bool retryOverlapScan;

    /// <summary>
    /// Gets a read-only view of all proxies registered with this tree.
    /// </summary>
    public ReadOnlyPartitionedSet<IDynamicTreeProxy> Proxies => new(proxies);

    internal void Trim()
    {
        proxies.Trim();
        movedLeaves.Trim();
        tempList.TrimExcess();
        freeNodes.TrimExcess();
    }

    private PairHashSet potentialPairs = [];

    /// <summary>
    /// Sentinel value indicating a null/invalid node index.
    /// </summary>
    public const int NullNode = -1;

    /// <summary>
    /// Initial capacity of the internal node array.
    /// </summary>
    public const int InitialSize = 1024;

    /// <summary>
    /// Fraction of the potential pairs hash set to scan per update for pruning invalid entries.
    /// Each batch extends through the next empty slot to avoid splitting a probe run.
    /// </summary>
    public const int PruningFraction = 128;

    // Target minimum batch size before adjusting boundaries to empty slots.
    private const int MinimumPruneBatch = 256;

    /// <summary>
    /// Specifies the factor by which the bounding box in the dynamic tree structure is expanded. The expansion is calculated as
    /// <see cref="IDynamicTreeProxy.Velocity"/> * ExpandFactor * (1 + alpha), where alpha is a pseudo-random number in the range [0, 1).
    /// </summary>
    public const Real ExpandFactor = (Real)0.1;

    /// <summary>
    /// Constant margin added on every side of a proxy's bounding box in the tree.
    /// </summary>
    public const Real ExpandEps = (Real)0.1;

    /// <summary>
    /// Represents a node in the AABB tree.
    /// </summary>
    public struct Node
    {
        /// <summary>Index of the left child node, or <see cref="NullNode"/> if this is a leaf.</summary>
        public int Left;

        /// <summary>Index of the right child node, or <see cref="NullNode"/> if this is a leaf.</summary>
        public int Right;

        /// <summary>Index of the parent node, or <see cref="NullNode"/> if this is the root.</summary>
        public int Parent;

        /// <summary>
        /// The expanded bounding box of this node, used for broadphase culling.
        /// For leaf nodes, this is the proxy's bounding box expanded by velocity and a margin.
        /// For internal nodes, this is the union of its children's boxes.
        /// </summary>
        public TreeBox ExpandedBox;

        /// <summary>
        /// Number of leaf nodes contained in this subtree. Leaf nodes have a count of one.
        /// </summary>
        public int LeafCount;

        /// <summary>
        /// Height of this subtree. Leaf nodes have a height of zero.
        /// </summary>
        public int Height;

        /// <summary>
        /// The proxy associated with this node, or <c>null</c> for internal nodes.
        /// </summary>
        public IDynamicTreeProxy? Proxy;

        /// <summary>
        /// When set, forces the node to be updated in the next <see cref="DynamicTree.Update"/> call,
        /// even if its bounding box hasn't changed.
        /// </summary>
        public bool ForceUpdate;

        /// <summary>
        /// Returns <c>true</c> if this is a leaf node (has an associated proxy).
        /// </summary>
        public readonly bool IsLeaf => Proxy != null;
    }

    private Node[] nodes = new Node[InitialSize];

    /// <summary>
    /// Read-only view of the internal tree nodes for debugging or visualization.
    /// Do not cache the returned span across tree operations.
    /// </summary>
    public ReadOnlySpan<Node> Nodes => nodes.AsSpan(0, nodePointer + 1);

    private readonly Stack<int> freeNodes = [];
    private int nodePointer = -1;
    private int root = NullNode;

    /// <summary>
    /// Gets the index of the root node, or <see cref="NullNode"/> if the tree is empty.
    /// </summary>
    public int Root => root;

    private Func<IDynamicTreeProxy, IDynamicTreeProxy, bool> filter = null!;

    /// <summary>
    /// Gets or sets the filter function used to exclude proxy pairs from collision detection.
    /// </summary>
    /// <remarks>
    /// Return <c>false</c> to exclude a pair, for example shapes on the same body.
    /// Changing the filter rebuilds the list of potential pairs for registered proxies.
    /// If the filter throws while scanning for overlaps during an update, the exception
    /// propagates. Run <see cref="Update(bool, Real)"/> successfully before enumerating
    /// overlaps again so the tree can retry incomplete scans.
    /// </remarks>
    /// <exception cref="ArgumentNullException">Thrown when the value is null.</exception>
    public Func<IDynamicTreeProxy, IDynamicTreeProxy, bool> Filter
    {
        get => filter;
        set
        {
            ArgumentNullException.ThrowIfNull(value);

            if (proxies.Count == 0)
            {
                filter = value;
                return;
            }

            PairHashSet previousPairs = potentialPairs;
            var previousFilter = filter;
            var rebuiltPairs = new PairHashSet();

            filter = value;
            potentialPairs = rebuiltPairs;

            try
            {
                foreach (var proxy in proxies)
                {
                    OverlapCheckAdd(root, proxy.NodePtr);
                }
            }
            catch
            {
                filter = previousFilter;
                potentialPairs = previousPairs;
                throw;
            }
        }
    }

    private readonly Action<OverlapEnumerationParam> enumerateOverlaps;
    private readonly Action<Parallel.Batch> updateBoundingBoxes;
    private readonly Action<Parallel.Batch> scanForOverlaps;
    private readonly Action<Parallel.Batch> pruneInvalidPairs;

    private readonly Random random = new(1234);
    private readonly Func<double> rndFunc;

    /// <summary>
    /// Initializes a new instance of the <see cref="DynamicTree"/> class.
    /// </summary>
    /// <param name="filter">
    /// A function that returns <c>false</c> to exclude a proxy pair from collision detection.
    /// See <see cref="Filter"/>.
    /// </param>
    /// <exception cref="ArgumentNullException">
    /// Thrown when <paramref name="filter"/> is <see langword="null"/>.
    /// </exception>
    public DynamicTree(Func<IDynamicTreeProxy, IDynamicTreeProxy, bool> filter)
    {
        enumerateOverlaps = EnumerateOverlapsCallback;
        updateBoundingBoxes = UpdateBoundingBoxesCallback;
        scanForOverlaps = ScanForOverlapsCallback;
        pruneInvalidPairs = PruneInvalidPairsCallback;

        rndFunc = () => random.NextDouble();

        Filter = filter;
    }

    /// <summary>
    /// Profiling buckets for <see cref="DebugTimings"/>, representing stages of <see cref="Update"/>.
    /// </summary>
    public enum Timings
    {
        /// <summary>Time spent removing stale pairs from the potential pairs set.</summary>
        PruneInvalidPairs,

        /// <summary>Time spent updating proxy bounding boxes, including movement detection.</summary>
        UpdateBoundingBoxes,

        /// <summary>Always zero. Movement detection is included in <see cref="UpdateBoundingBoxes"/>.</summary>
        ScanMoved,

        /// <summary>Time spent reinserting moved proxies into the tree.</summary>
        UpdateProxies,

        /// <summary>Time spent scanning for new overlapping pairs.</summary>
        ScanOverlaps,

        /// <summary>Time spent on incremental tree optimization.</summary>
        Optimize,

        /// <summary>Sentinel value for array sizing. Not a real timing bucket.</summary>
        Last
    }

    private readonly double[] debugTimings = new double[(int)Timings.Last];

    /// <summary>
    /// Contains timings for the stages of the last call to <see cref="Update"/>.
    /// Values are in milliseconds. Index using <c>(int)Timings.XYZ</c>.
    /// </summary>
    public ReadOnlySpan<double> DebugTimings => debugTimings;

    /// <summary>
    /// Gets the number of active proxies selected for reinsertion during the last
    /// <see cref="Update(bool, Real)"/>. This includes newly activated proxies.
    /// </summary>
    public int UpdatedProxyCount => movedLeaves.Count;

    /// <summary>
    /// Gets the total allocated slot count and the number of entries in the internal hash set
    /// used to store potential overlaps. Entries can include stale pairs awaiting pruning.
    /// Use <see cref="EnumerateOverlaps"/> to test the current proxy bounds.
    /// </summary>
    public (int TotalSize, int Count) HashSetInfo => (potentialPairs.Slots.Length, potentialPairs.Count);

    private void EnumerateOverlapsCallback(OverlapEnumerationParam parameter)
    {
        var batch = parameter.Batch;

        for (int e = batch.Start; e < batch.End; e++)
        {
            var node = potentialPairs.Slots[e];
            if (node.ID == 0) continue;

            var proxyA = nodes[node.ID1].Proxy;
            var proxyB = nodes[node.ID2].Proxy;

            if (proxyA == null || proxyB == null) continue;
            if (!Filter(proxyA, proxyB)) continue;

            if (!JBoundingBox.Disjoint(proxyA.WorldBoundingBox, proxyB.WorldBoundingBox))
            {
                parameter.Action(proxyA, proxyB);
            }
        }
    }

    /// <summary>
    /// Invokes the action for each stored pair that passes the filter and whose current
    /// world bounding boxes overlap. This does not test the underlying shapes.
    /// </summary>
    /// <param name="action">The action to invoke for each overlapping pair.</param>
    /// <param name="multiThread">If <c>true</c>, uses multithreading for enumeration.</param>
    public void EnumerateOverlaps(Action<IDynamicTreeProxy, IDynamicTreeProxy> action, bool multiThread = false)
    {
        if (potentialPairs.Count == 0) return;

        OverlapEnumerationParam overlapEnumerationParam;
        overlapEnumerationParam.Action = action;

        int slotsLength = potentialPairs.Slots.Length;

        if (multiThread)
        {
            var tpi = ThreadPool.Instance;

            // Typically, this is the first multithreaded phase of a simulation step.
            // Threads may still be asleep, so we use multiple tasks per thread
            // to improve load distribution as they wake up.
            const int taskMultiplier = 6;
            int taskCount = tpi.ThreadCount * taskMultiplier;

            for (int i = 0; i < taskCount; i++)
            {
                Parallel.GetBounds(slotsLength, taskCount, i, out int start, out int end);
                overlapEnumerationParam.Batch = new Parallel.Batch(start, end);
                tpi.AddTask(enumerateOverlaps, overlapEnumerationParam);
            }

            tpi.Execute();
        }
        else
        {
            overlapEnumerationParam.Batch = new Parallel.Batch(0, slotsLength);
            EnumerateOverlapsCallback(overlapEnumerationParam);
        }
    }

    /// <summary>
    /// Updates all active proxies in the tree.
    /// Each proxy is checked for movement immediately after its own bounds update.
    /// Other proxies may still be updating at that point.
    /// </summary>
    /// <param name="multiThread">If <c>true</c>, uses multithreading for the update.</param>
    /// <param name="dt">The timestep in seconds, used for velocity-based bounding box expansion.</param>
    public void Update(bool multiThread, Real dt)
    {
        long time = Stopwatch.GetTimestamp();
        double invFrequency = 1.0d / Stopwatch.Frequency;

        void SetTime(Timings type)
        {
            long ctime = Stopwatch.GetTimestamp();
            double delta = (ctime - time) * 1000.0d;
            debugTimings[(int)type] = delta * invFrequency;
            time = ctime;
        }

        this.stepDt = dt;

        Tracer.ProfileBegin(TraceName.PruneInvalidPairs);
        PruneInvalidPairs(multiThread);
        Tracer.ProfileEnd(TraceName.PruneInvalidPairs);
        SetTime(Timings.PruneInvalidPairs);

        Tracer.ProfileBegin(TraceName.UpdateBoundingBoxes);
        movedLeaves.Clear();
        var batch = new Parallel.Batch(0, proxies.ActiveCount);
        if (multiThread) proxies.ParallelForBatch(256, updateBoundingBoxes);
        else UpdateBoundingBoxesCallback(batch);
        Tracer.ProfileEnd(TraceName.UpdateBoundingBoxes);
        SetTime(Timings.UpdateBoundingBoxes);

        Tracer.ProfileBegin(TraceName.UpdateProxies);
        for (int i = 0; i < movedLeaves.Count; i++)
        {
            ReinsertLeaf(movedLeaves[i]);
        }
        Tracer.ProfileEnd(TraceName.UpdateProxies);
        SetTime(Timings.UpdateProxies);

        Tracer.ProfileBegin(TraceName.OptimizeBroadPhase);
        if (EnableAutomaticOptimization) OptimizeIncrementally(AutomaticOptimizationBudget);
        Tracer.ProfileEnd(TraceName.OptimizeBroadPhase);
        SetTime(Timings.Optimize);

        Tracer.ProfileBegin(TraceName.ScanOverlaps);
        try
        {
            if (retryOverlapScan) RetryInactiveOverlaps();
            if (multiThread) movedLeaves.ParallelForBatch(24, scanForOverlaps);
            else ScanForOverlapsCallback(new Parallel.Batch(0, movedLeaves.Count));
        }
        catch
        {
            // Workers have finished. The new bounds are already installed, so a stationary
            // leaf would otherwise skip the next scan. Adding the same pair twice is safe.
            for (int i = 0; i < movedLeaves.Count; i++) nodes[movedLeaves[i]].ForceUpdate = true;
            retryOverlapScan = true;
            throw;
        }
        finally
        {
            Tracer.ProfileEnd(TraceName.ScanOverlaps);
        }
        SetTime(Timings.ScanOverlaps);
    }

    private void RetryInactiveOverlaps()
    {
        // A failed leaf may have gone to sleep. Only active proxies pass through
        // UpdateBoundingBoxesCallback, so scan inactive leaves in place.
        for (int i = proxies.ActiveCount; i < proxies.Count; i++)
        {
            int index = proxies[i].NodePtr;
            if (!nodes[index].ForceUpdate) continue;
            OverlapCheckAdd(root, index);
            nodes[index].ForceUpdate = false;
        }
        retryOverlapScan = false;
    }

    private Real stepDt;

    private void UpdateBoundingBoxesCallback(Parallel.Batch batch)
    {
        bool concurrent = batch.Start != 0 || batch.End != proxies.ActiveCount;
        for (int i = batch.Start; i < batch.End; i++)
        {
            var proxy = proxies[i];
            if (proxy is IUpdatableBoundingBox updatable) updatable.UpdateWorldBoundingBox(stepDt);

            int index = proxy.NodePtr;
            ref var node = ref nodes[index];
            if (!node.ForceUpdate && node.ExpandedBox.Contains(proxy.WorldBoundingBox)) continue;

            if (concurrent) movedLeaves.ConcurrentAdd(index);
            else movedLeaves.Add(index);
        }
    }

    private void ThrowIfUnregistered(IDynamicTreeProxy proxy)
    {
        ArgumentNullException.ThrowIfNull(proxy);
        if (!proxies.Contains(proxy))
            throw new InvalidOperationException("The proxy is not registered with this tree instance.");
    }

    /// <summary>
    /// Forces an immediate update of a single proxy in the tree.
    /// </summary>
    /// <typeparam name="T">The proxy type.</typeparam>
    /// <param name="proxy">The proxy to update.</param>
    /// <exception cref="InvalidOperationException">Thrown if the proxy is not registered with this tree.</exception>
    public void Update<T>(T proxy) where T : class, IDynamicTreeProxy
        => Update(proxy, (Real)0.0);

    /// <summary>
    /// Forces an immediate update of a single proxy in the tree using the specified timestep.
    /// </summary>
    /// <typeparam name="T">The proxy type.</typeparam>
    /// <param name="proxy">The proxy to update.</param>
    /// <param name="dt">The timestep passed to an <see cref="IUpdatableBoundingBox"/> proxy when updating its bounding box.</param>
    /// <exception cref="InvalidOperationException">Thrown if the proxy is not registered with this tree.</exception>
    public void Update<T>(T proxy, Real dt) where T : class, IDynamicTreeProxy
    {
        ThrowIfUnregistered(proxy);
        if (proxy is IUpdatableBoundingBox sh) sh.UpdateWorldBoundingBox(dt);
        OverlapCheckRemove(root, proxy.NodePtr);
        InternalRemoveProxy(proxy);
        InternalAddProxy(proxy);
        try
        {
            OverlapCheckAdd(root, proxy.NodePtr);
        }
        catch
        {
            nodes[proxy.NodePtr].ForceUpdate = true;
            retryOverlapScan = true;
            throw;
        }
    }

    /// <summary>
    /// Adds a proxy to the tree.
    /// </summary>
    /// <typeparam name="T">The proxy type.</typeparam>
    /// <param name="proxy">The proxy to add.</param>
    /// <param name="active">If <c>true</c>, the proxy is tracked for movement each update.</param>
    /// <exception cref="ArgumentNullException">Thrown if <paramref name="proxy"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="proxy"/> is already registered with this tree instance.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="proxy"/>'s bounding box is too large for robust tree optimization.
    /// </exception>
    public void AddProxy<T>(T proxy, bool active = true) where T : class, IDynamicTreeProxy
    {
        ArgumentNullException.ThrowIfNull(proxy);
        if (proxies.Contains(proxy))
        {
            throw new ArgumentException(
                $"The proxy '{proxy}' has already been added to this tree instance.", nameof(proxy));
        }

        // 2^53 (approx 9e15) is the limit where double-precision values lose integer precision
        // (i.e., x + 1.0 == x). Beyond this surface area, the Surface Area Heuristic (SAH)
        // cannot detect small changes, causing tree insertion and optimization to degrade.
        //
        // Note: Since TreeBox calculates surface area using 'double', this assertion
        // is valid and necessary for both Single (float) and Double (double) precision builds.
        double surfaceArea = proxy.WorldBoundingBox.GetSurfaceArea();
        if (surfaceArea > 9.007e15)
        {
            throw new ArgumentOutOfRangeException(
                nameof(proxy), surfaceArea,
                "The proxy's bounding box is too large for robust tree optimization.");
        }

        InternalAddProxy(proxy, balance: true);
        int node = proxy.NodePtr;

        try
        {
            OverlapCheckAdd(root, node);
            proxies.Add(proxy, active);
        }
        catch
        {
            // The filter may throw after some pairs have already been added.
            for (int i = 0; i < potentialPairs.Slots.Length; i++)
            {
                var pair = potentialPairs.Slots[i];
                if (pair.ID == 0 || (pair.ID1 != node && pair.ID2 != node)) continue;

                potentialPairs.Remove(i);
                i = -1; // Removal can move entries or resize the table.
            }

            if (proxies.Contains(proxy)) proxies.Remove(proxy);
            InternalRemoveProxy(proxy, balance: true);
            proxy.NodePtr = NullNode;
            throw;
        }
    }

    /// <summary>
    /// Checks whether the specified proxy is currently active.
    /// </summary>
    /// <typeparam name="T">The proxy type.</typeparam>
    /// <param name="proxy">The proxy to check.</param>
    /// <returns><c>true</c> if the proxy is active; otherwise, <c>false</c>. Unregistered proxies return false.</returns>
    public bool IsActive<T>(T proxy) where T : class, IDynamicTreeProxy
    {
        ArgumentNullException.ThrowIfNull(proxy);
        return proxies.Contains(proxy) && proxies.IsActive(proxy);
    }

    /// <summary>
    /// Marks a proxy as active. The next <see cref="Update(bool, Real)"/> reinserts a
    /// newly activated proxy to restore pairs pruned while it was inactive.
    /// </summary>
    /// <typeparam name="T">The proxy type.</typeparam>
    /// <param name="proxy">The proxy to activate.</param>
    /// <exception cref="InvalidOperationException">Thrown if the proxy is not registered with this tree.</exception>
    public void ActivateProxy<T>(T proxy) where T : class, IDynamicTreeProxy
    {
        ThrowIfUnregistered(proxy);
        if (proxies.MoveToActive(proxy))
        {
            nodes[proxy.NodePtr].ForceUpdate = true;
        }
    }

    /// <summary>
    /// Marks a proxy as inactive, assuming it will not move outside its expanded bounding box.
    /// </summary>
    /// <typeparam name="T">The proxy type.</typeparam>
    /// <param name="proxy">The proxy to deactivate.</param>
    /// <exception cref="InvalidOperationException">Thrown if the proxy is not registered with this tree.</exception>
    public void DeactivateProxy<T>(T proxy) where T : class, IDynamicTreeProxy
    {
        ThrowIfUnregistered(proxy);
        proxies.MoveToInactive(proxy);
    }

    /// <summary>
    /// Removes a proxy from the tree.
    /// </summary>
    /// <param name="proxy">The proxy to remove.</param>
    /// <exception cref="InvalidOperationException">Thrown if the proxy is not in this tree.</exception>
    public void RemoveProxy(IDynamicTreeProxy proxy)
    {
        ThrowIfUnregistered(proxy);

        OverlapCheckRemove(root, proxy.NodePtr);
        InternalRemoveProxy(proxy, balance: true);
        proxy.NodePtr = NullNode;
        proxies.Remove(proxy);
    }

    /// <summary>
    /// Measures the tree's spatial grouping by summing all node surface areas.
    /// </summary>
    /// <returns>The total cost. Lower values indicate better spatial grouping.</returns>
    public double CalculateCost()
    {
        if (root == NullNode) return 0.0d;
        return Cost(ref nodes[root]);
    }

    /// <summary>
    /// Enumerates all axis-aligned bounding boxes in the tree.
    /// </summary>
    /// <param name="action">The action to perform on each bounding box and node height in the tree.</param>
    public void EnumerateTreeBoxes(Action<TreeBox, int> action)
    {
        if (root == -1) return;
        EnumerateTreeBoxes(ref nodes[root], action);
    }

    private void EnumerateTreeBoxes(ref Node node, Action<TreeBox, int> action, int depth = 1)
    {
        action(node.ExpandedBox, depth);
        if (node.IsLeaf) return;

        EnumerateTreeBoxes(ref nodes[node.Left], action, depth + 1);
        EnumerateTreeBoxes(ref nodes[node.Right], action, depth + 1);
    }

    private int pruneCursor;

    /// <summary>
    /// Removes entries from the internal bookkeeping when both proxies are inactive or
    /// their expanded bounding boxes no longer overlap.
    /// Only searches a small subset of all elements per call to reduce overhead.
    /// </summary>
    private void PruneInvalidPairs(bool multiThread)
    {
        var slots = potentialPairs.Slots;
        int mask = slots.Length - 1;
        int count = slots.Length / PruningFraction;
        int start = pruneCursor & mask;

        // A single-threaded update must not create the thread pool.
        int tasks = multiThread ? Math.Min(ThreadPool.Instance.ThreadCount, Math.Max(1, count / MinimumPruneBatch)) : 1;

        // Backward-shift deletion needs the empty slot after a probe run. End each
        // batch there so even runs longer than a batch can be pruned. Plan all
        // boundaries before starting the workers, while the table is unchanged.
        int next = start;
        for (int i = 0; i < tasks; i++)
        {
            Parallel.GetBounds(count, tasks, i, out _, out int offset);
            int end = start + offset;
            if (end <= next) continue;
            while (slots[(end - 1) & mask].ID != 0) end++;

            var batch = new Parallel.Batch(next, end);
            if (tasks == 1) PruneInvalidPairsCallback(batch);
            else ThreadPool.Instance.AddTask(pruneInvalidPairs, batch);
            next = end;
        }

        if (tasks > 1) ThreadPool.Instance.Execute();
        pruneCursor = next;
        potentialPairs.Trim();
    }

    private void PruneInvalidPairsCallback(Parallel.Batch batch)
    {
        var slots = potentialPairs.Slots;
        int mask = slots.Length - 1;
        bool allActive = proxies.ActiveCount == proxies.Count;

        for (int i = batch.Start; i < batch.End; i++)
        {
            int slot = i & mask;

            // Removing a pair moves the pairs behind it forward, so the slot is checked again.
            while (true)
            {
                var pair = slots[slot];
                if (pair.ID == 0) break;

                var proxyA = nodes[pair.ID1].Proxy;
                var proxyB = nodes[pair.ID2].Proxy;

                if (proxyA != null && proxyB != null &&
                    !TreeBox.Disjoint(nodes[pair.ID1].ExpandedBox, nodes[pair.ID2].ExpandedBox) &&
                    (allActive || proxies.IsActive(proxyA) || proxies.IsActive(proxyB)))
                {
                    break;
                }

                if (!potentialPairs.RemoveWithin(slot, batch.End - i)) break;
            }
        }
    }

    [ThreadStatic] private static Stack<int>? _stack;

    private static Stack<int> QueryStack => _stack ??= new Stack<int>(256);

    private static void PopTo(Stack<int> stack, int count)
    {
        while (stack.Count > count) stack.Pop();
    }

    /// <summary>
    /// Queries the tree for proxies whose world bounding boxes intersect a ray and appends the candidates to the sink.
    /// </summary>
    /// <typeparam name="TSink">The sink type receiving candidate proxies.</typeparam>
    /// <param name="hits">The sink receiving candidate proxies; their shapes may not intersect the ray.</param>
    /// <param name="rayOrigin">The origin of the ray.</param>
    /// <param name="rayDirection">The direction of the ray.</param>
    public void Query<TSink>(ref TSink hits, in JVector rayOrigin, in JVector rayDirection)
        where TSink : ISink<IDynamicTreeProxy>
    {
        if (root == NullNode) return;

        Stack<int> stack = QueryStack;
        int baseCount = stack.Count;
        try
        {
            stack.Push(root);

            while (stack.Count > baseCount)
            {
                int index = stack.Pop();
                ref Node node = ref nodes[index];

                if (node.IsLeaf)
                {
                    if (node.Proxy!.WorldBoundingBox.RayIntersect(rayOrigin, rayDirection, out _))
                    {
                        hits.Add(node.Proxy);
                    }

                    continue;
                }

                int left = node.Left;
                int right = node.Right;

                if (nodes[left].ExpandedBox.RayIntersect(rayOrigin, rayDirection, out _))
                {
                    stack.Push(left);
                }

                if (nodes[right].ExpandedBox.RayIntersect(rayOrigin, rayDirection, out _))
                {
                    stack.Push(right);
                }
            }
        }
        finally
        {
            PopTo(stack, baseCount);
        }
    }

    /// <summary>
    /// Queries the tree for proxies overlapping an axis-aligned bounding box and appends all hits to the specified sink.
    /// </summary>
    /// <typeparam name="TSink">The sink type receiving all overlapping proxies.</typeparam>
    /// <param name="hits">The sink receiving all overlapping proxies.</param>
    /// <param name="box">The bounding box to query.</param>
    public void Query<TSink>(ref TSink hits, in JBoundingBox box)
        where TSink : ISink<IDynamicTreeProxy>
    {
        if (root == NullNode) return;

        var sbox = new TreeBox(box);

        Stack<int> stack = QueryStack;
        int baseCount = stack.Count;
        try
        {
            stack.Push(root);

            while (stack.Count > baseCount)
            {
                int index = stack.Pop();
                ref Node node = ref nodes[index];

                if (node.IsLeaf)
                {
                    if (!JBoundingBox.Disjoint(node.Proxy!.WorldBoundingBox, box))
                    {
                        hits.Add(node.Proxy);
                    }

                    continue;
                }

                int left = node.Left;
                int right = node.Right;

                if (!TreeBox.Disjoint(nodes[left].ExpandedBox, sbox))
                {
                    stack.Push(left);
                }

                if (!TreeBox.Disjoint(nodes[right].ExpandedBox, sbox))
                {
                    stack.Push(right);
                }
            }
        }
        finally
        {
            PopTo(stack, baseCount);
        }
    }

    /// <summary>
    /// Queries the tree for proxies whose world bounding boxes intersect a ray.
    /// </summary>
    /// <typeparam name="T">The collection type.</typeparam>
    /// <param name="hits">Collection to store candidate proxies; their shapes may not intersect the ray.</param>
    /// <param name="rayOrigin">The origin of the ray.</param>
    /// <param name="rayDirection">The direction of the ray.</param>
    public void Query<T>(T hits, in JVector rayOrigin, in JVector rayDirection)
        where T : class, ICollection<IDynamicTreeProxy>
    {
        var sink = new CollectionSink<IDynamicTreeProxy>(hits);
        Query(ref sink, in rayOrigin, in rayDirection);
    }

    /// <summary>
    /// Queries the tree for proxies overlapping an axis-aligned bounding box.
    /// </summary>
    /// <typeparam name="T">The collection type.</typeparam>
    /// <param name="hits">Collection to store overlapping proxies.</param>
    /// <param name="box">The bounding box to query.</param>
    public void Query<T>(T hits, in JBoundingBox box)
        where T : class, ICollection<IDynamicTreeProxy>
    {
        var sink = new CollectionSink<IDynamicTreeProxy>(hits);
        Query(ref sink, in box);
    }

    readonly List<IDynamicTreeProxy> tempList = new();

    /// <summary>
    /// Attempts to speed up spatial queries by regrouping randomly selected proxies.
    /// </summary>
    /// <param name="sweeps">Number of synchronous optimization passes. Must be greater than zero.</param>
    /// <param name="chance">Probability of reinserting each proxy per probabilistic sweep. Range: [0, 1].</param>
    /// <param name="incremental">
    /// If <c>false</c>, all proxies are reinserted in random order on the first sweep. If
    /// <c>true</c>, every sweep selects proxies according to <paramref name="chance"/>.
    /// This option does not spread work across calls or simulation steps.
    /// </param>
    /// <remarks>
    /// Existing proxies, node indices, bounding boxes, activity, and potential pairs are preserved.
    /// Random selection means a call is not guaranteed to improve <see cref="CalculateCost"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="sweeps"/> is less than one, or when <paramref name="chance"/> is outside [0, 1].
    /// </exception>
    public void Optimize(int sweeps = 100, Real chance = (Real)0.01, bool incremental = false)
    {
        Optimize(rndFunc, sweeps, chance, incremental);
    }

    /// <summary>
    /// Attempts to speed up spatial queries by regrouping proxies using caller-supplied random values.
    /// </summary>
    /// <remarks>
    /// Existing proxies, node indices, bounding boxes, activity, and potential pairs are preserved.
    /// Random selection means a call is not guaranteed to improve <see cref="CalculateCost"/>.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="sweeps"/> is less than one, or when <paramref name="chance"/> is outside [0, 1].
    /// </exception>
    /// <param name="getNextRandom">A function returning random values in [0, 1).</param>
    /// <param name="sweeps">The number of optimization sweeps.</param>
    /// <param name="chance">Probability of selecting each leaf in a sweep, from 0 to 1.</param>
    /// <param name="incremental">If <c>true</c>, select proxies using <paramref name="chance"/> on every sweep;
    /// otherwise, reinsert all proxies on the first sweep.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="getNextRandom"/> is <see langword="null"/>.</exception>
    public void Optimize(Func<double> getNextRandom, int sweeps, Real chance, bool incremental)
    {
        ArgumentNullException.ThrowIfNull(getNextRandom);
        if (sweeps <= 0) throw new ArgumentOutOfRangeException(nameof(sweeps), "Sweeps must be greater than zero.");
        ArgumentCheck.InRange(chance, (Real)0.0, (Real)1.0, nameof(chance));

        for (int e = 0; e < sweeps; e++)
        {
            bool takeAll = (e == 0) && !incremental;

            try
            {
                for (int i = 0; i < proxies.Count; i++)
                {
                    if (!takeAll && getNextRandom() > chance) continue;

                    var proxy = proxies[i];
                    tempList.Add(proxy);
                    int leaf = proxy.NodePtr;
                    RemoveLeaf(leaf, balance: true);
                    nodes[leaf].Parent = NullNode;
                }

                // Fisher-Yates shuffle
                int n = tempList.Count;

                for (int i = n - 1; i > 0; i--)
                {
                    double scaledValue = getNextRandom() * (i + 1);
                    int j = (int)scaledValue;
                    (tempList[i], tempList[j]) = (tempList[j], tempList[i]);
                }

            }
            finally
            {
                foreach (var proxy in tempList)
                {
                    InsertLeaf(proxy.NodePtr, root, balance: true);
                }

                tempList.Clear();
            }
        }

        if (!incremental)
        {
            // In non-incremental mode, the first sweep processes all proxies and may
            // cause tempList to grow significantly. Since we're unlikely to need that
            // capacity again, we trim the excess to reduce memory usage.
            tempList.TrimExcess();
        }
    }

    private int AllocateNode()
    {
        int result;

        if (freeNodes.Count > 0)
        {
            result = freeNodes.Pop();
            return result;
        }

        nodePointer += 1;
        if (nodePointer == nodes.Length)
        {
            Array.Resize(ref nodes, nodes.Length * 2);
            Logger.Information("{0}: Resized array of tree to {1} elements.", nameof(DynamicTree), nodes.Length);
        }

        return nodePointer;
    }

    private void FreeNode(int node)
    {
        nodes[node] = new Node
        {
            Left = NullNode,
            Right = NullNode,
            Parent = NullNode
        };
        freeNodes.Push(node);
    }

    private double Cost(ref Node node)
    {
        if (node.IsLeaf)
        {
            return node.ExpandedBox.GetSurfaceArea();
        }

        return node.ExpandedBox.GetSurfaceArea() + Cost(ref nodes[node.Left]) + Cost(ref nodes[node.Right]);
    }

    private void OverlapCheckAdd(int index, int node, bool concurrent = false)
    {
        if (nodes[index].IsLeaf)
        {
            if (node == index) return;
            if (!Filter(nodes[node].Proxy!, nodes[index].Proxy!)) return;
            var pair = new PairHashSet.Pair(index, node);
            if (concurrent) potentialPairs.ConcurrentAdd(pair);
            else potentialPairs.Add(pair);
        }
        else
        {
            int child1 = nodes[index].Left;
            int child2 = nodes[index].Right;

            if (!TreeBox.Disjoint(nodes[child1].ExpandedBox, nodes[node].ExpandedBox))
                OverlapCheckAdd(child1, node, concurrent);

            if (!TreeBox.Disjoint(nodes[child2].ExpandedBox, nodes[node].ExpandedBox))
                OverlapCheckAdd(child2, node, concurrent);
        }
    }

    private void OverlapCheckRemove(int index, int node)
    {
        if (nodes[index].IsLeaf)
        {
            if (node == index) return;
            // Removing an absent pair is harmless. A filter could throw midway through cleanup.
            potentialPairs.Remove(new PairHashSet.Pair(index, node));
        }
        else
        {
            int child1 = nodes[index].Left;
            int child2 = nodes[index].Right;

            if (!TreeBox.Disjoint(nodes[child1].ExpandedBox, nodes[node].ExpandedBox))
                OverlapCheckRemove(child1, node);

            if (!TreeBox.Disjoint(nodes[child2].ExpandedBox, nodes[node].ExpandedBox))
                OverlapCheckRemove(child2, node);
        }
    }

    private void ScanForOverlapsCallback(Parallel.Batch batch)
    {
        bool concurrent = batch.Start != 0 || batch.End != movedLeaves.Count;
        for (int i = batch.Start; i < batch.End; i++)
        {
            OverlapCheckAdd(root, movedLeaves[i], concurrent);
        }
    }

    private static void ExpandBoundingBox(ref JBoundingBox box, in JVector direction)
    {
        if (direction.X < (Real)0.0) box.Min.X += direction.X;
        else box.Max.X += direction.X;

        if (direction.Y < (Real)0.0) box.Min.Y += direction.Y;
        else box.Max.Y += direction.Y;

        if (direction.Z < (Real)0.0) box.Min.Z += direction.Z;
        else box.Max.Z += direction.Z;

        box.Min -= new JVector(ExpandEps);
        box.Max += new JVector(ExpandEps);
    }

    private void ReinsertLeaf(int index)
    {
        nodes[index].ForceUpdate = false;
        var proxy = nodes[index].Proxy!;
        JBoundingBox box = proxy.WorldBoundingBox;

        // RemoveLeaf frees the parent, but the leaf keeps its index and proxy.
        int parent = RemoveLeaf(index);
        Real pseudoRandomExt = (Real)random.NextDouble();
        ExpandBoundingBox(ref box, proxy.Velocity * ExpandFactor * ((Real)1.0 + pseudoRandomExt));

        nodes[index].ExpandedBox = new TreeBox(box);

        // InsertLeaf takes 'where' as a hint, i.e. it still walks up the tree until
        // the new node is fully contained. Note: The insertion node could also be found when searching
        // from the root, since the search always descends into child nodes fully containing the new node.
        InsertLeaf(index, parent);
    }

    private void InternalAddProxy(IDynamicTreeProxy proxy, bool balance = false)
    {
        JBoundingBox box = proxy.WorldBoundingBox;

        int index = AllocateNode();

        nodes[index] = new Node
        {
            Left = NullNode,
            Right = NullNode,
            Parent = NullNode,
            Proxy = proxy,
            LeafCount = 1,
            Height = 0,
            ExpandedBox = new TreeBox(box)
        };
        proxy.NodePtr = index;

        InsertLeaf(index, root, balance);
    }

    private void InternalRemoveProxy(IDynamicTreeProxy proxy, bool balance = false)
    {
        Debug.Assert(nodes[proxy.NodePtr].IsLeaf);
        RemoveLeaf(proxy.NodePtr, balance);
        FreeNode(proxy.NodePtr);
    }

    private int RemoveLeaf(int node, bool balance = false)
    {
        if (node == root)
        {
            root = NullNode;
            return NullNode;
        }

        int parent = nodes[node].Parent;
        int grandParent = nodes[parent].Parent;

        int sibling = nodes[parent].Left == node ? nodes[parent].Right : nodes[parent].Left;

        if (grandParent == NullNode)
        {
            root = sibling;
            nodes[sibling].Parent = NullNode;
            FreeNode(parent);
            return root;
        }

        if (nodes[grandParent].Left == parent) nodes[grandParent].Left = sibling;
        else nodes[grandParent].Right = sibling;

        nodes[sibling].Parent = grandParent;
        FreeNode(parent);

        if (balance) RefitAndBalanceAncestors(grandParent);
        else RefitAncestors(grandParent);

        return grandParent;
    }

    private readonly PriorityQueue<int, double> priorityQueue = new();

    /// <summary>
    /// Finds the exact best insertion point for <paramref name="node"/> in the BVH,
    /// starting from <paramref name="where"/>, using a priority-queue driven
    /// Surface Area Heuristic (SAH) search. This method guarantees the same
    /// result as a brute-force search, unlike the faster greedy version <see cref="FindBestGreedy"/>.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private int FindBest(int node, int where)
    {
        ref Node nb = ref nodes[node];

        double rootMergedArea = TreeBox.MergedSurface(nodes[where].ExpandedBox, nb.ExpandedBox);

        double bestCost = double.MaxValue;
        int currentBest = where;

        // value = node index, priority = full cost at that node
        priorityQueue.Enqueue(where, rootMergedArea);

        while (priorityQueue.TryDequeue(out int currentIndex, out double cost))
        {
            ref Node cn = ref nodes[currentIndex];

            // Reconstruct inherited cost *before* this node:
            // cost = inhCostBefore + SA(merge(node, nb))
            double mergedHere = TreeBox.MergedSurface(cn.ExpandedBox, nb.ExpandedBox);
            double inhCostBeforeNode = cost - mergedHere;

            // Prune: even the lower bound is already worse than best
            if (inhCostBeforeNode > bestCost)
                continue;

            // This node is a candidate insertion position
            if (cost < bestCost)
            {
                bestCost = cost;
                currentBest = currentIndex;
            }

            if (cn.IsLeaf) continue;

            double oldSurface = cn.ExpandedBox.GetSurfaceArea();

            // Inherited cost *after* this node
            double inhCostAfterNode = cost - oldSurface;

            // Expand to children
            double leftMerged = TreeBox.MergedSurface(nodes[cn.Left].ExpandedBox, nb.ExpandedBox);
            double rightMerged = TreeBox.MergedSurface(nodes[cn.Right].ExpandedBox, nb.ExpandedBox);

            double leftCost = inhCostAfterNode + leftMerged;
            double rightCost = inhCostAfterNode + rightMerged;

            // Store only index + full cost; inhCost will be reconstructed on pop
            priorityQueue.Enqueue(cn.Left, leftCost);
            priorityQueue.Enqueue(cn.Right, rightCost);
        }

        return currentBest;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private int FindBestGreedy(int node, int where, int preferredSibling = NullNode)
    {
        /*
        This method is adapted from Box2D.
        https://github.com/erincatto/box2d/blob/3a4f0da8374af61293a03021c9a0b3ebcfe67948/src/dynamic_tree.c#L187
        Modified from the original version.

        Box2D is available under the MIT license:

        MIT License

        Copyright (c) 2022 Erin Catto

        Permission is hereby granted, free of charge, to any person obtaining a copy
        of this software and associated documentation files (the "Software"), to deal
        in the Software without restriction, including without limitation the rights
        to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
        copies of the Software, and to permit persons to whom the Software is
        furnished to do so, subject to the following conditions:

        The above copyright notice and this permission notice shall be included in all
        copies or substantial portions of the Software.

        THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
        IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
        FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
        AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
        LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
        OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
        SOFTWARE.
        */

        ref TreeBox nodeTreeBox = ref nodes[node].ExpandedBox;

        double areaD = nodes[node].ExpandedBox.GetSurfaceArea();
        double areaBase = nodes[where].ExpandedBox.GetSurfaceArea();
        double directCost = TreeBox.MergedSurface(nodes[where].ExpandedBox, nodeTreeBox);
        double inheritedCost = 0.0d;

        int bestSibling = where;
        double bestCost = directCost;

        if (preferredSibling != NullNode)
        {
            // Restoring the old sibling is the baseline. Equal-cost candidates must not
            // displace it, or stationary leaves can keep changing their grouping forever.
            bestSibling = preferredSibling;
            bestCost = TreeBox.MergedSurface(nodes[preferredSibling].ExpandedBox, nodeTreeBox);
            for (int ancestor = nodes[preferredSibling].Parent;
                 ancestor != NullNode; ancestor = nodes[ancestor].Parent)
            {
                bestCost += TreeBox.MergedSurface(nodes[ancestor].ExpandedBox, nodeTreeBox) -
                            nodes[ancestor].ExpandedBox.GetSurfaceArea();
            }
        }

        while (!nodes[where].IsLeaf)
        {
            int left = nodes[where].Left;
            int right = nodes[where].Right;

            double cost = directCost + inheritedCost;

            if (cost < bestCost)
            {
                bestSibling = where;
                bestCost = cost;
            }

            inheritedCost += directCost - areaBase;

            //
            // Cost of descending into left child
            //
            double lowerCostLeft = double.MaxValue;
            double directCostLeft = TreeBox.MergedSurface(nodes[left].ExpandedBox, nodeTreeBox);
            double areaLeft = 0.0d;

            if (nodes[left].IsLeaf)
            {
                // Left child is a leaf
                // Cost of creating new node and increasing area of node P
                double costLeft = directCostLeft + inheritedCost;

                // Need this here due to while condition above
                if (costLeft < bestCost)
                {
                    bestSibling = left;
                    bestCost = costLeft;
                }
            }
            else
            {
                // Left child is an internal node
                areaLeft = nodes[left].ExpandedBox.GetSurfaceArea();

                // Lower bound cost of inserting under left child.
                lowerCostLeft = inheritedCost + directCostLeft + double.Min(areaD - areaLeft, 0.0d);
            }

            //
            // Cost of descending into right child
            //
            double lowerCostRight = double.MaxValue;
            double directCostRight = TreeBox.MergedSurface(nodes[right].ExpandedBox, nodeTreeBox);
            double areaRight = 0.0d;

            if (nodes[right].IsLeaf)
            {
                // Right child is a leaf
                double costRight = directCostRight + inheritedCost;

                if (costRight < bestCost)
                {
                    bestSibling = right;
                    bestCost = costRight;
                }
            }
            else
            {
                // Right child is an internal node
                areaRight = nodes[right].ExpandedBox.GetSurfaceArea();
                lowerCostRight = inheritedCost + directCostRight + double.Min(areaD - areaRight, 0.0d);
            }

            // If neither subtree offers improvement, stop descending.
            if (bestCost <= lowerCostLeft && bestCost <= lowerCostRight)
                break;

            // Tie-break by proximity to the new node's center
            // ReSharper disable once CompareOfFloatsByEqualityOperator
            if (lowerCostLeft == lowerCostRight)
            {
                var center = nodeTreeBox.Center;
                lowerCostLeft = (nodes[left].ExpandedBox.Center - center).LengthSquared();
                lowerCostRight = (nodes[right].ExpandedBox.Center - center).LengthSquared();
            }

            // Descend into whichever child is better
            if (lowerCostLeft < lowerCostRight)
            {
                where = left;
                areaBase = areaLeft;
                directCost = directCostLeft;
            }
            else
            {
                where = right;
                areaBase = areaRight;
                directCost = directCostRight;
            }
        }

        return bestSibling;
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining | MethodImplOptions.AggressiveOptimization)]
    private int FindBestHeuristic(int node, int where)
    {
        ref TreeBox nodeTreeBox = ref nodes[node].ExpandedBox;

        while (!nodes[where].IsLeaf)
        {
            int left = nodes[where].Left;
            int right = nodes[where].Right;

            double cost = 2.0d * nodes[where].ExpandedBox.GetSurfaceArea();

            double leftCost, rightCost;

            if (nodes[left].IsLeaf)
            {
                // cost of additional node
                leftCost = TreeBox.MergedSurface(nodes[left].ExpandedBox, nodeTreeBox);
            }
            else
            {
                // cost of descending
                double oldArea = nodes[left].ExpandedBox.GetSurfaceArea();
                double newArea = TreeBox.MergedSurface(nodes[left].ExpandedBox, nodeTreeBox);
                leftCost = newArea - oldArea;
            }

            if (nodes[right].IsLeaf)
            {
                rightCost = TreeBox.MergedSurface(nodes[right].ExpandedBox, nodeTreeBox);
            }
            else
            {
                double oldArea = nodes[right].ExpandedBox.GetSurfaceArea();
                double newArea = TreeBox.MergedSurface(nodes[right].ExpandedBox, nodeTreeBox);
                rightCost = newArea - oldArea;
            }

            if (cost < leftCost && cost < rightCost) break;

            where = leftCost < rightCost ? left : right;
        }

        return where;
    }

    private void InsertLeaf(int node, int where, bool balance = false, int preferredSibling = NullNode)
    {
        if (root == NullNode)
        {
            root = node;
            nodes[root].Parent = NullNode;
            return;
        }

        ref TreeBox nodeTreeBox = ref nodes[node].ExpandedBox;

        while (where != root)
        {
            if (TreeBox.Contains(nodes[where].ExpandedBox, nodeTreeBox))
            {
                break;
            }

            where = nodes[where].Parent;
        }

        // search for the best sibling
        int sibling = FindBestGreedy(node, where, preferredSibling);

        // create a new parent
        int oldParent = nodes[sibling].Parent;
        int newParent = AllocateNode();

        nodes[newParent] = new Node
        {
            Left = sibling,
            Right = node,
            Parent = oldParent,
            LeafCount = nodes[sibling].LeafCount + nodes[node].LeafCount,
            Height = 1 + int.Max(nodes[sibling].Height, nodes[node].Height)
        };

        if (oldParent != NullNode)
        {
            if (nodes[oldParent].Left == sibling) nodes[oldParent].Left = newParent;
            else nodes[oldParent].Right = newParent;

            nodes[sibling].Parent = newParent;
            nodes[node].Parent = newParent;
        }
        else
        {
            nodes[sibling].Parent = newParent;
            nodes[node].Parent = newParent;
            root = newParent;
        }

        if (balance) RefitAndBalanceAncestors(newParent);
        else RefitAncestors(newParent);
    }
}
