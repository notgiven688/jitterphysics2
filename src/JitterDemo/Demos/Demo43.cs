using System;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;
using JitterDemo.SceneBuilder;
using Vellum;

namespace JitterDemo;

/*
 * LLM Scene Builder
 * Code generated and optimized with OpenAI Codex
 */

public sealed class Demo43 : IDemo
{
    public string Name => "LLM Scene Builder";
    public string Description => "Describe a physics scene and build it with OpenAI or a local model. " +
                                 "Scenes run on their own by default. Ask for keyboard controls to operate a machine.";
    public string Controls => "Open the inspector (I) to generate, refine or paste a scene. " +
                              "R replays the scene. Shift + WASD moves the camera even when a scene uses WASD.";
    public string ControlsIcon => MaterialSymbols.AutoAwesome;
    public string ControlsTitle => "Scene builder";

    private readonly SceneBuilderPanel panel = new();
    private Playground pg = null!;
    private SceneAssembly assembly = null!;
    private readonly Func<Keyboard.Key, bool> keyDown;

    public Demo43() => keyDown = key => pg.IsSceneKeyDown(key) &&
        !pg.IsSceneKeyDown(Keyboard.Key.LeftShift) && !pg.IsSceneKeyDown(Keyboard.Key.RightShift);

    internal JBoundingBox? Bounds => panel.HasScene ? assembly.Bounds : null;

    public void Build(Playground playground)
    {
        pg = playground;
        pg.AddFloor();
        assembly = new SceneAssembly(pg.World, panel.Plan, Playground.PhysicsTimestep);
        pg.World.PostStep += assembly.Run.Observe;
        if (pg.Camera is FreeCamera camera) camera.SceneKeys = assembly.Run.Keys;
    }

    public void CleanUp()
    {
        pg.World.PostStep -= assembly.Run.Observe;
        if (pg.Camera is FreeCamera camera) camera.SceneKeys = null;
        panel.Cancel();
    }

    public void BeforeStep() => assembly.Run.ApplyControls(Playground.PhysicsTimestep, keyDown);

    public void DrawGui(Ui ui) => panel.Draw(ui, pg, assembly.Run);

    internal void DrawControls(Ui ui, int width, int height) => panel.DrawControls(ui, assembly.Run, width, height);

    public void DrawUpdate()
    {
        assembly.Draw(pg);
        // Keep polling while paused or hidden. Swap worlds only after drawing.
        if (panel.CompleteGeneration()) pg.RestartScene();
    }
}
