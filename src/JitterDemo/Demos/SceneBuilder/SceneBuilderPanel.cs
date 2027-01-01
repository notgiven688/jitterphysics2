using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Vellum;

namespace JitterDemo.SceneBuilder;

internal sealed class SceneBuilderPanel
{
    private const string EmptyStatus = "Describe a scene or paste scene JSON.";
    private const string Ollama = "http://localhost:11434/v1";
    private const string LmStudio = "http://localhost:1234/v1";
    private const string GenerateTip =
        "Build a new scene from your description. Ask for keyboard controls if you want to operate it.";
    private const string RefineTip =
        "Run the scene, then describe what to change. For example, “The arm can’t lift the bucket.”\n\n" +
        "Refine sends the model your request, the initial scene and a report of motion, contacts and control use " +
        "since reset. The revised scene starts over and keeps existing controls unless you ask to change them.";

    private Provider provider = Provider.OpenAI;
    private string openAIModel = "gpt-6.2-astra";
    private string localModel = "";
    private ref string Model => ref (provider == Provider.Local ? ref localModel : ref openAIModel);
    private string baseUrl = Ollama;
    private bool structured = true;
    private string key = "";
    private string prompt = "";
    private string status = EmptyStatus;
    private ScenePlan? previousPlan;
    private CancellationTokenSource? cancellation;
    private Task<SceneGenerator.Result>? pending;
    private long requestStarted;
    private readonly WindowState controlsWindow = new(new System.Numerics.Vector2(16, Playground.ToolbarHeight + 16));

    public ScenePlan Plan { get; private set; } = new([0, -9.81f, 0], [], [], []);
    public bool HasScene => Plan.Bodies.Length != 0;

    public void Cancel()
    {
        if (cancellation == null) return;
        cancellation.Cancel();
        cancellation.Dispose();
        cancellation = null;
        pending = null;
        status = "Generation cancelled.";
    }

    public bool CompleteGeneration()
    {
        if (pending is not { IsCompleted: true }) return false;
        var result = pending.GetAwaiter().GetResult();
        pending = null;
        cancellation!.Dispose();
        cancellation = null;
        status = result.Message;
        if (result.Plan == null) return false;
        previousPlan = Plan;
        Plan = result.Plan;
        return true;
    }

    private void Generate(SceneRun? feedback)
    {
        if (prompt.Length > 4000 || Model.Length > 128)
        {
            status = "Limit the prompt to 4,000 characters and the model ID to 128.";
            return;
        }
        requestStarted = Stopwatch.GetTimestamp();
        string input = feedback == null ? prompt.Trim() : SceneGenerator.Revision(prompt.Trim(), Plan, feedback);
        cancellation = new CancellationTokenSource();
        pending = SceneGenerator.Instance.GenerateAsync(provider, Model.Trim(), key, input,
            baseUrl, structured, cancellation.Token);
        status = feedback == null ? "Generating" : "Refining";
    }

    private void PasteKey(Ui ui)
    {
        // Vellum text fields show and copy their contents. Never give one the key.
        string value = ui.Platform.GetClipboardText().Trim();
        if (value.Length is < 12 or > 1024 || value.AsSpan().IndexOfAnyExceptInRange('!', '~') >= 0)
        {
            status = "Copy a single API key and paste it here.";
            return;
        }
        key = value;
        status = "Key ready. Enter a scene description.";
    }

    private static bool Button(Ui ui, string label, string tip, bool enabled = true, float? width = null,
        string? hint = null)
    {
        var button = ui.Button(label, width, enabled: enabled && hint == null);
        if (Playground.IsInspectorControlHovered(ui, button))
            ui.Tooltip(hint == null ? tip : $"{tip}\n\n{hint}", 340, 17);
        return button.Activated;
    }

