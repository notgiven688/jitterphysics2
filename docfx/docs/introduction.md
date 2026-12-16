---
title: Jitter2 documentation
---

# Jitter2 documentation

[Drop a box](first-simulation.md) for one second in a C# console program. Run it at 60 Hz and then at 100 Hz. The [time step guide](time-steps.md) explains why you get two different heights.

<h2 id="start-with-a-tutorial">Tutorials</h2>

- [Draw falling boxes with Raylib](tutorials/boxes/project-setup.md) and add a floor for them to land on.
- [Stack Utah teapots](tutorials/teapots/project-setup.md) using a collision shape built from the model’s vertices.
- [Connect two boxes with a hinge](tutorials/hinge/project-setup.md) and use Jitter’s debug drawer to see where it attaches.

<h2 id="understand-the-engine">Bodies and collisions</h2>

A [world](documentation/world.md) advances the simulation. Attach [shapes](documentation/shapes.md) to a [rigid body](documentation/bodies.md) to give it a collision surface. [Constraints](documentation/constraints.md) restrict how bodies move relative to one another. In a [soft body](documentation/softbodies.md), springs connect the individual vertices.

The [dynamic tree](documentation/dynamictree.md) finds pairs of shapes that might touch. [Arbiters](documentation/arbiters.md) keep track of their contact points between steps. [Collision filters](documentation/filters.md) let you skip pairs or adjust the contacts.

<h2 id="explore-further">Reference</h2>

See [general concepts](documentation/general.md) for precision, determinism and math conventions. The [API reference](~/api/Jitter2.yml) lists public types and methods. The [changelog](changelog.md) tracks changes between releases.

The [articles](articles/index.md) include interactive collision examples. You can also [watch four JitterDemo scenes](~/index.md) or [browse the C# source](https://github.com/notgiven688/jitterphysics2/tree/main/src/JitterDemo/Demos).
