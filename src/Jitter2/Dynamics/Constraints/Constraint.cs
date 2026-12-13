/*
 * Jitter2 Physics Library
 * (c) Thorben Linneweber and contributors
 * SPDX-License-Identifier: MIT
 */

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using Jitter2.LinearMath;
using Jitter2.Unmanaged;

namespace Jitter2.Dynamics.Constraints;

/// <summary>
/// Low-level data for constraints that fit within <see cref="Precision.ConstraintSizeSmall"/> bytes.
/// </summary>
/// <remarks>
/// <para>
/// This structure is stored in unmanaged memory and accessed via <see cref="Constraint.SmallHandle"/>.
/// It contains a solver dispatch id, a stable constraint identifier, and handles to the connected bodies.
/// </para>
/// <para>
/// The data is valid only while the constraint is registered with the world. Do not cache references
/// across simulation steps. Not safe to access concurrently with <see cref="World.Step(Real, bool)"/>.
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential, Size = Precision.ConstraintSizeSmall)]
public unsafe struct SmallConstraintData
{
    internal int _internal;
    /// <summary>Identifier of the registered solver dispatch pair for this constraint.</summary>
    public uint DispatchId;
    /// <summary>Stable creation-order identifier used for deterministic sorting.</summary>
    public ulong ConstraintId;

    /// <summary>Handle to the first body's simulation data.</summary>
    public JHandle<RigidBodyData> Body1;
    /// <summary>Handle to the second body's simulation data.</summary>
    public JHandle<RigidBodyData> Body2;

    /// <summary>Gets whether this constraint is enabled.</summary>
    public readonly bool IsEnabled => DispatchId != 0;

    /// <summary>Prepares an enabled constraint for the solver iterations.</summary>
    /// <param name="constraint">Mutable data matching this instance's solver callbacks.</param>
    /// <param name="timeStep">Timing information for the current step.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void PrepareForIteration(ref SmallConstraintData constraint, in TimeStep timeStep)
    {
        ref readonly var dispatch = ref ConstraintDispatchTable.Get(DispatchId);
        ((delegate*<ref SmallConstraintData, in TimeStep, void>)dispatch.Prepare)(ref constraint, timeStep);
    }

    /// <summary>Runs one solver iteration for an enabled constraint.</summary>
    /// <param name="constraint">Mutable data matching this instance's solver callbacks.</param>
    /// <param name="timeStep">Timing information for the current step.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Iterate(ref SmallConstraintData constraint, in TimeStep timeStep)
    {
        ref readonly var dispatch = ref ConstraintDispatchTable.Get(DispatchId);
        ((delegate*<ref SmallConstraintData, in TimeStep, void>)dispatch.Iterate)(ref constraint, timeStep);
    }
}

/// <summary>
/// Low-level data for constraints, stored in unmanaged memory.
/// </summary>
/// <remarks>
/// <para>
/// This structure is stored in unmanaged memory and accessed via <see cref="Constraint.Handle"/>.
/// It contains a solver dispatch id, a stable constraint identifier, and handles to the connected bodies.
/// </para>
/// <para>
/// The data is valid only while the constraint is registered with the world. Do not cache references
/// across simulation steps. Not safe to access concurrently with <see cref="World.Step(Real, bool)"/>.
/// </para>
/// </remarks>
[StructLayout(LayoutKind.Sequential, Size = Precision.ConstraintSizeFull)]
public unsafe struct ConstraintData
{
    internal int _internal;
    /// <summary>Identifier of the registered solver dispatch pair for this constraint.</summary>
    public uint DispatchId;
    /// <summary>Stable creation-order identifier used for deterministic sorting.</summary>
    public ulong ConstraintId;

    /// <summary>Handle to the first body's simulation data.</summary>
    public JHandle<RigidBodyData> Body1;
    /// <summary>Handle to the second body's simulation data.</summary>
    public JHandle<RigidBodyData> Body2;

    /// <summary>Gets whether this constraint is enabled.</summary>
    public readonly bool IsEnabled => DispatchId != 0;

    /// <summary>Prepares an enabled constraint for the solver iterations.</summary>
    /// <param name="constraint">Mutable data matching this instance's solver callbacks.</param>
    /// <param name="timeStep">Timing information for the current step.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void PrepareForIteration(ref ConstraintData constraint, in TimeStep timeStep)
    {
        ref readonly var dispatch = ref ConstraintDispatchTable.Get(DispatchId);
        ((delegate*<ref ConstraintData, in TimeStep, void>)dispatch.Prepare)(ref constraint, timeStep);
    }

