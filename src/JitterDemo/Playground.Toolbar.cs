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
    private int SceneButtonLeft => Width >= WordmarkMinWidth ? 162 : Width >= IconMinWidth ? 66 : 10;

    private int headerShade;
    private int footerShade;

    // A soft corner fade keeps labels readable on bright and busy scenes, without
    // dimming the entire simulation. Reuse one mask for both ends of the viewport.
    private void CreateShadeTexture()
    {
        const int size = 256;
        var pixels = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float t = Math.Clamp((size - x) / 120f, 0, 1);
            float fade = 1 - (float)y / size;
            int pixel = 4 * (y * size + x);
            pixels[pixel] = 10;
            pixels[pixel + 1] = 15;
            pixels[pixel + 2] = 23;
            pixels[pixel + 3] = (byte)(220 * t * t * (3 - 2 * t) * fade * fade);
        }
        headerShade = GuiRenderer.CreateTexture(pixels, size, size);
        var flipped = new byte[pixels.Length];
        for (int y = 0; y < size; y++)
            Array.Copy(pixels, y * size * 4, flipped, (size - y - 1) * size * 4, size * 4);
        footerShade = GuiRenderer.CreateTexture(flipped, size, size);
    }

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
        bool hover = canvas.HitTest(x, primary ? 11 : 12, 38, primary ? 41 : 38);
        if (hover) Gui.Tooltip(hint, size: 17);
        bool pressed = pressedButton == hint;
        float y = 12;
        Color fill = pressed ? Selection : hover ? Hover : Color.Transparent;
        if (primary)
        {
            canvas.FillRect(x, 14, 38, 38, new Color(204, 100, 25), 8);
            y = pressed ? 14 : 11;
            fill = pressed ? new Color(237, 141, 41) : hover ? new Color(255, 195, 106) : AccentFill;
        }
        canvas.FillRect(x, y, 38, 38, fill, 8);
        CenterText(canvas, icon, center, y + 21, 30, Ink);
        return Clicked(canvas, hint, hover);
    }

    private void DrawAmbientOcclusionButton(UiCanvas c, float center)
    {
        bool on = Shadow.AmbientOcclusion;
        bool hover = c.HitTest(center - 19, 12, 38, 38);
        c.DrawRect(center - 17, 17, 34, 28, hover ? Hover : on ? Selection : Panel,
            on || hover ? Accent : Line, 1, 7);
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

        float width = w < 550 ? 40 : 126;
        bool hover = c.HitTest(left, 12, width, 38);
        bool open = Gui.IsPopupOpen("scenes");
        c.DrawRect(left, 12, width, 38, open ? Selection : hover ? Hover : Panel, open || hover ? Accent : Line, 1, 8);
        CenterText(c, Icon.GridView, left + 21, 32, 25, Ink);
        if (width > 40)
        {
            CenterText(c, "Scenes", left + 66, 31, 20, Ink);
            CenterText(c, Icon.KeyboardArrowDown, left + 107, 32, 24, Muted);
        }
        if (Clicked(c, "scenes", hover)) TogglePopup("scenes");

        if (w >= 700)
        {
            if (ToolButton(c, left + width + 30, Icon.ChevronLeft, "Previous scene  ["))
                requestedScene = selectedDemoIndex - 1;
            if (ToolButton(c, left + width + 66, Icon.ChevronRight, "Next scene  ]"))
                requestedScene = selectedDemoIndex + 1;
        }

        float middle = MathF.Round(w / 2);
        if (w >= 320 && ToolButton(c, middle - 48, Icon.RestartAlt, "Restart scene  R")) requestedScene = selectedDemoIndex;
        if (ToolButton(c, middle, paused ? Icon.PlayArrow : Icon.Pause, paused ? "Resume  K" : "Pause  K", true))
            paused = !paused;
        if (w >= 320 && ToolButton(c, middle + 48, Icon.SkipNext, "Advance one step  .")) StepOnce();

        if (w >= 820)
        {
            c.FillRect(w - 336, 27, 8, 8, paused ? AccentFill : Live, 4);
            c.DrawText(paused ? "Paused" : "Running", w - 319, 21, 19, Ink);
            c.FillRect(w - 252, 21, 1, 20, Line);
            CenterText(c, $"{fps} FPS", w - 213, 31, 19, Muted);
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

        c.DrawImage(headerShade, 0, 0, Math.Max(c.Width, 680), 245);
        c.DrawImage(footerShade, 0, c.Height - 110, Math.Max(c.Width, 920), 110);
        DrawWorldLabels(c);

        float textWidth = Math.Min(320, c.Width - 48);
        Gui.FontStack = bold;
        c.FillRect(25, 22, 27, 21, AccentFill, 5);
        CenterText(c, $"{selectedDemoIndex + 1:00}", 38, 32, 16, Ink);
        c.DrawText(CurrentScene.Heading, 61, 24, 16, OverlayInk);
        c.DrawText(CurrentScene.Demo.Name, 24, 43, c.Width < 510 ? 27 : 36, OverlayInk,
            maxWidth: c.Width - 48, overflow: TextOverflowMode.Ellipsis);
        Gui.FontStack = regular;
        if (c.Height > 570 && c.Width > 630)
            c.DrawText(CurrentScene.Demo.Description, 26, 89, 18, new Color(209, 218, 233),
                textWidth, TextWrapMode.WordWrap, TextOverflowMode.Ellipsis, 2);

        if (c.Height < 260) return;
        float x = 24;
        void Hint(string key, string action)
        {
            float y = c.Height - 36;
            float keyWidth = MathF.Ceiling(c.MeasureText(key, 16).X) + 16;
            float actionWidth = c.MeasureText(action, 17).X;
            if (x + keyWidth + actionWidth + 18 > c.Width) return;
            c.DrawRect(x, y - 12, keyWidth, 24, new Color(26, 32, 43, 210), new Color(102, 117, 137), 1, 5);
            CenterText(c, key, x + keyWidth * 0.5f, y, 16, OverlayInk);
            c.DrawText(action, x + keyWidth + 7, y - 9, 17, OverlayInk);
            x += keyWidth + 27 + actionWidth;
        }
        Hint("WASD", "Move");
        Hint("RMB", "Look");
        Hint("LMB", "Grab");
        Hint(grabbing ? "Wheel" : "Space", grabbing ? "Distance" : "Launch cube");
        switch (CurrentScene.Demo)
        {
            case Demo01 or Demo06: Hint("Arrows", "Drive"); break;
            case Demo05: Hint("Arrows", "Walk"); Hint("Ctrl", "Jump"); break;
            case Demo30: Hint("O / P", "Change cast"); break;
            case Demo31: Hint("B", "Break"); break;
            case { ControlsIcon: not null } when !InspectorVisible: Hint("I", "Scene controls"); break;
            default: Hint("F1", "Controls"); break;
        }
    }
}
