using System;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public static class ColorGenerator
{
    // Use related hues and varied lightness so adjacent bodies stay distinguishable.
    private static readonly Vector3[] Palette =
    [
        new(0.17f, 0.40f, 0.78f), new(0.90f, 0.44f, 0.14f), new(0.34f, 0.74f, 0.79f),
        new(0.94f, 0.91f, 0.83f), new(0.95f, 0.75f, 0.22f), new(0.29f, 0.60f, 0.86f),
        new(0.85f, 0.27f, 0.19f), new(0.64f, 0.81f, 0.92f), new(0.13f, 0.61f, 0.59f),
        new(0.93f, 0.77f, 0.58f), new(0.23f, 0.42f, 0.63f)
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
