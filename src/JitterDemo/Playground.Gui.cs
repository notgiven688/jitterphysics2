using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using JitterDemo.Renderer;
using JitterDemo.Renderer.OpenGL;
using Vellum;
using Vellum.Rendering;
using Icon = Vellum.MaterialSymbols;

namespace JitterDemo;

public partial class Playground
{
    private bool darkTheme;
    private bool themeToggleRequested;

    private Color Bar => darkTheme ? new(32, 36, 42) : new(250, 249, 245);
    private Color Panel => darkTheme ? new(40, 45, 52) : new(242, 242, 238);
    private Color Line => darkTheme ? new(76, 85, 96) : new(199, 205, 211);
    private Color Ink => darkTheme ? new(240, 242, 245) : new(22, 38, 63);
    private Color Muted => darkTheme ? new(179, 192, 207) : new(76, 94, 116);
    private Color Hover => darkTheme ? new(72, 53, 41) : new(255, 237, 220);
    private Color Selection => darkTheme ? new(97, 63, 34) : new(255, 222, 187);
    private static readonly Color AccentFill = new(255, 158, 42);
    private Color Accent => darkTheme ? AccentFill : new(221, 87, 0);
    private Color AccentInk => darkTheme ? new(255, 184, 96) : new(176, 64, 0);
    private Color Live => darkTheme ? new(90, 214, 191) : new(0, 115, 98);
    private Color PlotBackground => darkTheme ? new(26, 30, 36) : new(255, 253, 249);
    private Color Trace => Accent;

    private UiFont regular = null!;
    private UiFont bold = null!;
    private readonly HashSet<UiKey> uiPressedKeys = new();
    private readonly HashSet<UiMouseButton> uiDownMouseButtons = new();
    private readonly StringBuilder uiTextInput = new();

    internal const int ToolbarHeight = 48;
    private const int SidebarWidth = 316;
    private bool hideUi;
    private bool hoveringButton;
    private bool showInspector;
    internal bool EditingInspectorText { get; set; }
    private int InspectorWidth => !hideUi && showInspector ? Math.Min(SidebarWidth, Math.Max(0, Width - 1)) : 0;
    private int WorkspaceWidth => Math.Max(1, Width - InspectorWidth);
    // Let the inspector cover the scene on narrow windows instead of crushing the camera frustum.
    protected override int ViewWidth => WorkspaceWidth < 280 ? Math.Max(1, Width) : WorkspaceWidth;
    protected override int ViewHeight => Math.Max(1, hideUi ? Height : Height - ToolbarHeight);

    private bool paused;
    private bool singleStep;
    private int? requestedScene;
    private string? pressedButton;
    private string sceneQuery = "";
    private bool focusSearch;

    private void ConfigureGuiTheme()
    {
        static string Asset(string filename) => Path.Combine(AppContext.BaseDirectory, "assets", filename);

        logoIcon = GuiRenderer.CreateTexture(Image.LoadImage(Asset("logo.tga")));
        wordmark = GuiRenderer.CreateTexture(Image.LoadImage(Asset("wordmark.tga")));

        var icons = UiFont.Source(Icon.Font, offsetY: 2f);
        regular = UiFont.Merge(UiFont.Source(UiFonts.DefaultSans), icons);
        bold = UiFont.Merge(UiFont.Source(UiFonts.DefaultSansBold), icons);
        Gui.FontStack = regular;
        Gui.DefaultFontSize = 18;
        Gui.RootPadding = 0;
        Gui.Lcd = false;
        ApplyGuiTheme();
    }

