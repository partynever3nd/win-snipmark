using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenshotTool.App;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;

// Explicit opt-in only. Never saves desktop pixels or writes the user's clipboard.
internal static class Probe
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--update-check")
        {
            var result = ReleaseChecker.CheckAsync(AboutWindow.ProductVersion, default).GetAwaiter().GetResult();
            Console.WriteLine($"{AboutWindow.ProductVersion} GitHub release check: {result}");
            return;
        }
        if (args.Length == 1 && args[0] == "--clipboard-check")
        {
            ClipboardProbe.Run();
            return;
        }
        if (args.Length != 1 || args[0] is not ("--in-memory" or "--synthetic" or "--stress" or "--color-check")) return;
        if (Environment.GetEnvironmentVariable("PROBE_HARDWARE") != "1")
            RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        Console.WriteLine($"Render mode: {RenderOptions.ProcessRenderMode}");
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        if (args[0] == "--color-check")
        {
            CheckColors();
            app.Shutdown();
            return;
        }
        if (args[0] != "--in-memory")
        {
            TestCommands(app, args[0] == "--stress" ? 120 : 30);
            app.Shutdown();
            return;
        }
        using (var hotkeys = new Hotkeys())
        {
            Console.WriteLine("Capture shortcut: " + hotkeys.BindCapture("Alt+A", "Alt+Q"));
            Console.WriteLine("Alt+Q available: " + hotkeys.Bind(1, "Alt+Q"));
        }
        var sw = Stopwatch.StartNew();
        var (frame, bounds) = CaptureDesktop.Freeze();
        Console.WriteLine($"Desktop {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y}, first capture {sw.ElapsedMilliseconds} ms");
        var rect = new Int32Rect(bounds.X + 100, bounds.Y + 100, 800, 600);
        var image = CaptureDesktop.Extract(frame, bounds, rect);
        var process = Process.GetCurrentProcess();
        int rounds = 30;
        sw.Restart();
        for (int n = 0; n < rounds; n++)
        {
            Window window = new EditorWindow(image, frame, bounds, rect, new Preferences(), false);
            window.Opacity = 0;
            window.Topmost = false;
            window.IsHitTestVisible = false;
            window.ShowActivated = false;
            bool loaded = false;
            window.Loaded += (_, _) => loaded = true;
            var loop = new DispatcherFrame();
            window.Dispatcher.InvokeAsync(() => { window.Close(); loop.Continue = false; }, DispatcherPriority.ApplicationIdle);
            window.Show();
            Dispatcher.PushFrame(loop);
            if (!loaded) throw new InvalidOperationException("Window not loaded");
            if (n == 0 || n == 9 || n == 29)
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                process.Refresh();
                Console.WriteLine($"Editor cycle {n + 1}: {process.HandleCount} handles, managed {GC.GetTotalMemory(false) / 1048576} MiB, windows {app.Windows.Count}, {sw.ElapsedMilliseconds} ms elapsed");
            }
        }
        app.Shutdown();
    }

    // Probe SDR UI rendering on the current monitor without persisting desktop pixels.
    private static void CheckColors()
    {
        int[] colors = [0, 0x202020, 0x404040, 0x808080, 0xc0c0c0, 0xffffff, 0xff4040, 0x30c060, 0x0a84ff];
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var rgb in colors)
            row.Children.Add(new Border
            {
                Width = 48,
                Height = 64,
                Background = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb))
            });
        var window = new Window
        {
            Content = row,
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.WidthAndHeight,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            ShowActivated = false,
            Topmost = true,
            ShowInTaskbar = false
        };
        var loop = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) => loop.Continue = false;
        window.Show();
        try
        {
            timer.Start();
            Dispatcher.PushFrame(loop);
            var (frame, bounds) = CaptureDesktop.Freeze();
            int worst = 0;
            for (int i = 0; i < colors.Length; i++)
            {
                var center = row.PointToScreen(new Point(24 + i * 48, 32));
                var p = new int[1];
                frame.CopyPixels(new Int32Rect((int)center.X - bounds.X, (int)center.Y - bounds.Y, 1, 1), p, 4, 0);
                foreach (int shift in new[] { 0, 8, 16 })
                    worst = Math.Max(worst, Math.Abs(((colors[i] >> shift) & 255) - ((p[0] >> shift) & 255)));
                Console.WriteLine($"{colors[i]:X6} -> {p[0] & 0xffffff:X6}");
            }
            Console.WriteLine($"Max channel error: {worst}/255");
        }
        finally { timer.Stop(); window.Close(); }
    }

    // Exercise the real window lifecycle while the user's keyboard, clipboard
    // and desktop pixels remain untouched. No settings store or file output.
    private static void TestCommands(Application app, int rounds)
    {
        const int width = 1280, height = 800;
        var pixels = new int[width * height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = i;
        var frame = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
        frame.Freeze();
        var bounds = new Int32Rect(0, 0, width, height);
        using var process = Process.GetCurrentProcess();
        string[] commands = ["取消", "重截", "复制"];
        var clock = Stopwatch.StartNew();
        var closed = new WeakReference[rounds];
        int copies = 0;
        // Keep window locals out of the stack frame that checks weak references.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        void RunCycle(int n)
        {
            var rect = new Int32Rect(10 + n, 20 + n, 800, 600);
            var image = CaptureDesktop.Extract(frame, bounds, rect);
            var prefs = new Preferences { Animate = n % 2 == 0, Glass = n % 4 < 2 };
            var command = commands[n % 3];
            var before = copies;
            Action<BitmapSource> copy = imageToCopy =>
            {
                if (imageToCopy.PixelWidth != 800 || imageToCopy.PixelHeight != 600) return;
                var pixel = new int[1];
                imageToCopy.CopyPixels(new Int32Rect(0, 0, 1, 1), pixel, 4, 0);
                if (pixel[0] == rect.Y * width + rect.X) copies++;
            };
            var window = new EditorWindow(image, frame, bounds, rect, prefs, false)
            {
                Opacity = 0,
                Topmost = false,
                ShowActivated = false,
                IsHitTestVisible = false,
                CopyImage = copy
            };
            closed[n] = new WeakReference(window);
            var loop = new DispatcherFrame();
            window.Closed += (_, _) => loop.Continue = false;
            var timeout = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            bool expired = false;
            timeout.Tick += (_, _) => { expired = true; window.Close(); };
            window.Loaded += (_, _) => window.Dispatcher.InvokeAsync(() =>
            {
                var root = (Grid)window.Content;
                var bars = (StackPanel)root.Children.OfType<Viewbox>().Single().Child;
                var actions = (StackPanel)((Border)((Border)bars.Children[2]).Child).Child;
                var button = actions.Children.OfType<Button>().Single(b =>
                    ((StackPanel)b.Content).Children.OfType<TextBlock>().Single().Text == command);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }, DispatcherPriority.Input);
            timeout.Start();
            window.Show();
            Dispatcher.PushFrame(loop);
            timeout.Stop();
            if (expired || window.Recapture != (command == "重截") || copies - before != (command == "复制" ? 1 : 0)
                || app.Windows.Count != 0 || prefs.History.Count != 0)
                throw new InvalidOperationException($"Cycle {n + 1}: {command} failed.");
        }
        for (int n = 0; n < rounds; n++)
        {
            RunCycle(n);
            if (n is 0 or 9 || (n + 1) % 30 == 0)
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                process.Refresh();
                Console.WriteLine($"Cycle {n + 1}: {process.HandleCount} handles, private {process.PrivateMemorySize64 / 1048576} MiB, windows {app.Windows.Count}, copies {copies}, {clock.ElapsedMilliseconds} ms");
            }
        }
        // Give native composition and animation clocks an idle interval to drain.
        var idle = new DispatcherFrame();
        var settle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        settle.Tick += (_, _) => idle.Continue = false;
        settle.Start();
        Dispatcher.PushFrame(idle);
        settle.Stop();
        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
        process.Refresh();
        Console.WriteLine($"After idle: {process.HandleCount} handles, private {process.PrivateMemorySize64 / 1048576} MiB, retained editor instances {closed.Count(x => x.IsAlive)}");
    }
}
