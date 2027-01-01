using System;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public partial class Playground
{
    private sealed record Scene(IDemo Demo, string Category, Vector3 Eye, Vector3 Target,
        float FieldOfViewDegrees = 45, float FramingAspect = 1);

    // Keep the starting view with the scene so switching from a large benchmark to a
    // small mechanism never leaves the camera stranded outside the action.
    private readonly Scene[] scenes =
    [
        new(new Demo41(), "Rigid bodies", new(8, 4.5f, 10.5f), new(0, 1, 0)),
        new(new Demo00(), "Collision", new(20, 17, 29), new(2, 12, -10)),
        new(new Demo01(), "Vehicles", new(13, 17, 1), new(2, 6, -20)),
        new(new Demo02(), "Stacking", new(36, 34, 69), new(0, 18, 0)),
        new(new Demo03(), "Stacking", new(46, 36, 67), new(20, 17, 2)),
        new(new Demo04(), "Constraints", new(9, 8, 19), new(0, 6, 0)),
        new(new Demo05(), "Collision", new(-16, 26, 54), new(-2, 15, 24)),
        new(new Demo06(), "Vehicles", new(1, 4.5f, 11), new(0, 1, -3)),
        new(new Demo07(), "Stacking", new(69, 36.7f, 119.5f), new(23, 5, 49),
            FieldOfViewDegrees: 39, FramingAspect: 1.5f),
        new(new Demo09(), "Rigid bodies", new(1, 13, 21), new(1, 2, -7)),
        new(new Demo10(), "Stacking", new(20, 32, 90), new(5, 31, 0)),
        new(new Demo12(), "Collision", new(14, 10, 9), new(0, 5, -7)),
        new(new Demo13(), "Constraints", new(7, 9, 22), new(2, 4, 0)),
        new(new Demo14(), "Collision", new(6, 9, 20), new(0, 6, 0)),
        new(new Demo15(), "Soft bodies", new(3.2f, 4.4f, 10.1f), new(0, 1.25f, 0)),
        new(new Demo16(), "Soft bodies", new(6, 7.5f, 15), new(0, 4.7f, 0)),
        new(new Demo17(), "Soft bodies", new(9, 12, 12), new(0, 5.85f, 0)),
        new(new Demo20(), "Collision", new(14, 17, 37), new(0, 10, 0)),
        new(new Demo21(), "Collision", new(0, 18, 15), new(0, 4, -10)),
        new(new Demo22(), "Rigid bodies", new(18, 18, 27), new(0, 4, 0)),
        new(new Demo23(), "Rigid bodies", new(47, 42, 84), new(0, 0, 0)),
        new(new Demo24(), "Collision", new(14, 24, 27), new(0, 8.5f, 0)),
        new(new Demo25(), "Collision", new(49, 18, 89), new(49, 0, 53)),
        new(new Demo27(), "Collision", new(5, 5, -13), new(0, 3, -20)),
        new(new Demo28(), "Stacking", new(50, 56, 76), new(0, 9, 0)),
        new(new Demo29(), "Constraints", new(4, 7, 18), new(0, 3, 0)),
        new(new Demo30(), "Collision", new(0, 7, 20), new(0, 4, -10)),
        new(new Demo31(), "Rigid bodies", new(5, 7, 14), new(0, 4.2f, -7)),
        new(new Demo32(), "Constraints", new(0, 9, 15), new(0, 8.5f, -8)),
        new(new Demo33(), "Constraints", new(-8, 8, 7), new(-8, 4, -8)),
        new(new Demo34(), "Constraints", new(10, 8, 14), new(3, 4, 0)),
        new(new Demo37(), "Constraints", new(6, 6, 13), new(0, 3, 0)),
        new(new Demo38(), "Soft bodies", new(3, 9, 18), new(0, 4, 0)),
        new(new Demo40(), "Vehicles", new(4.35f, 1.60f, 3.65f), new(0, 0.91f, 8)),
        new(new Demo42(), "Collision", new(0, 18.45f, 14.2f), new(0, 1.45f, 2.1f), FramingAspect: 1.28f),
        new(new Demo43(), "Rigid bodies", new(8, 6, 14), Vector3.Zero, FramingAspect: 1.2f)
    ];

    private double sceneStarted;
    private int selectedDemoIndex = -1;
    private Scene CurrentScene => scenes[selectedDemoIndex];
    private Vector3 initialEye;
    private Vector3 initialTarget;

    internal void RestartScene() => requestedScene = selectedDemoIndex;

    private void SwitchDemo(int index)
    {
        ClearGrab();
        if (selectedDemoIndex >= 0) CurrentScene.Demo.CleanUp();
        ResetScene();
        int previousDemoIndex = selectedDemoIndex;
        selectedDemoIndex = (index + scenes.Length) % scenes.Length;
        CurrentScene.Demo.Build(this);
        if (CurrentScene.Demo.ControlsIcon != null) inspectorTab = InspectorTab.World;

        initialEye = CurrentScene.Eye;
        initialTarget = CurrentScene.Target;
        Camera.FieldOfView = CurrentScene.FieldOfViewDegrees * MathF.PI / 180f;
        Camera.FramingAspect = CurrentScene.FramingAspect;
        if (CurrentScene.Demo is Demo43 && previousDemoIndex != selectedDemoIndex) showInspector = true;
        if (CurrentScene.Demo is Demo43 { Bounds: { } bounds })
        {
            // Frame bodies and joint anchors without including the floor.
            bounds.Min.Y = MathF.Min(0, bounds.Min.Y);
            initialTarget = Conversion.FromJitter(bounds.Center);
            float radius = MathF.Max(1.5f, (bounds.Max - bounds.Min).Length() / 2);
            initialEye = initialTarget + Vector3.Normalize(initialEye) * (1.05f * radius / MathF.Sin(Camera.FieldOfView / 2));
        }
        // The tower's height is a benchmark parameter. Frame the built stack
        // once so that resetting the view still works after it falls.
        var tree = World.DynamicTree;
        if (CurrentScene.Demo is Demo02 && tree.Root != Jitter2.Collision.DynamicTree.NullNode)
        {
            float height = tree.Nodes[tree.Root].ExpandedBox.Max.Y;
            Vector3 offset = initialEye - initialTarget;
            initialTarget.Y = 0.45f * height;
            float distance = height * 0.62f / MathF.Tan(Camera.FieldOfView / 2) + 20;
            initialEye = initialTarget + offset * MathF.Max(1, distance / offset.Length());
        }
        Camera.FarPlane = MathF.Max(400, (initialEye - initialTarget).Length() * 1.6f);
        ResetCamera();
        sceneStarted = Time;
        singleStep = false;
        ResetSamples();
    }

    private void ResetCamera()
    {
        Camera.Position = initialEye;
        Vector3 direction = Vector3.Normalize(initialTarget - Camera.Position);
        Camera.Phi = Math.Atan2(-direction.X, -direction.Z);
        Camera.Theta = Math.Acos(direction.Y);
        Camera.UpdateMatrices(ViewAspect);
    }
}
