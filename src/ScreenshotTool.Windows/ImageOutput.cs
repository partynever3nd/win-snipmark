using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;
using SkiaSharp;

[assembly: InternalsVisibleTo("ScreenshotTool.Tests")]

namespace ScreenshotTool.Windows;

public static class ImageOutput
{
    public static string Save(BitmapSource image, Preferences prefs)
    {
        // Render completely before creating the destination, and never overwrite an existing file.
        var ext = prefs.Format.ToLowerInvariant();
        var stem = prefs.FileStem(DateTime.Now);
        using var bytes = Encode(image, ext);
        Directory.CreateDirectory(prefs.Folder);
        for (int n = 0; n < 10000; n++)
        {
            var name = stem + (n == 0 ? "" : $"_{n}") + "." + ext;
            var file = Path.Combine(prefs.Folder, name);
            FileStream stream;
            try { stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None); }
            catch (IOException) when (File.Exists(file)) { continue; }
            try
            {
                using (stream) bytes.WriteTo(stream);
                return file;
            }
            catch { File.Delete(file); throw; }
        }
        throw new IOException("同名文件过多，请调整命名规则。");
    }

    public static MemoryStream Encode(BitmapSource image, string ext)
    {
        var buffer = new MemoryStream();
        if (ext == "webp")
        {
            var pixels = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            using var bitmap = new SKBitmap(image.PixelWidth, image.PixelHeight,
                SKColorType.Bgra8888, SKAlphaType.Unpremul);
            pixels.CopyPixels(Int32Rect.Empty, bitmap.GetPixels(), bitmap.ByteCount, bitmap.RowBytes);
            using var encoded = bitmap.Encode(SKEncodedImageFormat.Webp, 100)
                ?? throw new IOException("WebP 编码失败");
            encoded.SaveTo(buffer);
        }
        else
        {
            BitmapEncoder encoder = ext switch
            {
                "png" => new PngBitmapEncoder(),
                "jpg" => new JpegBitmapEncoder { QualityLevel = 95 },
                _ => throw new ArgumentException("不支持的图片格式")
            };
            encoder.Frames.Add(BitmapFrame.Create(image));
            encoder.Save(buffer);
        }
        buffer.Position = 0;
        return buffer;
    }

    public static void Copy(BitmapSource image) =>
        WithClipboardData(image, data => Clipboard.SetDataObject(data, true));

    internal static void WithClipboardData(BitmapSource image, Action<DataObject> publish)
    {
        // WPF SetImage advertises CF_BITMAP but not CF_DIB to native OLE clients.
        var bitmap = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var data = new DataObject();
        using var png = Encode(image, "png");
        data.SetData("PNG", png);
        data.SetImage(bitmap);
        using var dib = EncodeDib(bitmap);
        data.SetData(DataFormats.Dib, dib, false);
        publish(data);
    }

    private static MemoryStream EncodeDib(BitmapSource bitmap)
    {
        // CF_DIB starts at BITMAPINFOHEADER. Let WIC handle scanline order
        // and DWORD padding, then expose its bytes without the BMP file header.
        const int fileHeader = 14, infoHeader = 40;
        int stride = checked((bitmap.PixelWidth * 3 + 3) & ~3);
        using var bmp = new MemoryStream(checked(fileHeader + infoHeader + stride * bitmap.PixelHeight));
        var encoder = new BmpBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(bmp);
        return new MemoryStream(bmp.GetBuffer(), fileHeader, (int)bmp.Length - fileHeader, false);
    }
}
