# Collision Filters

Collision filters let you skip selected collisions or adjust contact information. They run at three stages:

| Filter | When it runs | Use it to |
| --- | --- | --- |
| `world.DynamicTree.Filter` | When the tree considers a pair of objects | Exclude pairs from collision detection. |
| `world.BroadPhaseFilter` | Before testing the shapes for contact | Apply collision groups or handle custom objects. |
| `world.NarrowPhaseFilter` | After contact points are found | Reject a collision or adjust its contact information. |

With multithreaded stepping, filter calls may run concurrently. Protect shared mutable data.

## Dynamic tree filter

`world.DynamicTree.Filter` has this type:

```cs
public Func<IDynamicTreeProxy, IDynamicTreeProxy, bool> Filter { get; set; }
```

Its default is `World.DefaultDynamicTreeFilter`, which excludes shapes attached to the same body:

```cs
public static bool DefaultDynamicTreeFilter(IDynamicTreeProxy proxyA, IDynamicTreeProxy proxyB)
{
    if (proxyA is RigidBodyShape rbsA && proxyB is RigidBodyShape rbsB)
    {
        return rbsA.RigidBody != rbsB.RigidBody;
    }

    return true;
}
```

Pairs rejected here are not passed to either of the later filters.

For [soft bodies](softbodies.md), `SoftBodies.DynamicTreeCollisionFilter.Filter` is used instead. It also rejects pairs of shapes that belong to the same soft body.

## Broad phase filter

`world.BroadPhaseFilter` is optional:

```cs
public IBroadPhaseFilter? BroadPhaseFilter { get; set; }
```

The default is `null`. When assigned, it receives pairs whose bounding boxes overlap. Return `false` to skip the shape collision test.

If you add custom objects to `world.DynamicTree`, handle their collisions in this filter and return `false` for those pairs. The world's built-in collision detection only handles `RigidBodyShape` pairs; passing other types to it throws `InvalidCollisionTypeException`. Soft bodies use this approach through `SoftBodies.BroadPhaseCollisionFilter`.

### Example: Collision groups

This filter lets members of the same team collide, while ignoring collisions between red and blue. Bodies without a team collide normally:

```cs
public class TeamFilter : IBroadPhaseFilter
{
    public class TeamMember { }
    
    public static TeamMember TeamRed = new();
    public static TeamMember TeamBlue = new();
    
    public bool Filter(IDynamicTreeProxy proxyA, IDynamicTreeProxy proxyB)
    {
        if (proxyA is not RigidBodyShape shapeA || proxyB is not RigidBodyShape shapeB)
        {
            return true;
        }

        if (shapeA.RigidBody.Tag is not TeamMember || shapeB.RigidBody.Tag is not TeamMember)
        {
            // Handle collision normally if at least one body is not a member of any team
            return true;
        }

        // There is no collision between team red and team blue.
        return shapeA.RigidBody.Tag == shapeB.RigidBody.Tag;
    }
}
```

The `TeamFilter` class can then be instantiated and assigned to `world.BroadPhaseFilter`:

```cs
world.BroadPhaseFilter = new TeamFilter();
...
bodyA.Tag = TeamFilter.TeamBlue;
bodyB.Tag = TeamFilter.TeamRed;
bodyC.Tag = TeamFilter.TeamRed;
```

## Narrow phase filter

After detecting a collision, Jitter calls `INarrowPhaseFilter.Filter` if `world.NarrowPhaseFilter` is set.

```cs
public INarrowPhaseFilter? NarrowPhaseFilter { get; set; }
```

The callback receives both shapes, the contact points, the normal and the penetration depth. Return `true` to register the contact immediately or `false` to skip registration. You can adjust the points and normal before returning `true`. Changing the depth alone has no effect on the contact response.

### Collecting contacts

When a decision depends on other hits in the same step, implement `INarrowPhaseCollector` and assign it to `world.NarrowPhaseFilter`. It extends `INarrowPhaseFilter` with two required callbacks.

1. `Begin(World world, IParallelExecutor? executor)` prepares an empty buffer for the world's discrete collision pass. The executor is the one selected for this step, or `null` for single-threaded execution.
2. In `Filter`, return `true` for contacts to register immediately. To defer a contact, save a copy of the hit and return `false`. To discard it, just return `false`.
3. `Flush(world)` runs after all discrete pairs have been tested, even if there were no hits. Choose which saved contacts to keep and call `world.RegisterContact` for each one, preserving the original order of the shape IDs, bodies and points. Registration bypasses the filter. These contacts participate in the current step.

`Begin` and `Flush` run on the stepping thread. Calls to `Filter` between them can run in parallel. Keep separate buffers for each world if you share a collector. The optional `Reset(world)` callback lets you discard an interrupted pass or release cached storage when `world.Trim()` runs.

