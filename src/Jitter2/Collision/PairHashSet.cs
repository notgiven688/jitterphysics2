/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace Jitter2.Collision;

/// <summary>
/// A hash set implementation which stores unordered pairs of (int, int) values.
/// The implementation is based on open addressing with power-of-two sizing.
/// </summary>
/// <remarks>
/// <para>
/// Pairs are stored in a canonical form where the smaller ID comes first.
/// A pair with <see cref="Pair.ID"/> equal to zero is treated as an empty slot.
/// </para>
/// <para>
/// This class is not generally thread-safe. Only <see cref="ConcurrentAdd"/> may be called
/// concurrently from multiple threads. All other methods require external synchronization.
/// </para>
/// </remarks>
internal unsafe class PairHashSet : IEnumerable<PairHashSet.Pair>
{
    /// <summary>
    /// Represents an unordered pair of integer IDs stored in canonical form.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 8)]
    public readonly struct Pair
    {
        /// <summary>Combined 64-bit identifier for the pair.</summary>
        [FieldOffset(0)] public readonly long ID;

        /// <summary>The smaller of the two IDs.</summary>
        [FieldOffset(0)] public readonly int ID1;

        /// <summary>The larger of the two IDs.</summary>
        [FieldOffset(4)] public readonly int ID2;

        /// <summary>A zero pair representing an empty slot.</summary>
        public static readonly Pair Zero = new();

        /// <summary>
        /// Creates a pair from two IDs, storing them in canonical order.
        /// </summary>
        /// <param name="id1">First ID.</param>
        /// <param name="id2">Second ID.</param>
        public Pair(int id1, int id2)
        {
            if (id1 < id2)
            {
                (ID1, ID2) = (id1, id2);
            }
            else
            {
                (ID1, ID2) = (id2, id1);
            }
        }

        /// <summary>
        /// Computes a hash code for the pair.
        /// </summary>
        /// <returns>The hash code.</returns>
        public int GetHash()
        {
            // The tree visits pairs in slot order. Use the SplitMix64 finalizer to mix
            // both node indices into the low bits without a per-process hash seed.
            unchecked
            {
                ulong x = (uint)ID1 | ((ulong)(uint)ID2 << 32);
                x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9UL;
                x = (x ^ (x >> 27)) * 0x94d049bb133111ebUL;
                return (int)(x ^ (x >> 31));
            }
        }
    }

    /// <summary>
    /// Enumerates non-empty pairs in the hash set.
    /// </summary>
    public struct Enumerator(PairHashSet hashSet) : IEnumerator<Pair>
    {
        private int index = -1;

        /// <inheritdoc/>
        public readonly Pair Current => hashSet.Slots[index];

        readonly object IEnumerator.Current => Current;

        /// <inheritdoc/>
        public readonly void Dispose()
        {
        }

        /// <inheritdoc/>
        public bool MoveNext()
        {
            var slots = hashSet.Slots;

            while (index < slots.Length - 1)
            {
                if (slots[++index].ID != 0) return true;
            }

            return false;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            index = -1;
        }
    }

    /// <summary>
    /// The internal storage array for pairs. Empty slots have <see cref="Pair.ID"/> equal to zero.
    /// </summary>
    public Pair[] Slots = [];
    private int count;

    /// <summary>
    /// Minimum number of slots in the hash set (128 KB at 8 bytes per slot).
    /// </summary>
    public const int MinimumSize = 16384;

    /// <summary>
    /// Factor used to determine when to shrink the hash set.
    /// </summary>
    public const int TrimFactor = 8;

    /// <summary>
    /// Factor used to leave growth headroom after shrinking the hash set.
    /// </summary>
    public const int TrimTargetFactor = 4;

    /// <summary>
    /// Gets the number of pairs in the hash set.
    /// </summary>
    public int Count => count;

    private static int PickSize(int size = -1)
    {
        int p2 = MinimumSize;
        while (p2 < size)
        {
            p2 *= 2;
        }

        return p2;
    }