    /// <summary>Runs one solver iteration for an enabled constraint.</summary>
    /// <param name="constraint">Mutable data matching this instance's solver callbacks.</param>
    /// <param name="timeStep">Timing information for the current step.</param>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly void Iterate(ref ConstraintData constraint, in TimeStep timeStep)
    {
        ref readonly var dispatch = ref ConstraintDispatchTable.Get(DispatchId);
        ((delegate*<ref ConstraintData, in TimeStep, void>)dispatch.Iterate)(ref constraint, timeStep);
    }
}

internal static unsafe class ConstraintDispatchTable
{
    internal readonly struct Entry(nint prepare, nint iterate)
    {
        public readonly nint Prepare = prepare;
        public readonly nint Iterate = iterate;
    }

    private static readonly object Sync = new();
    private static Entry[] entries = [default];

    public static uint Register(
        delegate*<ref ConstraintData, in TimeStep, void> prepare,
        delegate*<ref ConstraintData, in TimeStep, void> iterate)
    {
        if (prepare == null) throw new ArgumentNullException(nameof(prepare));
        if (iterate == null) throw new ArgumentNullException(nameof(iterate));

        lock (Sync)
        {
            return Register((nint)prepare, (nint)iterate);
        }
    }

    public static uint Register(
        delegate*<ref SmallConstraintData, in TimeStep, void> prepare,
        delegate*<ref SmallConstraintData, in TimeStep, void> iterate)
    {
        if (prepare == null) throw new ArgumentNullException(nameof(prepare));
        if (iterate == null) throw new ArgumentNullException(nameof(iterate));

        lock (Sync)
        {
            return Register((nint)prepare, (nint)iterate);
        }
    }

    private static uint Register(nint prepare, nint iterate)
    {
        Entry[] current = entries;
        if (current.Length == int.MaxValue)
        {
            throw new InvalidOperationException("Too many registered constraint dispatch entries.");
        }

        Entry[] next = new Entry[current.Length + 1];
        Array.Copy(current, next, current.Length);
        next[current.Length] = new Entry(prepare, iterate);

        Volatile.Write(ref entries, next);
        return (uint)current.Length;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ref readonly Entry Get(uint dispatchId)
    {
        Entry[] table = Volatile.Read(ref entries);
        return ref table[(int)dispatchId];
    }
}

/// <summary>
/// Generic base class for constraints that store custom data of type <typeparamref name="T"/>.
/// </summary>
/// <typeparam name="T">
/// The unmanaged data structure containing constraint-specific state. Must fit within
/// <see cref="ConstraintData"/> (i.e., <see cref="Precision.ConstraintSizeFull"/> bytes).
/// </typeparam>
/// <remarks>
/// Derive from this class to create constraints with custom data layouts. The <see cref="Data"/>
/// property provides typed access to the constraint's unmanaged memory.
/// </remarks>
public abstract class Constraint<T> : Constraint where T : unmanaged
{
    /// <summary>
    /// Gets a reference to the constraint's typed data stored in unmanaged memory.
    /// </summary>
    /// <remarks>Do not retain this reference across storage changes, removal, or world disposal.</remarks>
    /// <exception cref="InvalidOperationException">The constraint is unregistered or has been removed.</exception>
    /// <exception cref="ObjectDisposedException">The owning world has been disposed.</exception>
    public ref T Data
    {
        get
        {
            VerifyNotZero();
            return ref JHandle<ConstraintData>.AsHandle<T>(Handle).Data;
        }
    }

    /// <inheritdoc />
    public override unsafe bool IsSmallConstraint => sizeof(T) <= sizeof(SmallConstraintData);

    /// <inheritdoc />
    protected override void Create() => Constraint.CheckDataSize<T>();
}

/// <summary>
/// Base class for constraints that connect two rigid bodies and restrict their relative motion.
/// </summary>
public abstract class Constraint : IDebugDrawable
{
    /// <summary>Default softness (compliance) for angular constraints.</summary>
    public const Real DefaultAngularSoftness = (Real)0.001;

    /// <summary>Default bias factor for angular error correction.</summary>
    public const Real DefaultAngularBias = (Real)0.2;

