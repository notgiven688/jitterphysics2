using System;
using System.Numerics;
using Jitter2.LinearMath;
using Raylib_cs;
using static JitterClipVisualizer.ClipDebug;

namespace JitterClipVisualizer;

internal static class Program
{
    private static readonly Color Background = new(246, 241, 233, 255);
    private static readonly Color PanelFill = new(255, 252, 246, 255);
    private static readonly Color PanelBorder = new(205, 191, 170, 255);
    private static readonly Color Ink = new(37, 45, 57, 255);
    private static readonly Color Muted = new(78, 89, 105, 255);
    private static readonly Color SubjectFill = new(35, 101, 176, 64);
    private static readonly Color SubjectStroke = new(35, 101, 176, 255);
    private static readonly Color ClipFill = new(230, 142, 33, 64);
    private static readonly Color ClipStroke = new(230, 142, 33, 255);
    private static readonly Color RawContactFill = new(100, 104, 119, 90);
    private static readonly Color RawContactStroke = new(100, 104, 119, 255);
    private static readonly Color OutputFill = new(37, 151, 92, 88);
    private static readonly Color OutputStroke = new(37, 151, 92, 255);
    private static readonly Color InputStroke = new(118, 128, 140, 255);
    private static readonly Color CurrentEdge = new(198, 61, 63, 255);

    private static int presetIndex;
    private static int stepIndex;
    private static float sceneTime;
    private static float stepTimer;
    private static bool animateGeometry = true;
    private static bool animateSteps = true;

    private static void Main()
    {
        Raylib.SetConfigFlags(ConfigFlags.ResizableWindow | ConfigFlags.Msaa4xHint);
        Raylib.InitWindow(1280, 760, "Jitter2 | Contact clipping");
        Raylib.SetWindowMinSize(960, 620);
        Raylib.SetTargetFPS(60);

        while (!Raylib.WindowShouldClose())
        {
            float deltaTime = Raylib.GetFrameTime();

            HandleInput();

            if (animateGeometry)
            {
                sceneTime += deltaTime;
            }

            ClipFrame frame = Presets[presetIndex].BuildFrame(sceneTime);
            ClipSnapshot snapshot = BuildSnapshot(frame);
            UpdateCurrentStep(snapshot, deltaTime);

            Raylib.BeginDrawing();
            Raylib.ClearBackground(Background);

            DrawScene(snapshot);

            Raylib.EndDrawing();
        }

        Raylib.CloseWindow();
    }

    private static void HandleInput()
    {
        if (Raylib.IsKeyPressed(KeyboardKey.Space))
        {
            animateSteps = !animateSteps;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.A))
        {
            animateGeometry = !animateGeometry;
        }

        int next = presetIndex;
        if (Raylib.IsKeyPressed(KeyboardKey.Tab)) next = (presetIndex + 1) % Presets.Count;
        for (int i = 0; i < Presets.Count; i++)
            if (Raylib.IsKeyPressed(KeyboardKey.One + i)) next = i;

