# Your first simulation

Drop a box under gravity. All you need is the .NET SDK and a console project.

## Install the package

Run this in your project directory.

```sh
dotnet add package Jitter2
```

## Drop a box

Replace the contents of `Program.cs` with the following code. It creates a <xref:Jitter2.World>, adds a box five units above the origin and advances the simulation by one second.

```cs
using System;
using Jitter2;
using Jitter2.Collision.Shapes;
using Jitter2.LinearMath;

using var world = new World();
var box = world.CreateRigidBody();
box.AddShape(new BoxShape(1));
box.Position = new JVector(0, 5, 0);

for (int i = 0; i < 60; i++)
    world.Step(1f / 60f);

Console.WriteLine(box.Position.Y);
```

Run `dotnet run` to print the final height. You should see a value close to 0.36. Try doubling the number of steps. The box falls below zero because the world has no floor yet.

To see the box land, follow the [falling boxes tutorial](tutorials/boxes/project-setup.md).