    private void DrawProvider(Ui ui, Playground pg)
    {
        var previous = provider;
        using (ui.Row())
        {
            ui.Tooltip(ui.RadioValue("OpenAI", ref provider, Provider.OpenAI),
                "Use the OpenAI API with your own key. API charges may apply.", 300, 17);
            ui.Tooltip(ui.RadioValue("Local", ref provider, Provider.Local),
                "Use a model server on this computer. Switching providers clears the API key.", 300, 17);
        }
        if (previous != provider)
        {
            key = "";
            status = provider == Provider.Local ? "Use a model on your local server." :
                $"Paste your {provider} API key to generate.";
        }

        if (provider == Provider.Local)
        {
            ui.Label("OpenAI-compatible base URL");
            pg.EditingInspectorText |= ui.TextField("server", ref baseUrl).Focused;
            using (ui.Row())
            {
                if (Button(ui, "Ollama", "Set the server URL to " + Ollama)) baseUrl = Ollama;
                if (Button(ui, "LM Studio", "Set the server URL to " + LmStudio)) baseUrl = LmStudio;
            }
        }
        ui.Label("Model");
        pg.EditingInspectorText |= ui.TextField("model", ref Model, placeholder: "Model ID").Focused;
        if (provider == Provider.Local)
        {
            ui.Tooltip(ui.Checkbox("Use structured output", ref structured),
                "Ask the server to enforce the scene JSON schema. Turn this off if the server rejects it.", 320, 17);
            return;
        }

        using (ui.Row())
        {
            if (Button(ui, key.Length == 0 ? "Paste API key" : "Replace key",
                    "Read the OpenAI key from the clipboard and keep it in memory for this session.")) PasteKey(ui);
            if (key.Length > 0 && Button(ui, "Clear key", "Forget the API key for this session."))
            {
                key = "";
                status = "Key cleared.";
            }
        }
        ui.Label(key.Length == 0 ? "Keys stay in memory for this session." : "••••••••   Session only", size: 16);
    }

    private void PasteScene(Ui ui, Playground pg)
    {
        string json = ui.Platform.GetClipboardText();
        if (string.IsNullOrWhiteSpace(json))
        {
            status = "Copy scene JSON to the clipboard first.";
            return;
        }
        if (Encoding.UTF8.GetByteCount(json) > 1024 * 1024)
        {
            status = "Scene JSON exceeds 1 MiB.";
            return;
        }

        try
        {
            var scene = ScenePlan.Parse(json);
            previousPlan = Plan;
            Plan = scene;
            status = "Scene pasted from clipboard.";
            pg.RestartScene();
        }
        catch (InvalidDataException ex) { status = ex.Message; }
        catch (JsonException) { status = "Clipboard text is not valid scene JSON."; }
    }

    public void DrawControls(Ui ui, SceneRun run, int width, int height)
    {
        if (run.Controls.Count == 0 || width < 200 || height < 120) return;

        const int fontSize = 16, gap = 6;
        int rows = Math.Min(run.Controls.Count, 8);
        float windowWidth = Math.Min(232, width - 16);
        // Include the scroll area's one-pixel border on each side.
        float listHeight = Math.Min(rows * (fontSize + gap) - gap + 2, height - 100);
        float windowHeight = controlsWindow.Collapsed ? 32 : listHeight + 90;
        controlsWindow.Position.X = Math.Clamp(controlsWindow.Position.X, 0, width - windowWidth);
        controlsWindow.Position.Y = Math.Clamp(controlsWindow.Position.Y, Playground.ToolbarHeight,
            Playground.ToolbarHeight + height - windowHeight);
        ui.Window("Scene controls", controlsWindow, windowWidth, window =>
        {
            window.ItemSpacing(gap);
            window.ScrollArea("bindings", window.AvailableWidth, listHeight, list =>
            {
                list.ItemSpacing(gap);
                foreach (var (keys, action) in run.Controls)
                {
                    using (list.Row())
                    {
                        list.Label(keys, size: fontSize, color: list.Theme.WindowTitleText, width: 82);
                        var label = list.Label(action, size: fontSize, maxWidth: list.AvailableWidth,
                            overflow: TextOverflowMode.Ellipsis);
                        if (label.Hovered) list.Tooltip(action, 300, fontSize);
                    }
                }
            });
            window.Separator();
            window.Label("Shift + WASD   Move camera", size: 15, color: window.Theme.TextSecondary);
        }, closable: false);
    }

