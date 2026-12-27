using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;
using Forms = System.Windows.Forms;

namespace ScreenshotTool.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        using var singleton = new Mutex(true, @"Local\ScreenshotTool.Instance", out bool first);
        using var signal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ScreenshotTool.Open");
        if (!first) { signal.Set(); return; }
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var tray = new TrayHost();
        var waiter = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
            app.Dispatcher.InvokeAsync(() => tray.Configure(false)), null, -1, false);
        app.Startup += (_, _) =>
        {
            tray.Start();
            if (Array.Exists(args, a => a == "--settings")) tray.Configure(false);
        };
        app.Run();
        waiter.Unregister(null);
    }
}

internal sealed class TrayHost : IDisposable
{
    private readonly PreferenceStore store = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ScreenshotTool", "settings.json"));
    private Preferences prefs = new();
    private readonly Hotkeys keys = new();
    private readonly Forms.NotifyIcon tray = new();
    private readonly Forms.ContextMenuStrip menu = new();
    private readonly Forms.ToolStripMenuItem capture, ocr, startup;
    private bool busy;
    private readonly DispatcherTimer releaseFrames = new(DispatcherPriority.ApplicationIdle)
    {
        Interval = TimeSpan.FromSeconds(2)
    };
    private PreferencesWindow? settings;

    public TrayHost()
    {
        releaseFrames.Tick += (_, _) =>
        {
            releaseFrames.Stop();
            // Closed full-screen WPF windows can retain large native bitmaps
            // even when the managed heap is small enough to defer collection.
            if (!busy) GC.Collect(2, GCCollectionMode.Forced, blocking: false);
        };
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.Text = "截屏工具";
        tray.ContextMenuStrip = menu;
        menu.ShowImageMargin = false;
        capture = Add("开始截屏", () => Request(false));
        ocr = Add("识别文字", () => Request(true));
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add("已保存的截图", () => Configure(true));
        Add("打开截图文件夹", () =>
        {
            Directory.CreateDirectory(prefs.Folder);
            Process.Start(new ProcessStartInfo(prefs.Folder) { UseShellExecute = true });
        });
        Add("设置", () => Configure(false));
        startup = Add("开机启动", () => startupToggle());
        void startupToggle()
        {
            Hotkeys.AutoStart = !Hotkeys.AutoStart;
            Refresh();
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add("退出", () => Application.Current.Shutdown());
        tray.DoubleClick += (_, _) => Request(false);
        tray.BalloonTipClicked += (_, _) => Configure(false);
        keys.Requested += Request;
    }

    private Forms.ToolStripMenuItem Add(string label, Action action)
    {
        var item = new Forms.ToolStripMenuItem(label);
        item.Click += (_, _) =>
        {
            try { action(); }
            catch (Exception e) { Warn(e.Message); }
        };
        menu.Items.Add(item);
        return item;
    }

    public void Start()
    {
        tray.Visible = true;
        try { prefs = store.Read(); }
        catch (Exception e) { Warn("无法读取设置，已临时使用默认值。" + e.Message); }
        var message = "";
        try
        {
            var result = keys.BindCapture(prefs.CaptureKey, prefs.OcrKey);
            if (result == "") message += $"{prefs.CaptureKey} 无法注册。";
            else if (result != prefs.CaptureKey)
            {
                message += $"{prefs.CaptureKey} 已被占用，截屏快捷键改用 {result}。";
                prefs.CaptureKey = result;
            }
        }
        catch { message += "截屏快捷键无效。"; }
        try { if (!keys.Bind(1, prefs.OcrKey)) message += $"{prefs.OcrKey} 无法注册。"; }
        catch { message += "识别快捷键无效。"; }
        Refresh();
        if (message != "") Warn(message + "点击此处打开设置。");
    }

    private void Warn(string message) => tray.ShowBalloonTip(4000, "截屏工具", message, Forms.ToolTipIcon.Warning);

    private void Refresh()
    {
        capture.ShortcutKeyDisplayString = prefs.CaptureKey;
        ocr.ShortcutKeyDisplayString = prefs.OcrKey;
        tray.Text = $"截屏 {prefs.CaptureKey}  ·  识别 {prefs.OcrKey}";
        startup.Checked = Hotkeys.AutoStart;
    }

    public void Configure(bool history)
    {
        if (busy) return;
        if (settings != null) { settings.Switch(history); settings.Activate(); return; }
        settings = new PreferencesWindow(prefs, history, (next, autostart) =>
        {
            var previous = Hotkeys.AutoStart;
            next.CaptureKey = Hotkeys.Normalize(next.CaptureKey);
            next.OcrKey = Hotkeys.Normalize(next.OcrKey);
            keys.Rebind(next.CaptureKey, next.OcrKey);
            try
            {
                if (previous != autostart) Hotkeys.AutoStart = autostart;
                store.Write(next);
            }
            catch
            {
                if (previous != autostart) Hotkeys.AutoStart = previous;
                keys.Rebind(prefs.CaptureKey, prefs.OcrKey);
                throw;
            }
            prefs = next;
            Refresh();
        });
        settings.Closed += (_, _) => settings = null;
        settings.Show();
    }

    private void Request(bool recognize)
    {
        if (busy) return;
        releaseFrames.Stop();
        busy = true;
        Application.Current.Dispatcher.InvokeAsync(() =>
        {
            try
            {
                do
                {
                    var picker = new SelectionWindow(prefs.Magnifier, prefs.Animate);
                    if (picker.ShowDialog() != true || picker.Result == null) break;
                    var editor = new EditorWindow(picker.Result, picker.BackgroundFrame, picker.DesktopBounds,
                        picker.SelectedBounds, prefs, recognize);
                    editor.ShowDialog();
                    try { store.Write(prefs); } catch (Exception ex) { Warn(ex.Message); }
                    if (!editor.Recapture) break;
                    recognize = editor.RecognizeAgain;
                } while (!Application.Current.Dispatcher.HasShutdownStarted);
            }
            catch (Exception e) { Warn("截屏失败。" + e.Message); }
            finally { busy = false; releaseFrames.Start(); }
        }, DispatcherPriority.ApplicationIdle);
    }

    public void Dispose()
    {
        releaseFrames.Stop();
        tray.Visible = false;
        keys.Dispose();
        tray.Icon?.Dispose();
        tray.Dispose();
        menu.Dispose();
    }
}
