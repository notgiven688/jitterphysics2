using System;
using Vellum;
using Vellum.Rendering;
using Icon = Vellum.MaterialSymbols;

namespace JitterDemo;

public partial class Playground
{
    private int logoIcon;
    private int wordmark;
    private const int WordmarkMinWidth = 910;
    private const int IconMinWidth = 360;
    private int SceneButtonLeft => Width >= WordmarkMinWidth ? 156 : Width >= IconMinWidth ? 62 : 10;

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

    private bool ToolButton(UiCanvas canvas, float center, string icon, string hint, bool primary = false)
    {
        float x = center - 19;
        bool hover = canvas.HitTest(x, 12, 38, 38);
        if (hover) Gui.Tooltip(hint, size: 17);
        bool pressed = pressedButton == hint;
        Color fill = pressed ? Selection : hover ? Hover : Color.Transparent;
        if (primary)
            fill = pressed ? new Color(237, 141, 41) : hover ? new Color(255, 195, 106) : AccentFill;
        canvas.FillRect(x, 12, 38, 38, fill, 4);
        CenterText(canvas, icon, center, 33, 30, Ink);
        return Clicked(canvas, hint, hover);
    }

    private void DrawAmbientOcclusionButton(UiCanvas c, float center)
    {
        bool on = Shadow.AmbientOcclusion;
        bool hover = c.HitTest(center - 19, 12, 38, 38);
        c.DrawRect(center - 17, 17, 34, 28, hover ? Hover : on ? Selection : Panel,
            on || hover ? Accent : Line, 1, 3);
        Gui.FontStack = bold;
        CenterText(c, "AO", center, 31, 18, on ? AccentInk : Muted);
        Gui.FontStack = regular;
        if (hover) Gui.Tooltip(on ? "Ambient occlusion on  ·  L" : "Ambient occlusion off  ·  L", size: 17);
        if (Clicked(c, "Ambient occlusion", hover)) Shadow.AmbientOcclusion = !on;
    }

    private void DrawToolbar(UiCanvas c)
    {
        float w = c.Width;
        c.FillRect(0, 0, w, ToolbarHeight, Bar);
        c.FillRect(0, ToolbarHeight - 1, w, 1, Line);
        float left = SceneButtonLeft;
        if (w >= WordmarkMinWidth)
        {
            c.DrawImage(wordmark, 11, 9, 120, 45);
            c.FillRect(141, 17, 1, 28, Line);
        }
        else if (w >= IconMinWidth)
        {
            c.DrawImage(logoIcon, 6, 13, 38, 35);
            c.FillRect(50, 17, 1, 28, Line);
        }

        // Keep the arrows fixed as names change. On smaller windows, let playback
        // move into the space before the status text and right-hand buttons.
        const int playbackHalfWidth = 48 + 19 + 10;
        float middle = MathF.Round(w / 2);
        bool arrows = w >= 700;
        float reserved = left + (arrows ? 85 : 0) + playbackHalfWidth;
        if (arrows)
        {
            float right = w - (w >= 820 ? 320 : 166);
            middle = Math.Clamp(reserved + 230, middle, right - playbackHalfWidth);
        }
        float available = middle - reserved;
        float width = available < 106 ? 38 : Math.Min(available, 284);
        bool hover = c.HitTest(left, 12, width, 38);
        bool open = Gui.IsPopupOpen("scenes");
        c.DrawRect(left, 12, width, 38, open ? Selection : hover ? Hover : Bar, open || hover ? Accent : Line, 1, 3);
        if (width == 38)
            CenterText(c, Icon.GridView, left + 19, 32, 25, Ink);
        else
        {
            float inset = width >= 160 ? 40 : 11;
            if (width >= 160)
                c.DrawText($"{selectedDemoIndex + 1:00}", left + 11, 22, 18, Muted);
            Gui.FontStack = bold;
            c.DrawText(CurrentScene.Demo.Name, left + inset, 21, 19, Ink,
                maxWidth: width - inset - 32, overflow: TextOverflowMode.Ellipsis);
            Gui.FontStack = regular;
            CenterText(c, Icon.KeyboardArrowDown, left + width - 17, 32, 24, Muted);
        }
        if (hover && !open)
            Gui.Tooltip($"Browse scenes  F2\n{selectedDemoIndex + 1:00}  {CurrentScene.Demo.Name}\n{CurrentScene.Demo.Description}", size: 17);
        if (Clicked(c, "scenes", hover)) TogglePopup("scenes");

        if (arrows)
        {
            if (ToolButton(c, left + width + 28, Icon.ChevronLeft, "Previous scene  ["))
                requestedScene = selectedDemoIndex - 1;
            if (ToolButton(c, left + width + 66, Icon.ChevronRight, "Next scene  ]"))
                requestedScene = selectedDemoIndex + 1;
        }

        if (w >= 320 && ToolButton(c, middle - 48, Icon.RestartAlt, "Restart scene  R")) requestedScene = selectedDemoIndex;
        if (ToolButton(c, middle, paused ? Icon.PlayArrow : Icon.Pause, paused ? "Resume  K" : "Pause  K", true))
            paused = !paused;
        if (w >= 320 && ToolButton(c, middle + 48, Icon.SkipNext, "Advance one step  .")) StepOnce();

        if (w >= 820)
        {
            if (paused) c.DrawText("Paused", w - 317, 21, 19, AccentInk);
            if (fps > 0) CenterText(c, $"{fps} FPS", w - 213, 31, 19, Muted);
            c.FillRect(w - 174, 17, 1, 28, Line);
        }

        if (w >= 400) DrawAmbientOcclusionButton(c, w >= 480 ? w - 145 : w - 107);
        if (w >= 480 && ToolButton(c, w - 107, Icon.CenterFocusStrong, "Reset camera  F")) ResetCamera();
        if (w >= 320 && ToolButton(c, w - 69, Icon.Help, "Controls  F1")) TogglePopup("help");
        if (ToolButton(c, w - 31, Icon.DockToRight, "Toggle inspector  I")) showInspector = !InspectorVisible;
    }

