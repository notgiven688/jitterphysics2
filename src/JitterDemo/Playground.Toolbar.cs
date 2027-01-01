using System;
using Vellum;
using Vellum.Rendering;
using Icon = Vellum.MaterialSymbols;

namespace JitterDemo;

public partial class Playground
{
    private int logoIcon;
    private int wordmark;
    private const int WordmarkMinWidth = 850;
    private const int IconMinWidth = 500;
    private int SceneButtonLeft => Width >= WordmarkMinWidth ? 116 : Width >= IconMinWidth ? 52 : 6;

    private static void CenterText(UiCanvas canvas, string text, float x, float y, float size, Color color)
    {
        var extent = canvas.MeasureText(text, size);
        canvas.DrawText(text, MathF.Round(x - extent.X * 0.5f), MathF.Round(y - extent.Y * 0.5f), size, color);
    }

    private bool Clicked(UiCanvas canvas, string id, bool hovered)
    {
        if (!hovered) return false;
        hoveringButton = true;
        if (canvas.IsMousePressed(UiMouseButton.Left))
        {
            pressedButton = id;
            Gui.ClearFocus();
        }
        return pressedButton == id && canvas.IsMouseReleased(UiMouseButton.Left);
    }

    private bool ToolButton(UiCanvas c, float center, string icon, string hint, bool active = false,
        string? label = null)
    {
        float width = label == null ? 34 : 106;
        float x = center - 17;
        bool hover = c.HitTest(x, 7, width, 34);
        if (hover) Gui.Tooltip(hint, size: 17);
        if (hover || active)
            c.FillRect(x, 7, width, 34, pressedButton == hint ? Selection : Hover, 3);
        Color color = active ? AccentInk : Ink;
        CenterText(c, icon, center, 25, 26, color);
        if (label != null) c.DrawText(label, x + 34, 15, 18, color);
        return Clicked(c, hint, hover);
    }

    private void DrawAmbientOcclusionButton(UiCanvas c, float center)
    {
        bool on = Shadow.AmbientOcclusion;
        bool hover = c.HitTest(center - 17, 7, 34, 34);
        c.DrawRect(center - 16, 10, 32, 28, hover ? Hover : on ? Selection : Panel,
            on || hover ? Accent : Line, 1, 3);
        Gui.FontStack = bold;
        CenterText(c, "AO", center, 24, 17, on ? AccentInk : Muted);
        Gui.FontStack = regular;
        if (hover) Gui.Tooltip(on ? "Ambient occlusion on  ·  L" : "Ambient occlusion off  ·  L", size: 17);
        if (Clicked(c, "Ambient occlusion", hover)) Shadow.AmbientOcclusion = !on;
    }

    private void DrawToolbar(UiCanvas c)
    {
        float w = c.Width;
        c.FillRect(0, 0, w, ToolbarHeight, Bar);
        if (w >= WordmarkMinWidth)
            c.DrawImage(wordmark, 12, 8, 86, 32);
        else if (w >= IconMinWidth)
            c.DrawImage(logoIcon, 9, 10, 30, 28);

        // Reserve the middle for transport controls so they don't move with the scene name.
        float middle = MathF.Round(w / 2);
        float left = SceneButtonLeft;
        bool arrows = w >= 640;
        float available = middle - (w >= 320 ? 64 : 24) - left - (arrows ? 76 : 0);
        float width = available < 102 ? 34 : Math.Min(available, 244);
        if (w >= IconMinWidth) c.FillRect(left - 8, 12, 1, 24, Line);
        DrawSceneButton(c, left, width);
        if (arrows)
        {
            if (ToolButton(c, left + width + 23, Icon.ChevronLeft, "Previous scene  ["))
                requestedScene = selectedDemoIndex - 1;
            if (ToolButton(c, left + width + 57, Icon.ChevronRight, "Next scene  ]"))
                requestedScene = selectedDemoIndex + 1;
        }

        if (w >= 320 && ToolButton(c, middle - 38, Icon.RestartAlt, "Restart scene  R"))
            requestedScene = selectedDemoIndex;
        if (ToolButton(c, middle, paused ? Icon.PlayArrow : Icon.Pause, paused ? "Resume  K" : "Pause  K", paused))
            paused = !paused;
        if (w >= 320 && ToolButton(c, middle + 38, Icon.SkipNext, "Advance one step  .")) StepOnce();

        bool wide = w >= 832;
        bool showTheme = w >= 500;
        float inspector = w - (wide ? 98 : 26);
        float reset = inspector - (showTheme ? 108 : 72);
        float ao = w >= 430 ? reset - 36 : inspector - (w >= 350 ? 72 : 36);
        if (wide)
        {
            float divider = ao - 26;
            float statsLeft = divider - 84;
            if (fps > 0) CenterText(c, $"{fps} FPS", divider - 42, 24, 17, Muted);
            // The inspector includes World.NullBody and the default floor in its engine totals.
            int count = World.RigidBodies.Count - 1 - (floorShape == null ? 0 : 1);
            if (w >= 1080 && count > 0)
            {
                string bodies = count == 1 ? "1 body" : $"{count:N0} bodies";
                float textWidth = c.MeasureText(bodies, 17).X;
                statsLeft = divider - 88 - textWidth;
                c.DrawText(bodies, statsLeft, 15, 17, Muted);
                if (c.HitTest(statsLeft, 7, textWidth, 34))
                    Gui.Tooltip("Scene bodies exclude the default floor and world anchor.", size: 17);
            }
            float pausedLeft = middle + 66;
            if (paused && pausedLeft + c.MeasureText("Paused", 18).X + 10 <= statsLeft)
                c.DrawText("Paused", pausedLeft, 15, 18, AccentInk);
            c.FillRect(divider, 12, 1, 24, Line);
        }
        if (w >= 200) DrawAmbientOcclusionButton(c, ao);
        if (w >= 430 && ToolButton(c, reset, Icon.CenterFocusStrong, "Reset camera  F")) ResetCamera();
        if (showTheme && ToolButton(c, inspector - 72, darkTheme ? Icon.LightMode : Icon.DarkMode,
                darkTheme ? "Switch to light theme  T" : "Switch to dark theme  T"))
            themeToggleRequested = true;
        if (w >= 350 && ToolButton(c, inspector - 36, Icon.Help, "Controls  F1", Gui.IsPopupOpen("help")))
            TogglePopup("help");
        if (ToolButton(c, inspector, Icon.DockToRight, "Toggle inspector  I", showInspector, wide ? "Inspector" : null))
            showInspector = !showInspector;
    }

