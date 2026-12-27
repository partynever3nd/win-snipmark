using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ScreenshotTool.Windows;

/// <summary>One immutable frame for selection, magnification and extraction.</summary>
public static class CaptureDesktop
{
    private const int VirtualX = 76, VirtualY = 77, VirtualWidth = 78, VirtualHeight = 79;
    private const uint SrcCopy = 0x00CC0020, CaptureBlt = 0x40000000;

    public static (BitmapSource Frame, Int32Rect Bounds) Freeze()
    {
        // Wait for any previously dismissed screenshot UI to leave the desktop.
        DwmFlush();
        var rect = new Int32Rect(GetSystemMetrics(VirtualX), GetSystemMetrics(VirtualY),
                                 GetSystemMetrics(VirtualWidth), GetSystemMetrics(VirtualHeight));
        int stride = checked(rect.Width * 4);
        int bytes = checked(stride * rect.Height);
        if (bytes <= 0) throw new InvalidOperationException("无法读取屏幕尺寸。");

        var info = new BitmapInfoHeader
        {
            Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
            Width = rect.Width,
            Height = -rect.Height, // top-down DIB
            Planes = 1,
            BitCount = 32
        };
        nint screen = GetDC(0);
        if (screen == 0) throw new InvalidOperationException("无法访问当前桌面。");
        nint destination = 0, bitmap = 0, previous = 0;
        try
        {
            destination = CreateCompatibleDC(screen);
            if (destination == 0) throw new Win32Exception();
            bitmap = CreateDIBSection(screen, ref info, 0, out nint bits, 0, 0);
            if (bitmap == 0 || bits == 0) throw new Win32Exception();
            previous = SelectObject(destination, bitmap);
            if (previous == 0) throw new Win32Exception();
            if (!BitBlt(destination, 0, 0, rect.Width, rect.Height, screen,
                        rect.X, rect.Y, SrcCopy | CaptureBlt))
                throw new Win32Exception();
            GdiFlush();
            // Bgr32 ignores undefined alpha bytes from the screen DC. BitmapSource.Create
            // copies the unmanaged buffer, so no GDI objects are retained by the editor.
            BitmapSource frame = BitmapSource.Create(rect.Width, rect.Height, 96, 96,
                PixelFormats.Bgr32, null, bits, bytes, stride);
            frame.Freeze();
            return (frame, rect);
        }
        finally
        {
            if (previous != 0) SelectObject(destination, previous);
            if (bitmap != 0) DeleteObject(bitmap);
            if (destination != 0) DeleteDC(destination);
            ReleaseDC(0, screen);
        }
    }

    public static BitmapSource Extract(BitmapSource frame, Int32Rect desktop, Int32Rect selection)
    {
        var local = new Int32Rect(selection.X - desktop.X, selection.Y - desktop.Y,
                                  selection.Width, selection.Height);
        if (local.X < 0 || local.Y < 0 || local.Width <= 0 || local.Height <= 0 ||
            local.Width > frame.PixelWidth - local.X || local.Height > frame.PixelHeight - local.Y)
            throw new ArgumentOutOfRangeException(nameof(selection));

        // A CroppedBitmap retains its full desktop source. Materialize only small
        // selections; for nearly full-screen selections avoid a second large copy.
        BitmapSource result = new CroppedBitmap(frame, local);
        if ((long)local.Width * local.Height * 2 <= (long)frame.PixelWidth * frame.PixelHeight)
            result = new WriteableBitmap(result);
        result.Freeze();
        return result;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, SizeImage;
        public int XPelsPerMeter, YPelsPerMeter;
        public uint ClrUsed, ClrImportant;
    }

    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern nint CreateDIBSection(
        nint dc, ref BitmapInfoHeader info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool BitBlt(
        nint dest, int x, int y, int width, int height, nint src, int srcX, int srcY, uint operation);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