    /// <summary>Default softness for angular limit enforcement.</summary>
    public const Real DefaultAngularLimitSoftness = (Real)0.001;

    /// <summary>Default bias factor for angular limit correction.</summary>
    public const Real DefaultAngularLimitBias = (Real)0.1;

    /// <summary>Default softness (compliance) for linear constraints.</summary>
    public const Real DefaultLinearSoftness = (Real)0.00001;

    /// <summary>Default bias factor for linear error correction.</summary>
    public const Real DefaultLinearBias = (Real)0.2;

    /// <summary>Default softness for linear limit enforcement.</summary>
    public const Real DefaultLinearLimitSoftness = (Real)0.0001;

    /// <summary>Default bias factor for linear limit correction.</summary>
    public const Real DefaultLinearLimitBias = (Real)0.2;


    /// <summary>Gets the first rigid body connected by this constraint.</summary>
    public RigidBody Body1 { private set; get; } = null!;

    /// <summary>Gets the second rigid body connected by this constraint.</summary>
    public RigidBody Body2 { private set; get; } = null!;

    /// <summary>
    /// Gets or sets application data associated with this constraint. The engine does not use this value.
    /// </summary>
    public object? Tag { get; set; }

    /// <summary>Gets whether this constraint uses the smaller data layout.</summary>
    public virtual bool IsSmallConstraint { get; } = false;

    /// <summary>
    /// A handle for accessing the raw constraint data.
    /// </summary>
    public JHandle<ConstraintData> Handle { internal set; get; }

    // The solver color of this constraint, and its position in the list of that color.
    internal int Color = NotColored;
    internal int ColorIndex;

    internal const int NotColored = -1;

    /// <summary>
    /// Gets a value indicating whether the underlying constraint data is still valid.
    /// </summary>
    public bool IsValid => !Handle.IsZero && !Body1.World.IsDisposed;

    /// <summary>Returns a short description of the constraint's ID, connected bodies, and state.</summary>
    public override string ToString() => FormatDescription(nameof(Constraint));

    /// <summary>Formats the constraint's ID, connected body IDs, and state using the supplied name.</summary>
    /// <param name="name">The constraint type name to display.</param>
    protected string FormatDescription(string name)
    {
        if (Body1 == null || Body2 == null) return $"{name} {{ Uninitialized }}";

        string bodies = $"Body1={Body1.RigidBodyId}, Body2={Body2.RigidBodyId}";
        if (!IsValid) return $"{name} {{ {bodies}, Invalid }}";

        ref ConstraintData data = ref Handle.Data;
        return $"{name} {{ Id={data.ConstraintId}, {bodies}, IsEnabled={data.IsEnabled} }}";
    }

    /// <summary>
    /// Gets a handle to the constraint data reinterpreted as <see cref="SmallConstraintData"/>.
    /// </summary>
    public JHandle<SmallConstraintData> SmallHandle => JHandle<ConstraintData>.AsHandle<SmallConstraintData>(Handle);

    /// <summary>
    /// Checks that the constraint data type fits within <see cref="ConstraintData"/>.
    /// </summary>
    /// <typeparam name="T">The constraint-specific data type.</typeparam>
    /// <exception cref="InvalidOperationException">Thrown if the data type is too large.</exception>
    protected static unsafe void CheckDataSize<T>() where T : unmanaged
    {
        if (sizeof(T) > sizeof(ConstraintData))
        {
            throw new InvalidOperationException("The size of the constraint data is too large.");
        }
    }

    /// <summary>
    /// Verifies that the constraint still has live storage in its world.
    /// </summary>
    /// <exception cref="InvalidOperationException">The constraint was never registered or has been removed.</exception>
    /// <exception cref="ObjectDisposedException">The owning world has been disposed.</exception>
    protected void VerifyNotZero()
    {
        if (Handle.IsZero)
        {
            throw new InvalidOperationException(
                "The constraint is unregistered or has been removed. Use World.CreateConstraint<T>() to create constraints.");
        }

        ObjectDisposedException.ThrowIf(Body1.World.IsDisposed, Body1.World);
    }

    /// <summary>
    /// Called when the world creates this constraint. Override to set <see cref="DispatchId"/>
    /// to the ID returned by registering the constraint's solver methods.
    /// </summary>
    protected virtual void Create()
    {
    }

