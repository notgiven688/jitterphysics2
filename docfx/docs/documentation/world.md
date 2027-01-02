# Jitter World

A `World` contains the bodies, contacts, and constraints in a simulation. Call `world.Step` to advance it.

## World.Step

`world.Step(dt)` advances the simulation by `dt` seconds.

### Time step size

> [!NOTE]
> **Units in Jitter2**
> The unit system is not explicitly defined.
> The engine is optimized for objects with a size of 1 [len_unit].
> For example, the collision system uses length thresholds on the order of 1e-04 [len_unit].
> It assumes a unit density of 1 [mass_unit/len_unit³] for mass properties of shapes.
> Consequently, the default mass of a unit cube is 1 [mass_unit].
> The default value for gravity is 9.81 [len_unit/time_unit²], which aligns with the gravitational acceleration on Earth in metric units (m/s²).
> Therefore, it is reasonable to use metric units (kg, m, s) when conceptualizing these values.

Use a fixed time step of 1/60 second or less. Smaller steps generally improve stability but require more work for the same amount of simulated time.

The following example accumulates elapsed time and advances physics in fixed 1/100-second steps. `maxSteps` limits the number of physics steps performed in one call if the application falls behind.

```cs
private float accumulatedTime = 0.0f;

public void FixedTimeStep(float dt, int maxSteps = 4)
{
    const float fixedStep = 1.0f / 100.0f;

    int steps = 0;
    accumulatedTime += dt;

    while (accumulatedTime >= fixedStep)
    {
        world.Step(fixedStep);
        accumulatedTime -= fixedStep;

        // we cannot keep up with real time, i.e. the simulation
        // is running slower than the real time is passing.
        if (++steps >= maxSteps) return;
    }
}
```

### Multithreading

`Step` and `Stabilize` use the executor selected by `world.ParallelExecutor`. Choose it when creating the world or change it between calls. The executor types are in `Jitter2.Parallelization`.

| Constructor | Execution |
| --- | --- |
| `new World()` | Uses the built-in `JitterThreadPool.Shared` pool. |
| `new World(executor: null)` | Runs entirely on the calling thread, skipping dispatches and executor hooks. |
| `new World(executor)` | Uses a private pool or your engine's implementation of `IParallelExecutor`. |

For example, you can stabilize a restored scene on the calling thread, then resume simulation on the shared pool.

```cs
world.ParallelExecutor = null;
world.Stabilize(dt, iterations);
world.ParallelExecutor = JitterThreadPool.Shared;
world.Step(dt);
```

Each call uses the executor it started with. Assigning `ParallelExecutor` during a step or stabilization, including from a callback, throws `InvalidOperationException`. Your application owns any executor it supplies. Replacing it or disposing the world leaves the executor available to other worlds.

#### Sharing a pool

The built-in pool runs one dispatch at a time. Two worlds can run their serial phases concurrently while sharing workers for collision detection, solving and other parallel work. Separate pools can run their dispatches concurrently as well.

```cs
using System.Threading.Tasks;
using Jitter2;
using Jitter2.Parallelization;

using var pool = new JitterThreadPool(4);
using var first = new World(pool);
using var second = new World(pool);

await Task.WhenAll(
    Task.Run(() => first.Step(0.01f)),
    Task.Run(() => second.Step(0.01f)));
```

The four threads include three background workers and the thread submitting the current dispatch. The pool starts its workers on first use. Dispose private pools after the last world finishes using them. The shared pool lives for the lifetime of the process.

The shared pool initially uses 90% of the available logical processors, rounded down, with a minimum of one thread. Use `JitterThreadPool.Shared.ChangeThreadCount(4)` to change the total between steps. A pool rejects resizing and disposal while a step or dispatch is active.

By default, the pool pauses workers when it becomes idle. Set `pool.KeepWorkersAwake = true` to reduce wake-up latency at the cost of higher CPU usage. This policy applies to all worlds using that pool.

#### Using your own scheduler

Implement `Jitter2.Parallelization.IParallelExecutor` and supply it to `new World(executor)`. Jitter chooses the work partitions and solver pass order. Your scheduler decides how to execute them.

| Member | Contract |
| --- | --- |
| `ThreadCount` | Report the largest number of cooperating workers the executor can provide, including the caller if it participates. Keep it positive and stable during a step. |
| `DispatchJobs(jobCount, job)` | Run each index from zero through `jobCount - 1` once. Jobs are independent and may run sequentially or in any order. There can be more jobs than threads. |
| `DispatchWorkers(workerCount, worker)` | Run each index from zero through `workerCount - 1` once. Provide the full group, even when some participants wait at a barrier. Jitter requests at most `ThreadCount` workers. |
| `BeginStep()` and `EndStep()` | Optional hooks for managing workers. Each successful begin has a matching end on the calling thread, including when a step throws. |

