using System;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public static class ColorGenerator
{
    // Use related hues and varied lightness so adjacent bodies stay distinguishable.
    private static readonly Vector3[] Palette =
    [
        new(0.12f, 0.40f, 0.88f), new(1.00f, 0.42f, 0.04f), new(0.26f, 0.76f, 0.82f),
        new(0.95f, 0.91f, 0.81f), new(1.00f, 0.75f, 0.09f), new(0.23f, 0.61f, 0.94f),
        new(0.96f, 0.24f, 0.14f), new(0.60f, 0.82f, 0.96f), new(0.04f, 0.64f, 0.61f),
        new(0.97f, 0.76f, 0.53f), new(0.19f, 0.43f, 0.69f)
    ];

    public static Vector3 NextColor() => Palette[Random.Shared.Next(Palette.Length)];

    // When color identifies a strand or a sample, avoid duplicates.
    public static Vector3[] ShuffledPalette()
    {
        var colors = (Vector3[])Palette.Clone();
        Random.Shared.Shuffle(colors);
        return colors;
    }
}
