/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Jitter2.Parallelization;

namespace Jitter2.Unmanaged;

/// <summary>
/// Handle for an unmanaged object stored in a <see cref="PartitionedBuffer{T}"/>.
/// The handle remains stable even when the underlying memory is resized.
/// </summary>
/// <typeparam name="T">The unmanaged type of the data.</typeparam>
/// <remarks>
/// <para>
/// A handle is valid until its element is freed or its buffer is disposed.
/// </para>
/// <para>
/// Buffer changes can move elements in memory. Keep the handle, and obtain a fresh
/// <see cref="Data"/> reference after changing the buffer.
/// </para>
/// </remarks>
public readonly unsafe struct JHandle<T> : IEquatable<JHandle<T>> where T : unmanaged
{
    /// <summary>
    /// A handle representing a null/invalid reference.
    /// </summary>
    public static readonly JHandle<T> Zero = new(null);

    internal readonly T** Pointer;

    /// <summary>
    /// Gets a reference to the underlying data.
    /// </summary>
    public ref T Data => ref Unsafe.AsRef<T>(*Pointer);

    internal JHandle(T** ptr)
    {
        Pointer = ptr;
    }

    /// <summary>
    /// Gets whether this is the zero handle.
    /// </summary>
    /// <remarks>A freed handle can remain nonzero. This property does not check whether its element is still valid.</remarks>
    public readonly bool IsZero => Pointer == null;

    /// <summary>
    /// Reinterprets a handle as a handle to a different type.
    /// </summary>
    /// <typeparam name="TConvert">The target unmanaged type to reinterpret as.</typeparam>
    /// <param name="handle">The handle to reinterpret.</param>
    /// <returns>A handle reinterpreted as the target type.</returns>
    /// <remarks>
    /// The caller must ensure that <typeparamref name="T"/> and <typeparamref name="TConvert"/>
    /// have compatible memory layouts. No runtime validation is performed.
    /// </remarks>
    public static JHandle<TConvert> AsHandle<TConvert>(JHandle<T> handle) where TConvert : unmanaged
    {
        return new JHandle<TConvert>((TConvert**)handle.Pointer);
    }

    /// <summary>Determines whether both handles refer to the same handle slot.</summary>
    /// <remarks>A later allocation can reuse a freed slot and compare equal to the old handle.</remarks>
    public readonly bool Equals(JHandle<T> other)
    {
        return Pointer == other.Pointer;
    }

    public readonly override bool Equals(object? obj)
    {
        return obj is JHandle<T> other && Equals(other);
    }

    public readonly override int GetHashCode()
    {
        return ((nint)Pointer).GetHashCode();
    }

    public static bool operator ==(JHandle<T> left, JHandle<T> right)
    {
        return left.Equals(right);
    }

    public static bool operator !=(JHandle<T> left, JHandle<T> right)
    {
        return !(left == right);
    }
}

/// <summary>
/// Stores unmanaged structs in a resizable buffer with active and inactive partitions.
/// </summary>
/// <typeparam name="T">The unmanaged type to store. Must be at least 4 bytes in size.</typeparam>
/// <remarks>
/// <para>
/// Reserve the first 4 bytes of <typeparamref name="T"/> for the buffer's element ID.
/// Do not overwrite these bytes. Place an integer at offset zero, for example as the first field
/// of a sequential layout:
/// </para>
/// <code>
/// [StructLayout(LayoutKind.Sequential)]
/// public struct MyData
/// {
///     private readonly int _index; // Reserved by PartitionedBuffer
///
///     public JVector Position;
///     public JQuaternion Orientation;
///     // ... other fields
/// }
/// </code>
/// <para>
/// Do not modify the buffer concurrently. Readers that may run during an allocation must
/// call <see cref="EnterResizeReadLock"/> before accessing data and <see cref="ExitResizeReadLock"/>
/// afterward. Callers must also prevent reads from conflicting with element moves or writes.
/// </para>
/// <para>
/// Dispose the buffer when it is no longer needed to release its unmanaged memory.
/// </para>
/// </remarks>
public sealed unsafe class PartitionedBuffer<T> : IDisposable where T : unmanaged
{
    /// <summary>
    /// Thrown when the buffer reaches its maximum element capacity.
    /// </summary>
    public class MaximumSizeException : Exception
    {
        public MaximumSizeException() { }
        public MaximumSizeException(string message) : base(message) { }
        public MaximumSizeException(string message, Exception inner) : base(message, inner) { }
    }

