using System;
using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using ScreenshotTool.App;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;

// Explicit opt-in only. Never saves desktop pixels, sets clipboard data or injects input.
internal static class Probe
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length!=1 || args[0]!="--in-memory") return;
        var app = new Application { ShutdownMode=ShutdownMode.OnExplicitShutdown };
        using (var hotkeys = new Hotkeys())
        {
            Console.WriteLine("Capture shortcut: "+hotkeys.BindCapture("Alt+A","Alt+Q"));
            Console.WriteLine("Alt+Q available: "+hotkeys.Bind(1, "Alt+Q"));
        }
        var sw=Stopwatch.StartNew();
        var (frame,bounds)=CaptureDesktop.Freeze();
        Console.WriteLine($"Desktop {bounds.Width}x{bounds.Height} at {bounds.X},{bounds.Y}, first capture {sw.ElapsedMilliseconds} ms");
        var rect = new Int32Rect(bounds.X+100,bounds.Y+100,800,600);
        var image = CaptureDesktop.Extract(frame,bounds,rect);
        var editorType = typeof(EditSurface).Assembly.GetType("ScreenshotTool.App.EditorWindow",true)!;
        var process=Process.GetCurrentProcess();
        int rounds = 30;
        sw.Restart();
        for (int n=0;n<rounds;n++)
        {
            Window window = (Window)Activator.CreateInstance(editorType,
                image,frame,bounds,rect,new Preferences(),false)!;
            window.Opacity=0;
            window.Topmost=false;
            window.IsHitTestVisible=false;
            window.ShowActivated=false;
            bool loaded = false;
            window.Loaded += (_,_) => loaded=true;
            var loop=new DispatcherFrame();
            window.Dispatcher.InvokeAsync(()=> { window.Close(); loop.Continue=false; }, DispatcherPriority.ApplicationIdle);
            window.Show();
            Dispatcher.PushFrame(loop);
            if(!loaded) throw new InvalidOperationException("Window not loaded");
            if (n==0 || n==9 || n==29)
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                process.Refresh();
                Console.WriteLine($"Editor cycle {n+1}: {process.HandleCount} handles, managed {GC.GetTotalMemory(false)/1048576} MiB, windows {app.Windows.Count}, {sw.ElapsedMilliseconds} ms elapsed");
            }
        }
        app.Shutdown();
    }
}
