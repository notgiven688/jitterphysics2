using System;
using Jitter2;
using Jitter2.Dynamics;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;
using Vellum;

namespace JitterDemo;

/*
 * Meshing Gears
 * Code generated and optimized with OpenAI Codex
 */

public sealed class Demo42 : IDemo
{
    public string Name => "Meshing Gears";
    public string Description => "Compare the 2:1 spur gears, the 20:1 worm drive and the Geneva drive. " +
                                 "Each orange part has its own motor. The pin advances the Geneva wheel by 90° " +
                                 "per turn and the disk locks it between steps.";
    public string Controls => "Open the inspector (I) to reverse or disconnect each motor. " +
                              "Try driving the worm from its wheel or applying torque to the Geneva wheel while it is locked.";
    public string ControlsIcon => MaterialSymbols.Sync;

    private static readonly GearWheel Pinion = new(16);
    private static readonly GearWheel SpurWheel = new(32);
    private static readonly GearWheel WormWheel = new(20, Worm.Lead / (MathF.Tau * Worm.PitchRadius));
    private sealed class PinionDrawable() : InstancedDrawable(Pinion.CreateMesh());
    private sealed class SpurWheelDrawable() : InstancedDrawable(SpurWheel.CreateMesh());
    private sealed class WormWheelDrawable() : InstancedDrawable(WormWheel.CreateMesh());
    private sealed class ThreadDrawable() : InstancedDrawable(Worm.CreateMesh());

    private Playground pg = null!;
    private RigidBody pinion = null!, spurWheel = null!, worm = null!, wormWheel = null!;
    private RigidBody crank = null!, genevaWheel = null!;
    private GearDrive spurDrive = null!, wormDrive = null!, genevaDrive = null!;
    private float genevaLoad;
    private float friction;
    private bool backDrive;

    public void Build(Playground playground)
    {
        pg = playground;
        pg.AddFloor();
        World world = pg.World;
        world.SolverIterations = (16, 4);
        world.SubstepCount = 4;
        world.ContactSettings.AllowedPenetration = 0.001f;

        // The 45-degree diagonal lines up with a tooth on both gears.
        // Rotate the large wheel by half a pitch to present a gap instead.
        JVector left = new(-4.3f, 1.65f, -5.15f);
        JVector diagonal = JVector.Normalize(new JVector(-1, 0, 1));
        pinion = Pinion.CreateBody(world, left + diagonal * (Pinion.PitchRadius + SpurWheel.PitchRadius));
        spurWheel = SpurWheel.CreateBody(world, left);
        spurWheel.Orientation = JQuaternion.CreateRotationY(MathF.PI / SpurWheel.Teeth);
        spurDrive = new GearDrive(pinion, JVector.UnitY, spurWheel, 24, 600);

        JVector right = new(6.3f, 1.65f, -5.1f);
        wormWheel = WormWheel.CreateBody(world, right);
        wormWheel.Orientation = JQuaternion.CreateRotationY(MathF.PI / WormWheel.Teeth);
        worm = Worm.CreateBody(world, right + JVector.UnitZ * (WormWheel.PitchRadius + Worm.PitchRadius));
        wormDrive = new GearDrive(worm, JVector.UnitX, wormWheel, 120, 150);
        backDrive = false;
        friction = 0;

        JVector front = new(0, 1.3f, 5);
        crank = Geneva.CreateCrank(world, front - JVector.UnitX * (Geneva.Spacing / 2));
        crank.Orientation = JQuaternion.CreateRotationY(-0.75f * MathF.PI);
        genevaWheel = Geneva.CreateWheel(world, front + JVector.UnitX * (Geneva.Spacing / 2));
        genevaDrive = new GearDrive(crank, JVector.UnitY, genevaWheel, 36, 1200);
        genevaLoad = 0;
    }

    public void BeforeStep()
    {
        if (backDrive && !wormDrive.Powered) ApplyTorque(wormWheel, 100);
        if (genevaLoad != 0) ApplyTorque(genevaWheel, genevaLoad);

        static void ApplyTorque(RigidBody wheel, float torque)
        {
            if (!wheel.IsActive) wheel.SetActivationState(true);
            wheel.Torque += torque * JVector.UnitY;
        }
    }

    public void DrawGui(Ui ui)
    {
        using (ui.Id(0))
        {
            ui.Label("Left   ·   Spur gears   2:1", size: 19);
            spurDrive.DrawGui(ui, $"Pinion   {Pinion.Teeth} teeth", $"Wheel   {SpurWheel.Teeth} teeth", 60);
        }
        ui.Spacing(6);
        ui.Separator();
        ui.Spacing(6);
        using (ui.Id(1))
        {
            ui.Label("Right   ·   Worm drive   20:1", size: 19);
            wormDrive.DrawGui(ui, "Worm   1 start", $"Wheel   {WormWheel.Teeth} teeth", 240);
            if (wormDrive.Powered) backDrive = false;
            else ui.Checkbox("Apply wheel torque (100 N·m)", ref backDrive);
            if (ui.Slider("Tooth friction", ref friction, 0, 0.5f, ui.AvailableWidth).Changed)
            {
                worm.Friction = wormWheel.Friction = friction;
                // Existing pairs keep their material until their arbiter expires.
                foreach (var arbiter in worm.Contacts)
                    if (arbiter.Body1 == wormWheel || arbiter.Body2 == wormWheel)
                        arbiter.Handle.Data.Friction = friction;
            }
        }
        ui.Spacing(6);
        ui.Separator();
        ui.Spacing(6);
        using (ui.Id(2))
        {
            ui.Label("Front   ·   Geneva drive   90°", size: 19);
            genevaDrive.DrawGui(ui, "Crank", "Wheel", 48);
            ui.Slider("Wheel torque (N·m)", ref genevaLoad, -30, 30, ui.AvailableWidth);
            if (ui.Button("Remove load").Activated) genevaLoad = 0;
        }
    }

    public void DrawUpdate()
    {
        Vector3 blue = new(0.24f, 0.52f, 0.78f);
        Pinion.Draw(pg, pinion, pg.GetDrawable<PinionDrawable>(), new Vector3(0.86f, 0.42f, 0.13f));
        SpurWheel.Draw(pg, spurWheel, pg.GetDrawable<SpurWheelDrawable>(), blue);
        WormWheel.Draw(pg, wormWheel, pg.GetDrawable<WormWheelDrawable>(), blue);
        Worm.Draw(pg, worm, pg.GetDrawable<ThreadDrawable>());
        Geneva.Draw(pg, crank, genevaWheel);
    }
}
