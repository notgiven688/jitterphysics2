using System;
using System.Linq;
using Jitter2;
using Jitter2.Collision;
using Vellum;
using Vellum.Rendering;

namespace JitterDemo;

public partial class Playground
{
    private enum InspectorTab { World, Profiler, Debug }
    private const int InspectorTabsHeight = 42;
    private InspectorTab inspectorTab;
    private const int HistoryLength = 100;
    private readonly float[] physicsTime = new float[HistoryLength];
    private readonly float[] treeCost = new float[HistoryLength];
    private int samplingRate = 5;
    private int accSteps;
    private int sampleCount;
    private int newestSample;
    private bool treeCostSampleDue;
    private int treeDepth;
    private int maximumTreeImbalance;
    private double treeAreaRatio;
    private bool treeQualitySectionOpen;
    private double lastTime;
    private int frameCount;
    private int fps;

    private void UpdateFrameRate()
    {
        frameCount++;
        double elapsed = Time - lastTime;
        if (elapsed < 0.5) return;
        fps = (int)Math.Round(frameCount / elapsed);
        frameCount = 0;
        lastTime = Time;
    }

    private void ResetSamples()
    {
        Array.Clear(physicsTime);
        Array.Clear(treeCost);
        sampleCount = 0;
        newestSample = 0;
        accSteps = 0;
        treeCostSampleDue = true;
    }

    private int SampleIndex(int age) => (newestSample + HistoryLength - age) % HistoryLength;

    private void SamplePhysics()
    {
        if (++accSteps < samplingRate && !singleStep) return;
        accSteps = 0;
        // The World graph and every profiler phase share one ring position. Keep
        // recording hidden phases so filters also work on previously drawn steps.
        newestSample = (newestSample + 1) % HistoryLength;
        ReadOnlySpan<double> timings = World.DebugTimings;
        foreach (var phase in phases) phase.Values[newestSample] = (float)timings[(int)phase.Timing];

        double total = 0;
        foreach (double ms in timings) total += ms;
        physicsTime[newestSample] = (float)total;
        sampleCount = Math.Min(HistoryLength, sampleCount + 1);
        treeCostSampleDue = true;
    }

    private void SampleTreeQuality()
    {
        Array.Copy(treeCost, 1, treeCost, 0, treeCost.Length - 1);

        DynamicTree tree = World.DynamicTree;
        double cost = tree.CalculateCost();
        treeCost[^1] = (float)cost;
        treeDepth = 0;
        maximumTreeImbalance = 0;
        treeAreaRatio = 0.0d;

        if (tree.Root != DynamicTree.NullNode)
        {
            ReadOnlySpan<DynamicTree.Node> nodes = tree.Nodes;
            DynamicTree.Node rootNode = nodes[tree.Root];
            treeDepth = rootNode.Height + 1;

            double rootArea = rootNode.ExpandedBox.GetSurfaceArea();
            if (rootArea > 0.0d) treeAreaRatio = cost / rootArea;

            for (int i = 0; i < nodes.Length; i++)
            {
                DynamicTree.Node node = nodes[i];
                if (node.Left == DynamicTree.NullNode || node.Right == DynamicTree.NullNode)
                    continue;

                int imbalance = int.Abs(nodes[node.Left].Height - nodes[node.Right].Height);
                maximumTreeImbalance = int.Max(maximumTreeImbalance, imbalance);
            }
        }

        treeCostSampleDue = false;
    }