        bool reset = Raylib.IsKeyPressed(KeyboardKey.R);
        if (reset || next != presetIndex)
        {
            if (reset) sceneTime = 0;
            presetIndex = next;
            stepIndex = 0;
            stepTimer = 0.0f;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.Right))
        {
            animateSteps = false;
            stepIndex++;
        }

        if (Raylib.IsKeyPressed(KeyboardKey.Left))
        {
            animateSteps = false;
            stepIndex--;
        }
    }

    private static void UpdateCurrentStep(ClipSnapshot snapshot, float deltaTime)
    {
        if (animateSteps)
        {
            stepTimer += deltaTime;
            if (stepTimer >= 0.95f)
            {
                stepTimer -= 0.95f;
                stepIndex++;
            }
        }

        // A moving patch can gain or lose reduction steps.
        int count = snapshot.Steps.Length;
        if (stepIndex < 0) stepIndex = count - 1;
        if (stepIndex >= count) stepIndex = 0;
    }

    private static void DrawScene(ClipSnapshot snapshot)
    {
        int width = Raylib.GetScreenWidth();
        int height = Raylib.GetScreenHeight();

        const float outerMargin = 20.0f;
        const float columnGap = 14.0f;
        const float panelTop = 98.0f;
        const float panelBottom = 66.0f;
        float panelWidth = (width - outerMargin * 2.0f - columnGap * 2.0f) / 3.0f;
        float panelHeight = height - panelTop - panelBottom;

        Rectangle leftPanel = new(outerMargin, panelTop, panelWidth, panelHeight);
        Rectangle centerPanel = new(outerMargin + panelWidth + columnGap, panelTop, panelWidth, panelHeight);
        Rectangle rightPanel = new(outerMargin + (panelWidth + columnGap) * 2.0f, panelTop, panelWidth, panelHeight);

        ClipStep step = snapshot.Steps[stepIndex];
        WorldBounds bounds = CollectBounds(snapshot.Frame);

        DrawHeader(Presets[presetIndex]);

        DrawPanel(leftPanel, "Input features");
        DrawPanel(centerPanel, $"Step {stepIndex + 1} of {snapshot.Steps.Length}");
        DrawPanel(rightPanel, "Solver manifold");

        DrawInputPanel(leftPanel, bounds, snapshot.Frame);
        DrawStepPanel(centerPanel, bounds, snapshot.Frame, step);
        DrawResultPanel(rightPanel, bounds, snapshot);

        DrawFooter();
    }

    private static void DrawHeader(ClipPreset preset)
    {
        Raylib.DrawText($"{presetIndex + 1}   {preset.Name}", 24, 20, 32, Ink);
        Raylib.DrawText(preset.Description, 24, 62, 18, Muted);
    }

    private static void DrawFooter()
    {
        int y = Raylib.GetScreenHeight() - 42;
        string controls = $"Tab / 1-4  Preset     Left / Right  Step     Space  Steps {(animateSteps ? "on" : "off")}" +
                          $"     A  Motion {(animateGeometry ? "on" : "off")}     R  Reset     Esc  Quit";
        Raylib.DrawText(controls, 24, y, Raylib.GetScreenWidth() < 1160 ? 16 : 18, Muted);
    }

    private static void DrawPanel(Rectangle rect, string title)
    {
        Raylib.DrawRectangleRounded(rect, 0.03f, 8, PanelFill);
        Raylib.DrawRectangleRoundedLinesEx(rect, 0.03f, 8, 1.4f, PanelBorder);
        Raylib.DrawText(title, (int)rect.X + 16, (int)rect.Y + 12, 24, Ink);
    }

    private static void DrawInputPanel(Rectangle rect, WorldBounds bounds, ClipFrame frame)
    {
        Rectangle plot = GetPlotRect(rect);
        DrawGrid(plot, bounds, frame.ZeroDepthX);
        DrawFeature(plot, bounds, frame.A, SubjectFill, SubjectStroke, 2.4f);
        DrawFeature(plot, bounds, frame.B, ClipFill, ClipStroke, 2.4f);
        DrawLegend((int)rect.X + 16, (int)rect.Y + 46, SubjectStroke, "Shape A");
        DrawLegend((int)rect.X + 132, (int)rect.Y + 46, ClipStroke, "Shape B");

        if (frame.B.Length == 2)
            DrawCaption(rect, "Shared interval", "Intersect the two segments along their common axis.");
        else
            DrawCaption(rect, "Contact patch", "Use B as the reference face. Clip A to its boundary and check the depth of each point.");
    }

    private static Rectangle DrawOutlines(Rectangle panel, WorldBounds bounds, ClipFrame frame)
    {
        Rectangle plot = GetPlotRect(panel);
        DrawGrid(plot, bounds, frame.ZeroDepthX);
        DrawFeature(plot, bounds, frame.A, default, Raylib.Fade(SubjectStroke, 0.5f), 1.8f);
        DrawFeature(plot, bounds, frame.B, default, Raylib.Fade(ClipStroke, 0.5f), 1.8f);
        return plot;
    }

    private static void DrawStepPanel(Rectangle rect, WorldBounds bounds, ClipFrame frame, ClipStep step)
    {
        Rectangle plot = DrawOutlines(rect, bounds, frame);
        DrawLegend((int)rect.X + 16, (int)rect.Y + 46, InputStroke, "Input");
        DrawLegend((int)rect.X + 132, (int)rect.Y + 46, OutputStroke, "Kept");

        DrawFeature(plot, bounds, step.Input, default, InputStroke, 2.6f);
        if (step.Edge is { } edge)
        {
            Vector2 a = WorldToScreen(plot, bounds, edge.Start);
            Vector2 b = WorldToScreen(plot, bounds, edge.End);
            Raylib.DrawLineEx(a, b, 5, CurrentEdge);
            Raylib.DrawCircleV(a, 5, CurrentEdge);
            Raylib.DrawCircleV(b, 5, CurrentEdge);
        }

        DrawContacts(plot, bounds, step.Output);
        DrawCaption(rect, step.Title, step.Summary);
    }

    private static void DrawResultPanel(Rectangle rect, WorldBounds bounds, ClipSnapshot snapshot)
    {
        Rectangle plot = DrawOutlines(rect, bounds, snapshot.Frame);
        DrawLegend((int)rect.X + 16, (int)rect.Y + 46, RawContactStroke, "Candidates");
        DrawLegend((int)rect.X + 162, (int)rect.Y + 46, OutputStroke, "Selected");

        DrawContacts(plot, bounds, snapshot.Candidates, candidates: true);
        DrawContacts(plot, bounds, snapshot.Result);
        string title = snapshot.Result.Length == 0 ? "No feature contacts"
            : $"{snapshot.Result.Length} of {snapshot.Candidates.Length} selected";
        DrawCaption(rect, title, snapshot.Status);
    }

    private static void DrawCaption(Rectangle panel, string title, string text)
    {
        int x = (int)panel.X + 16;
        int y = (int)(panel.Y + panel.Height) - 110;
        float width = panel.Width - 32;
        Raylib.DrawText(title, x, y, Raylib.MeasureText(title, 20) > width ? 16 : 20, Ink);
        y += 28;
        int size = width < 360 ? 16 : 18;
        string line = "";
        foreach (string word in text.Split(' '))
        {
            string next = line.Length == 0 ? word : line + " " + word;
            if (Raylib.MeasureText(next, size) <= width)
            {
                line = next;
                continue;
            }
            Raylib.DrawText(line, x, y, size, Muted);
            y += size + 2;
            line = word;
        }
        Raylib.DrawText(line, x, y, size, Muted);
    }

    private static void DrawGrid(Rectangle plot, WorldBounds bounds, float? zeroDepthX)
    {
        Raylib.DrawRectangleRounded(plot, 0.02f, 6, new Color(250, 247, 241, 255));

        Vector2 left = WorldToScreen(plot, bounds, new JVector(bounds.MinX, 0.0f, 0));
        Vector2 right = WorldToScreen(plot, bounds, new JVector(bounds.MaxX, 0.0f, 0));
        Vector2 top = WorldToScreen(plot, bounds, new JVector(0.0f, bounds.MaxY, 0));
        Vector2 bottom = WorldToScreen(plot, bounds, new JVector(0.0f, bounds.MinY, 0));

        Raylib.DrawLineEx(left, right, 1.0f, new Color(226, 219, 206, 255));
        Raylib.DrawLineEx(top, bottom, 1.0f, new Color(226, 219, 206, 255));

        if (zeroDepthX is float depthX)
        {
            float x = WorldToScreen(plot, bounds, new JVector(depthX, 0, 0)).X;
            Raylib.DrawRectangleRec(new Rectangle(x, plot.Y, plot.X + plot.Width - x, plot.Height),
                Raylib.Fade(CurrentEdge, 0.06f));
            for (float y = plot.Y + 4; y < plot.Y + plot.Height - 8; y += 12)
                Raylib.DrawLineEx(new Vector2(x, y), new Vector2(x, y + 6), 2, CurrentEdge);
        }
    }

    private static void DrawLegend(int x, int y, Color color, string text)
    {
        Raylib.DrawRectangle(x, y + 3, 16, 10, color);
        Raylib.DrawText(text, x + 22, y, 18, Muted);
    }

    private static Rectangle GetPlotRect(Rectangle panel)
    {
        return new Rectangle(panel.X + 14, panel.Y + 76, panel.Width - 28, panel.Height - 202);
    }

    private static void DrawFeature(Rectangle plot, WorldBounds bounds, JVector[] feature,
        Color fill, Color stroke, float thickness)
    {
        if (feature.Length == 0) return;

        Vector2[] vertices = new Vector2[feature.Length];

        for (int i = 0; i < feature.Length; i++)
        {
            vertices[i] = WorldToScreen(plot, bounds, feature[i]);
        }

        if (feature.Length >= 3 && fill.A > 0)
        {
            for (int i = 1; i < vertices.Length - 1; i++)
            {
                Raylib.DrawTriangle(vertices[0], vertices[i], vertices[i + 1], fill);
            }
        }

        if (feature.Length == 1)
        {
            Raylib.DrawCircleV(vertices[0], 6.0f, stroke);
            return;
        }

        for (int i = 0; i < vertices.Length - 1; i++)
        {
            Raylib.DrawLineEx(vertices[i], vertices[i + 1], thickness, stroke);
        }

        if (feature.Length >= 3)
        {
            Raylib.DrawLineEx(vertices[^1], vertices[0], thickness, stroke);
        }

        foreach (Vector2 vertex in vertices)
        {
            Raylib.DrawCircleV(vertex, 4.5f, stroke);
            Raylib.DrawCircleV(vertex, 2.2f, PanelFill);
        }
    }

    private static void DrawContacts(Rectangle plot, WorldBounds bounds, JVector[] contacts, bool candidates = false)
    {
        if (contacts.Length == 0) return;

        Vector2[] vertices = new Vector2[contacts.Length];

        for (int i = 0; i < contacts.Length; i++)
        {
            vertices[i] = WorldToScreen(plot, bounds, contacts[i]);
        }

        if (!candidates && contacts.Length > 1)
        {
            // The solver picks the widest diagonal second. Connect only the
            // display vertices in winding order, leaving selection order intact.
            if (contacts.Length == 4)
            {
                Vector2 center = (vertices[0] + vertices[1] + vertices[2] + vertices[3]) * 0.25f;
                float Angle(Vector2 p) => MathF.Atan2(p.Y - center.Y, p.X - center.X);
                Array.Sort(vertices, (a, b) => Angle(a).CompareTo(Angle(b)));
            }
            for (int i = 0; i < vertices.Length - 1; i++)
            {
                Raylib.DrawLineEx(vertices[i], vertices[i + 1], 3, OutputStroke);
            }

            if (contacts.Length > 2)
            {
                Raylib.DrawLineEx(vertices[^1], vertices[0], 3, OutputStroke);
            }
        }

        float radius = candidates ? 5.4f : 6.8f;
        foreach (Vector2 vertex in vertices)
        {
            Raylib.DrawCircleV(vertex, radius, candidates ? RawContactFill : OutputFill);
            Raylib.DrawCircleV(vertex, radius - 1.8f, candidates ? RawContactStroke : OutputStroke);
            Raylib.DrawCircleV(vertex, radius - 3.4f, PanelFill);
        }
    }

    private static Vector2 WorldToScreen(Rectangle plot, WorldBounds bounds, JVector point)
    {
        float rangeX = MathF.Max(bounds.MaxX - bounds.MinX, 1.0f);
        float rangeY = MathF.Max(bounds.MaxY - bounds.MinY, 1.0f);
        float scale = MathF.Min((plot.Width - 36.0f) / rangeX, (plot.Height - 36.0f) / rangeY);

        float centerX = 0.5f * (bounds.MinX + bounds.MaxX);
        float centerY = 0.5f * (bounds.MinY + bounds.MaxY);

        return new Vector2(
            plot.X + plot.Width * 0.5f + ((float)point.X - centerX) * scale,
            plot.Y + plot.Height * 0.5f - ((float)point.Y - centerY) * scale);
    }

    private static WorldBounds CollectBounds(ClipFrame frame)
    {
        WorldBounds bounds = new(float.MaxValue, float.MaxValue, float.MinValue, float.MinValue);

        Expand(ref bounds, frame.A);
        Expand(ref bounds, frame.B);

        if (bounds.MinX == float.MaxValue)
        {
            bounds = new WorldBounds(-120.0f, -120.0f, 120.0f, 120.0f);
        }

        float sizeX = bounds.MaxX - bounds.MinX;
        float sizeY = bounds.MaxY - bounds.MinY;
        float pad = MathF.Max(MathF.Max(sizeX, sizeY) * 0.16f, 24.0f);

        return new WorldBounds(bounds.MinX - pad, bounds.MinY - pad, bounds.MaxX + pad, bounds.MaxY + pad);
    }

    private static void Expand(ref WorldBounds bounds, JVector point)
    {
        bounds.MinX = MathF.Min(bounds.MinX, (float)point.X);
        bounds.MinY = MathF.Min(bounds.MinY, (float)point.Y);
        bounds.MaxX = MathF.Max(bounds.MaxX, (float)point.X);
        bounds.MaxY = MathF.Max(bounds.MaxY, (float)point.Y);
    }

    private static void Expand(ref WorldBounds bounds, JVector[] points)
    {
        foreach (JVector point in points)
        {
            Expand(ref bounds, point);
        }
    }

    private struct WorldBounds(float minX, float minY, float maxX, float maxY)
    {
        public float MinX = minX;
        public float MinY = minY;
        public float MaxX = maxX;
        public float MaxY = maxY;
    }
}
