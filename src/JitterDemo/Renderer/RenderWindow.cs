using System;
using System.Collections.Generic;
using Vellum;
using Vellum.Rendering;
using JitterDemo.Renderer.OpenGL;

namespace JitterDemo.Renderer;

/// Scene-level host for the engine. Owns the shadow caster, lit shader, debug
/// renderer, GUI backend, skybox, camera, and the registry of instanced drawables.
public class RenderWindow : GLFWWindow
{
    public static RenderWindow Instance { get; private set; } = null!;

    public Camera Camera { get; set; }
    public ShadowCaster Shadow { get; private set; } = null!;
    public DebugRenderer DebugRenderer { get; private set; } = null!;
    public GuiRenderer GuiRenderer { get; private set; } = null!;

    public bool ShowShadowDebug { get; set; }

    private Skybox skybox = null!;
    private Shader litShader = null!;
    private TexturedQuad? shadowDebug;
    private double lastTime;

    private readonly Dictionary<Type, InstancedDrawable> drawables = new();

    // The scene occupies the lower left of the framebuffer. The UI uses logical pixels.
    protected virtual int ViewWidth => Math.Max(1, Width);
    protected virtual int ViewHeight => Math.Max(1, Height);
    protected float ViewAspect => (float)ViewWidth / ViewHeight;

    public RenderWindow()
    {
        Instance = this;
        Camera = new FreeCamera();
    }

    /// Registers a drawable the first time it is requested, caching it by its runtime type.
    public T GetDrawable<T>() where T : InstancedDrawable, new()
    {
        if (!drawables.TryGetValue(typeof(T), out var d))
        {
            d = new T();
            drawables.Add(typeof(T), d);
        }
        return (T)d;
    }

    /// Registers an externally-constructed drawable. Useful when construction needs arguments.
    public T RegisterDrawable<T>(T drawable) where T : InstancedDrawable
    {
        drawables[typeof(T)] = drawable;
        return drawable;
    }

    public IReadOnlyCollection<InstancedDrawable> Drawables => drawables.Values;

    public Ui Gui { get; private set; } = null!;
    public bool WantsCaptureMouse { get; protected set; }
    public bool WantsCaptureKeyboard { get; protected set; }

    public bool IsSceneKeyDown(Keyboard.Key key) => !WantsCaptureKeyboard && Keyboard.IsKeyDown(key);

    public override void Load()
    {
        GuiRenderer = new GuiRenderer();
        Gui = new Ui(GuiRenderer)
        {
            DefaultFontSize = 18f,
            FontStack = UiFont.Merge(
                UiFont.Source(UiFonts.DefaultSans),
                UiFont.Source(MaterialSymbols.Font, offsetY: 2f)),
            Lcd = true,
            Platform = new UiPlatform(this)
        };
        Gui.Theme.SurfaceBg = Color.Transparent;
        
        Shadow = new ShadowCaster();
        DebugRenderer = new DebugRenderer();

        skybox = new Skybox();
        skybox.Load();

        litShader = LitShader.Create();
        // Initialize the fallback texture before any shadow samplers are bound.
        Texture2D.Empty();

        DebugRenderer.Load();

        VerticalSync = true;

        Camera.Position = new Vector3(0, 4, 8);
        Camera.UpdateMatrices(ViewAspect);
        lastTime = Time;
    }

    protected virtual void DrawCustomOverlay(int logicalWidth, int logicalHeight,
        int framebufferWidth, int framebufferHeight)
    {
    }

    public override void Draw()
    {
        (int fbw, int fbh) = FramebufferSize;
        int viewW = (int)MathF.Round(fbw * (float)ViewWidth / Math.Max(1, Width));
        int viewH = (int)MathF.Round(fbh * (float)ViewHeight / Math.Max(1, Height));
        GLDevice.Viewport(0, 0, viewW, viewH);

        // --- Render setup -------------------------------------------------
        GLDevice.Enable(Capability.DepthTest);
        GLDevice.Enable(Capability.CullFace);
        GLDevice.Enable(Capability.Blend);
        GLDevice.Blend(BlendFunc.SrcAlpha, BlendFunc.OneMinusSrcAlpha);

        GLDevice.ClearColor(0.10f, 0.12f, 0.15f, 1f);
        GLDevice.Clear(ClearFlags.ColorAndDepth);

        skybox.Draw(Camera);

        // --- Upload all drawable instance buffers once --------------------
        foreach (var d in drawables.Values) d.UploadInstances();

        // --- Shadow pass --------------------------------------------------
        Shadow.Render(Camera, ViewWidth, ViewHeight, cullMode =>
        {
            foreach (var d in drawables.Values) d.DrawDepth(cullMode);
        });

        // --- Lit pass -----------------------------------------------------
        GLDevice.Viewport(0, 0, viewW, viewH);

        litShader.Use();
        litShader.Set("uProjection", Camera.ProjectionMatrix);
        litShader.Set("uView", Camera.ViewMatrix);
        litShader.Set("uViewPos", Camera.Position);
        Shadow.BindToLitShader(litShader);

        foreach (var d in drawables.Values) d.DrawLit(litShader);

        // --- Debug lines --------------------------------------------------
        DebugRenderer.Draw(Camera);

        if (ShowShadowDebug)
        {
            shadowDebug ??= new TexturedQuad { Texture = Shadow.DepthMaps[0], Size = new Vector2(200, 200) };
            shadowDebug.Position = new Vector2(10, 10);
            shadowDebug.Draw(fbw, fbh);
        }

        if (Keyboard.IsKeyDown(Keyboard.Key.Escape)) Close();

        GLDevice.Viewport(0, 0, fbw, fbh);
        GuiRenderer.SetFramebufferSize(fbw, fbh);
        DrawCustomOverlay(Width, Math.Max(1, Height), fbw, fbh);

        WantsCaptureKeyboard = Gui.WantsCaptureKeyboard;
        WantsCaptureMouse = Gui.WantsCaptureMouse;

        // --- Clear per-frame instance data after we've used it ------------
        foreach (var d in drawables.Values) d.Clear();

        // --- Camera update ------------------------------------------------
        Camera.IgnoreKeyboardInput = WantsCaptureKeyboard;
        Camera.IgnoreMouseInput = WantsCaptureMouse;
        float elapsed = Math.Clamp((float)(Time - lastTime), 0, 0.1f);
        lastTime = Time;
        Camera.Update(Keyboard, Mouse, ViewAspect, elapsed);
    }
}