    // Paging constants for the indirection table
    private const int PageSize = 4096;
    private const int PageMask = PageSize - 1;
    private const int PageShift = 12; // 2^12 = 4096
    private const int MaxPages = 1024 * 16; // Capacity for ~67 million handles
    private const int MaximumCapacity = MaxPages * PageSize;

    private T* memory;
    private T*** pages; // Array of pointers to pages (indirection table)

    private int activeCount;
    private int size;
    private int pageCount;
    private bool disposed;

    internal readonly ReaderWriterLock ResizeLock = new();

    /// <summary>Prevents <see cref="Allocate"/> from resizing the buffer while this thread reads it.</summary>
    /// <remarks>
    /// Release the lock on the same thread with <see cref="ExitResizeReadLock"/> in a finally block.
    /// Do not acquire the lock recursively or modify the buffer while holding it.
    /// </remarks>
    public void EnterResizeReadLock() => ResizeLock.EnterReadLock();

    /// <summary>Releases the read lock acquired by <see cref="EnterResizeReadLock"/>.</summary>
    public void ExitResizeReadLock() => ResizeLock.ExitReadLock();

    /// <summary>
    /// Gets the number of allocated elements in the buffer.
    /// </summary>
    public int Count { get; private set; }

    /// <summary>
    /// Indicates whether the allocated memory is aligned to a 64-byte boundary.
    /// </summary>
    public bool Aligned64 { get; }

