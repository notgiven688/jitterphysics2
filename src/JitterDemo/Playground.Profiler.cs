using System;
using Jitter2;
using JitterDemo.Renderer.OpenGL;
using Vellum;
using Vellum.Rendering;
using Icon = Vellum.MaterialSymbols;

namespace JitterDemo;

public partial class Playground
{
    private sealed class TimingPhase(World.Timings timing, string label, Color color)
    {
        public readonly World.Timings Timing = timing;
        public readonly string Label = label;
        public readonly Color Color = color;
        public readonly float[] Values = new float[HistoryLength];
        public bool Visible = true;
    }

    // Keep the legend in execution order and the matching bands in top-to-bottom order.
    private readonly TimingPhase[] phases =
    [
        new(World.Timings.PreStep, "Pre-step", new(95, 114, 142)),
        new(World.Timings.NarrowPhase, "Narrow phase", new(49, 112, 207)),
        new(World.Timings.AddArbiter, "Add arbiter", new(207, 74, 120)),
        new(World.Timings.CheckDeactivation, "Check deactivation", new(201, 140, 16)),
        new(World.Timings.RemoveArbiter, "Remove arbiter", new(100, 145, 57)),
        new(World.Timings.Solve, "Solve", new(231, 100, 22)),
        new(World.Timings.UpdateBodies, "Update bodies", new(132, 89, 190)),
        new(World.Timings.BroadPhase, "Broad phase", new(1, 148, 136)),
        new(World.Timings.PostStep, "Post-step", new(159, 83, 55))
    ];

    private void DrawProfiler(Ui ui)
    {
        Section(ui, Icon.QueryStats, "Step timings", World.SubstepCount == 1 ? "1 substep" : $"{World.SubstepCount} substeps");
        DrawStepSummary(ui);
        DrawPhaseHistory(ui);
        ui.Slider("Steps per sample", ref samplingRate, 1, 10, ui.AvailableWidth);
        TableRow(ui, "Solver iterations", World.SolverIterations.solver.ToString());
        TableRow(ui, "Relaxation iterations", World.SolverIterations.relaxation.ToString());
        Divider(ui);
        Section(ui, Icon.Memory, "Garbage collection");
        for (int generation = 0; generation <= GC.MaxGeneration; generation++)
            TableRow(ui, $"Generation {generation}", GC.CollectionCount(generation).ToString("N0"));
        TableRow(ui, "Total pause", FormatTime(GC.GetTotalPauseDuration().TotalMilliseconds));
    }

    private float VisibleTime(int index)
    {
        float ms = 0;
        foreach (var phase in phases)
            if (phase.Visible) ms += phase.Values[index];
        return ms;
    }

    private void DrawPhaseHistory(Ui ui)
    {
        int visible = 0;
        foreach (var phase in phases)
            if (phase.Visible) visible++;

        int sample = newestSample;
        TimingPhase? highlighted = null;
        ui.Canvas(ui.AvailableWidth, ViewHeight < 700 ? 108 : 128, c =>
        {
            c.DrawRect(0, 0, c.Width, c.Height, PlotBackground, Line, 1, 6);
            if (visible == 0 || sampleCount == 0)
            {
                string message = visible == 0 ? "Select a phase below" : "Waiting for a step";
                CenterText(c, message, c.Width / 2, c.Height / 2, 17, Muted);
                return;
            }

            float peak = 0;
            for (int age = 0; age < sampleCount; age++)
                peak = Math.Max(peak, VisibleTime(SampleIndex(age)));

            // Fit the visible stack more closely than the overview, down to 0.01 ms.
            float interval = StepTimeLimit(peak) / 5;
            float limit = peak <= 0.01f ? 0.01f : MathF.Ceiling(peak / interval) * interval;
            const float top = 12;
            float left = MathF.Max(56, MathF.Ceiling(c.MeasureText(FormatTime(limit), 14).X) + 14);
            float bottom = c.Height - 12, right = c.Width - 9;
            if (right <= left) return;
            DrawPlotGrid(c, left, right, top, bottom, limit);
            float pixelsPerMs = (bottom - top) / limit;
            float dx = (right - left) / Math.Max(16, sampleCount);
            float end = right;
            for (int age = 0; age < sampleCount; age++)
            {
                int index = SampleIndex(age);
                float x = MathF.Round(right - dx * (age + 1));
                bool hover = c.HitTest(x, top, end - x, bottom - top);
                float sum = 0, lower = bottom;
                for (int i = phases.Length - 1; i >= 0; i--)
                {
                    var phase = phases[i];
                    if (!phase.Visible) continue;
                    sum += phase.Values[index];
                    // Round cumulative boundaries so tiny phases do not displace larger ones.
                    float y = MathF.Round(bottom - sum * pixelsPerMs);
                    if (visible == 1 && sum > 0) y = MathF.Min(y, bottom - 1);
                    if (y >= lower) continue;
                    c.FillRect(x, y, end - x, lower - y, phase.Color);
                    if (hover && c.MousePosition.Y >= y && c.MousePosition.Y < lower)
                        highlighted = phase;
                    lower = y;
                }

                if (hover)
                {
                    sample = index;
                    c.FillRect(x, top, end - x, bottom - top, Ink.WithAlpha(60));
                    c.FillRect(x, top - 3, end - x, 3, Ink);
                    string title = visible == phases.Length ? "Step" : "Selected";
                    string detail = highlighted == null ? "" :
                        $"{highlighted.Label}  {FormatTime(highlighted.Values[index])}\n";
                    ui.Tooltip(c.X + c.MousePosition.X, c.Y + top, $"{detail}{title}  {FormatTime(sum)}");
                }
                end = x;
            }
        });

        DrawPhaseLegend(ui, visible, sample, highlighted);
    }

