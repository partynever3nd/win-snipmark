using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.App;
using Xunit;

namespace ScreenshotTool.Tests;

public class EditingTests
{
    private static void OnSta(Action test)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    private static BitmapSource Stripes(int width = 120, int height = 80)
    {
        var bytes = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            bytes[4 * i] = (i & 1) == 0 ? (byte)255 : (byte)0;
            bytes[4 * i + 3] = 255;
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, bytes, width * 4);
    }

    private static Color Pixel(BitmapSource image, int x, int y)
    {
        var p = new byte[4];
        image.CopyPixels(new Int32Rect(x, y, 1, 1), p, 4, 0);
        return Color.FromArgb(p[3], p[2], p[1], p[0]);
    }

    private static byte[] Bytes(BitmapSource image)
    {
        var bytes = new byte[image.PixelWidth * image.PixelHeight * 4];
        image.CopyPixels(bytes, image.PixelWidth * 4, 0);
        return bytes;
    }

    private static BitmapSource Preview(EditSurface surface)
    {
        var size = new Size(surface.Width, surface.Height);
        surface.Measure(size);
        surface.Arrange(new Rect(size));
        surface.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(surface);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Drag(EditSurface surface, string tool, int x1, int y1, int x2, int y2)
    {
        surface.Tool = tool;
        surface.StartGesture(new Point(x1, y1));
        surface.ContinueGesture(new Point((x1 + x2) / 2.0, (y1 + y2) / 2.0));
        surface.EndGesture(new Point(x2, y2));
    }

    [Fact]
    public void MoveDeleteUndoRedoBranchedHistory() => OnSta(() =>
    {
        var original = Stripes();
        var surface = new EditSurface(original) { Ink = Colors.Red, Filled = true };
        Drag(surface, "rectangle", 10, 10, 40, 40);
        var initial = Bytes(surface.Export());
        Drag(surface, "select", 20, 20, 60, 50);
        var moved = surface.Export();
        Assert.Equal(Colors.Red, Pixel(moved, 60, 50));
        Assert.Equal(Pixel(original, 20, 20), Pixel(moved, 20, 20));
        surface.DeleteSelection();
        Assert.Equal(Bytes(original), Bytes(surface.Export()));
        surface.Undo();
        Assert.Equal(Bytes(moved), Bytes(surface.Export()));
        surface.Undo();
        Assert.Equal(initial, Bytes(surface.Export()));
        surface.Undo();
        Assert.False(surface.CanUndo);
        surface.Redo();
        Assert.Equal(initial, Bytes(surface.Export()));
        Drag(surface, "line", 0, 0, 60, 60);
        Assert.False(surface.CanRedo);
    });

    [Theory]
    [InlineData("pen")]
    [InlineData("highlighter")]
    [InlineData("line")]
    [InlineData("rectangle")]
    [InlineData("ellipse")]
    [InlineData("triangle")]
    [InlineData("arrow")]
    public void StylesSelectionAndErase(string kind) => OnSta(() =>
    {
        var original = Stripes();
        var surface = new EditSurface(original) { Tool = kind, Ink = Colors.Red, Filled = true };
        Drag(surface, kind, 10, 10, 70, 60);
        var result = surface.Export();
        var color = Pixel(result, 40, 35);
        if (kind == "highlighter") Assert.InRange(color.R, 1, 160);
        else Assert.Equal(Colors.Red, color);
        Drag(surface, "select", 40, 35, 40, 35);
        Assert.Equal(kind, surface.SelectedTool);
        Assert.Equal(Bytes(result), Bytes(surface.Export())); // no selection handles
        surface.Ink = Colors.Green;
        Assert.True(Pixel(surface.Export(), 40, 35).G > 0);
        Drag(surface, "eraser", 40, 35, 41, 36);
        Assert.Equal(Bytes(original), Bytes(surface.Export()));
        surface.Undo();
        surface.Undo();
        Assert.Equal(Bytes(result), Bytes(surface.Export()));
    });

    [Fact]
    public void SliderDragsUndoSeparatelyEvenWithoutAPause() => OnSta(() =>
    {
        var surface = new EditSurface(Stripes()) { Ink = Colors.Red };
        Drag(surface, "arrow", 10, 36, 110, 36);
        var first = Bytes(surface.Export());
        Drag(surface, "select", 35, 36, 35, 36);
        Assert.Equal("arrow", surface.SelectedTool);
        surface.BeginStyleAdjustment();
        surface.ThicknessValue = 6;
        surface.ThicknessValue = 8;
        surface.EndStyleAdjustment();
        var second = Bytes(surface.Export());
        surface.BeginStyleAdjustment();
        surface.ThicknessValue = 9;
        surface.ThicknessValue = 12;
        surface.EndStyleAdjustment();
        var third = Bytes(surface.Export());
        Assert.NotEqual(first, second);
        Assert.NotEqual(second, third);
        surface.Undo();
        Assert.Equal(second, Bytes(surface.Export()));
        surface.Undo();
        Assert.Equal(first, Bytes(surface.Export()));
        surface.Redo();
        Assert.Equal(second, Bytes(surface.Export()));
    });

    [Fact]
    public void ArrowEndpointsCanBeEditedAfterRotation() => OnSta(() =>
    {
        var surface = new EditSurface(Stripes()) { Ink = Colors.Red };
        Drag(surface, "arrow", 10, 20, 80, 20);
        surface.Rotate();
        Drag(surface, "select", 60, 40, 60, 40);
        Assert.Equal("arrow", surface.SelectedTool);
        Drag(surface, "select", 60, 80, 20, 80);
        Assert.Equal(Colors.Red, Pixel(surface.Export(), 40, 45));
        Assert.Equal(0, Pixel(surface.Export(), 60, 45).R);
    });

    [Fact]
    public void CorrectTextWithoutChangingOriginalImage() => OnSta(() =>
    {
        var surface = new EditSurface(Stripes(360, 140)) { Tool = "text" };
        surface.StartGesture(new Point(10, 10));
        var box = Assert.IsType<TextBox>(surface.Children[0]);
        box.Text = "编辑 Test 2026!";
        surface.CommitText();
        var before = Bytes(surface.Export());
        surface.Tool = "select";
        surface.StartGesture(new Point(24, 24), 2);
        box = Assert.IsType<TextBox>(surface.Children[0]);
        Assert.Equal("编辑 Test 2026!", box.Text);
        box.Text = "编辑 Test 2027!";
        surface.CommitText();
        Assert.NotEqual(before, Bytes(surface.Export()));
        surface.Undo();
        Assert.Equal(before, Bytes(surface.Export()));
    });

    [Fact]
    public void MosaicRedactsOnlyItsRegionAfterCropAndRotation() => OnSta(() =>
    {
        var original = Stripes(800, 600);
        var surface = new EditSurface(original) { ViewScale = .5 };
        Drag(surface, "mosaic", 200, 140, 300, 180);
        var masked = surface.Export();
        Assert.InRange(Pixel(masked, 220, 160).B, 100, 160);
        Assert.Equal(Pixel(original, 180, 160), Pixel(masked, 180, 160));
        Drag(surface, "arrow", 180, 100, 240, 100);
        surface.BeginCrop();
        surface.SetCropRatio(4.0 / 3);
        Drag(surface, "crop", 100, 80, 500, 380);
        Assert.Equal(new Int32Rect(100, 80, 400, 300), surface.CropRect);
        surface.ApplyCrop();
        var cropped = surface.Export();
        Assert.Equal(400, cropped.PixelWidth);
        Assert.Equal(300, cropped.PixelHeight);
        Assert.InRange(Pixel(cropped, 120, 80).B, 100, 160);
        surface.Rotate();
        var rotated = surface.Export();
        Assert.Equal(300, rotated.PixelWidth);
        Assert.Equal(400, rotated.PixelHeight);
        Assert.InRange(Pixel(rotated, 220, 120).B, 100, 160);
        Assert.Equal(255, Pixel(rotated, 280, 120).R);
        for (int i = 0; i < 3; i++) surface.Rotate();
        Assert.Equal(Bytes(cropped), Bytes(surface.Export()));
        for (int i = 0; i < 6; i++) surface.Undo();
        Assert.Equal(Bytes(masked), Bytes(surface.Export()));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(4.0 / 3)]
    [InlineData(16.0 / 9)]
    [InlineData(9.0 / 16)]
    public void FixedCropStaysInsideAndMaintainsRatio(double ratio)
    {
        var selection = new CropSelection(800, 600);
        selection.SetRatio(ratio);
        var r = selection.Region;
        selection.Start(new Point(r.X, r.Y), 1);
        selection.Drag(new Point(r.X + 50, r.Y + 30));
        r = selection.Region;
        Assert.InRange(Math.Abs(r.Width / ratio - r.Height), 0, 1);
        selection.Start(new Point(r.X + 20, r.Y + 20), 1);
        selection.Drag(new Point(1000, 900));
        Assert.Equal(800, selection.Region.Width + selection.Region.X);
        Assert.Equal(600, selection.Region.Height + selection.Region.Y);
    }

    [Fact]
    public void CancelDoesNotCommitAndCropAfterRotateMatchesSourcePixels() => OnSta(() =>
    {
        var original = Stripes();
        var surface = new EditSurface(original);
        surface.BeginCrop();
        surface.SetCropRatio(1);
        surface.CancelCrop();
        Assert.False(surface.CanUndo);
        surface.Rotate();
        surface.BeginCrop();
        Drag(surface, "crop", 15, 15, 75, 100);
        surface.ApplyCrop();
        var export = surface.Export();
        Assert.Equal(60, export.PixelWidth);
        Assert.Equal(85, export.PixelHeight);
        for (var i = 0; i < 85; i++)
            Assert.Equal(Pixel(original, 15 + i, 64), Pixel(export, 0, i));
    });

    [Fact]
    public void PendingStrokeExportsOnceAndModeChangeReleasesGesture() => OnSta(() =>
    {
        var surface = new EditSurface(Stripes()) { Tool = "pen", Ink = Colors.Red };
        surface.StartGesture(new Point(10, 10));
        surface.ContinueGesture(new Point(50, 10));
        Assert.Equal(Colors.Red, Pixel(surface.Export(), 30, 10));
        surface.EndGesture(new Point(55, 10));
        surface.Tool = "select";
        surface.StartGesture(new Point(20, 10));
        surface.ContinueGesture(new Point(20, 40));
        surface.ClearSelection();
        surface.EndGesture(new Point(25, 42));
        Assert.Equal(Colors.Red, Pixel(surface.Export(), 30, 10));
        surface.Undo();
        Assert.False(surface.CanUndo);
    });

    [Fact]
    public void ProductionBgr32MosaicOnOddDimensionsRemainsOpaque() => OnSta(() =>
    {
        var source = new FormatConvertedBitmap(Stripes(119, 87), PixelFormats.Bgr32, null, 0);
        var surface = new EditSurface(source);
        Drag(surface, "mosaic", 0, 0, 119, 87);
        var result = surface.Export();
        foreach (var p in new[] { Pixel(result, 0, 0), Pixel(result, 50, 42), Pixel(result, 118, 86) })
        {
            Assert.Equal(255, p.A);
            Assert.InRange(p.B, 100, 160);
        }
    });

    [Fact]
    public void PendingMosaicMatchesPreviewAtSinglePixelAndFractionalEdges() => OnSta(() =>
    {
        var source = Stripes(119, 87);
        foreach (var end in new[] { new Point(34.02, 17.02), new Point(34, 51), new Point(104, 17) })
        {
            var surface = new EditSurface(source) { Tool = "mosaic", ViewScale = 32 };
            surface.StartGesture(new Point(34, 17));
            surface.ContinueGesture(end);
            var preview = Preview(surface);
            Assert.InRange(Pixel(preview, 34, 17).B, 100, 160);
            var export = surface.Export();
            Assert.Equal(Bytes(preview), Bytes(export));
            Assert.Equal(Pixel(source, 33, 17), Pixel(export, 33, 17));
            surface.Undo();
            Assert.Equal(Bytes(source), Bytes(surface.Export()));
        }
    });

    [Fact]
    public void CropReturningToOriginDoesNotCommitIntermediateSize() => OnSta(() =>
    {
        var surface = new EditSurface(Stripes(119, 87));
        surface.BeginCrop();
        var full = surface.CropRect;
        surface.StartGesture(new Point(11, 15));
        surface.ContinueGesture(new Point(83, 61));
        surface.EndGesture(new Point(11, 15));
        Assert.Equal(full, surface.CropRect);
        surface.StartGesture(new Point(0, 0));
        surface.ContinueGesture(new Point(10, 5));
        surface.EndGesture(new Point(0, 0));
        Assert.Equal(full, surface.CropRect);
    });

    [Fact]
    public void ActiveTextExportsExactlyOnceAndHandlesCancel() => OnSta(() =>
    {
        var surface = new EditSurface(Stripes(385, 161)) { Tool = "text" };
        surface.StartGesture(new Point(20, 20));
        var box = Assert.IsType<TextBox>(surface.Children[0]);
        box.Text = "中文字\r\nR and 123";
        var exported = Bytes(surface.Export());
        Assert.False(surface.IsTextEditing);
        Assert.Equal(exported, Bytes(surface.Export()));
        surface.StartGesture(new Point(25, 25));
        box = Assert.IsType<TextBox>(surface.Children[0]);
        box.Text = "取消";
        surface.CancelText();
        Assert.Equal(exported, Bytes(surface.Export()));
        surface.Undo();
        Assert.False(surface.CanUndo);
    });
}
