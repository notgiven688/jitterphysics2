# Time steps

Each call to [World.Step](xref:Jitter2.World.Step(System.Single,System.Boolean)) advances the simulation by a duration in seconds. Use a fixed interval so a slow frame doesn't turn into one large physics step.

## One second in 100 steps

Replace the loop in [your first simulation](first-simulation.md) with this one.

```cs
const float dt = 1f / 100f;
for (int i = 0; i < 100; i++)
    world.Step(dt);
```

The box still falls for one second, but its final height is now about 0.45. The engine updates velocity in smaller increments and applies [damping](xref:Jitter2.Dynamics.RigidBody.Damping) on every step. Smaller steps also give the engine more opportunities to detect collisions, at the cost of more CPU time.

## Substeps

When a joint needs more stability, try increasing [SubstepCount](xref:Jitter2.World.SubstepCount). The duration of each call to `Step` stays the same.

```cs
world.SubstepCount = 4;
world.Step(dt);
```

With `dt` set to 0.01 seconds, each of the four substeps lasts 0.0025 seconds. For a game or interactive demo, use a [fixed time step with an accumulator](documentation/world.md#time-step-size) to keep physics independent of the rendering frame rate.
