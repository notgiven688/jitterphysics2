using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;
using Vellum;

namespace JitterDemo;

/*
 * RC Buggy
 * Code generated and optimized with OpenAI Codex
 */

public class Demo40 : IDemo
{
    public string Name => "RC buggy";
    public string Description => "Race a four-wheel-drive buggy on a banked clay circuit. " +
                                 "Jitter solves the wheel contacts, suspension, steering servos and " +
                                 "limited-slip differentials in 1 ms substeps.";
    public string Controls => "Up / Down - Accelerate or reverse\nLeft / Right - Steer\nLeft Ctrl - Brake\n" +
                              "V - Switch between chase and free camera";
    public string ControlsIcon => MaterialSymbols.DirectionsCar;

    private Playground pg = null!;
    private Buggy buggy = null!;
    private Camera previousCamera = null!;
    private float stiffness, damping, grip;

    public void Build(Playground playground)
    {
        pg = playground;
        pg.World.SubstepCount = 10;
        pg.World.SolverIterations = (6, 2);
        BuggyTrack.Build(pg.World);
        buggy = new Buggy(pg.World, new JVector(0, 0, 8));
        pg.World.PreSubStep += buggy.UpdateDrivetrain;
        ResetTuning();

        previousCamera = pg.Camera;
        pg.Camera = new BuggyCamera(buggy.Chassis);
    }

    public void CleanUp()
    {
        pg.World.PreSubStep -= buggy.UpdateDrivetrain;
        pg.Camera = previousCamera;
    }

    private void ResetTuning()
    {
        stiffness = 1;
        damping = 0.65f;
        grip = 1.2f;
        buggy.DiffLock = 0.8f;
        buggy.Tune(stiffness, damping, grip);
    }

    public void BeforeStep()
    {
        float Axis(Keyboard.Key positive, Keyboard.Key negative) =>
            (pg.IsSceneKeyDown(positive) ? 1 : 0) - (pg.IsSceneKeyDown(negative) ? 1 : 0);

        buggy.SetInput(Axis(Keyboard.Key.Up, Keyboard.Key.Down), Axis(Keyboard.Key.Left, Keyboard.Key.Right),
            pg.IsSceneKeyDown(Keyboard.Key.LeftControl));
    }

    public void DrawUpdate()
    {
        BuggyTrack.Draw(pg);
        BuggyRenderer.Draw(pg, buggy);
    }

    public void DrawGui(Ui controls)
    {
        int contacts = 0;
        foreach (var wheel in buggy.Wheels)
            if (wheel.Contacts.Count > 0) contacts++;
        controls.Label($"{buggy.Chassis.Velocity.Length() * 3.6f:0} km/h   ·   {contacts}/4 wheels in contact");
        bool changed = controls.Slider("Spring rate", ref stiffness, 0.6f, 2, controls.AvailableWidth).Changed;
        changed |= controls.Slider("Damping ratio", ref damping, 0.1f, 1.5f, controls.AvailableWidth).Changed;
        changed |= controls.Slider("Tire friction", ref grip, 0.2f, 1.5f, controls.AvailableWidth).Changed;
        controls.Slider("Diff locking", ref buggy.DiffLock, 0, 3, controls.AvailableWidth);
        if (changed) buggy.Tune(stiffness, damping, grip);
        if (controls.Button("Reset tuning").Activated) ResetTuning();
    }
}
