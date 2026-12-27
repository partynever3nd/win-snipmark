using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;
using Xunit;

namespace ScreenshotTool.Tests;

public sealed class SelectionTests
{
    private static SelectionGesture Desktop() => new(new SelectionArea(-1920, -240, 4480, 1680));

    [Theory]
    [InlineData(-400, -170, 400, 430)]
    [InlineData(-400, 430, 400, -170)]
    [InlineData(400, -170, -400, 430)]
    [InlineData(400, 430, -400, -170)]
    public void DragInEveryDirectionAcrossOrigin(int x1, int y1, int x2, int y2)
    {
        var drag = Desktop();
        drag.Start(x1, y1);
        drag.Update(x2, y2, square: false, pan: false);
        Assert.Equal(new SelectionArea(-400, -170, 800, 600), drag.Finish());
        Assert.False(drag.Dragging);
    }

    [Fact]
    public void ShiftUsesLargestAxisAndFitsBounds()
    {
        var drag = Desktop();
        drag.Start(-1880, 100);
        drag.Update(-1900, 300, square: true, pan: false);
        Assert.Equal(new SelectionArea(-1920, 100, 40, 40), drag.Area);
        drag.Update(-1900, 300, square: false, pan: false);
        Assert.Equal(new SelectionArea(-1900, 100, 20, 200), drag.Finish());
    }

    [Fact]
    public void SpacePreservesSizeAndDoesNotJumpAfterClamping()
    {
        var drag = Desktop();
        drag.Start(100, 100);
        drag.Update(200, 160, false, false);
        drag.Update(-1920, -240, false, true);
        Assert.Equal(new SelectionArea(-1920, -240, 100, 60), drag.Area);
        drag.Update(-1920, -240, false, false);
        Assert.Equal(new SelectionArea(-1920, -240, 100, 60), drag.Area);
        drag.Update(-1900, -220, false, false);
        Assert.Equal(new SelectionArea(-1920, -240, 120, 80), drag.Finish());
    }

    [Fact]
    public void ReversePanMaintainsOriginalAnchorDirection()
    {
        var drag = Desktop();
        drag.Start(140, 80);
        drag.Update(40, 30, false, false);
        drag.Update(-40, -30, false, true);
        Assert.Equal(new SelectionArea(-40, -30, 100, 50), drag.Area);
        drag.Update(-50, -60, false, false);
        Assert.Equal(new SelectionArea(-50, -60, 110, 80), drag.Finish());
    }

    [Fact]
    public void ClickCancelAndRetry()
    {
        var drag = Desktop();
        drag.Start(80, 90);
        drag.Update(80, 90, false, false);
        Assert.True(drag.Finish().IsEmpty);
        drag.Start(80, 90);
        drag.Update(95, 100, false, false);
        drag.Cancel();
        Assert.True(drag.Area.IsEmpty);
        Assert.False(drag.Dragging);
        drag.Start(-1920, -240);
        drag.Update(2559, 1439, false, false);
        Assert.Equal(new SelectionArea(-1920, -240, 4480, 1680), drag.Finish());
    }

    [Fact]
    public void ReverseFullDesktopSelectionIncludesLastPixel()
    {
        var drag = Desktop();
        drag.Start(2559, 1439);
        drag.Update(2559, 1439, false, false);
        Assert.True(drag.Area.IsEmpty);
        drag.Update(-1920, -240, false, false);
        Assert.Equal(new SelectionArea(-1920, -240, 4480, 1680), drag.Finish());
    }

    [Fact]
    public void CrossScreenDragKeepsExactColumnsOnOffsetMixedScaleMonitors()
    {
        // 1920x1080 at 100% to the left of a 2560x1440 display at 150%.
        var desktop = new Int32Rect(-1920, -180, 4480, 1440);
        var drag = new SelectionGesture(new SelectionArea(desktop.X, desktop.Y, desktop.Width, desktop.Height));
        drag.Start(300, 600);
        drag.Update(-500, 0, false, false);
        var bounds = drag.Finish();
        Assert.Equal(new SelectionArea(-500, 0, 800, 600), bounds);
        var pattern = new byte[4480 * 1440];
        for (int i = 0; i < pattern.Length; i++) pattern[i] = (byte)((i % 4480) % 251);
        var frame = BitmapSource.Create(4480, 1440, 96, 96, PixelFormats.Gray8, null, pattern, 4480);
        var image = CaptureDesktop.Extract(frame, desktop, new Int32Rect(bounds.X, bounds.Y, bounds.Width, bounds.Height));
        var actual = new byte[800 * 600];
        image.CopyPixels(actual, 800, 0);
        for (int y = 0; y < 600; y++)
            Assert.Equal(pattern.AsSpan((180 + y) * 4480 + 1420, 800), actual.AsSpan(y * 800, 800));
    }

    [Fact]
    public void ExtractUsesFrameOriginWithoutResamplingOrUiDecorations()
    {
        // Simulate an irregular virtual origin and a selection straddling x=0.
        byte[] image = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };
        var frame = BitmapSource.Create(4, 3, 96, 96, PixelFormats.Gray8, null, image, 4);
        frame.Freeze();
        var desktop = new Int32Rect(-2, -1, 4, 3);
        var result = CaptureDesktop.Extract(frame, desktop, new Int32Rect(-1, 0, 2, 2));
        Assert.True(result.IsFrozen);
        Assert.IsNotType<CroppedBitmap>(result);
        byte[] pixels = new byte[4];
        result.CopyPixels(pixels, 2, 0);
        Assert.Equal(new byte[] { 5, 6, 9, 10 }, pixels);
        Assert.Throws<ArgumentOutOfRangeException>(() => CaptureDesktop.Extract(
            frame, desktop, new Int32Rect(-3, 0, 2, 2)));
    }
}