    private void DrawSceneButton(UiCanvas c, float x, float width)
    {
        bool hover = c.HitTest(x, 7, width, 34);
        bool open = Gui.IsPopupOpen("scenes");
        c.FillRect(x, 7, width, 34, open ? Selection : hover ? Hover : Panel, 3);
        if (width == 34)
            CenterText(c, Icon.GridView, x + 17, 25, 24, Ink);
        else
        {
            float inset = width >= 160 ? 38 : 10;
            if (width >= 160) c.DrawText($"{selectedDemoIndex + 1:00}", x + 10, 15, 18, Muted);
            Gui.FontStack = bold;
            c.DrawText(CurrentScene.Demo.Name, x + inset, 14, 20, Ink,
                maxWidth: width - inset - 30, overflow: TextOverflowMode.Ellipsis);
            Gui.FontStack = regular;
            CenterText(c, Icon.KeyboardArrowDown, x + width - 16, 25, 23, Muted);
        }
        if (hover && !open)
            Gui.Tooltip($"Browse scenes  F2\n{CurrentScene.Demo.Description}", size: 17);
        if (Clicked(c, "scenes", hover)) TogglePopup("scenes");
    }

    private void DrawViewport(UiCanvas c)
    {
        DrawWorldLabels(c);

        // Keep hints out of the way once the user has had time to learn the scene.
        float opacity = grabbing ? 1 : Math.Clamp((float)(sceneStarted + 9 - Time), 0, 1);
        if (opacity <= 0 || c.Width < 200 || c.Height < 300 ||
            Gui.IsPopupOpen("help") || Gui.IsPopupOpen("scenes")) return;

        string hint = CurrentScene.Demo switch
        {
            _ when grabbing => "Scroll to adjust grab distance",
            Demo01 or Demo06 => "Arrow keys to drive",
            Demo40 => "Arrows to drive     Ctrl to brake     V for camera",
            Demo30 => "O / P to change cast",
            Demo31 => "B to break the targeted body",
            Demo43 when !showInspector => "I to open scene builder",
            { ControlsIcon: not null } when !showInspector => "I to open scene controls",
            _ when c.Width < 315 => "Left drag to grab",
            _ => "Left drag to grab     Space to launch a cube"
        };
        float width = Math.Min(c.Width - 32, MathF.Ceiling(c.MeasureText(hint, 17).X) + 24);
        c.FillRect(16, c.Height - 44, width, 28, Bar.WithAlpha((byte)(185 * opacity)), 2);
        c.DrawText(hint, 28, c.Height - 39, 17, Ink.WithAlpha((byte)(255 * opacity)),
            maxWidth: width - 24, overflow: TextOverflowMode.Ellipsis);
    }
}