    public void Draw(Ui ui, Playground pg, SceneRun run)
    {
        bool busy = pending != null;
        using (ui.Disabled(busy))
        {
            DrawProvider(ui, pg);
            ui.Spacing(8);
            ui.Label("Describe a scene or changes");
            pg.EditingInspectorText |= ui.TextArea("prompt", ref prompt, height: 100, size: 17,
                placeholder: "Three cubes stacked on top of each other.").Focused;
            string note = provider == Provider.Local ? "Sends the prompt to your local server." :
                "Sends the prompt to OpenAI. API charges may apply.";
            ui.Label(note + " Refine also sends the scene and simulation report.",
                size: 15, maxWidth: ui.AvailableWidth, wrap: TextWrapMode.WordWrap);
        }

        float half = (ui.AvailableWidth - ui.Theme.Gap) / 2;
        if (busy)
        {
            DrawProgress(ui);
        }
        else
        {
            string? hint = MissingInput();
            using (ui.Row())
            {
                if (Button(ui, "Generate", GenerateTip, width: half, hint: hint)) Generate(null);
                if (Button(ui, "Refine", RefineTip, width: half,
                        hint: HasScene ? hint : "Generate or paste a scene first.")) Generate(run);
            }
        }

        using (ui.Disabled(pending != null))
        {
            float rowWidth = ui.AvailableWidth - 2 * ui.Theme.Gap;
            using (ui.Row())
            {
                if (Button(ui, "Undo", "Restore the scene from before the last generation, refinement or paste.",
                        previousPlan != null, rowWidth * 0.3f))
                {
                    Plan = previousPlan!;
                    previousPlan = null;
                    status = HasScene ? "Restored previous scene." : EmptyStatus;
                    pg.RestartScene();
                }
                if (Button(ui, "Reset", "Replay the current scene and start a fresh simulation report.",
                        HasScene, rowWidth * 0.3f))
                    pg.RestartScene();
                if (Button(ui, "Copy report", "Copy the simulation measurements that Refine sends to the model.",
                        HasScene, rowWidth * 0.4f))
                {
                    ui.Platform.SetClipboardText(run.Report());
                    status = "Simulation report copied.";
                }
            }
            using (ui.Row())
            {
                if (Button(ui, "Copy scene", "Copy the initial scene and its controls to the clipboard as JSON.", HasScene, half))
                {
                    ui.Platform.SetClipboardText(Plan.ToJson(indented: true));
                    status = "Scene JSON copied to clipboard.";
                }
                if (Button(ui, "Paste scene", "Validate the scene JSON on the clipboard and run it without calling the model.",
                        width: half))
                    PasteScene(ui, pg);
            }
        }
        if (pending == null) ui.Label(status, maxWidth: ui.AvailableWidth, wrap: TextWrapMode.WordWrap);
    }

    private string? MissingInput()
    {
        if (provider == Provider.OpenAI && key.Length == 0) return "Paste your OpenAI API key first.";
        if (provider == Provider.Local && string.IsNullOrWhiteSpace(baseUrl)) return "Enter the local server URL.";
        if (string.IsNullOrWhiteSpace(Model)) return "Enter a model ID.";
        return string.IsNullOrWhiteSpace(prompt) ? "Enter a description in the text box." : null;
    }

    private void DrawProgress(Ui ui)
    {
        const float cancelWidth = 82;
        double elapsed = Stopwatch.GetElapsedTime(requestStarted).TotalSeconds;
        using (ui.Row())
        {
            using (ui.FixedWidth(ui.AvailableWidth - cancelWidth - ui.Theme.Gap))
            {
                ui.Spacing(6);
                using (ui.Row())
                {
                    ui.Spinner();
                    ui.Label($"{status}   ·   {elapsed:0.0} s", size: 18);
                }
            }
            if (Button(ui, "Cancel", "Stop waiting and keep the current scene.", width: cancelWidth)) Cancel();
        }
    }
}
