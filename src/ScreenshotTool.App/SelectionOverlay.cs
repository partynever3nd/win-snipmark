using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;

namespace ScreenshotTool.App;

/// <summary>Transient selection chrome. Never referenced by the exported bitmap.</summary>
internal sealed class SelectionOverlay : FrameworkElement
{
    private static readonly Typeface LabelFont = new(new FontFamily("Segoe UI, Microsoft YaHei UI"),
        FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
    private readonly SolidColorBrush shade = new(Color.FromArgb(102, 0, 0, 0));
    private readonly Brush glass = new LinearGradientBrush(
        Color.FromArgb(225, 43, 49, 62), Color.FromArgb(232, 15, 19, 28), 90);
    private readonly Brush shine = new LinearGradientBrush(
        Color.FromArgb(144, 255, 255, 255), Color.FromArgb(48, 255, 255, 255), 90);
    private readonly Brush shadow = new SolidColorBrush(Color.FromArgb(55, 0, 0, 0));
    private readonly Int32Rect desktop;
    private readonly bool magnifier;
    private readonly ImageBrush lens;
    private Rect monitor, area;
    private double scale = 1;
    private int x, y;
    private bool dragging;
    private FormattedText? hint;

    public SelectionOverlay(BitmapSource frame, Int32Rect desktop, bool magnifier, bool animations)
    {
        this.desktop = desktop;
        this.magnifier = magnifier;
        monitor = new Rect(0, 0, desktop.Width, desktop.Height);
        lens = new ImageBrush(frame) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        IsHitTestVisible = false;
        if (animations)
            Loaded += (_, _) => shade.BeginAnimation(Brush.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(80)));
    }

    public void SetMonitor(Rect screen, double scale)
    {
        monitor = screen;
        this.scale = scale;
        hint = null;
    }

    public void Move(int screenX, int screenY, SelectionGesture gesture)
    {
        x = Math.Clamp(screenX - desktop.X, 0, desktop.Width - 1);
        y = Math.Clamp(screenY - desktop.Y, 0, desktop.Height - 1);
        dragging = gesture.Dragging;
        var r = gesture.Area;
        area = dragging ? new Rect(r.X - desktop.X, r.Y - desktop.Y, r.Width, r.Height) : Rect.Empty;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        // The HWND has a single WPF scale. Using physical pixels here avoids discontinuities
        // as the pointer crosses displays and keeps the selection border exactly one pixel.
        dc.PushTransform(new ScaleTransform(ActualWidth / desktop.Width, ActualHeight / desktop.Height));
        DrawShade(dc);
        if (!dragging)
        {
            hint ??= Label("拖动选择区域    ·    Esc 退出", 14);
            double w = hint.Width + 40 * scale, h = 42 * scale;
            var bounds = new Rect(monitor.X + (monitor.Width - w) / 2, monitor.Bottom - 94 * scale, w, h);
            DrawGlass(dc, bounds, h / 2);
            Center(dc, hint, bounds);
        }
        if (magnifier || dragging) DrawPointerInfo(dc);
        DrawCrosshair(dc);
        dc.Pop();
    }