    private void ApplyGuiTheme()
    {
        Gui.Theme = new Theme
        {
            Accent = Accent, FocusBorder = Accent, SurfaceBg = Color.Transparent, PanelBg = Panel, PanelBorder = Line,
            TextPrimary = Ink, TextSecondary = Muted, TextMuted = Muted, WindowTitleText = AccentInk,
            WindowTitleBg = Bar, WindowTitleBgHover = Hover,
            UseLcdText = false, Gap = 8, BorderRadius = 2, Separator = Line,
            ButtonBg = Bar, ButtonBgHover = Hover, ButtonBgPressed = Selection,
            ButtonBorder = Line, ButtonBorderHover = Accent, ButtonBorderPressed = Accent,
            PopupBg = Panel, PopupBorder = Line, PopupPadding = new EdgeInsets(14),
            TooltipBg = Bar, TooltipBorder = Line, TooltipText = Ink, TooltipPadding = new EdgeInsets(8, 12),
            TextFieldBg = Bar, TextFieldBgFocused = Bar, TextFieldBgHover = Hover,
            TextFieldBorder = Line, TextFieldBorderFocused = Accent, TextFieldPlaceholder = Muted,
            TextFieldSelectionBg = Accent.WithAlpha(55), TextFieldCaret = Ink,
            SelectableBg = Color.Transparent, SelectableBgHover = Hover, SelectableBgPressed = Selection,
            SelectableBgSelected = Selection, SelectableIndicator = Accent,
            SelectableBorder = Color.Transparent, SelectableBorderHover = Color.Transparent,
            SelectableBorderSelected = Accent, SelectableBorderPressed = Accent,
            ScrollAreaBg = Color.Transparent, ScrollAreaBorder = Color.Transparent, ScrollbarTrack = Color.Transparent,
            ScrollbarThumb = darkTheme ? new Color(102, 117, 134) : new Color(161, 175, 190),
            ScrollbarThumbHover = Muted, ScrollbarThumbActive = Accent,
            ScrollbarWidth = 6, ScrollWheelStep = 52,
            SliderBg = Bar, SliderBgHover = Hover, SliderBgActive = Bar,
            SliderFill = darkTheme ? new Color(230, 150, 70) : new Color(255, 196, 128), SliderFillActive = AccentFill,
            SliderBorder = Line, SliderFillText = darkTheme ? Bar : Ink, SliderHeight = 30, SliderBlockWidthFactor = 0.18f,
            ToggleBg = Line, ToggleBorder = Line, ToggleBgActive = Accent,
            ToggleBorderActive = Accent, ToggleIndicator = darkTheme ? Bar : Color.White, ToggleBgHover = Hover,
            ToggleBorderHover = Accent, ToggleBgPressed = Selection, ToggleBorderPressed = Accent,
            SwitchThumb = darkTheme ? Muted : new Color(128, 128, 125),
            SwitchThumbHover = darkTheme ? Ink : new Color(40, 40, 38),
            SwitchThumbActive = darkTheme ? Bar : Color.White,
            SwitchTrack = darkTheme ? Bar : new Color(229, 229, 226),
            SwitchBorder = darkTheme ? Line : new Color(184, 184, 179),
            PlotBg = PlotBackground, PlotFill = Trace.WithAlpha(70), PlotBorder = Line,
            CollapsingHeaderBg = Color.Transparent, CollapsingHeaderBgOpen = Color.Transparent,
            CollapsingHeaderBgHover = Hover, CollapsingHeaderBgPressed = Selection, TreeIndent = 0
        };
    }

