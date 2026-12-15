using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public static class ColorGenerator
{
    // Use related hues and varied lightness so adjacent sleeping bodies stay distinguishable.
    private static readonly Vector3[] Palette =
    [
        new(0.23f, 0.46f, 0.88f), new(0.99f, 0.47f, 0.16f), new(0.32f, 0.75f, 0.74f),
        new(0.90f, 0.91f, 0.95f), new(0.97f, 0.70f, 0.30f), new(0.43f, 0.64f, 0.92f),
        new(0.89f, 0.34f, 0.32f), new(0.63f, 0.55f, 0.87f), new(0.25f, 0.55f, 0.69f),
        new(0.96f, 0.85f, 0.68f), new(0.57f, 0.78f, 0.93f)
    ];

    public static Vector3 GetColor(int seed) => Palette[(uint)seed % Palette.Length];
}
