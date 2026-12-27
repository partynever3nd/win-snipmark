using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;
using ScreenshotTool.App;
using Xunit;

namespace ScreenshotTool.Tests;

public class EditorWindowTests
{
    [Fact]
    public void ToolbarAndModeTransitions() => InUiThread(Exercise);

    private static void InUiThread(Action run)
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

    [Fact]
    public void SaveRetriesOnlyClipboardThenNewEditSavesNewImage() => InUiThread(() =>
    {
        var frame = Sample(1280, 800, true);
        var image = Sample(800, 600, false);
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory != null && !File.Exists(Path.Combine(directory.FullName, "ScreenshotTool.sln")))
            directory = directory.Parent;
        string folder = Path.Combine(directory!.FullName, "artifacts", "save-" + Guid.NewGuid().ToString("N"));
        var prefs = new Preferences { Animate = false, Folder = folder };
        int calls = 0;
        var window = new EditorWindow(image, frame, new Int32Rect(0, 0, 1280, 800), new Int32Rect(10, 10, 800, 600), prefs, false)
        {
            CopyImage = source =>
            {
                calls++;
                if (calls == 1) throw new IOException("Busy");
            }
        };
        try
        {
            var root = (Grid)window.Content;
            var bars = (StackPanel)root.Children.OfType<Viewbox>().Single().Child;
            var bottom = (StackPanel)((Border)((Border)bars.Children[2]).Child).Child;
            void Click(int i) => bottom.Children[i].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Click(2);
            Assert.Single(prefs.History);
            Assert.Single(Directory.GetFiles(folder));
            Click(2);
            Assert.Equal(2, calls);
            Assert.Single(Directory.GetFiles(folder));
            Click(1);
            Assert.Equal(3, calls);
            Assert.Single(Directory.GetFiles(folder));
            var vp = root.Children.OfType<Canvas>().Single();
            var surface = ((Grid)vp.Children[1]).Children.OfType<EditSurface>().Single();
            surface.Rotate();
            prefs.AutoCopy = false;
            Click(2);
            Assert.Equal(3, calls);
            Assert.Equal(2, prefs.History.Count);
            Assert.Equal(2, Directory.GetFiles(folder).Length);
            using var input = File.OpenRead(prefs.History[0]);
            var result = BitmapFrame.Create(input);
            Assert.Equal(600, result.PixelWidth);
            Assert.Equal(800, result.PixelHeight);
        }
        finally
        {
            window.Close();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    private static BitmapSource Sample(int w, int h, bool bright)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush(bright ? Colors.LightSkyBlue : Colors.MidnightBlue, Colors.DarkSlateBlue, 30), null, new Rect(0, 0, w, h));
            dc.DrawEllipse(new LinearGradientBrush(Colors.Coral, Colors.DarkOrchid, 45), null, new Point(w * .68, h * .25), w * .39, h * .56);
            dc.DrawEllipse(new LinearGradientBrush(Colors.LightSeaGreen, Colors.RoyalBlue, 60), null, new Point(w * .25, h * .85), w * .37, h * .53);
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Exercise()
    {
        var path = Environment.GetEnvironmentVariable("SCREENSHOT_TOOL_UI_TEST");
        var frame = Sample(1280, 800, true);
        var image = Sample(748, 420, false);
        foreach (var (w, h) in new[] { (1280, 800), (960, 540) })
        {
            var window = new EditorWindow(image, frame, new Int32Rect(0, 0, 1280, 800),
                new Int32Rect(22, 44, 748, 420), new Preferences { Animate = false }, false);
            var panel = (Grid)window.Content;
            var vp = panel.Children.OfType<Canvas>().Single();
            var surf = ((Grid)vp.Children[1]).Children.OfType<EditSurface>().Single();
            void Layout(string name)
            {
                panel.Measure(new Size(w, h));
                panel.Arrange(new Rect(0, 0, w, h));
                panel.UpdateLayout();
                if (path == null) return;
                var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
                result.Render(panel);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(result));
                using var stream = File.Create(Path.Combine(path, $"{name}-{w}.png"));
                png.Save(stream);
            }
            Layout("editor");
            var bars = (StackPanel)panel.Children.OfType<Viewbox>().Single().Child;
            var rows = (Grid)((Border)((Border)bars.Children[1]).Child).Child;
            var tools = (StackPanel)rows.Children[0];
            var crop = (StackPanel)rows.Children[1];
            var ocr = (StackPanel)rows.Children[2];
            void Click(Panel row, int index) => row.Children[index].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.True(surf.Width * surf.ViewScale <= vp.ActualWidth);
            Assert.True(surf.Height * surf.ViewScale <= vp.ActualHeight);
            for (int i = 0; i < 8; i++) { Click(tools, i); if (i == 1) Layout("pen"); }
            Click(tools, 10);
            Assert.Equal("crop", surf.Tool);
            Click(crop, 2);
            Assert.Equal(surf.CropRect.Width, surf.CropRect.Height);
            Layout("crop");
            Click(crop, 7);
            Assert.Equal(420, surf.Width);
            Click(tools, 11);
            Click(tools, 12);
            Assert.Equal(Visibility.Visible, ocr.Visibility);
            Click(ocr, 4);
            Assert.Equal(Visibility.Visible, tools.Visibility);
            window.Close();
        }
    }
}
