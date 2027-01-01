using Vellum;

namespace JitterDemo;

public interface IDemo
{
    public void Build(Playground pg);
    public void CleanUp() { }
    /// <summary>Apply controls and forces once per physics step, including single steps.</summary>
    public void BeforeStep() { }
    public void DrawUpdate() { }
    /// <summary>Icon for the scene controls section, if this demo has one.</summary>
    public string? ControlsIcon => null;
    public string ControlsTitle => "Scene controls";
    public void DrawGui(Ui ui) { }
    public string Name { get; }
    public string Description => string.Empty;
    public string Controls => string.Empty;
}
