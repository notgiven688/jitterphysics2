using System;
using System.Collections.Generic;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

public class Camera
{
    public Matrix4 ViewMatrix { get; protected set; } = Matrix4.Identity;
    public Matrix4 ProjectionMatrix { get; protected set; } = Matrix4.Identity;

    public Vector3 Position { get; set; }
    public Vector3 Direction { get; protected set; }

    public float FieldOfView { get; set; } = MathF.PI / 4f;
    public float FramingAspect { get; set; } = 1f;

    public double Theta { get; set; } = Math.PI / 2.0;
    public double Phi { get; set; }

    public float NearPlane { get; set; } = 0.1f;
    public float FarPlane { get; set; } = 400f;

    public bool IgnoreMouseInput { get; set; }
    public bool IgnoreKeyboardInput { get; set; }
    public float MouseSensitivity { get; set; } = 0.006f;

    protected void LookAround(Mouse mouse, bool active)
    {
        if (active && !IgnoreMouseInput)
        {
            Phi -= mouse.DeltaPosition.X * MouseSensitivity;
            Theta += mouse.DeltaPosition.Y * MouseSensitivity;
        }

        // Keep the camera from flipping at the poles.
        Theta = Math.Clamp(Theta, 0.1, Math.PI - 0.1);
    }

    public virtual void Update(Keyboard keyboard, Mouse mouse, float aspect, float elapsed) { }

    // Preserve horizontal framing when the viewport is narrower than the scene.
    public float VerticalFieldOfView(float aspect) =>
        2 * MathF.Atan(MathF.Tan(FieldOfView / 2) * Math.Max(1f, FramingAspect / Math.Max(0.25f, aspect)));

    public void UpdateMatrices(float aspect)
    {
        Direction = new Vector3(
            -(float)(Math.Sin(Theta) * Math.Sin(Phi)),
            (float)Math.Cos(Theta),
            -(float)(Math.Sin(Theta) * Math.Cos(Phi)));
        ViewMatrix = MatrixHelper.CreateLookAt(Position, Position + Direction, Vector3.UnitY);
        ProjectionMatrix = MatrixHelper.CreatePerspectiveFieldOfView(VerticalFieldOfView(aspect), aspect, NearPlane, FarPlane);
    }
}

public class FreeCamera : Camera
{
    public float MoveSpeed { get; set; } = 40f;
    internal IReadOnlySet<Keyboard.Key>? SceneKeys { get; set; }

    public override void Update(Keyboard keyboard, Mouse mouse, float aspect, float elapsed)
    {
        LookAround(mouse, mouse.IsButtonDown(Mouse.Button.Right));

        Vector3 right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY, Direction));
        Vector3 movement = Vector3.Zero;

        bool fast = keyboard.IsKeyDown(Keyboard.Key.LeftShift) || keyboard.IsKeyDown(Keyboard.Key.RightShift);
        bool Move(Keyboard.Key key) => keyboard.IsKeyDown(key) && (fast || SceneKeys?.Contains(key) != true);
        if (!IgnoreKeyboardInput && !keyboard.IsKeyDown(Keyboard.Key.LeftControl))
        {
            if (Move(Keyboard.Key.W)) movement += Direction;
            if (Move(Keyboard.Key.S)) movement -= Direction;
            if (Move(Keyboard.Key.A)) movement += right;
            if (Move(Keyboard.Key.D)) movement -= right;
        }

        if (movement.LengthSquared() > 0.1f) movement = Vector3.Normalize(movement);
        Position += (fast ? 2 : 1) * MoveSpeed * elapsed * movement;

        UpdateMatrices(aspect);
    }
}
