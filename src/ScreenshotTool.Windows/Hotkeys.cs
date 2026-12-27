using System;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace ScreenshotTool.Windows;

public sealed class Hotkeys : IDisposable
{
    private readonly HwndSource source = new(new HwndSourceParameters("ScreenshotTool.Hotkeys")
    { ParentWindow = new IntPtr(-3), Width = 0, Height = 0, WindowStyle = 0 });
    private readonly string[] registered = ["", ""];
    public string ActiveCapture => registered[0].Length == 0 ? "未注册" : registered[0];
    public string ActiveOcr => registered[1].Length == 0 ? "未注册" : registered[1];
    public event Action<bool>? Requested;
    public Hotkeys() => source.AddHook(Receive);

    private IntPtr Receive(IntPtr hwnd, int msg, IntPtr w, IntPtr l, ref bool handled)
    {
        if (msg == 0x0312)
        {
            handled = true;
            Requested?.Invoke(w.ToInt32() == 2);
        }
        return IntPtr.Zero;
    }

    public static string Normalize(string value)
    {
        var gesture = Parse(value);
        return new KeyGestureConverter().ConvertToInvariantString(gesture)!;
    }

    private static KeyGesture Parse(string s)
    {
        if (new KeyGestureConverter().ConvertFromInvariantString(s.Trim()) is not KeyGesture g ||
            g.Key == Key.None || g.Modifiers == ModifierKeys.None && (g.Key < Key.F1 || g.Key > Key.F24))
            throw new ArgumentException("请输入组合键，如 Ctrl+Shift+A 或 F8。");
        return g;
    }

    public bool Bind(int slot, string value)
    {
        if (registered[slot] == value && value.Length > 0) return true;
        var g = Parse(value);
        if (!RegisterHotKey(source.Handle, slot + 1, (uint)g.Modifiers | 0x4000,
                (uint)KeyInterop.VirtualKeyFromKey(g.Key))) return false;
        registered[slot] = value;
        return true;
    }

    // Keep a conflicting default usable without taking over another app's shortcut.
    public string BindCapture(string preferred, string ocr)
    {
        if (Bind(0, preferred)) return preferred;
        if (preferred == "Alt+A")
            foreach (var alternative in new[] { "Ctrl+Alt+A", "Ctrl+Shift+F8" })
                if (alternative != ocr && Bind(0, alternative)) return alternative;
        return "";
    }

    public void Rebind(string capture, string ocr)
    {
        string[] next = [Normalize(capture), Normalize(ocr)];
        if (next[0] == next[1]) throw new ArgumentException("两个快捷键不能相同。");
        var old = (string[])registered.Clone();
        Clear();
        for (int i = 0; i < 2; i++)
        {
            if (Bind(i, next[i])) continue;
            Clear();
            for (int j = 0; j < 2; j++) if (old[j].Length > 0) Bind(j, old[j]);
            throw new InvalidOperationException($"{next[i]} 已被占用，请换一个组合键。");
        }
    }

    private void Clear()
    {
        for (int i = 0; i < 2; i++)
        {
            UnregisterHotKey(source.Handle, i + 1);
            registered[i] = "";
        }
    }

    public void Dispose() { Clear(); source.Dispose(); }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint mods, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    internal static bool OwnsStartup(string? command, string executable) =>
        string.Equals(command, executable, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "\"" + executable + "\"", StringComparison.OrdinalIgnoreCase);

    public static bool AutoStart
    {
        get => OwnsStartup(Registry.GetValue(@"HKEY_CURRENT_USER\" + RunKey, "ScreenshotTool", null) as string, Environment.ProcessPath!);
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (key.GetValue("ScreenshotTool") is { } current && !OwnsStartup(current as string, Environment.ProcessPath!))
                throw new InvalidOperationException("启动项已指向其他程序或另一份 Win SnipMark，请先在原程序中关闭开机启动。");
            if (value) key.SetValue("ScreenshotTool", "\"" + Environment.ProcessPath + "\"");
            else key.DeleteValue("ScreenshotTool", false);
        }
    }
}
