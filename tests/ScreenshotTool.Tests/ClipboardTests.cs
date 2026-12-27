using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.App;
using ScreenshotTool.Windows;
using Xunit;
using ComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace ScreenshotTool.Tests;

public class ClipboardTests
{
    // Read only from our own in-memory data object. No system clipboard calls.
    private static Task OnSta(Action test)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { test(); done.SetResult(); }
            catch (Exception ex) { done.SetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static BitmapSource Sample(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)(i / 4 * 31);
            pixels[i + 1] = (byte)(i / width * 47);
            pixels[i + 2] = (byte)(255 - i / 4);
            // Like a GDI screen capture, Bgr32 has an unused fourth byte.
        }
        return BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, width * 4);
    }

    private static byte[] Bgr24(BitmapSource image)
    {
        int stride = image.PixelWidth * 3;
        var data = new byte[stride * image.PixelHeight];
        new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0).CopyPixels(data, stride, 0);
        return data;
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(5, 3)]
    [InlineData(12, 17)]
    public Task DirectCaptureKeepsEveryPixelAcrossClipboardFormats(int width, int height) => OnSta(() =>
    {
        var image = new CroppedBitmap(Sample(width + 4, height + 4), new Int32Rect(2, 2, width, height));
        ImageOutput.WithClipboardData(image, data => CheckFormats(image, data));
    });

    [Fact]
    public Task EditedPixelsMatchWhileSelectionHandlesStayOffClipboard() => OnSta(() =>
    {
        var canvas = new EditSurface(Sample(141, 125)) { Tool = "mosaic", ViewScale = .5 };
        canvas.StartGesture(new Point(35, 36));
        canvas.EndGesture(new Point(85, 90));
        canvas.Rotate();
        canvas.Tool = "select";
        canvas.StartGesture(new Point(60, 50));
        canvas.EndGesture(new Point(60, 50));
        Assert.True(canvas.HasSelection);
        var image = canvas.Export();
        ImageOutput.WithClipboardData(image, data => CheckFormats(image, data));
    });

    private static void CheckFormats(BitmapSource expected, DataObject data)
    {
        Assert.False(data.ContainsText());
        var bitmap = Assert.IsAssignableFrom<BitmapSource>(data.GetImage());
        Assert.Equal(PixelFormats.Bgr24, bitmap.Format);
        Assert.Equal((expected.PixelWidth, expected.PixelHeight), (bitmap.PixelWidth, bitmap.PixelHeight));
        var source = Bgr24(expected);
        Assert.Equal(source, Bgr24(bitmap));
        var oleBitmap = new FORMATETC
        {
            cfFormat = 2,
            tymed = TYMED.TYMED_GDI, // CF_BITMAP
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1
        };
        Assert.Equal(0, ((ComDataObject)data).QueryGetData(ref oleBitmap));
        var png = ReadPayload(data, DataFormats.GetDataFormat("PNG").Id);
        using var stream = new MemoryStream(png);
        var decoded = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((expected.PixelWidth, expected.PixelHeight), (decoded.PixelWidth, decoded.PixelHeight));
        Assert.Equal(source, Bgr24(decoded));
        var dib = ReadPayload(data, 8); // CF_DIB
        Assert.Equal(40, BitConverter.ToInt32(dib)); // BITMAPINFOHEADER, no file header
        Assert.Equal(expected.PixelWidth, BitConverter.ToInt32(dib, 4));
        Assert.Equal(expected.PixelHeight, BitConverter.ToInt32(dib, 8)); // bottom-up
        Assert.Equal(24, BitConverter.ToInt16(dib, 14));
        Assert.Equal(0, BitConverter.ToInt32(dib, 16)); // uncompressed
        int rowBytes = 3 * expected.PixelWidth;
        int stride = (rowBytes + 3) & ~3;
        for (int y = 0; y < expected.PixelHeight; y++)
        {
            int offset = 40 + (expected.PixelHeight - 1 - y) * stride;
            Assert.Equal(source.AsSpan(y * rowBytes, rowBytes), dib.AsSpan(offset, rowBytes));
        }
    }

    private static byte[] ReadPayload(ComDataObject data, int format)
    {
        var descriptor = new FORMATETC
        {
            cfFormat = unchecked((short)format),
            tymed = TYMED.TYMED_HGLOBAL,
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = -1
        };
        Assert.True(data.QueryGetData(ref descriptor) == 0, $"Missing format {format}");
        data.GetData(ref descriptor, out var medium);
        try
        {
            var memory = medium.unionmember;
            var bytes = new byte[(int)GlobalSize(memory)];
            var pointer = GlobalLock(memory);
            Assert.NotEqual(IntPtr.Zero, pointer);
            try { Marshal.Copy(pointer, bytes, 0, bytes.Length); }
            finally { GlobalUnlock(memory); }
            return bytes;
        }
        finally { ReleaseStgMedium(ref medium); }
    }

    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
}