    private void DrawInspector(Ui ui)
    {
        const int tabsHeight = InspectorTabsHeight;
        ui.ItemSpacing(0);
        ui.Canvas(InspectorWidth, tabsHeight, c =>
        {
            // Paint one continuous background behind the tabs and scrolling content.
            c.FillRect(0, 0, c.Width, ViewHeight, Panel);
            c.FillRect(0, tabsHeight - 1, c.Width, 1, Line);
            float width = c.Width / 3;
            void Tab(int i, string title, InspectorTab tab)
            {
                float x = i * width;
                bool selected = inspectorTab == tab;
                bool hover = c.HitTest(x, 0, width, tabsHeight);
                if (hover) c.FillRect(x, 0, width, tabsHeight - 1, Hover);
                if (selected) c.FillRect(x + 14, tabsHeight - 2, width - 28, 2, Accent);
                CenterText(c, title, x + width / 2, tabsHeight / 2, 18, selected ? AccentInk : Muted);
                if (Clicked(c, title, hover)) inspectorTab = tab;
            }

            ui.FontStack = bold;
            Tab(0, "World", InspectorTab.World);
            Tab(1, "Profiler", InspectorTab.Profiler);
            Tab(2, "Debug", InspectorTab.Debug);
            ui.FontStack = regular;
        }, clip: false);

        // Scroll positions belong to the content. Switching from an inspector with
        // many controls should not push the next scene's controls out of view.
        using var tab = ui.Id((int)inspectorTab);
        int scrollId = inspectorTab == InspectorTab.World ? selectedDemoIndex : 0;
        ui.ScrollArea(scrollId, InspectorWidth, Math.Max(1, ViewHeight - tabsHeight), area =>
        {
            area.Spacing(14);
            using (area.Row())
            {
                area.Spacing(19);
                using (area.FixedWidth(Math.Max(1, InspectorWidth - 40)))
                {
                    area.ItemSpacing(8);
                    switch (inspectorTab)
                    {
                        case InspectorTab.World: DrawWorldPanel(area); break;
                        case InspectorTab.Profiler: DrawProfiler(area); break;
                        case InspectorTab.Debug: DrawDebugPanel(area); break;
                    }
                    area.Spacing(16);
                }
            }
        });
    }

    private void Section(Ui ui, string title)
    {
        ui.FontStack = bold;
        ui.Label(title, size: 19);
        ui.FontStack = regular;
    }

    internal static bool IsInspectorControlHovered(Ui ui, Response control)
    {
        // Vellum skips hover events on disabled controls. Keep their help accessible.
        if (!control.Disabled) return control.Hovered;
        var mouse = ui.MousePosition;
        return mouse.Y >= ToolbarHeight + InspectorTabsHeight &&
               mouse.X >= control.X && mouse.X < control.X + control.W &&
               mouse.Y >= control.Y && mouse.Y < control.Y + control.H &&
               !ui.IsPopupOpen("help") && !ui.IsPopupOpen("scenes");
    }

    private void Divider(Ui ui)
    {
        ui.Spacing(ViewHeight < 700 ? 8 : 16);
        ui.Separator();
        ui.Spacing(ViewHeight < 700 ? 6 : 12);
    }

    private void DrawWorldPanel(Ui ui)
    {
        IDemo demo = CurrentScene.Demo;
        if (demo.ControlsIcon is string icon) Section(ui, $"{icon}  {demo.ControlsTitle}");
        demo.DrawGui(ui);
        if (demo.ControlsIcon != null) Divider(ui);

        Section(ui, "Performance");
        DrawStepSummary(ui);
        ui.Canvas(ui.AvailableWidth, 84, c =>
        {
            c.DrawRect(0, 0, c.Width, c.Height, PlotBackground, Line, 1, 2);
            if (sampleCount == 0)
                CenterText(c, "Waiting for a step", c.Width / 2, c.Height / 2, 17, Muted);
            else
                DrawStepHistory(ui, c);
        });
        Divider(ui);

        float rowHeight = ViewHeight < 700 ? 25 : 28;
        ui.Canvas(ui.AvailableWidth, 30 + 6 * rowHeight, c =>
        {
            void Cell(string value, float end, float y, Color color, float size = 18)
            {
                c.DrawText(value, end - c.MeasureText(value, size).X, y, size, color);
            }

            ui.FontStack = bold;
            c.DrawText("Objects", 0, 0, 19, Ink);
            ui.FontStack = regular;
            Cell("Total", c.Width - 75, 3, Muted, 17);
            Cell("Active", c.Width, 3, Muted, 17);
            void Counts(int row, string label, int total, int active)
            {
                float y = 32 + row * rowHeight;
                c.DrawText(label, 0, y, 18, Muted);
                Cell(total.ToString("N0"), c.Width - 75, y, Ink);
                Cell(active.ToString("N0"), c.Width, y, active > 0 ? Live : Muted);
            }

            World.SpanData data = World.RawData;
            Counts(0, "Rigid bodies", data.RigidBodies.Length, data.ActiveRigidBodies.Length);
            Counts(1, "Islands", World.Islands.Count, World.Islands.ActiveCount);
            Counts(2, "Arbiters", data.Contacts.Length, data.ActiveContacts.Length);
            Counts(3, "Constraints", data.Constraints.Length, data.ActiveConstraints.Length);
            Counts(4, "Small constraints", data.SmallConstraints.Length, data.ActiveSmallConstraints.Length);
            Counts(5, "Proxies", World.DynamicTree.Proxies.Count, World.DynamicTree.Proxies.ActiveCount);
        });
        Divider(ui);
        Section(ui, "Simulation");
        ui.ItemSpacing(ViewHeight < 700 ? 8 : 12);
        bool deactivation = World.AllowDeactivation;
        if (Toggle(ui, "Allow deactivation", ref deactivation, "Put resting bodies to sleep until something wakes them."))
            World.AllowDeactivation = deactivation;
        bool auxiliary = World.EnableAuxiliaryContactPoints;
        if (Toggle(ui, "Auxiliary contact points", ref auxiliary, "Generate up to four contacts for each collision."))
            World.EnableAuxiliaryContactPoints = auxiliary;
        bool multiThread = Multithreading;
        if (Toggle(ui, "Multithreading", ref multiThread, "Distribute simulation work across worker threads.  M"))
            Multithreading = multiThread;
        bool deterministic = World.SolveMode == SolveMode.Deterministic;
        if (Toggle(ui, "Deterministic solver", ref deterministic, "Use a reproducible solve order at a performance cost."))
            World.SolveMode = deterministic ? SolveMode.Deterministic : SolveMode.Regular;
    }

