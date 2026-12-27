using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.App;
using Xunit;

namespace ScreenshotTool.Tests;

public class ArrowTests
{
    private static void OnSta(Action run)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { run(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private const int Size = 256;
    private static byte[] Pixels(BitmapSource image)
    {
        var pixels = new byte[Size * Size * 4];
        image.CopyPixels(pixels, Size * 4, 0);
        return pixels;
    }

    [Theory]
    [InlineData(0, -96, 11)]
    [InlineData(0, 96, 7)]
    [InlineData(-96, 0, 16)]
    [InlineData(96, 0, 4)]
    [InlineData(72, -72, 13)]
    [InlineData(72, 72, 9)]
    [InlineData(-72, 72, 9)]
    [InlineData(-72, -72, 9)]
    [InlineData(16, 0, 80)]
    [InlineData(0, -12, 40)]
    public void ArrowTapersToPointerInPreviewAndExport(int dx, int dy, double width) => OnSta(() =>
    {
        var original = BitmapSource.Create(Size, Size, 96, 96, PixelFormats.Bgr32, null,
            new byte[Size * Size * 4], Size * 4);
        var surface = new EditSurface(original) { Tool = "arrow", ThicknessValue = width, Ink = Colors.Red };
        var start = new Point(128, 128);
        var tip = new Point(start.X + dx, start.Y + dy);
        var axis = tip - start;
        axis.Normalize();
        surface.StartGesture(start);
        surface.ContinueGesture(tip);
        var size = new Size(Size, Size);
        surface.Measure(size);
        surface.Arrange(new Rect(size));
        var preview = new RenderTargetBitmap(Size, Size, 96, 96, PixelFormats.Pbgra32);
        preview.Render(surface);
        surface.EndGesture(tip);
        var pixels = Pixels(surface.Export());
        Assert.Equal(Pixels(preview), pixels);
        int nearTip = 0;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                if (pixels[(y * Size + x) * 4 + 2] < 24) continue;
                var offset = tip - new Point(x + .5, y + .5);
                double depth = offset * axis;
                // Allow subpixel antialiasing but no rounded cap beyond the pointer.
                Assert.True(depth >= -.75, $"Arrow overran its endpoint at {x},{y}");
                if (depth < 4)
                {
                    nearTip++;
                    Assert.True(Math.Abs(Vector.CrossProduct(offset, axis)) <= .45 * depth + .85);
                }
            }
        Assert.True(nearTip > 0);
    });

    [Fact]
    public void HitTestingUsesVisibleHeadAndRoundedTail()
    {
        var arrow = new Annotation("arrow", new Point(20, 50), new Point(120, 50),
            new MarkStyle(Colors.Red, 10, 1, 16, false));
        Assert.True(arrow.Hit(new Point(16, 50), 0));
        Assert.True(arrow.Hit(new Point(50, 54), 0));
        Assert.True(arrow.Hit(new Point(82, 66), 0));
        Assert.False(arrow.Hit(new Point(118, 54), 0));
        Assert.False(arrow.Hit(new Point(123, 50), 0));
        Assert.True(arrow.Hit(new Point(123, 50), 5));
        Assert.False(arrow.Hit(new Point(128, 50), 5));
        var rotation = new Matrix(0, 1, -1, 0, 100, 0);
        Assert.True(arrow.Transform(rotation).Hit(rotation.Transform(new Point(82, 66)), 0));
    }
}