    /// <summary>
    /// Clears impulses saved from the previous solve, without changing constraint settings.
    /// </summary>
    /// <remarks>
    /// Use after restoring a saved state or making a sudden change to the bodies,
    /// when impulses from their previous state should no longer be reused.
    /// </remarks>
    public virtual void ResetWarmStart()
    {
    }

    /// <summary>Gets or sets the registered solver ID used when this constraint is enabled.</summary>
    protected uint DispatchId { get; set; }

    /// <summary>Registers solver callbacks for the full constraint layout. Register once per constraint type.</summary>
    /// <param name="prepare">Prepares the constraint for the solver iterations.</param>
    /// <param name="iterate">Performs one solver iteration.</param>
    /// <returns>The ID to assign to <see cref="DispatchId"/> in <see cref="Create()"/>.</returns>
    protected static unsafe uint RegisterFullConstraint(
        delegate*<ref ConstraintData, in TimeStep, void> prepare,
        delegate*<ref ConstraintData, in TimeStep, void> iterate)
    {
        return ConstraintDispatchTable.Register(prepare, iterate);
    }

    /// <summary>Registers solver callbacks for the small constraint layout. Register once per constraint type.</summary>
    /// <param name="prepare">Prepares the constraint for the solver iterations.</param>
    /// <param name="iterate">Performs one solver iteration.</param>
    /// <returns>The ID to assign to <see cref="DispatchId"/> in <see cref="Create()"/>.</returns>
    protected static unsafe uint RegisterSmallConstraint(
        delegate*<ref SmallConstraintData, in TimeStep, void> prepare,
        delegate*<ref SmallConstraintData, in TimeStep, void> iterate)
    {
        return ConstraintDispatchTable.Register(prepare, iterate);
    }

    /// <summary>
    /// Gets or sets whether this constraint is enabled.
    /// </summary>
    /// <remarks>
    /// Use <see cref="World.Remove(Constraint)"/> for permanent removal.
    /// An enabled constraint is solved only while at least one connected body is dynamic and awake.
    /// Changing body motion types or activation states does not change this property.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The constraint is unregistered or cannot be enabled without a solver dispatch.</exception>
    /// <exception cref="ObjectDisposedException">The owning world has been disposed.</exception>
    public unsafe bool IsEnabled
    {
        get
        {
            VerifyNotZero();
            return Handle.Data.DispatchId != 0;
        }
        set
        {
            VerifyNotZero();

            if (value && DispatchId == 0)
            {
                throw new InvalidOperationException(
                    $"The constraint has no registered solver dispatch. " +
                    $"Set {nameof(DispatchId)} in {nameof(Create)}().");
            }

            Handle.Data.DispatchId = value ? DispatchId : 0u;
        }
    }

    internal void Create(JHandle<SmallConstraintData> handle, RigidBody body1, RigidBody body2)
    {
        var cd = JHandle<SmallConstraintData>.AsHandle<ConstraintData>(handle);
        Create(cd, body1, body2);
    }

    internal void Create(JHandle<ConstraintData> handle, RigidBody body1, RigidBody body2)
    {
        Body1 = body1;
        Body2 = body2;
        Handle = handle;

        handle.Data.Body1 = body1.Handle;
        handle.Data.Body2 = body2.Handle;

        Create();

        IsEnabled = true;
    }

    /// <summary>
    /// Draws a debug visualization of this constraint.
    /// </summary>
    /// <param name="drawer">The debug drawer to receive visualization primitives.</param>
    /// <exception cref="NotImplementedException">Thrown if the derived class does not override this method.</exception>
    public virtual void DebugDraw(IDebugDrawer drawer)
    {
        throw new NotImplementedException();
    }

    /// <summary>
    /// Draws this constraint using the supplied visualization settings.
    /// Custom constraints that only override <see cref="DebugDraw(IDebugDrawer)"/> use their default visualization.
    /// </summary>
    public virtual void DebugDraw(IDebugDrawer drawer, in DebugDrawSettings settings) => DebugDraw(drawer);

    /// <summary>Gets the display origin for an angular constraint, keeping world-relative guides near body 2.</summary>
    protected JVector GetDebugDrawOrigin(in DebugDrawSettings settings) =>
        settings.Origin ?? (Body1 == Body1.World.NullBody ? Body2.Position : Body1.Position);
}