    private static bool Toggle(Ui ui, string label, ref bool value, string tip)
    {
        var control = ui.Switch(label, ref value, width: ui.AvailableWidth, size: 18);
        ui.Tooltip(control, tip);
        return control.Changed;
    }

    private static string FormatTime(double ms) => $"{ms:0.00} ms";

    private void DrawStepSummary(Ui ui)
    {
        ui.Canvas(ui.AvailableWidth, 42, c =>
        {
            double stepMs = physicsTime[newestSample];
            string current = sampleCount > 0 ? FormatTime(stepMs) : "—";
            string capacity = stepMs > 0 ? $"{1000 / stepMs:N0} Hz" : "—";
            const string label = "Theoretical rate";
            c.DrawText("Physics step", 0, 0, 17, Muted);
            c.DrawText(label, c.Width - c.MeasureText(label, 17).X, 0, 17, Muted);
            ui.FontStack = bold;
            c.DrawText(current, 0, 19, 22, Ink);
            c.DrawText(capacity, c.Width - c.MeasureText(capacity, 22).X, 19, 22, Ink);
            ui.FontStack = regular;
            if (c.HitTest(c.Width / 2, 0, c.Width / 2, c.Height))
                ui.Tooltip("Estimated physics steps per second, excluding rendering.");
        });
    }

    // Round up to 1, 2 or 5 times a power of ten so small fluctuations in
    // the peak don't rescale the entire trace.
    private static float StepTimeLimit(float peak)
    {
        float unit = 0.1f;
        while (peak > unit)
        {
            if (peak <= 2 * unit) return 2 * unit;
            if (peak <= 5 * unit) return 5 * unit;
            unit *= 10;
        }
        return unit;
    }

    private static float PlotLeft(UiCanvas c, float limit) =>
        MathF.Max(56, MathF.Ceiling(c.MeasureText(FormatTime(limit), 14).X) + 14);

    private void DrawPlotGrid(UiCanvas c, float left, float right, float top, float bottom, float limit)
    {
        for (int i = 0; i < 8; i++)
            c.FillRect(MathF.Round(left + (right - left) * i / 8), top, 1, bottom - top, Line.WithAlpha(75));
        for (int i = 0; i <= 4; i++)
        {
            float y = top + (bottom - top) * i / 4;
            c.FillRect(left, y, right - left, 1, Line.WithAlpha(115));
            if (i % 2 != 0 || (i == 2 && limit < 0.02f)) continue;
            string tick = FormatTime(limit * (4 - i) / 4);
            c.DrawText(tick, left - 7 - c.MeasureText(tick, 14).X, y - 7, 14, Muted);
        }
    }

