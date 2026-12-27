using System;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using ScreenshotTool.Windows;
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
    public void UpdateWindowCanRetryOfflineAndClearsOldDownloadOnSuccess() => InUiThread(() =>
    {
        int attempts = 0;
        var window = new UpdateWindow(() => attempts++);
        try
        {
            var panel = (StackPanel)window.Content;
            var actions = (StackPanel)panel.Children[4];
            var open = (Button)actions.Children[0];
            var retry = (Button)actions.Children[1];
            Assert.False(retry.IsEnabled);
            window.Display(new(ReleaseStatus.RateLimited));
            Assert.Contains("限制", ((TextBlock)panel.Children[2]).Text);
            Assert.True(retry.IsEnabled);
            retry.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, attempts);
            window.Display(new(ReleaseStatus.Available, "v1.0.0"));
            Assert.Contains("v1.0.0", ((TextBlock)panel.Children[2]).Text);
            Assert.Equal(Visibility.Visible, open.Visibility);
            window.Display(new(ReleaseStatus.Current));
            Assert.Equal(Visibility.Collapsed, open.Visibility);
        }
        finally { window.Close(); }
    });

    [Theory]
    [InlineData(null, false)]
    [InlineData(@"""C:\Apps\Win SnipMark\ScreenshotTool.exe""", true)]
    [InlineData(@"c:\apps\win snipmark\screenshottool.exe", true)]
    [InlineData(@"D:\Portable\ScreenshotTool.exe", false)]
    [InlineData(@"""C:\Apps\Win SnipMark\ScreenshotTool.exe"" --custom", false)]
    public void StartupEntryMatchesOnlyCurrentCopy(string? command, bool expected) =>
        Assert.Equal(expected, Hotkeys.OwnsStartup(command, @"C:\Apps\Win SnipMark\ScreenshotTool.exe"));

    [Fact]
    public void SettingsShowsActualBindingsSeparatelyFromRequestedShortcuts() => InUiThread(() =>
    {
        var window = new PreferencesWindow(new Preferences(), false, (_, _) => { }, "Ctrl+Alt+A", "未注册");
        try
        {
            Assert.Equal("Win SnipMark · 设置", window.Title);
            var root = (FrameworkElement)window.Content;
            root.Measure(new Size(620, 660));
            root.Arrange(new Rect(0, 0, 620, 660));
            static IEnumerable<string> Labels(DependencyObject parent)
            {
                if (parent is TextBlock text) yield return text.Text;
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
                    foreach (var label in Labels(VisualTreeHelper.GetChild(parent, i))) yield return label;
            }
            Assert.Contains(Labels(root), s => s.Contains("Ctrl+Alt+A") && s.Contains("未注册"));
        }
        finally { window.Close(); }
    });

    [Fact]
    public void ToolbarAndModeTransitions() => InUiThread(Exercise);

    [Fact]
    public void MissingOcrComponentMessageSurvivesCopyAndStopsOnExit() => InUiThread(() =>
    {
        const string message = "请安装 OCR 组件";
        var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null, new byte[] { 255 }, 1);
        var overlay = new OcrOverlay(image)
        {
            ReadWords = (_, _) => Task.FromException<IReadOnlyList<RecognizedWord>>(new InvalidOperationException(message))
        };
        var status = new List<string>();
        overlay.Status += status.Add;
        overlay.RaiseEvent(new RoutedEventArgs(FrameworkElement.LoadedEvent));
        Assert.Equal(message, status.Last());
        status.Clear();
        overlay.CopyText();
        overlay.Stop();
        overlay.CopyText();
        Assert.Equal(message, Assert.Single(status));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void FitUsesPhysicalPixelsWithoutEnlargingSmallShots(double dpi)
    {
        var viewport = new Size(1200 / dpi + 32, 900 / dpi + 32);
        Assert.Equal(1, EditorWindow.FitZoom(viewport, new Size(800, 600), dpi), 6);
        Assert.Equal(.5, EditorWindow.FitZoom(viewport, new Size(2400, 1800), dpi), 6);
        Assert.True(EditorWindow.FitZoom(new Size(1, 1), new Size(800, 600), dpi) > 0);
    }

    [Fact]
    public void AboutShowsVersionAndActiveShortcutsEvenWhenOneIsUnavailable() => InUiThread(() =>
    {
        var about = new AboutWindow("Ctrl+Alt+A", "未注册");
        try
        {
            var panel = (StackPanel)about.Content;
            panel.Measure(new Size(430, 600));
            panel.Arrange(new Rect(panel.DesiredSize));
            var version = typeof(AboutWindow).Assembly.GetName().Version!.ToString(3);
            Assert.Contains(version, ((TextBlock)panel.Children[1]).Text);
            var details = (StackPanel)panel.Children[2];
            var values = details.Children.OfType<DockPanel>().Select(row => ((TextBlock)row.Children[1]).Text).ToList();
            Assert.Contains("Ctrl+Alt+A", values);
            Assert.Contains("未注册", values);
        }
        finally { about.Close(); }
    });

    [Fact]
    public void CachedBlurPreservesEdgesAndSoftensHighContrastDetails() => InUiThread(() =>
    {
        const int w = 128, h = 80;
        var data = Enumerable.Range(0, w * h).Select(i => i % w < w / 2 ? 0 : 0xffffff).ToArray();
        var source = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, data, w * 4);
        var result = EditorWindow.Soften(source);
        Assert.True(result.IsFrozen);
        var pixels = new byte[w * h * 4];
        result.CopyPixels(pixels, w * 4, 0);
        for (int i = 0; i < w * h; i++) Assert.InRange(pixels[4 * i + 3], (byte)250, (byte)255);
        Assert.True(pixels[0] < 5);
        Assert.True(pixels[^4] > 250);
        Assert.InRange(pixels[4 * (w * h / 2 + w / 2)], (byte)60, (byte)200);
    });

    [Theory]
    [InlineData(1.0, true)]
    [InlineData(1.5, true)]
    [InlineData(2.0, false)]
    public void HeaderCapsulesHaveStraightRunsAndSemicircularEnds(double dpi, bool glass) => InUiThread(() =>
    {
        const int w = 960, h = 540;
        var window = new EditorWindow(Sample(420, 200, false), Sample(w, h, true),
            new Int32Rect(0, 0, w, h), new Int32Rect(50, 50, 420, 200),
            new Preferences { Animate = false, Glass = glass }, false);
        try
        {
            var panel = (Grid)window.Content;
            panel.Measure(new Size(w, h));
            panel.Arrange(new Rect(0, 0, w, h));
            panel.UpdateLayout();
            var upper = panel.Children.OfType<Grid>().Single();
            var groups = upper.Children.OfType<Border>().ToArray();
            Assert.Equal(2, groups.Length);
            foreach (var box in groups)
            {
                // Inspect the actual outer silhouette without the diffuse shadow.
                box.Effect = null;
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                    dc.DrawRectangle(new VisualBrush(box), null, new Rect(box.RenderSize));
                int width = (int)Math.Round(box.ActualWidth * dpi);
                int height = (int)Math.Round(box.ActualHeight * dpi);
                var bitmap = new RenderTargetBitmap(width, height, 96 * dpi, 96 * dpi, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var pixels = new byte[width * height * 4];
                bitmap.CopyPixels(pixels, width * 4, 0);
                int Alpha(int x, int y) => pixels[(y * width + x) * 4 + 3];
                double r = height / 2d;
                for (int y = 0; y < height; y++)
                    for (int x = 0; x < width; x++)
                    {
                        var dx = Math.Max(0, Math.Max(r - x - .5, x + .5 - width + r));
                        var dy = y + .5 - r;
                        var distance = Math.Sqrt(dx * dx + dy * dy);
                        // The 1 DIP outline fades to alpha 38 at the bottom.
                        if (distance <= r - 1.4) Assert.True(Alpha(x, y) > 28, $"Missing interior at {x},{y}");
                        if (distance >= r + 1.4) Assert.True(Alpha(x, y) < 20, $"Corner not round at {x},{y}");
                    }
            }
        }
        finally { window.Close(); }
    });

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

    [Fact]
    public void ArrowPreviewTracksWidthWithoutPaintingOntoTheScreenshot() => InUiThread(() =>
    {
        const int w = 1280, h = 800;
        var image = BitmapSource.Create(870, 540, 96, 96, PixelFormats.Bgr32, null,
            Enumerable.Repeat(0x0D1218, 870 * 540).ToArray(), 870 * 4);
        var window = new EditorWindow(image, Sample(w, h, true), new Int32Rect(0, 0, w, h),
            new Int32Rect(50, 50, 870, 540), new Preferences { Animate = false, PenWidth = 11 }, false);
        try
        {
            var panel = (Grid)window.Content;
            panel.Measure(new Size(w, h));
            panel.Arrange(new Rect(0, 0, w, h));
            panel.UpdateLayout();
            var bars = (StackPanel)panel.Children.OfType<Viewbox>().Single().Child;
            var rows = (Grid)((Border)((Border)bars.Children[1]).Child).Child;
            var arrow = (Button)((StackPanel)rows.Children[0]).Children[4];
            var vp = panel.Children.OfType<Canvas>().Single();
            var surface = ((Grid)vp.Children[1]).Children.OfType<EditSurface>().Single();
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            panel.UpdateLayout();
            var options = panel.Children.OfType<ContentControl>().Single();
            var palette = (StackPanel)((Border)((Border)options.Content).Child).Child;
            var preview = palette.Children.OfType<StylePreview>().Single();
            var width = palette.Children.OfType<StackPanel>().SelectMany(p => p.Children.OfType<Slider>()).First();
            int StrokePixels()
            {
                panel.UpdateLayout();
                var bitmap = new RenderTargetBitmap(312, 48, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(preview);
                var pixels = new byte[312 * 48 * 4];
                bitmap.CopyPixels(pixels, 312 * 4, 0);
                return Enumerable.Range(0, 48).Count(y => pixels[(y * 312 + 100) * 4 + 2] > 150);
            }
            var originalWidth = StrokePixels();
            Assert.InRange(originalWidth, 10, 12);
            width.Value = 4;
            Assert.InRange(StrokePixels(), 3, 5);
            Assert.Same(image, surface.Export());
            width.Value = 11;
            arrow.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(Visibility.Collapsed, options.Visibility);
            foreach (var (x, y) in new[] { (190, 120), (515, 120), (795, 265) })
            {
                surface.StartGesture(new Point(x == 190 ? x : x - 220, y == 265 ? y : 420));
                surface.EndGesture(new Point(x, y));
            }
            panel.UpdateLayout();
            if (Environment.GetEnvironmentVariable("SCREENSHOT_TOOL_UI_TEST") is string path)
            {
                var render = new RenderTargetBitmap(1920, 1200, 144, 144, PixelFormats.Pbgra32);
                render.Render(panel);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(render));
                using var stream = File.Create(Path.Combine(path, "arrow-and-capsules.png"));
                png.Save(stream);
            }
        }
        finally { window.Close(); }
    });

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
