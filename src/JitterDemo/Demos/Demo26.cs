using Jitter2;
using Jitter2.Collision;
using Jitter2.Collision.Shapes;
using Jitter2.LinearMath;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo;

public class Demo26 : IDemo
{
    public string Name => "Angular Sweep";
    public string Description => "Visualizes NarrowPhase.Sweep with angular velocity. " +
                                 "A rotating box sweeps toward a static bar, showing " +
                                 "interpolated orientations up to the time of impact.";
    public string Controls => "O/P - Move sweep origin forward/backward";

    private BoxShape staticBar = null!;
    private BoxShape dynamicBox = null!;

    private Playground pg = null!;
    private Vector3[] sweepColors = null!;

    private JVector position = new JVector(0, 0, 10);
    private JVector velocity = new JVector(0, 0, -10);
    private JVector angularVelocity = new JVector(1, 2,2);

    public void Build(Playground pg)
    {
        this.pg = pg;
        sweepColors = ColorGenerator.ShuffledPalette();
        staticBar = new BoxShape(10,10,0.1f);
        dynamicBox = new BoxShape(5,1,1);
    }

    private Matrix4 CreateMatrix(JVector pos, JVector vel, JVector angVel, float dt)
    {
        JQuaternion quat = MathHelper.RotationQuaternion(angularVelocity, dt);
        Matrix4 orientation = Conversion.FromJitter(JMatrix.CreateFromQuaternion(quat));
        Matrix4 translation = MatrixHelper.CreateTranslation(Conversion.FromJitter(pos + vel * dt));
        Matrix4 scale = MatrixHelper.CreateScale(5, 1, 1);

        return translation * orientation * scale;
    }

    public void DrawUpdate()
    {
        var kb = Keyboard.Instance;
        if(kb.IsKeyDown(Keyboard.Key.O)) position += new JVector(0,0,0.01f);
        if(kb.IsKeyDown(Keyboard.Key.P)) position -= new JVector(0,0,0.01f);

        var cr = pg.Cubes;

        cr.Push(MatrixHelper.CreateScale(10, 10, 0.1f), new Vector3(0.2f, 0.2f, 0.2f));

        bool res = NarrowPhase.Sweep(staticBar, dynamicBox, JQuaternion.Identity, JQuaternion.Identity,
            JVector.Zero, position,
            JVector.Zero, velocity, JVector.Zero, angularVelocity, 10, 10,
            out JVector posA, out JVector posB, out JVector normal, out float lambda);

        if (!res) return;

        for (int i = 0; i < sweepColors.Length; i++)
        {
            float time = i * lambda / (sweepColors.Length - 1);
            cr.Push(CreateMatrix(position, velocity, angularVelocity, time), sweepColors[i]);
        }

        pg.DebugRenderer.PushPoint(DebugRenderer.Color.White, Conversion.FromJitter(posA), 2);
        pg.DebugRenderer.PushPoint(DebugRenderer.Color.White, Conversion.FromJitter(posB), 2);
    }
}