    protected override void DrawCustomOverlay(int logicalWidth, int logicalHeight,
        int framebufferWidth, int framebufferHeight)
    {
        var mouse = new System.Numerics.Vector2((float)Mouse.Position.X, (float)Mouse.Position.Y);
        bool popupOpen = Gui.IsPopupOpen("scenes") || Gui.IsPopupOpen("help");
        var frame = new RenderFrameInfo(logicalWidth, logicalHeight, framebufferWidth, framebufferHeight);
        Gui.BeginFrame(frame, mouse, BuildUiInputState());

        if (Keyboard.KeyPressBegin(Keyboard.Key.Escape))
        {
            if (hideUi) hideUi = false;
            else if (popupOpen || WantsCaptureKeyboard)
            {
                Gui.CloseAllPopups();
                Gui.ClearFocus();
            }
            else Close();
        }
        else if (Keyboard.KeyPressBegin(Keyboard.Key.F1)) TogglePopup("help");
        else if (Keyboard.KeyPressBegin(Keyboard.Key.F2)) TogglePopup("scenes");
        else if (!popupOpen && !Gui.WantsCaptureKeyboard) HandleShortcuts();

        hoveringButton = false;
        EditingInspectorText = false;
        if (hideUi) worldLabels.Clear();
        else DrawWorkspace(logicalWidth);

        // A mouse click on an inspector widget should not take the camera's
        // keyboard controls away. Leave keyboard navigation and text entry alone.
        if (!popupOpen && !EditingInspectorText && Mouse.ButtonPressEnd(Mouse.Button.Left)) Gui.ClearFocus();
        Gui.EndFrame();

        // Change both the canvas colors and Vellum controls between frames.
        if (themeToggleRequested)
        {
            themeToggleRequested = false;
            darkTheme = !darkTheme;
            ApplyGuiTheme();
        }
        if (hoveringButton) Gui.Platform.SetCursor(UiCursor.PointingHand);

        if (!Mouse.IsButtonDown(Mouse.Button.Left)) pressedButton = null;
        WantsCaptureKeyboard = popupOpen || Gui.WantsCaptureKeyboard;
        WantsCaptureMouse = popupOpen || Gui.WantsCaptureMouse || pressedButton != null ||
                            mouse.X >= WorkspaceWidth || mouse.Y < Height - ViewHeight;
        if (!WantsCaptureMouse && (Mouse.ButtonPressBegin(Mouse.Button.Left) || grabbing)) Pick();
        if (!Mouse.IsButtonDown(Mouse.Button.Left)) ClearGrab();
    }

    private void DrawWorkspace(int logicalWidth)
    {
        Gui.ItemSpacing(0);
        Gui.Canvas(logicalWidth, ToolbarHeight, DrawToolbar);
        using (Gui.Row())
        {
            Gui.ItemSpacing(0);
            Gui.Canvas(WorkspaceWidth, ViewHeight, DrawViewport);
            if (InspectorWidth > 0)
            {
                using (Gui.FixedWidth(InspectorWidth)) DrawInspector(Gui);
            }
        }

        if (CurrentScene.Demo is Demo43 builder) builder.DrawControls(Gui, WorkspaceWidth, ViewHeight);

        float popupWidth = Math.Clamp(Width - 24, 1, 420);
        float popupHeight = Math.Max(1, Height - ToolbarHeight - 22);
        Gui.Popup("scenes", Math.Min(SceneButtonLeft, Width - popupWidth - 12), ToolbarHeight + 6,
            popupWidth, popupHeight, DrawScenePicker);
        Gui.Popup("help", Width - popupWidth - 12, ToolbarHeight + 6, popupWidth, popupHeight, DrawHelp);
    }

    private void HandleShortcuts()
    {
        if (Camera is BuggyCamera buggy && Keyboard.KeyPressBegin(Keyboard.Key.V))
        {
            ClearGrab();
            buggy.Following = !buggy.Following;
        }
        if (Keyboard.KeyPressBegin(Keyboard.Key.M)) Multithreading = !Multithreading;
        if (Keyboard.KeyPressBegin(Keyboard.Key.Space)) ShootPrimitive();
        if (Keyboard.KeyPressBegin(Keyboard.Key.K)) paused = !paused;
        if (Keyboard.KeyPressBegin(Keyboard.Key.Period)) StepOnce();
        if (Keyboard.KeyPressBegin(Keyboard.Key.R)) requestedScene = selectedDemoIndex;
        if (Keyboard.KeyPressBegin(Keyboard.Key.F)) ResetCamera();
        if (Keyboard.KeyPressBegin(Keyboard.Key.L)) Shadow.AmbientOcclusion = !Shadow.AmbientOcclusion;
        if (Keyboard.KeyPressBegin(Keyboard.Key.T)) themeToggleRequested = true;
        if (Keyboard.KeyPressBegin(Keyboard.Key.I)) showInspector = !showInspector;
        if (Keyboard.KeyPressBegin(Keyboard.Key.LeftBracket)) requestedScene = selectedDemoIndex - 1;
        if (Keyboard.KeyPressBegin(Keyboard.Key.RightBracket)) requestedScene = selectedDemoIndex + 1;
        if (Keyboard.KeyPressBegin(Keyboard.Key.H)) hideUi = !hideUi;
    }