    private void DrawPhaseLegend(Ui ui, int visible, int sample, TimingPhase? highlighted)
    {
        const int header = 30;
        int rowHeight = ViewHeight < 700 ? 24 : 26;
        ui.Canvas(ui.AvailableWidth, header + rowHeight * phases.Length, c =>
        {
            string status = $"{visible} of {phases.Length} phases";
            if (visible > 0 && visible < phases.Length && sampleCount > 0)
                status += $"  ·  {FormatTime(VisibleTime(sample))}";
            c.DrawText(status, 0, 4, 17, Muted);
            void SetAll(string text, float x, bool show)
            {
                bool enabled = show ? visible < phases.Length : visible > 0;
                bool hover = enabled && c.HitTest(x, 0, 44, 24);
                if (hover) c.FillRect(x, 0, 44, 24, Hover, 5);
                CenterText(c, text, x + 22, 12, 17, enabled ? AccentInk : Muted);
                if (!Clicked(c, text, hover)) return;
                foreach (var phase in phases) phase.Visible = show;
            }
            SetAll("All", c.Width - 90, true);
            c.FillRect(c.Width - 46, 5, 1, 14, Line);
            SetAll("None", c.Width - 44, false);

            for (int i = 0; i < phases.Length; i++)
            {
                var phase = phases[i];
                float y = header + i * rowHeight;
                float center = y + rowHeight / 2;
                bool hover = c.HitTest(0, y, c.Width, rowHeight);
                if (Clicked(c, phase.Label, hover))
                {
                    if (Keyboard.IsKeyDown(Keyboard.Key.LeftShift) || Keyboard.IsKeyDown(Keyboard.Key.RightShift))
                    {
                        foreach (var other in phases) other.Visible = other == phase;
                    }
                    else
                    {
                        phase.Visible = !phase.Visible;
                    }
                }
                if (hover || highlighted == phase)
                    c.FillRect(0, y, c.Width, rowHeight, phase.Color.WithAlpha(28), 4);
                if (hover && c.MousePosition.X < 24)
                    ui.Tooltip("Click to toggle. Shift-click to isolate.", size: 17);
                if (phase.Visible)
                {
                    c.FillRect(1, center - 8, 16, 16, phase.Color, 4);
                    CenterText(c, Icon.Check, 9, center, 18, Color.White);
                }
                else
                    c.StrokeRect(1, center - 8, 16, 16, phase.Color, 1.5f, 4);

                string value = sampleCount == 0 ? "—" : FormatTime(phase.Values[sample]);
                c.DrawText(phase.Label, 26, center - 9, 18, phase.Visible ? Ink : Muted);
                c.DrawText(value, c.Width - c.MeasureText(value, 18).X, center - 9, 18, phase.Visible ? Ink : Muted);
            }
        });
    }
}
