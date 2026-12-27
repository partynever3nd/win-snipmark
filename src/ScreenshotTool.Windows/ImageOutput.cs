using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Core;
using SkiaSharp;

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

    public static void Copy(BitmapSource image)
    {
        // Send a flattened 24-bit DIB for Windows apps, plus PNG for clients that prefer it.
        var data = new DataObject();
        using var png = Encode(image, "png");
        data.SetData("PNG", png);
        data.SetImage(new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0));
        Clipboard.SetDataObject(data, true);
    }
}