    private void StepOnce()
    {
        paused = true;
        singleStep = true;
    }

    private void TogglePopup(string id)
    {
        bool wasOpen = Gui.IsPopupOpen(id);
        Gui.CloseAllPopups();
        Gui.ClearFocus();
        if (wasOpen) return;

        hideUi = false;
        if (id == "scenes")
        {
            sceneQuery = "";
            focusSearch = true;
        }
        Gui.OpenPopup(id);
    }

    private void DrawScenePicker(Ui ui)
    {
        ui.ItemSpacing(10);
        ui.FontStack = bold;
        ui.Label("Scenes", size: 21);
        ui.FontStack = regular;
        if (focusSearch)
        {
            ui.RequestFocus(UiWidgetKind.TextField, "search");
            focusSearch = false;
        }
        var search = ui.TextField("search", ref sceneQuery, placeholder: "Search by name, number or category");
        ui.ScrollArea("scene-list", ui.AvailableWidth, Math.Clamp(Height - 210, 46, 490), list =>
        {
            list.ItemSpacing(2);
            int matches = 0;
            for (int i = 0; i < scenes.Length; i++)
            {
                Scene scene = scenes[i];
                if (!scene.Demo.Name.Contains(sceneQuery, StringComparison.OrdinalIgnoreCase) &&
                    !scene.Category.Contains(sceneQuery, StringComparison.OrdinalIgnoreCase) &&
                    !$"{i + 1:00}".Contains(sceneQuery, StringComparison.OrdinalIgnoreCase)) continue;

                matches++;
                var row = list.Selectable($"{i + 1:00}    {scene.Demo.Name}", selectedDemoIndex == i,
                    width: list.AvailableWidth, padding: new EdgeInsets(7, 10), id: i);
                if (row.Hovered)
                {
                    string details = $"{scene.Category}   ·   {scene.Demo.GetType().Name}\n{scene.Demo.Description}";
                    if (scene.Demo.Controls.Length > 0) details += "\n\n" + scene.Demo.Controls;
                    list.Tooltip(details, 330, 18);
                }
                if (row.Activated || (matches == 1 && search.Submitted))
                {
                    requestedScene = i;
                    ui.CloseCurrentPopup();
                    ui.ClearFocus();
                    break;
                }
            }
            if (matches == 0) list.Label("No matching scenes", color: Muted);
        });
    }

    private void DrawHelp(Ui ui)
    {
        ui.ItemSpacing(8);
        ui.FontStack = bold;
        ui.Label(CurrentScene.Demo.Name, size: 23, color: AccentInk);
        ui.FontStack = regular;
        ui.Label(CurrentScene.Demo.Description, maxWidth: ui.AvailableWidth, wrap: TextWrapMode.WordWrap);
        if (!string.IsNullOrEmpty(CurrentScene.Demo.Controls))
            ui.Label(CurrentScene.Demo.Controls, color: AccentInk, maxWidth: ui.AvailableWidth, wrap: TextWrapMode.WordWrap);
        ui.Separator();
        if (Camera is BuggyCamera { Following: true }) TableRow(ui, "Orbit buggy", "Right drag");
        else
        {
            TableRow(ui, "Move camera", "W A S D");
            TableRow(ui, "Move twice as fast", "Shift");
            TableRow(ui, "Look around", "Right drag");
        }
        TableRow(ui, "Grab a body", "Left drag");
        TableRow(ui, "Adjust grab distance", "Scroll");
        TableRow(ui, "Launch a cube", "Space");
        TableRow(ui, "Reset camera", "F");
        TableRow(ui, "Toggle ambient occlusion", "L");
        TableRow(ui, "Pause or resume", "K");
        TableRow(ui, "Advance one step", ".");
        TableRow(ui, "Restart scene", "R");
        TableRow(ui, "Previous or next scene", "[   ]");
        TableRow(ui, "Browse scenes", "F2");
        TableRow(ui, "Toggle multithreading", "M");
        TableRow(ui, "Toggle inspector", "I");
        TableRow(ui, "Toggle dark mode", "T");
        TableRow(ui, "Hide or show interface", "H");
        TableRow(ui, "Show controls", "F1");
        TableRow(ui, "Dismiss or quit", "Esc");
    }

