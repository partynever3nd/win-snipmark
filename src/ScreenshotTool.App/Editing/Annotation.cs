using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenshotTool.App;

internal readonly record struct MarkStyle(Color Ink, double Size, double Alpha, double TextSize, bool Filled);

// A mark owns a local coordinate space. After a crop or a rotation we only
// change its pose, so text, arrowheads and hit tests all use the same geometry.
internal sealed record Annotation(string Kind, Point A, Point B, MarkStyle Style)
{
    internal Matrix Pose { get; init; } = Matrix.Identity;
    internal string Text { get; init; } = "";
    internal IReadOnlyList<Point> Trail { get; init; } = Array.Empty<Point>();
    internal static readonly FontFamily TextFont = new("Microsoft YaHei UI");

    internal Point Local(Point p)
    {
        var inverse = Pose;
        inverse.Invert();
        return inverse.Transform(p);
    }

    internal Annotation Transform(Matrix matrix) => this with { Pose = Pose * matrix };
    internal bool HasEndpoints => Kind is "arrow" or "line";
    internal bool HasArea => Kind is "rectangle" or "ellipse" or "triangle" or "mosaic";
    private bool FillShape => Kind is "arrow" or "mosaic" or "text" || (HasArea && Style.Filled);

    private FormattedText Layout(Brush brush) => new(Text, CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight, new Typeface(TextFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal),
        Style.TextSize, brush, 1);

    internal Rect Bounds()
    {
        if (Kind == "text")
        {
            var layout = Layout(Brushes.Black);
            return new Rect(A, new Size(layout.WidthIncludingTrailingWhitespace, layout.Height));
        }
        var bounds = new Rect(A, B);
        foreach (var p in Trail) bounds.Union(p);
        return bounds;
    }

    internal Rect OnCanvas => Rect.Transform(Bounds(), Pose);

    private Geometry Outline()
    {
        var box = new Rect(A, B);
        switch (Kind)
        {
            case "arrow": return ArrowOutline();
            case "ellipse": return new EllipseGeometry(box);
            case "rectangle": case "mosaic": return new RectangleGeometry(box);
            case "text": return new RectangleGeometry(Bounds());
            case "triangle":
                return Path(new[] { new Point(box.X + box.Width / 2, box.Top), box.BottomRight, box.BottomLeft }, true);
            case "pen":
            case "highlighter":
                return Trail.Count > 1 ? Path(Trail, false) : new EllipseGeometry(A, .01, .01);
            default: return new LineGeometry(A, B);
        }
    }

    private static Geometry Path(IReadOnlyList<Point> points, bool closed)
    {
        var path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(points[0], closed, closed);
            for (var i = 1; i < points.Count; i++)
                ctx.LineTo(points[i], true, true);
        }
        path.Freeze();
        return path;
    }

    private Geometry ArrowOutline()
    {
        var d = B - A;
        if (d.Length < .1) return Geometry.Empty;
        var length = Math.Min(d.Length * .8, Math.Max(12, Style.Size * 4));
        d.Normalize();
        var normal = new Vector(-d.Y, d.X);
        var neck = B - d * length;
        var wing = normal * (length * .45);
        // Keep the shaft narrower than the head even for a very short drag.
        var radius = Math.Min(Style.Size / 2, length / 8);
        var half = normal * radius;

        // A single filled contour leaves B as the only tip. A stroked line
        // ending at B would push the round end cap through the triangle.
        var path = new StreamGeometry();
        using (var ctx = path.Open())
        {
            ctx.BeginFigure(A + half, true, true);
            ctx.LineTo(neck + half, true, false);
            ctx.LineTo(neck + wing, true, false);
            ctx.LineTo(B, true, false);
            ctx.LineTo(neck - wing, true, false);
            ctx.LineTo(neck - half, true, false);
            ctx.LineTo(A - half, true, false);
            ctx.ArcTo(A + half, new Size(radius, radius), 0, false, SweepDirection.Counterclockwise, true, false);
        }
        path.Freeze();
        return path;
    }

    internal bool Hit(Point p, double allowance)
    {
        p = Local(p);
        var bounds = Bounds();
        var margin = Kind == "arrow" ? Math.Max(12, Style.Size * 4) * .45 : Style.Size;
        bounds.Inflate(margin + allowance, margin + allowance);
        if (!bounds.Contains(p)) return false;
        var g = Outline();
        var pen = new Pen(Brushes.Black, (Kind == "arrow" ? 0 : Style.Size) + allowance * 2)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        return (FillShape && g.FillContains(p)) || g.StrokeContains(pen, p);
    }

    internal void Draw(DrawingContext dc)
    {
        dc.PushTransform(new MatrixTransform(Pose));
        var brush = new SolidColorBrush(Style.Ink);
        var pen = new Pen(brush, Style.Size)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        // Apply opacity to the whole stroke to avoid darkening all pen segment joins.
        dc.PushOpacity(Kind == "highlighter" ? Math.Min(.60, Style.Alpha) : Style.Alpha);
        if (Kind == "text") dc.DrawText(Layout(brush), A);
        else if (Kind is "pen" or "highlighter" && Trail.Count <= 1)
            dc.DrawEllipse(brush, null, A, Style.Size / 2, Style.Size / 2);
        else dc.DrawGeometry(FillShape ? brush : null, Kind == "arrow" ? null : pen, Outline());
        dc.Pop();
        dc.Pop();
    }
}

// Never retain a second full-size raster per mark. One small pixelated version
// of the original is shared by all masks in this screenshot's entire history.
internal static class Mosaic
{
    internal static BitmapSource Pixelate(BitmapSource original)
    {
        const int block = 16;
        int width = original.PixelWidth, height = original.PixelHeight;
        int cols = Math.Max(1, width / block), rows = Math.Max(1, height / block);
        var pixels = new byte[cols * rows * 4];
        var input = new FormatConvertedBitmap(original, PixelFormats.Bgr32, null, 0);
        var stripe = new byte[width * 4 * ((height + rows - 1) / rows)];
        for (int row = 0; row < rows; row++)
        {
            int top = row * height / rows;
            int h = (row + 1) * height / rows - top;
            input.CopyPixels(new Int32Rect(0, top, width, h), stripe, width * 4, 0);
            for (int col = 0; col < cols; col++)
            {
                int x1 = col * width / cols, x2 = (col + 1) * width / cols;
                int b = 0, g = 0, r = 0;
                for (int y = 0; y < h; y++)
                    for (int x = x1; x < x2; x++)
                    {
                        int offset = (y * width + x) * 4;
                        b += stripe[offset];
                        g += stripe[offset + 1];
                        r += stripe[offset + 2];
                    }
                int count = h * (x2 - x1), target = (row * cols + col) * 4;
                pixels[target] = (byte)(b / count);
                pixels[target + 1] = (byte)(g / count);
                pixels[target + 2] = (byte)(r / count);
            }
        }
        var result = BitmapSource.Create(cols, rows, 96, 96, PixelFormats.Bgr32, null, pixels, cols * 4);
        result.Freeze();
        return result;
    }
}
