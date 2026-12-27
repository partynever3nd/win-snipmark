using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace ScreenshotTool.App;

// All crop boundaries are pixel edges; right and bottom are exclusive.
internal sealed class CropSelection(int width, int height)
{
    private Int32Rect _startRect;
    private Point _start;
    private int _leftRight, _topBottom;
    private bool _create;
    private double _ratio;
    public Int32Rect Region { get; private set; } = new(0, 0, width, height);
    private Rect Box => new(Region.X, Region.Y, Region.Width, Region.Height);

    public void SetRatio(double value)
    {
        _ratio = value;
        if (_ratio <= 0) return;
        int w = Math.Clamp((int)Math.Round(Math.Min(width, height * _ratio)), 1, width);
        int h = Math.Clamp((int)Math.Round(Math.Min(height, width / _ratio)), 1, height);
        Region = new Int32Rect((width - w) / 2, (height - h) / 2, w, h);
    }

    private (int x, int y) Hit(Point p, double tolerance)
    {
        var r = Box;
        if (!r.Contains(p) && !Rect.Inflate(r, tolerance, tolerance).Contains(p)) return (0, 0);
        static int Side(double x, double lo, double hi, double threshold)
        {
            var a = Math.Abs(x - lo);
            var b = Math.Abs(x - hi);
            return Math.Min(a, b) > threshold ? 0 : a < b ? -1 : 1;
        }
        return (Side(p.X, r.Left, r.Right, tolerance), Side(p.Y, r.Top, r.Bottom, tolerance));
    }

    private bool CanMove(Point p) => Box.Contains(p) && (Region.Width < width || Region.Height < height);

    public Cursor CursorAt(Point p, double unit) => Hit(p, 9 * unit) switch
    {
        (0, 0) => CanMove(p) ? Cursors.SizeAll : Cursors.Cross,
        (0, _) => Cursors.SizeNS,
        (_, 0) => Cursors.SizeWE,
        var (x, y) => x == y ? Cursors.SizeNWSE : Cursors.SizeNESW
    };

    public void Start(Point p, double unit)
    {
        _startRect = Region;
        _start = p;
        (_leftRight, _topBottom) = Hit(p, 9 * unit);
        _create = _leftRight == 0 && _topBottom == 0 && !CanMove(p);
    }

    public void CancelDrag() => Region = _startRect;

    public void Drag(Point p)
    {
        var r = _startRect;
        var d = p - _start;
        int sx = _leftRight, sy = _topBottom;
        if (_create)
        {
            if (d.LengthSquared < 1) { Region = _startRect; return; }
            sx = d.X < 0 ? -1 : 1;
            sy = d.Y < 0 ? -1 : 1;
            r = new Int32Rect((int)Math.Round(_start.X), (int)Math.Round(_start.Y), 0, 0);
        }
        else if (sx == 0 && sy == 0)
        {
            Region = new Int32Rect(Math.Clamp(r.X + (int)Math.Round(d.X), 0, width - r.Width),
                Math.Clamp(r.Y + (int)Math.Round(d.Y), 0, height - r.Height), r.Width, r.Height);
            return;
        }

        // Opposite corner stays put. Side handles keep the orthogonal midpoint fixed.
        double x = r.X + (1 - sx) * r.Width / 2.0;
        double y = r.Y + (1 - sy) * r.Height / 2.0;
        double maxW = sx == 0 ? 2 * Math.Min(x, width - x) : sx < 0 ? x : width - x;
        double maxH = sy == 0 ? 2 * Math.Min(y, height - y) : sy < 0 ? y : height - y;
        double w = Math.Min(maxW, Math.Max(1, r.Width + sx * d.X));
        double h = Math.Min(maxH, Math.Max(1, r.Height + sy * d.Y));
        if (_ratio > 0)
        {
            double targetW = sx == 0 ? h * _ratio : sy == 0 ? w : Math.Min(w, h * _ratio);
            w = Math.Min(targetW, Math.Min(maxW, maxH * _ratio));
            h = w / _ratio;
        }
        var iw = Math.Clamp((int)Math.Round(w), 1, width);
        var ih = Math.Clamp((int)Math.Round(h), 1, height);
        int ix = Math.Clamp((int)Math.Round(x - (1 - sx) * iw / 2.0), 0, width - iw);
        int iy = Math.Clamp((int)Math.Round(y - (1 - sy) * ih / 2.0), 0, height - ih);
        Region = new Int32Rect(ix, iy, iw, ih);
    }

    public void Draw(DrawingContext dc, double unit)
    {
        var box = Box;
        var shade = new GeometryGroup { FillRule = FillRule.EvenOdd };
        shade.Children.Add(new RectangleGeometry(new Rect(0, 0, width, height)));
        shade.Children.Add(new RectangleGeometry(box));
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(155, 0, 0, 0)), null, shade);
        var hairline = new Pen(new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)), unit);
        for (int i = 1; i < 3; i++)
        {
            var x = box.X + box.Width * i / 3;
            var y = box.Y + box.Height * i / 3;
            dc.DrawLine(hairline, new Point(x, box.Y), new Point(x, box.Bottom));
            dc.DrawLine(hairline, new Point(box.X, y), new Point(box.Right, y));
        }
        var handle = new Pen(Brushes.White, 4 * unit) { StartLineCap = PenLineCap.Square, EndLineCap = PenLineCap.Square };
        var shadow = new Pen(new SolidColorBrush(Color.FromArgb(105, 0, 0, 0)), 6 * unit);
        dc.DrawRectangle(null, new Pen(shadow.Brush, unit * 3), box);
        dc.DrawRectangle(null, new Pen(Brushes.White, unit), box);
        foreach (int sign in new[] { -1, 1 })
        {
            var x = sign < 0 ? box.Left : box.Right;
            var y = sign < 0 ? box.Top : box.Bottom;
            double halfW = Math.Min(10 * unit, box.Width / 8);
            double halfH = Math.Min(10 * unit, box.Height / 8);
            foreach (var pen in new[] { shadow, handle })
            {
                dc.DrawLine(pen, new Point(box.X + box.Width / 2 - halfW, y), new Point(box.X + box.Width / 2 + halfW, y));
                dc.DrawLine(pen, new Point(x, box.Y + box.Height / 2 - halfH), new Point(x, box.Y + box.Height / 2 + halfH));
                foreach (int corner in new[] { -1, 1 })
                {
                    var start = new Point(x, corner < 0 ? box.Top : box.Bottom);
                    dc.DrawLine(pen, start, start - new Vector(sign * halfW * 2, 0));
                    dc.DrawLine(pen, start, start - new Vector(0, corner * halfH * 2));
                }
            }
        }
    }
}