    private void DrawStepHistory(Ui ui, UiCanvas c)
    {
        float peak = physicsTime.Max();
        float limit = StepTimeLimit(peak);
        const float top = 12;
        float left = PlotLeft(c, limit), bottom = c.Height - 12, right = c.Width - 9;
        if (right <= left) return;
        DrawPlotGrid(c, left, right, top, bottom, limit);

        // Right-align history and expand early samples until the plot fills.
        float dx = (right - left) / Math.Max(16, sampleCount);
        float SampleY(int offset) => MathF.Round(bottom - (bottom - top) * physicsTime[SampleIndex(offset)] / limit);
        float dotX = right, dotY = SampleY(0);
        float previous = dotY;
        float end = right;
        for (int offset = 0; offset < sampleCount; offset++)
        {
            float x = MathF.Round(right - dx * (offset + 1));
            float y = SampleY(offset);
            c.FillRect(x, y - 1, end - x, 2, Trace);
            if (y != previous) c.FillRect(end - 1, Math.Min(y, previous) - 1, 1, Math.Abs(previous - y) + 2, Trace);
            previous = y;
            end = x;
        }

        // Include the full marker on the latest sample in the hover area.
        if (c.HitTest(end, 0, right - end + 6, c.Height))
        {
            int offset = Math.Clamp((int)((right - c.MousePosition.X) / dx), 0, sampleCount - 1);
            dotX = MathF.Round(right - dx * (offset + 0.5f));
            dotY = SampleY(offset);
            c.FillRect(dotX, top, 1, bottom - top, Muted);
            ui.Tooltip($"Step {FormatTime(physicsTime[SampleIndex(offset)])}    Peak {FormatTime(peak)}");
        }
        c.FillRect(dotX - 3, dotY - 3, 6, 6, Trace, 3);
    }

    private void DrawDebugPanel(Ui ui)
    {
        Section(ui, "Viewport");
        if (CurrentScene.Demo is Demo15 or Demo16)
            ui.Checkbox("Soft body wireframe", ref softBodyWireframe);
        ui.Checkbox("Island bounds", ref debugDrawIslands);
        ui.Checkbox("Shape bounds", ref debugDrawShapeBounds);
        ui.Checkbox("Contacts", ref debugDrawContacts);
        ui.Checkbox("Bodies", ref debugDrawBodies);
        ui.Checkbox("Constraints", ref debugDrawConstraints);
        if (debugDrawConstraints)
            ui.Slider("Constraint size", ref debugDrawConstraintSize, 0.05f, 2f, ui.AvailableWidth);
        Divider(ui);
        Section(ui, "Broadphase");
        DynamicTree tree = World.DynamicTree;
        TableRow(ui, "Pair set capacity", $"{tree.HashSetInfo.TotalSize:N0}");
        TableRow(ui, "Pair count", $"{tree.HashSetInfo.Count:N0}");
        TableRow(ui, "Updated proxies", $"{tree.UpdatedProxyCount:N0}");
        for (int i = 0; i < (int)DynamicTree.Timings.Last; i++)
            TableRow(ui, ((DynamicTree.Timings)i).ToString(), FormatTime(tree.DebugTimings[i]));
        ui.Checkbox("Draw tree", ref debugDrawTree);
        if (ui.Slider("Tree depth", ref debugDrawTreeDepth, 1, 64, ui.AvailableWidth).Changed)
            debugDrawTree = true;

        ui.CollapsingHeader("Tree quality", ref treeQualitySectionOpen, width: ui.AvailableWidth);
        if (!treeQualitySectionOpen) return;
        if (treeCostSampleDue) SampleTreeQuality();
        TableRow(ui, "Tree depth", treeDepth.ToString());
        TableRow(ui, "Max imbalance", maximumTreeImbalance.ToString());
        TableRow(ui, "Area ratio", $"{treeAreaRatio:N2}");
        ui.Histogram(treeCost, ui.AvailableWidth, 80,
            $"SAH {treeCost[^1] / 1000f:N0}k   Peak {treeCost.Max() / 1000f:N0}k", scaleMin: 0f);
    }

    private void TableRow(Ui ui, string label, string value)
    {
        using (ui.Row())
        {
            ui.ItemSpacing(0);
            float width = ui.AvailableWidth;
            ui.Label(label, size: 18, color: Muted, width: width * 0.62f,
                maxWidth: width * 0.62f, overflow: TextOverflowMode.Ellipsis);
            ui.Label(value, size: 18, width: width * 0.38f, align: UiAlign.End);
        }
    }
}
