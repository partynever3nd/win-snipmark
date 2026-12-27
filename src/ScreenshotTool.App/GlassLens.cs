using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenshotTool.App;

/// <summary>Sample a tiny, softened copy of the frozen monitor. The rim bends
/// the samples towards the inside of each capsule. No live desktop dependency.</summary>
internal sealed class GlassLens
{
    private readonly byte[] pixels;
    private readonly int width, height;
    private readonly FrameworkElement root;
    private readonly bool bright;

    public GlassLens(BitmapSource background, FrameworkElement root, bool bright)
    {
        this.root = root;
        this.bright = bright;
        var factor = Math.Min(1, 128d / background.PixelWidth);
        var small = new TransformedBitmap(background, new ScaleTransform(factor, factor));
        width = small.PixelWidth;
        height = small.PixelHeight;
        pixels = new byte[width * height * 4];
        new FormatConvertedBitmap(small, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, width * 4, 0);
    }

    public void Attach(Border box)
    {
        var baseBrush = box.Background;
        void Refresh()
        {
            if (box.ActualWidth < 3 || box.ActualHeight < 3 || root.ActualWidth < 1 ||
                !root.IsAncestorOf(box)) return;
            var bounds = box.TransformToAncestor(root).TransformBounds(new Rect(box.RenderSize));
            if (bounds.Width < 1 || bounds.Height < 1) return;
            int w = (int)Math.Ceiling(bounds.Width), h = (int)Math.Ceiling(bounds.Height);
            var result = new byte[4 * w * h];
            double radius = h / 2d;
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    double dx = x - Math.Clamp((double)x, Math.Min(w / 2d, radius), Math.Max(w / 2d, w - radius)), dy = y - radius;
                    double edge = Math.Clamp((Math.Sqrt(dx * dx + dy * dy) / radius - .65) / .35, 0, 1);
                    double bend = edge * edge * .85;
                    double sx = Math.Clamp((bounds.X + x - dx * bend) * width / root.ActualWidth, 0, width - 1);
                    double sy = Math.Clamp((bounds.Y + y - dy * bend) * height / root.ActualHeight, 0, height - 1);
                    int x0 = (int)sx, y0 = (int)sy;
                    int i = (y0 * width + x0) * 4, j = i + (x0 + 1 < width ? 4 : 0);
                    int next = y0 + 1 < height ? width * 4 : 0;
                    double u = sx - x0, v = sy - y0;
                    int at = (y * w + x) * 4;
                    double highlight = edge * edge * (dy < 0 ? 64 : 29);
                    for (int c = 0; c < 3; c++)
                    {
                        var a = pixels[i + c] * (1 - u) + pixels[j + c] * u;
                        var b = pixels[i + c + next] * (1 - u) + pixels[j + c + next] * u;
                        result[at + c] = (byte)Math.Min(255, (a * (1 - v) + b * v) * (bright ? .55 : .80) + highlight);
                    }
                    result[at + 3] = 255;
                }
            var lens = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, result, w * 4);
            lens.Freeze();
            var layers = new DrawingGroup();
            using (var dc = layers.Open())
            {
                var rect = new Rect(0, 0, w, h);
                dc.DrawImage(lens, rect);
                dc.PushOpacity(.79);
                dc.DrawRectangle(baseBrush, null, rect);
                dc.Pop();
            }
            layers.Freeze();
            box.Background = new DrawingBrush(layers);
        }
        box.SizeChanged += (_, _) => Refresh();
        box.Loaded += (_, _) => Refresh();
    }
}
