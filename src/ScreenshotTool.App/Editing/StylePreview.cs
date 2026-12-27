using System;
using System.Windows;
using System.Windows.Media;

namespace ScreenshotTool.App;

/// <summary>Render an example through the same drawing path as an exported mark.</summary>
internal sealed class StylePreview : FrameworkElement
{
    private readonly EditSurface surface;
    private readonly string kind;

    internal StylePreview(EditSurface surface, string kind)
    {
        this.surface = surface;
        this.kind = kind;
        Height = 48;
        Margin = new Thickness(3, 0, 3, 5);
        IsHitTestVisible = false;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var ink = surface.Ink;
        var background = ink.R + ink.G * 2 + ink.B < 260 ? "#DBE5F2" : "#111827";
        dc.DrawRoundedRectangle(Glass.ColorBrush(background), null, new Rect(RenderSize), 13, 13);
        var style = new MarkStyle(ink, surface.ThicknessValue, surface.OpacityValue,
            surface.FontSizeValue, surface.Filled);
        var sample = new Annotation(kind, new Point(0, 0), new Point(208, 0), style);
        if (kind is "rectangle" or "ellipse" or "triangle")
            sample = sample with { B = new Point(80, 25) };
        else if (kind == "text")
            sample = sample with { Text = "Aa  文字" };
        else if (kind is "pen" or "highlighter")
        {
            var points = new Point[81];
            for (int i = 0; i < points.Length; i++)
                points[i] = new Point(208 * i / 80d, 7 * Math.Sin(i * Math.PI / 40));
            sample = sample with { Trail = points };
        }
        // Scale large samples down uniformly, preserving the arrow taper and the
        // proportions of a thick brush. The controls still display image pixels.
        var visual = new DrawingGroup();
        using (var draw = visual.Open()) sample.Draw(draw);
        var box = visual.Bounds;
        if (box.IsEmpty || box.Width <= 0 || box.Height <= 0) return;
        double factor = Math.Min(1, Math.Min((ActualWidth - 20) / box.Width, (ActualHeight - 10) / box.Height));
        if (factor <= 0) return;
        dc.PushTransform(new MatrixTransform(factor, 0, 0, factor,
            (ActualWidth - factor * box.Width) / 2 - factor * box.X,
            (ActualHeight - factor * box.Height) / 2 - factor * box.Y));
        dc.DrawDrawing(visual);
        dc.Pop();
    }
}