Continuous collision detection (CCD) runs after `Flush`. Decide on each swept contact immediately in `Filter`.

### Triangle edge filter

By default, `world.NarrowPhaseFilter` is a `TriangleEdgeCollisionFilter`. It helps objects slide across a mesh without catching on edges shared by neighboring triangles. Assigning a custom `INarrowPhaseFilter` replaces this default.

#### Discrete contacts

A ball resting on a flat floor can touch the face of one triangle and the edge of its neighbor. If the edge also pushes on the ball, it can catch or bounce. During a step, Jitter compares the contacts between each shape and the triangles on each opposing body.

1. **Keep supporting faces.** If the contact normal is within one degree of the triangle normal, Jitter clips the opposing shape's supporting feature to the triangle. A nonempty result gives the contact points and marks the triangle's vertices and edges as covered. Checking the actual overlap matters near an edge, where the normal alone can make an edge hit look like a face hit.
2. **Skip redundant edges and vertices.** Jitter processes the remaining hits from deepest to shallowest. For an edge to match, both endpoints must belong to the same covered triangle, in either order. Two floor triangles touching opposite ends of a wall's lip leave that lip exposed. Before skipping a covered feature at an inside corner, Jitter checks whether the second face supports the shape in front of the first face. For example, a tilted box can touch a wall and the floor even when both initial hits lie on the seam. A skipped triangle also marks its vertices and edges as covered so the decision can carry across a strip of triangles.
3. **Check the remaining hits against the geometry.** The triangle edge filter checks whether a face, an exposed edge, a convex ridge or a tip can support the shape. When it changes a discrete contact normal, it also recomputes the points and depth. If a hit depends on a neighbor that supplied no contact, Jitter keeps the first such hit on each unsupported patch. To distinguish two patches that touch at just one vertex, Jitter checks the triangles connected by edges at that vertex.

A ball balanced on a shared ridge can have one contact. In a valley, both faces can support it independently. Triangles from separate meshes on the same body can share coverage when their vertices have identical positions in body space. When both chunks report hits on the same boundary edge, Jitter checks the two faces together. Neighbor links within each mesh stay unchanged.

Calling `TriangleEdgeCollisionFilter.Filter` directly evaluates one pair without registering a contact. A derived filter can call `base.Filter(...)` and then modify or reject the result.

To keep cross-triangle filtering in a wrapper, store the inner filter as an `INarrowPhaseCollector` and forward `Begin`, `Filter`, `Flush` and `Reset` through that interface. Reject unwanted hits before forwarding them. The collector can register a face immediately or save an edge hit for `Flush`.

#### Swept contacts

For a swept contact, the points describe the bodies at the start of the sweep. The triangle edge filter checks the normal against the mesh orientation **at impact**, so a rotating platform can support a landing at a seam. A hit on a ridge or peak keeps its original normal when the surrounding faces support that direction.

Consider a wheel rolling across a seam. The leading rim moves downward as the wheel spins and can hit the seam before the bottom of the wheel reaches it. The triangle edge filter uses the wheel's translation relative to the moving surface to distinguish this from a landing. If the wheel is already supported and is not moving into the next face, the triangle edge filter can discard the redundant hit. A ramp that rises into the wheel's path still needs a contact.

Applying a face normal at the leading rim would turn spin into an upward impulse. The triangle edge filter can move the contact to the point or line facing the surface at impact, even on a single triangle. For a level tread, it prefers a point under the center of mass when the local mesh supports it. A wheel partly over a ledge can still tip. Both points remain expressed at the initial poses.

The solver uses the [lever arms at impact](arbiters.md#contact-points) to apply the impulse.

#### Dynamic meshes

Triangle edge filtering is enabled for static and kinematic triangle bodies. It is disabled by default for dynamic triangle bodies to avoid destabilizing moving meshes. Set `FilterDynamicBodies` to enable it for those bodies.

```cs
world.NarrowPhaseFilter = new TriangleEdgeCollisionFilter { FilterDynamicBodies = true };
```

#### Mesh boundaries

A missing contact on the other side of an edge can mean that the edge is exposed or that the neighboring triangle produced no hit. The triangle edge filter uses the neighbor links in `TriangleMesh` to distinguish these cases and to tell a convex ridge from a flat seam or a valley. At a vertex, it follows the links to check the faces connected by shared edges.

Removing a `TriangleShape` from a body leaves the neighbor links intact. To expose the edges around the hole, also call [`TriangleMesh.DisconnectTriangle`](shapes.md#triangleshape).

If only certain objects should pass through a triangle, leave the mesh intact. In a custom narrow phase filter, reject the triangle for those objects and keep their original contacts on the exposed edges of neighboring triangles. Pass other contacts to `TriangleEdgeCollisionFilter.Filter`.