    private void DrawViewport(UiCanvas c)
    {
        if (c.Width < 200)
        {
            worldLabels.Clear();
            return;
        }

        DrawWorldLabels(c);
        if (ShortcutHeight == 0) return;
        c.FillRect(0, c.Height - ShortcutHeight, c.Width, ShortcutHeight, new Color(14, 21, 33, 205));
        float x = 16;
        void Hint(string key, string action)
        {
            float y = c.Height - ShortcutHeight / 2 - 9;
            float actionWidth = MathF.Ceiling(c.MeasureText(action, 17).X);
            Gui.FontStack = bold;
            float keyWidth = MathF.Ceiling(c.MeasureText(key, 17).X);
            bool fits = x + keyWidth + actionWidth + 18 <= c.Width;
            if (fits) c.DrawText(key, x, y, 17, Color.White);
            Gui.FontStack = regular;
            if (fits) c.DrawText(action, x + keyWidth + 6, y, 17, new Color(198, 208, 222));
            x += keyWidth + 30 + actionWidth;
        }
        bool following = Camera is BuggyCamera { Following: true };
        if (Camera is BuggyCamera) Hint("V", following ? "Free camera" : "Chase camera");
        if (!following) Hint("WASD", "Move");
        Hint("RMB", following ? "Orbit" : "Look");
        Hint("LMB", "Grab");
        Hint(grabbing ? "Wheel" : "Space", grabbing ? "Distance" : "Launch cube");
        switch (CurrentScene.Demo)
        {
            case Demo01 or Demo06: Hint("Arrows", "Drive"); break;
            case Demo40: Hint("Arrows", "Drive"); Hint("Ctrl", "Brake"); Hint("R", "Restart"); break;
            case Demo05: Hint("Arrows", "Walk"); Hint("Ctrl", "Jump"); break;
            case Demo30: Hint("O / P", "Change cast"); break;
            case Demo31: Hint("B", "Break"); break;
            case { ControlsIcon: not null } when !InspectorVisible: Hint("I", "Scene controls"); break;
            default: Hint("F1", "Controls"); break;
        }
    }
}
