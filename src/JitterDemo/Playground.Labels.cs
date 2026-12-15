using System;
using System.Collections.Generic;
using Jitter2.LinearMath;
using JitterDemo.Renderer.OpenGL;
using Vellum;

namespace JitterDemo;

public partial class Playground
{
    private readonly record struct WorldLabel(JVector Position, string Title, string Description);
    private readonly List<WorldLabel> worldLabels = [];

    /// <summary>Queues a world-anchored, noninteractive label for this frame's Vellum overlay.</summary>
    public void DrawWorldLabel(JVector position, string title, string description) =>
        worldLabels.Add(new WorldLabel(position, title, description));

    private void DrawWorldLabels(UiCanvas canvas)
    {
        if (worldLabels.Count == 0) return;
        Matrix4 viewProjection = Camera.ProjectionMatrix * Camera.ViewMatrix;
        const float margin = 12;
        float logicalWidth = canvas.Width, logicalHeight = canvas.Height;
        float cardWidth = MathF.Min(Math.Clamp(logicalWidth * 0.18f, 140, 230), logicalWidth - 2 * margin);
        float titleFontSize = logicalWidth < 1000 ? 14 : 16;
        if (cardWidth <= 24 || logicalHeight <= 2 * margin)
        {
            worldLabels.Clear();
            return;
        }

        foreach (WorldLabel label in worldLabels)
        {
            Vector4 clip = viewProjection * new Vector4(Conversion.FromJitter(label.Position), 1);
            // The camera uses a zero-to-one depth projection. Cull instead of clamping
            // offscreen anchors, which would stack unrelated labels along the window edge.
            if (!(clip.W > 0) || !float.IsFinite(clip.W) || clip.Z < 0 || clip.Z > clip.W ||
                MathF.Abs(clip.X) > clip.W || MathF.Abs(clip.Y) > clip.W) continue;

            float screenX = (clip.X / clip.W * 0.5f + 0.5f) * logicalWidth;
            float screenY = (0.5f - clip.Y / clip.W * 0.5f) * logicalHeight;
            float textWidth = cardWidth - 20;
            var titleSize = canvas.MeasureText(label.Title, size: titleFontSize, maxWidth: textWidth,
                wrap: TextWrapMode.WordWrap);
            var descriptionSize = canvas.MeasureText(label.Description, size: 13, maxWidth: textWidth,
                wrap: TextWrapMode.WordWrap);
            float cardHeight = titleSize.Y + descriptionSize.Y + 25;
            float left = screenX - cardWidth / 2;
            if (left < margin || left + cardWidth > logicalWidth - margin) continue;
            float x = left;
            float y = screenY - cardHeight - 10;
            // Keep the attachment visible: a label above the viewport is simply hidden.
            if (y < 0 || y + cardHeight > canvas.Height) continue;
            if (y < 110 && left < 360) continue;

            canvas.DrawRect(x, y, cardWidth, cardHeight, Gui.Theme.PanelBg,
                Gui.Theme.PanelBorder, strokeWidth: 1, radius: 6);
            canvas.DrawText(label.Title, x + 10, y + 9, size: titleFontSize, color: AccentInk,
                maxWidth: textWidth, wrap: TextWrapMode.WordWrap);
            canvas.DrawText(label.Description, x + 10, y + titleSize.Y + 15, size: 13,
                color: Ink, maxWidth: textWidth, wrap: TextWrapMode.WordWrap);
        }
        worldLabels.Clear();
    }
}