    /// <summary>
    /// Removes all pairs from the hash set.
    /// </summary>
    /// <remarks>
    /// This method is not thread-safe. Do not call concurrently with any other method.
    /// </remarks>
    public void Clear()
    {
        Array.Clear(Slots, 0, Slots.Length);
        count = 0;
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PairHashSet"/> class.
    /// </summary>
    public PairHashSet()
    {
        Resize(PickSize());
    }

    private void Resize(int size)
    {
        if (Slots.Length == size) return;

        Logger.Information("{0}: Resizing from {1} to {2} elements.", nameof(PairHashSet), Slots.Length, size);

        var newSlots = new Pair[size];

        foreach (var pair in Slots)
        {
            if (pair.ID != 0)
            {
                int hash = pair.GetHash();
                int hashIndex = FindSlot(newSlots, hash, pair.ID);
                newSlots[hashIndex] = pair;
            }
        }

        Volatile.Write(ref Slots, newSlots);
    }

    private static int FindSlot(Pair[] slots, int hash, long id)
    {
        int modder = slots.Length - 1;

        hash &= modder;

        while (true)
        {
            if (slots[hash].ID == 0 || slots[hash].ID == id) return hash;
            hash = (hash + 1) & modder;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static long ReadConcurrentId(Pair[] slots, int index)
    {
        // ConcurrentAdd publishes IDs with an atomic 64-bit compare-exchange. Native
        // 64-bit loads are atomic, but a regular long read may tear in a 32-bit process.
        if (Environment.Is64BitProcess) return slots[index].ID;
        return Interlocked.Read(ref Unsafe.As<Pair, long>(ref slots[index]));
    }

    private static int FindSlotConcurrent(Pair[] slots, int hash, long id, out long slotId)
    {
        int modder = slots.Length - 1;

        hash &= modder;

        while (true)
        {
            slotId = ReadConcurrentId(slots, hash);
            if (slotId == 0 || slotId == id) return hash;
            hash = (hash + 1) & modder;
        }
    }

    /// <summary>
    /// Checks whether the hash set contains the specified pair.
    /// </summary>
    /// <param name="pair">The pair to check.</param>
    /// <returns><c>true</c> if the pair exists; otherwise, <c>false</c>.</returns>
    public bool Contains(Pair pair)
    {
        int hash = pair.GetHash();
        int hashIndex = FindSlot(Slots, hash, pair.ID);
        return Slots[hashIndex].ID != 0;
    }

    /// <summary>
    /// Adds a pair to the hash set.
    /// </summary>
    /// <param name="pair">The pair to add.</param>
    /// <returns><c>true</c> if the pair was added; <c>false</c> if it already exists.</returns>
    /// <remarks>
    /// This method is not thread-safe.
    /// </remarks>
    public bool Add(Pair pair)
    {
        int hash = pair.GetHash();
        int hashIndex = FindSlot(Slots, hash, pair.ID);

        if (Slots[hashIndex].ID == 0)
        {
            Slots[hashIndex] = pair;
            Interlocked.Increment(ref count);

            if (Slots.Length < 2 * count)
            {
                Resize(PickSize(Slots.Length * 2));
            }

            return true;
        }

        return false;
    }

    private readonly Jitter2.Parallelization.ReaderWriterLock rwLock = new();

    /// <summary>
    /// Attempts to add a pair to the hash set in a thread-safe manner.
    /// </summary>
    /// <remarks>
    /// Multiple threads may call <see cref="ConcurrentAdd"/> concurrently.
    /// However, no other methods (including <see cref="Add"/>, <see cref="Remove(Pair)"/>,
    /// <see cref="Clear"/>, or enumeration) may be called concurrently with this method.
    /// </remarks>
    /// <param name="pair">The pair to add.</param>
    /// <returns><c>true</c> if the pair was added; <c>false</c> if it already exists.</returns>
    public bool ConcurrentAdd(Pair pair)
    {
        int hash = pair.GetHash();

        // Fast path: This is a *huge* optimization in case of frequent additions
        // of already existing entries. Entirely bypassing any locks or synchronization.
        Pair[] fpSlots = Volatile.Read(ref Slots);
        _ = FindSlotConcurrent(fpSlots, hash, pair.ID, out long fpSlotId);
        if (fpSlotId == pair.ID) return false;

        rwLock.EnterReadLock();

        Pair[] slots = Slots;
        fixed (Pair* slotsPtr = slots)
        {
            while (true)
            {
                var hashIndex = FindSlotConcurrent(slots, hash, pair.ID, out long slotId);
                var slotPtr = &slotsPtr[hashIndex];

                if (slotId == pair.ID)
                {
                    rwLock.ExitReadLock();
                    return false;
                }

                if (Interlocked.CompareExchange(ref *(long*)slotPtr, pair.ID, 0) != 0)
                {
                    continue;
                }

                Interlocked.Increment(ref count);
                rwLock.ExitReadLock();

                Pair[] currentSlots = Volatile.Read(ref Slots);
                if (currentSlots.Length < 2 * count)
                {
                    rwLock.EnterWriteLock();

                    try
                    {
                        // Check if another thread already performed a resize.
                        if (Slots.Length < 2 * count)
                        {
                            Resize(PickSize(Slots.Length * 2));
                        }
                    }
                    finally
                    {
                        rwLock.ExitWriteLock();
                    }
                }

                return true;
            } // while
        } // fixed
    }

    /// <summary>
    /// Removes the pair at the specified slot index.
    /// </summary>
    /// <param name="slot">The slot index.</param>
    /// <returns><c>true</c> if a pair was removed; <c>false</c> if the slot was empty.</returns>
    public bool Remove(int slot)
    {
        if (Slots[slot].ID == 0) return false;

        RemoveSlot(slot);
        Trim();
        return true;
    }

    /// <summary>
    /// Removes the pair at the specified slot index if the removal stays within the next
    /// <paramref name="limit"/> slots, and never resizes the hash set.
    /// </summary>
    /// <remarks>
    /// A removal reads and writes the slots from the removed one up to the next empty one. Threads
    /// which each own a block of slots may therefore call this concurrently, with
    /// <paramref name="limit"/> being the number of slots from <paramref name="slot"/> to the end of
    /// the caller's block. No other method may run at the same time. Call <see cref="Trim"/> afterwards.
    /// </remarks>
    /// <param name="slot">The index of an occupied slot.</param>
    /// <param name="limit">The number of slots, starting at <paramref name="slot"/>, the removal may touch.</param>
    /// <returns><c>true</c> if the pair was removed; <c>false</c> if the next empty slot is out of reach.</returns>
    public bool RemoveWithin(int slot, int limit)
    {
        int modder = Slots.Length - 1;

        for (int i = 1; ; i++)
        {
            if (i >= limit) return false;
            if (Slots[(slot + i) & modder].ID == 0) break;
        }

        RemoveSlot(slot);
        return true;
    }

    /// <summary>
    /// Shrinks the hash set if it holds only few pairs for its size.
    /// </summary>
    public void Trim()
    {
        if (Slots.Length > MinimumSize && count * TrimFactor < Slots.Length)
        {
            Resize(PickSize(count * TrimTargetFactor));
        }
    }

    private void RemoveSlot(int slot)
    {
        int modder = Slots.Length - 1;
        int hashJ = slot;

        while (true)
        {
            hashJ = (hashJ + 1) & modder;

            if (Slots[hashJ].ID == 0)
            {
                break;
            }

            int hashK = Slots[hashJ].GetHash() & modder;

            // https://en.wikipedia.org/wiki/Open_addressing
            if ((hashJ > slot && (hashK <= slot || hashK > hashJ)) ||
                (hashJ < slot && hashK <= slot && hashK > hashJ))
            {
                Slots[slot] = Slots[hashJ];
                slot = hashJ;
            }
        }

        Slots[slot] = Pair.Zero;
        Interlocked.Decrement(ref count);
    }

    /// <summary>
    /// Removes the specified pair from the hash set.
    /// </summary>
    /// <param name="pair">The pair to remove.</param>
    /// <returns><c>true</c> if the pair was removed; <c>false</c> if it was not found.</returns>
    public bool Remove(Pair pair)
    {
        int hash = pair.GetHash();
        int hashIndex = FindSlot(Slots, hash, pair.ID);
        return Remove(hashIndex);
    }

    /// <inheritdoc/>
    public Enumerator GetEnumerator()
    {
        return new Enumerator(this);
    }

    IEnumerator<Pair> IEnumerable<Pair>.GetEnumerator()
    {
        return GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }
}