    private UiInputState BuildUiInputState()
    {
        uiPressedKeys.Clear();
        AddPressedKey(Keyboard.Key.Left, UiKey.Left);
        AddPressedKey(Keyboard.Key.Right, UiKey.Right);
        AddPressedKey(Keyboard.Key.Up, UiKey.Up);
        AddPressedKey(Keyboard.Key.Down, UiKey.Down);
        AddPressedKey(Keyboard.Key.Home, UiKey.Home);
        AddPressedKey(Keyboard.Key.End, UiKey.End);
        AddPressedKey(Keyboard.Key.Tab, UiKey.Tab);
        AddPressedKey(Keyboard.Key.Enter, UiKey.Enter);
        AddPressedKey(Keyboard.Key.KpEnter, UiKey.Enter);
        AddPressedKey(Keyboard.Key.Escape, UiKey.Escape);
        AddPressedKey(Keyboard.Key.Space, UiKey.Space);
        AddPressedKey(Keyboard.Key.Backspace, UiKey.Backspace);
        AddPressedKey(Keyboard.Key.Delete, UiKey.Delete);
        AddPressedKey(Keyboard.Key.A, UiKey.A);
        AddPressedKey(Keyboard.Key.C, UiKey.C);
        AddPressedKey(Keyboard.Key.V, UiKey.V);
        AddPressedKey(Keyboard.Key.X, UiKey.X);

        uiDownMouseButtons.Clear();
        if (Mouse.IsButtonDown(Mouse.Button.Left)) uiDownMouseButtons.Add(UiMouseButton.Left);
        if (Mouse.IsButtonDown(Mouse.Button.Right)) uiDownMouseButtons.Add(UiMouseButton.Right);
        if (Mouse.IsButtonDown(Mouse.Button.Middle)) uiDownMouseButtons.Add(UiMouseButton.Middle);

        uiTextInput.Clear();
        foreach (uint codepoint in Keyboard.CharInput)
        {
            if (codepoint is > 0 and <= 0x10ffff)
                uiTextInput.Append(char.ConvertFromUtf32((int)codepoint));
        }

        bool shift = Keyboard.IsKeyDown(Keyboard.Key.LeftShift) || Keyboard.IsKeyDown(Keyboard.Key.RightShift);
        bool ctrl = Keyboard.IsKeyDown(Keyboard.Key.LeftControl) || Keyboard.IsKeyDown(Keyboard.Key.RightControl);
        bool alt = Keyboard.IsKeyDown(Keyboard.Key.LeftAlt) || Keyboard.IsKeyDown(Keyboard.Key.RightAlt);
        bool meta = Keyboard.IsKeyDown(Keyboard.Key.LeftSuper) || Keyboard.IsKeyDown(Keyboard.Key.RightSuper);

        return new UiInputState(
            textInput: uiTextInput.Length > 0 ? uiTextInput.ToString() : null,
            pressedKeys: uiPressedKeys.Count > 0 ? uiPressedKeys : null,
            wheelDelta: new System.Numerics.Vector2((float)Mouse.ScrollWheel.X, (float)Mouse.ScrollWheel.Y),
            shift: shift,
            ctrl: ctrl,
            alt: alt,
            meta: meta,
            downMouseButtons: uiDownMouseButtons.Count > 0 ? uiDownMouseButtons : null,
            timeSeconds: Time);
    }

    private void AddPressedKey(Keyboard.Key key, UiKey uiKey)
    {
        if (Keyboard.KeyPressBegin(key))
            uiPressedKeys.Add(uiKey);
    }
}