Both dispatch methods wait for completion. If a callback fails, join all started work before propagating the exception. Release all references to the callbacks when the dispatch ends. Jitter immediately reuses the data they access.

The solver runs a sequence of passes inside each worker callback. Each participant waits for all the others after each pass. For example, if four callbacks share three available worker slots, three can reach the barrier while the fourth is still queued. Reserve enough workers for the entire group before starting any participant. A general-purpose loop such as `Parallel.For` can implement independent jobs but gives no guarantee that all cooperating workers can reach a barrier.

An executor shared between concurrently stepped worlds must handle concurrent calls. The built-in pool uses the same lock for both dispatch methods and counts overlapping steps separately. Avoid recursive dispatch to the same pool from a job or worker callback.

#### Threading Contract

Do not step or modify the same world from multiple threads at once. Avoid reading its state while another thread is stepping or changing it. Shared callbacks such as logging, collision filters and event handlers must be thread-safe.

## Solver

Jitter2 has a single solver. It groups contacts and constraints so that no two of a group share a dynamic body, and solves each group without locks; contacts are solved several at once with SIMD. It supports both single-threaded and multithreaded stepping, and for given groups the result does not depend on the number of threads or on their timing.

`World.SolveMode` selects how the contacts get their groups:

```cs
world.SolveMode = SolveMode.Deterministic;
```

- <xref:Jitter2.SolveMode.Regular> is the default and the fastest mode. A contact keeps its group for as long as it exists, so a step only has to group the contacts that are new. The groups, and with them the result, depend on which contacts existed earlier and, with several threads, on the order in which the threads found them.
- <xref:Jitter2.SolveMode.Deterministic> groups all contacts anew in every step, in an order that depends only on which contacts exist. The same world state then gives the same result on every run, for any number of threads and after restoring an earlier state. The regrouping costs time in every step.

Both modes produce equally valid results, and the mode can be changed between steps.