    /// <summary>
    /// Initializes a new instance of the class.
    /// </summary>
    /// <param name="initialSize">The initial size of the contiguous memory block.</param>
    /// <param name="aligned64">Indicates whether the memory should be aligned to 64 bytes.</param>
    /// <exception cref="ArgumentException">
    /// Thrown when <typeparamref name="T"/> is too small to store the internal element ID.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// Thrown when <paramref name="initialSize"/> is less than one or exceeds the maximum capacity.
    /// </exception>
    public PartitionedBuffer(int initialSize = 1024, bool aligned64 = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(initialSize, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(initialSize, MaximumCapacity);

        if (sizeof(T) < sizeof(int))
        {
            throw new ArgumentException($"Type {typeof(T).Name} is too small. It must be at least {sizeof(int)} bytes to store the internal ID.");
        }

        size = initialSize;

        // Allocate the master list of page pointers
        pages = (T***)MemoryHelper.AllocateHeap(MaxPages * sizeof(IntPtr));

        if (aligned64)
        {
            try { memory = MemoryHelper.AlignedAllocateHeap<T>(size, 64); }
            catch
            {
                Logger.Log(LogEvent.UnalignedMemoryFallback);
                aligned64 = false;
            }
        }

        if (!aligned64)
        {
            memory = MemoryHelper.AllocateHeap<T>(size);
        }

        this.Aligned64 = aligned64;

        EnsureHandleCapacity(size);

        // Initialize ID slots in the memory
        for (int i = 0; i < size; i++)
        {
            Unsafe.AsRef<int>(&memory[i]) = i;
        }
    }

    /// <summary>
    /// Returns the total number of bytes of unmanaged memory owned by the buffer, including handle storage.
    /// </summary>
    public long TotalBytesAllocated => (long)size * sizeof(T) + (long)pageCount * PageSize * sizeof(IntPtr) + MaxPages * sizeof(IntPtr);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private T** GetHandleSlot(int id)
    {
        return &pages[id >> PageShift][id & PageMask];
    }

    private void EnsureHandleCapacity(int requiredCount)
    {
        while (pageCount * PageSize < requiredCount)
        {
            if (pageCount >= MaxPages)
                throw new MaximumSizeException("Internal indirection table limit reached.");

            pages[pageCount] = (T**)MemoryHelper.AllocateHeap(PageSize * sizeof(IntPtr));
            pageCount++;
        }
    }

    /// <summary>
    /// Removes the associated unmanaged element from the buffer and invalidates the handle.
    /// </summary>
    /// <param name="handle">The handle to free.</param>
    /// <remarks>
    /// <b>Safety:</b> After calling this method, the handle becomes invalid.
    /// Do not use the handle or any cached references to its data.
    /// </remarks>
    public void Free(JHandle<T> handle)
    {
        Debug.Assert(!disposed);

        T* element = *handle.Pointer;
        int index = (int)(element - memory);
        int lastIndex = Count - 1;
        int freedId = Unsafe.Read<int>(element);

        Debug.Assert((uint)index < (uint)Count);

        // Only surviving elements need to be preserved. Fill the active hole from the
        // active boundary, then fill the resulting inactive hole from the last element.
        if (index < activeCount)
        {
            int lastActiveIndex = activeCount - 1;

            if (index != lastActiveIndex)
            {
                memory[index] = memory[lastActiveIndex];
                *GetHandleSlot(Unsafe.Read<int>(&memory[index])) = &memory[index];
            }

            activeCount = lastActiveIndex;

            if (lastActiveIndex != lastIndex)
            {
                memory[lastActiveIndex] = memory[lastIndex];
                *GetHandleSlot(Unsafe.Read<int>(&memory[lastActiveIndex])) = &memory[lastActiveIndex];
            }
        }
        else if (index != lastIndex)
        {
            memory[index] = memory[lastIndex];
            *GetHandleSlot(Unsafe.Read<int>(&memory[index])) = &memory[index];
        }

        Count = lastIndex;
        Unsafe.AsRef<int>(&memory[lastIndex]) = freedId;
        *handle.Pointer = &memory[lastIndex];
    }

    /// <summary>
    /// A span for all elements marked as active.
    /// </summary>
    /// <remarks>
    /// <b>Do not cache:</b> This span is invalidated when the buffer resizes.
    /// </remarks>
    public Span<T> Active => new(memory, activeCount);

    /// <summary>
    /// A span for all elements marked as inactive.
    /// </summary>
    /// <remarks>
    /// <b>Do not cache:</b> This span is invalidated when the buffer resizes.
    /// </remarks>
    public Span<T> Inactive => new(&memory[activeCount], Count - activeCount);

    /// <summary>
    /// A span for all elements.
    /// </summary>
    /// <remarks>
    /// <b>Do not cache:</b> This span is invalidated when the buffer resizes.
    /// </remarks>
    public Span<T> Elements => new(memory, Count);

    /// <summary>
    /// Returns the handle of the object. O(1) operation.
    /// </summary>
    /// <param name="t">A reference to the element in the buffer.</param>
    /// <returns>The handle for the element.</returns>
    public JHandle<T> GetHandle(ref T t)
    {
        return new JHandle<T>(GetHandleSlot(Unsafe.Read<int>(Unsafe.AsPointer(ref t))));
    }

    /// <summary>
    /// Checks if the element is stored as an active element. O(1).
    /// </summary>
    /// <param name="handle">The handle to check.</param>
    /// <returns><see langword="true"/> if the element is active; otherwise, <see langword="false"/>.</returns>
    public bool IsActive(JHandle<T> handle)
    {
        Debug.Assert(*handle.Pointer - memory < Count);
        return (nint)(*handle.Pointer) - (nint)memory < activeCount * sizeof(T);
    }

    /// <summary>
    /// Moves an object from inactive to active.
    /// </summary>
    /// <param name="handle">The handle of the element to move.</param>
    public void MoveToActive(JHandle<T> handle)
    {
        Debug.Assert(*handle.Pointer - memory < Count);

        if ((nint)(*handle.Pointer) - (nint)memory < activeCount * sizeof(T)) return;

        (**handle.Pointer, memory[activeCount]) = (memory[activeCount], **handle.Pointer);

        *GetHandleSlot(Unsafe.Read<int>(*handle.Pointer)) = *handle.Pointer;
        *GetHandleSlot(Unsafe.Read<int>(&memory[activeCount])) = &memory[activeCount];

        activeCount += 1;
    }

    /// <summary>
    /// Moves an object from active to inactive.
    /// </summary>
    /// <param name="handle">The handle of the element to move.</param>
    public void MoveToInactive(JHandle<T> handle)
    {
        if ((nint)(*handle.Pointer) - (nint)memory >= activeCount * sizeof(T)) return;

        activeCount -= 1;
        (**handle.Pointer, memory[activeCount]) = (memory[activeCount], **handle.Pointer);

        *GetHandleSlot(Unsafe.Read<int>(*handle.Pointer)) = *handle.Pointer;
        *GetHandleSlot(Unsafe.Read<int>(&memory[activeCount])) = &memory[activeCount];
    }

    /// <summary>
    /// Swap two entries based on their index. Adjusts handles accordingly.
    /// </summary>
    /// <param name="i">The index of the first element.</param>
    /// <param name="j">The index of the second element.</param>
    public void Swap(int i, int j)
    {
        (memory[i], memory[j]) = (memory[j], memory[i]);

        *GetHandleSlot(Unsafe.Read<int>(&memory[i])) = &memory[i];
        *GetHandleSlot(Unsafe.Read<int>(&memory[j])) = &memory[j];
    }

    /// <summary>
    /// Gets the index of the element referred to by the handle.
    /// </summary>
    /// <param name="handle">The handle to get the index for.</param>
    /// <returns>The index of the element in the buffer.</returns>
    public int GetIndex(JHandle<T> handle)
    {
        return (int)(((nint)(*handle.Pointer) - (nint)memory) / sizeof(T));
    }

    /// <summary>
    /// Adds an element, growing the buffer if needed.
    /// </summary>
    /// <param name="active">If <see langword="true"/>, the element is added to the active partition.</param>
    /// <param name="clear">If <see langword="true"/>, the element's memory (excluding the internal ID) is zeroed.</param>
    /// <returns>A handle to the newly allocated element.</returns>
    /// <remarks>
    /// Do not call concurrently with other modifications. This method can move existing elements;
    /// obtain fresh data references afterward. Concurrent readers must use
    /// <see cref="EnterResizeReadLock"/> and <see cref="ExitResizeReadLock"/> to prevent resizing.
    /// </remarks>
    /// <exception cref="MaximumSizeException">
    /// Thrown when the internal indirection table limit is reached.
    /// </exception>
    public JHandle<T> Allocate(bool active = false, bool clear = false)
    {
        Debug.Assert(!disposed);

        if (Count == size)
        {
            ResizeLock.EnterWriteLock();

            T* newMemory = null;
            bool published = false;

            try
            {
                int oldSize = size;
                if (size == MaximumCapacity)
                {
                    throw new MaximumSizeException("Internal indirection table limit reached.");
                }

                int newSize = Math.Min(checked(size * 2), MaximumCapacity);
                T* oldMemory = memory;

                if (Aligned64) newMemory = MemoryHelper.AlignedAllocateHeap<T>(newSize, 64);
                else newMemory = MemoryHelper.AllocateHeap<T>(newSize);

                // Ensure handles are ready before publishing any new data pointers.
                EnsureHandleCapacity(newSize);

                for (int i = 0; i < oldSize; i++)
                {
                    newMemory[i] = oldMemory[i];
                }

                for (int i = oldSize; i < newSize; i++)
                {
                    Unsafe.AsRef<int>(&newMemory[i]) = i;
                }

                for (int i = 0; i < oldSize; i++)
                {
                    *GetHandleSlot(Unsafe.Read<int>(&newMemory[i])) = &newMemory[i];
                }

                memory = newMemory;
                size = newSize;
                published = true;

                if (Aligned64) MemoryHelper.AlignedFree(oldMemory);
                else MemoryHelper.Free(oldMemory);
            }
            finally
            {
                if (!published && newMemory != null)
                {
                    if (Aligned64) MemoryHelper.AlignedFree(newMemory);
                    else MemoryHelper.Free(newMemory);
                }

                ResizeLock.ExitWriteLock();
            }
        }

        int freeIndex = Count;
        int hdlId = Unsafe.Read<int>(&memory[freeIndex]);
        T** slot = GetHandleSlot(hdlId);

        int targetIndex = freeIndex;

        // Place a new active element directly at the active boundary. The inactive
        // element displaced from there only needs to be moved once, into the free slot.
        if (active && activeCount != Count)
        {
            targetIndex = activeCount;
            memory[freeIndex] = memory[targetIndex];
            *GetHandleSlot(Unsafe.Read<int>(&memory[freeIndex])) = &memory[freeIndex];
            Unsafe.AsRef<int>(&memory[targetIndex]) = hdlId;
        }

        *slot = &memory[targetIndex];

        var handle = new JHandle<T>(slot);

        if (clear)
        {
            // Skip the first 4 bytes (the ID) when clearing
            MemoryHelper.MemSet((byte*)*slot + sizeof(int), sizeof(T) - sizeof(int));
        }

        Count += 1;
        if (active) activeCount += 1;

        return handle;
    }

    private void FreeResources()
    {
        if (!disposed)
        {
            for (int i = 0; i < pageCount; i++)
            {
                MemoryHelper.Free(pages[i]);
            }
            MemoryHelper.Free(pages);
            pages = (T***)0;

            if (Aligned64) MemoryHelper.AlignedFree(memory);
            else MemoryHelper.Free(memory);
            memory = (T*)0;

            disposed = true;
        }
    }

    ~PartitionedBuffer() => FreeResources();

    /// <summary>Releases the buffer's unmanaged memory and invalidates all handles, spans, and element references.</summary>
    public void Dispose()
    {
        FreeResources();
        GC.SuppressFinalize(this);
    }
}