    private void DrawShade(DrawingContext dc)
    {
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0)
        {
            dc.DrawRectangle(shade, null, new Rect(0, 0, desktop.Width, desktop.Height));
            return;
        }
        dc.DrawRectangle(shade, null, new Rect(0, 0, desktop.Width, area.Top));
        dc.DrawRectangle(shade, null, new Rect(0, area.Bottom, desktop.Width, desktop.Height - area.Bottom));
        dc.DrawRectangle(shade, null, new Rect(0, area.Top, area.Left, area.Height));
        dc.DrawRectangle(shade, null, new Rect(area.Right, area.Top, desktop.Width - area.Right, area.Height));
        dc.DrawRectangle(null, new Pen(Brushes.White, 1),
            new Rect(area.X - .5, area.Y - .5, area.Width + 1, area.Height + 1));
    }

    private void DrawPointerInfo(DrawingContext dc)
    {
        var label = dragging ? Label($"{area.Width:0} × {area.Height:0}", 13) : null;
        double step = Math.Max(4, Math.Round(6 * scale));
        const int count = 17;
        double side = magnifier ? count * step : 0;
        double padding = Math.Round(5 * scale);
        double w = Math.Max(side + padding * 2, label == null ? 0 : label.Width + 28 * scale);
        double h = side + (magnifier ? 2 * padding : 0) + (dragging ? 30 * scale : 0);
        double gap = Math.Round(20 * scale);
        Rect best = default;
        double minOverlap = double.PositiveInfinity;
        // Prefer the corner nearest the pointer that hides the fewest selected pixels.
        for (int i = 0; i < 4; i++)
        {
            double left = (i & 1) == 0 ? x + gap : x - gap - w;
            double top = (i & 2) == 0 ? y + gap : y - gap - h;
            var box = new Rect(Math.Round(left), Math.Round(top), w, h);
            if (!monitor.Contains(box)) continue;
            var overlap = Rect.Intersect(area, box);
            double value = overlap.IsEmpty ? 0 : overlap.Width * overlap.Height;
            if (value < minOverlap) (best, minOverlap) = (box, value);
            if (value == 0) break;
        }
        if (double.IsPositiveInfinity(minOverlap)) return;
        DrawGlass(dc, best, magnifier ? 15 * scale : h / 2);
        if (magnifier)
        {
            var box = new Rect(Math.Round(best.X + (w - side) / 2), best.Y + padding, side, side);
            lens.Viewbox = new Rect(x - count / 2, y - count / 2, count, count);
            dc.DrawRoundedRectangle(lens, null, box, 10 * scale, 10 * scale);
            double cx = box.X + count / 2 * step;
            double cy = box.Y + count / 2 * step;
            var axis = new Pen(new SolidColorBrush(Color.FromArgb(155, 10, 132, 255)), 1);
            dc.DrawLine(axis, new Point(cx + step / 2, box.Top), new Point(cx + step / 2, box.Bottom));
            dc.DrawLine(axis, new Point(box.Left, cy + step / 2), new Point(box.Right, cy + step / 2));
            var center = new Rect(cx, cy, step, step);
            dc.DrawRectangle(null, new Pen(Brushes.Black, 3), center);
            dc.DrawRectangle(null, new Pen(Brushes.White, 1), center);
        }
        if (label != null)
            Center(dc, label, new Rect(best.X, best.Bottom - 30 * scale, w, 30 * scale));
    }

    private void DrawCrosshair(DrawingContext dc)
    {
        double radius = Math.Round(12 * scale);
        for (int width = 3; width >= 1; width -= 2)
        {
            var brush = width == 3 ? Brushes.Black : Brushes.White;
            int inset = width / 2;
            dc.DrawRectangle(brush, null, new Rect(x - radius - inset, y - inset, 2 * radius + width, width));
            dc.DrawRectangle(brush, null, new Rect(x - inset, y - radius - inset, width, 2 * radius + width));
        }
    }

    private void DrawGlass(DrawingContext dc, Rect rect, double radius)
    {
        dc.DrawRoundedRectangle(shadow, null, new Rect(rect.X, rect.Y + 3 * scale, rect.Width, rect.Height),
                                radius, radius);
        dc.DrawRoundedRectangle(glass, new Pen(shine, scale), rect, radius, radius);
    }

    private FormattedText Label(string value, double size) =>
        new(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, LabelFont,
            size * scale, Brushes.White, 1);

    private static void Center(DrawingContext dc, FormattedText text, Rect bounds) =>
        dc.DrawText(text, new Point(bounds.X + (bounds.Width - text.Width) / 2,
                                    bounds.Y + (bounds.Height - text.Height) / 2));
}
