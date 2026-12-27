using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;

namespace ScreenshotTool.App;

/// <summary>One full virtual-desktop HWND. All pointer positions are physical pixels.</summary>
public sealed class SelectionWindow : Window
{
    public BitmapSource? Result { get; private set; }
    public BitmapSource BackgroundFrame { get; }
    public Int32Rect DesktopBounds { get; }
    public Int32Rect SelectedBounds { get; private set; }

    private readonly SelectionGesture gesture;
    private readonly SelectionOverlay overlay;
    private nint monitor;
    private bool closing;

    public SelectionWindow(bool magnifier, bool animations)
    {
        (BackgroundFrame, DesktopBounds) = CaptureDesktop.Freeze();
        var d = DesktopBounds;
        gesture = new SelectionGesture(new SelectionArea(d.X, d.Y, d.Width, d.Height));
        overlay = new SelectionOverlay(BackgroundFrame, d, magnifier, animations);

        Title = "截取区域";
        InputMethod.SetIsInputMethodEnabled(this, false);
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Topmost = true;
        Cursor = Cursors.None;
        ForceCursor = true;
        Background = Brushes.Black;
        var preview = new Image { Source = BackgroundFrame, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(preview, BitmapScalingMode.NearestNeighbor);
        Content = new Grid { Children = { preview, overlay } };
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(WindowMessages);
            int squareCorners = 1;
            DwmSetWindowAttribute(handle, 33, ref squareCorners, sizeof(int));
            CoverDesktop();
        };
        Loaded += (_, _) =>
        {
            CoverDesktop();
            Activate();
            UpdatePointer();
        };
        Closed += (_, _) =>
        {
            closing = true;
            if (IsMouseCaptured) ReleaseMouseCapture();
        };
    }

    private void CoverDesktop()
    {
        if (closing) return;
        var d = DesktopBounds;
        // Do not convert the whole desktop with the primary monitor's DPI.
        SetWindowPos(new WindowInteropHelper(this).Handle, -1, d.X, d.Y, d.Width, d.Height, 0);
    }

    private nint WindowMessages(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int DisplayChanged = 0x007E, DpiChanged = 0x02E0;
        if (message == DisplayChanged)
            Dispatcher.InvokeAsync(() => { if (!closing) Close(); });
        if (message == DpiChanged)
            Dispatcher.InvokeAsync(() =>
            {
                if (closing) return;
                monitor = 0;
                CoverDesktop();
                UpdatePointer();
            });
        return 0;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (GetPhysicalCursorPos(out var pos) && CaptureMouse())
        {
            gesture.Start(pos.X, pos.Y);
            UpdatePointer();
        }
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) => UpdatePointer();

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        if (gesture.Dragging)
        {
            gesture.Cancel();
            UpdatePointer();
        }
        base.OnLostMouseCapture(e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!gesture.Dragging) return;
        e.Handled = true;
        UpdatePointer();
        var selection = gesture.Finish();
        ReleaseMouseCapture();
        if (selection.IsEmpty)
        {
            UpdatePointer();
            return;
        }
        SelectedBounds = new Int32Rect(selection.X, selection.Y, selection.Width, selection.Height);
        Result = CaptureDesktop.Extract(BackgroundFrame, DesktopBounds, SelectedBounds);
        DialogResult = true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
        else if (e.Key is Key.LeftShift or Key.RightShift or Key.Space)
        {
            if (!e.IsRepeat) UpdatePointer();
            e.Handled = true;
        }
    }

    protected override void OnPreviewKeyUp(KeyEventArgs e)
    {
        if (e.Key is Key.LeftShift or Key.RightShift or Key.Space)
        {
            UpdatePointer();
            e.Handled = true;
        }
    }

    private void UpdatePointer()
    {
        if (closing || !GetPhysicalCursorPos(out var pos)) return;
        nint current = MonitorFromPoint(pos, 2); // MONITOR_DEFAULTTONEAREST
        if (current != monitor)
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (GetMonitorInfo(current, ref info))
            {
                monitor = current;
                var r = info.Bounds;
                double scale = GetDpiForMonitor(current, 0, out uint dpi, out _) == 0 ? dpi / 96d : 1;
                overlay.SetMonitor(new Rect(r.Left - DesktopBounds.X, r.Top - DesktopBounds.Y,
                                             r.Right - r.Left, r.Bottom - r.Top), scale);
            }
        }
        gesture.Update(pos.X, pos.Y, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),
                       Keyboard.IsKeyDown(Key.Space));
        overlay.Move(pos.X, pos.Y, gesture);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Bounds, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern bool GetPhysicalCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(
        nint window, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        nint window, int attribute, ref int value, int size);
}