Use `SolveMode.Deterministic` for rollback, replays that start from a saved state, or tests that compare against stored results. The engine version, precision, time steps, inputs, and creation order of interacting bodies must match. See [Deterministic Simulation](general.md#deterministic-simulation) for the full requirements and test coverage.

## Solver Iterations

Jitter2 solves contacts and constraints through repeated adjustments to body velocities. More iterations generally make contacts and joints more accurate, at a higher cost:

```cs
world.SolverIterations = (solver: 6, relaxation: 4);
```

`solver` sets the number of iterations used to resolve contacts and constraints. These iterations also add motion to separate overlapping bodies and correct joint positions.

`relaxation` sets the number of iterations used afterward to remove unwanted velocity introduced by those position corrections. Solving time grows roughly in proportion to the total number of iterations.

## Substep Count

`world.SubstepCount` divides each simulation step into smaller steps. Each substep updates body motion and solves contacts and constraints. Existing contact points follow the moving bodies, but collision detection is not rerun to find new contacts.

Each substep uses the iteration counts in `world.SolverIterations`. For example:

```cs
world.SubstepCount = 4;
world.SolverIterations = (solver: 2, relaxation: 1);
```

This performs eight solver iterations and four relaxation iterations per call to `world.Step`. Substeps usually cost more than putting the same number of iterations into one step, but can give better results for joints, large stacks, and heavy objects resting on light ones.

## Contact Settings

`world.ContactSettings` holds the solver settings shared by all contacts of the world. They are stored once per world, and every contact reads them when it is prepared, so a change applies to existing contacts as well:

```cs
world.ContactSettings.RestitutionThreshold = 0.05f;
world.ContactSettings = ContactSettings.Default; // back to the defaults
```

- `MaximumBias`: cap on the separation velocity that penetration correction adds to a contact. Default is `100`.
- `BiasFactor`: fraction of the penetration corrected per step. Default is `0.2`.
- `AllowedPenetration`: penetration depth that is tolerated without correction. Default is `0.01`.
- `BreakThreshold`: tangential drift at which a cached contact point is dropped. Default is `0.02`.
- `RestitutionThreshold`: minimum approach speed at which restitution is applied; slower impacts are fully inelastic. Default is `1`.
- `CcdRelaxationFactor`: fraction of the predicted gap that a CCD contact may close in one step. Default is `0.9`.

## Contact Manifold Persistence

By default, Jitter2 reuses contact points and impulses from the previous step (`world.PersistentContactManifold = true`). This gives the solver a useful starting point and helps resting objects stay stable. The set of contact points between two shapes is called a **contact manifold**.

Set `world.PersistentContactManifold = false` to discard contacts after each step. Rebuilding them from scratch can require more solver iterations to achieve the same stability.

Individual bodies can discard their cached contacts without changing the global setting:

```cs
body.ClearContactCache();  // discard cached manifold for this body
```

This is useful after restoring low-level body data. Setting `body.Position` or `body.Orientation` already clears the contact cache in both solver modes.

## Warm-Start Reset

Constraints reuse impulses from the previous step, a technique called **warm starting**. After loading a saved state or making a sudden change to the bodies, those impulses may no longer be appropriate. Call `ResetWarmStart()` to clear them without removing the constraints:

```cs
foreach (var constraint in body.Constraints)
{
    constraint.ResetWarmStart();
}
```

`World.Stabilize` can then adjust velocities to satisfy the restored contacts and constraints before simulation resumes. It does not advance body positions or orientations, and it uses the selected solver mode.

## Auxiliary Contacts

The narrow phase reports a single pair of deepest points for each touching pair of shapes. With auxiliary contacts enabled, the world builds a full contact manifold from it during the same collision test: each shape reports the feature it touches with (see [`ISupportFeature`](shapes.md#custom-shapes)), the two features are clipped against each other, and the result is reduced to up to four contact points.

The manifold covers the whole contact: the corners of touching faces, the two ends of the line on which a lying capsule or cylinder rests, the point below a sphere. This keeps stacks stable from the first step. It is also required for rolling: the single point of the narrow phase lies slightly off along a curved surface, so a sphere, capsule or cylinder rolling on it alone does not keep its speed.

This is enabled by default. Set `world.EnableAuxiliaryContactPoints = false` to register only the deepest point.

## Rigid Bodies

All rigid bodies registered with the world can be accessed using

```cs
world.RigidBodies
```

where `RigidBodies` is of type `ReadOnlyPartitionedSet<RigidBody>`.
The bodies are in no particular order and may be reordered during calls to `world.Step`.

## Raw Data

For low-level access to body, contact, and constraint data, use:

```cs
world.RawData
```

This provides spans over `RigidBodyData`, `ContactData`, `ConstraintData`, and `SmallConstraintData`. Most applications should use the properties on bodies, arbiters, and constraints instead.

> [!CAUTION]
> **Raw Memory Access**
> Do not retain spans or data references across calls to `Step` or changes to the world: the underlying storage can move.
> Do not access raw data while another thread is stepping or modifying the world.
> Direct field changes bypass normal updates, such as refreshing collision bounds, and can leave the simulation in an invalid state.

> [!WARNING]
> **Accessing Removed Entities**
> Removing a body or constraint makes its simulation data unavailable. Check `IsValid` before using a reference that may have been removed.
> Do not retain an arbiter after `EndCollide` or explicit removal; it may be reused for a different collision.

## Removing Entities

Rigid bodies, constraints, and shapes can be removed from the world:

```cs
world.Remove(body);        // removes body and its shapes
world.Remove(constraint);  // removes a constraint
world.Clear();             // removes all entities
```

Removing a body also removes its shapes, contacts, and attached constraints. Check `constraint.IsValid` before using a constraint whose body may have been removed. Changing body motion types suspends a constraint while neither body is dynamic; it does not remove the constraint. See [Constraint lifetime](constraints.md#constraint-lifetime).

## NullBody

The world provides a special static body `world.NullBody` that is pinned to the world.
It can be used to create constraints that fix a body relative to world space (see [Constraints](constraints.md)).

## Deactivation

The deactivation system can be globally disabled using `world.AllowDeactivation`.
Setting this to `false` prevents bodies from being deactivated but does not wake up already sleeping bodies.

Jitter2 puts connected groups of bodies, called **islands**, to sleep together. An island can sleep once all of its non-static bodies have stayed below their velocity thresholds for long enough. See [body activation](bodies.md#activationdeactivation) for the thresholds and controls.

Sleeping islands have very little simulation cost. They wake when your code activates a body, or when contact or a constraint connects them to active bodies.

Static bodies do not keep an island awake. Moving static geometry can still wake the bodies affected by the change.
