using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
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
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenshotTool");
        var path = Path.Combine(folder, "settings.json");
        var welcome = Path.Combine(folder, "welcome.seen");
        var store = new PreferenceStore(path);
        Preferences prefs;
        string? error = null;
        try { prefs = store.Read(); }
        catch (Exception e) { prefs = new(); error = e.Message; }
        RenderOptions.ProcessRenderMode = prefs.LowResourceMode ? RenderMode.SoftwareOnly : RenderMode.Default;
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        using var tray = new TrayHost(store, prefs);
        var waiter = ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
            app.Dispatcher.InvokeAsync(() => tray.Configure(false)), null, -1, false);
        app.Startup += (_, _) =>
        {
            tray.Start(error);
            bool firstLaunch = !File.Exists(path) && !File.Exists(welcome);
            if (firstLaunch || Array.Exists(args, a => a == "--settings")) tray.Configure(false);
            if (firstLaunch)
            {
                try
                {
                    Directory.CreateDirectory(folder);
                    using var marker = File.Open(welcome, FileMode.CreateNew, FileAccess.Write);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        };
        app.Run();
        waiter.Unregister(null);
    }
}

internal sealed partial class TrayHost : IDisposable
{
    private readonly PreferenceStore store;
    private Preferences prefs;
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

    public TrayHost(PreferenceStore store, Preferences initial)
    {
        this.store = store;
        prefs = initial;
        releaseFrames.Tick += (_, _) =>
        {
            releaseFrames.Stop();
            // Closed full-screen WPF windows can retain large native bitmaps
            // even when the managed heap is small enough to defer collection.
            if (!busy) GC.Collect(2, GCCollectionMode.Forced, blocking: false);
        };
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.Text = "Win SnipMark";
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
        updateItem = Add("检查更新", ShowUpdates);
        updateTimer.Tick += CheckWhenIdle;
        updateTimer.IsEnabled = initial.CheckForUpdates;
        Add("关于 Win SnipMark", () => new AboutWindow(keys.ActiveCapture, keys.ActiveOcr).ShowDialog());
        startup = Add("开机启动", () => startupToggle());
        void startupToggle()
        {
            Hotkeys.AutoStart = !Hotkeys.AutoStart;
            Refresh();
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        Add("退出", () => Application.Current.Shutdown());
        tray.DoubleClick += (_, _) => Request(false);
        tray.BalloonTipClicked += (_, _) =>
        {
            if (updateBalloon) ShowUpdates();
            else Configure(false);
        };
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

    public void Start(string? readError)
    {
        tray.Visible = true;
        var message = readError == null ? "" : "无法读取设置，已临时使用默认值。" + readError;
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

    private void Warn(string message)
    {
        updateBalloon = false;
        tray.ShowBalloonTip(4000, "Win SnipMark", message, Forms.ToolTipIcon.Warning);
    }

    private void Refresh()
    {
        capture.ShortcutKeyDisplayString = keys.ActiveCapture;
        ocr.ShortcutKeyDisplayString = keys.ActiveOcr;
        tray.Text = $"Win SnipMark  ·  截屏 {keys.ActiveCapture}  ·  识别 {keys.ActiveOcr}";
        startup.Checked = Hotkeys.AutoStart;
    }

    public void Configure(bool history)
    {
        if (busy) return;
        if (settings != null) { settings.Switch(history); settings.Activate(); return; }
        settings = new PreferencesWindow(prefs, history, (next, autostart) =>
        {
            var previous = Hotkeys.AutoStart;
            next.LastUpdateCheckUtc = prefs.LastUpdateCheckUtc;
            next.CaptureKey = Hotkeys.Normalize(next.CaptureKey);
            next.OcrKey = Hotkeys.Normalize(next.OcrKey);
            keys.Rebind(next.CaptureKey, next.OcrKey);
            bool startupChanged = false;
            try
            {
                if (previous != autostart)
                {
                    Hotkeys.AutoStart = autostart;
                    startupChanged = true;
                }
                store.Write(next);
            }
            catch
            {
                if (startupChanged) Hotkeys.AutoStart = previous;
                keys.Rebind(prefs.CaptureKey, prefs.OcrKey);
                throw;
            }
            prefs = next;
            updateTimer.IsEnabled = prefs.CheckForUpdates;
            if (!prefs.CheckForUpdates && updateWindow == null) pendingCheck?.Cancel();
            Refresh();
        }, keys.ActiveCapture, keys.ActiveOcr);
        settings.Closed += (_, _) => settings = null;
        settings.Show();
    }

    private EditorWindow? SelectRegion(bool recognize)
    {
        var picker = new SelectionWindow(prefs.Magnifier, prefs.Animate);
        if (picker.ShowDialog() != true || picker.Result == null) return null;
        return new EditorWindow(picker.Result, picker.BackgroundFrame, picker.DesktopBounds,
            picker.SelectedBounds, prefs, recognize);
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
                    var editor = SelectRegion(recognize);
                    if (editor == null) break;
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
        updateTimer.Stop();
        pendingCheck?.Cancel();
        releaseFrames.Stop();
        tray.Visible = false;
        keys.Dispose();
        tray.Icon?.Dispose();
        tray.Dispose();
        menu.Dispose();
    }
}
