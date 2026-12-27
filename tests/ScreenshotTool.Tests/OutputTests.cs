using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.App;
using ScreenshotTool.Core;
using ScreenshotTool.Windows;
using SkiaSharp;
using Xunit;

namespace ScreenshotTool.Tests;

public class OutputTests
{
    // Restrict all test files to a fresh workspace subdirectory. No real clipboard,
    // hotkey registration, settings, startup keys, or screenshots are touched.
    private static void InScratchFolder(Action<string> test)
    {
        DirectoryInfo? root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "Directory.Build.props")))
            root = root.Parent;
        if (root == null) throw new DirectoryNotFoundException("Workspace root not found.");
        string folder = Path.Combine(root.FullName, "artifacts", "OutputTests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try { test(folder); }
        finally
        {
            foreach (var file in Directory.EnumerateFiles(folder)) File.Delete(file);
            Directory.Delete(folder);
        }
    }

    private static Task OnSta(Action test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { test(); completion.SetResult(); }
            catch (Exception ex) { completion.SetException(ex); }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return completion.Task;
    }

    // The source is red on the left, blue on the right. Mark it, crop centrally,
    // and rotate clockwise. The export must be red above blue, with a green mark.
    private static BitmapSource EditedImage()
    {
        const int width = 120, height = 64;
        var samples = new byte[width * height * 4];
        for (var i = 0; i < width * height; i++)
        {
            samples[i * 4 + (i % width < width / 2 ? 2 : 0)] = 255;
            samples[i * 4 + 3] = 255;
        }
        var source = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, samples, width * 4);
        var canvas = new EditSurface(source)
        {
            Tool = "rectangle",
            Ink = Colors.Lime,
            Filled = true,
            ViewScale = 0.5
        };
        canvas.StartGesture(new Point(48, 20));
        canvas.EndGesture(new Point(72, 44));
        canvas.BeginCrop();
        canvas.SetCropRatio(1.5);
        canvas.ApplyCrop();
        canvas.Rotate();
        return canvas.Export();
    }

    [Theory]
    [InlineData("PNG", SKEncodedImageFormat.Png)]
    [InlineData("JPG", SKEncodedImageFormat.Jpeg)]
    [InlineData("WebP", SKEncodedImageFormat.Webp)]
    public Task SavedFilesDecodeToEditedPixels(string format, SKEncodedImageFormat codec) => OnSta(() =>
        InScratchFolder(folder =>
        {
            var settings = new Preferences { Folder = folder, Pattern = "Final", Format = format, AutoCopy = false };
            var file = ImageOutput.Save(EditedImage(), settings);
            Assert.Equal(Path.Combine(folder, "Final." + format.ToLowerInvariant()), file);
            using var decoder = SKCodec.Create(file);
            Assert.Equal(codec, decoder.EncodedFormat);
            using var bitmap = SKBitmap.Decode(file);
            Assert.Equal((64, 96), (bitmap.Width, bitmap.Height));
            // Sample the solid interior so JPEG compression at block edges is irrelevant.
            CheckColor(bitmap.GetPixel(32, 10), SKColors.Red);
            CheckColor(bitmap.GetPixel(32, 48), SKColors.Lime);
            CheckColor(bitmap.GetPixel(32, 86), SKColors.Blue);

            static void CheckColor(SKColor actual, SKColor expected)
            {
                Assert.InRange(Math.Abs(actual.Red - expected.Red), 0, 8);
                Assert.InRange(Math.Abs(actual.Green - expected.Green), 0, 8);
                Assert.InRange(Math.Abs(actual.Blue - expected.Blue), 0, 8);
                Assert.Equal(255, actual.Alpha);
            }
        }));

    [Fact]
    public Task ClipboardPngSourcePreservesEveryEditedPixel() => OnSta(() =>
    {
        var export = EditedImage();
        using var encoded = ImageOutput.Encode(export, "png");
        Assert.Equal(0, encoded.Position);
        var decoded = new PngBitmapDecoder(encoded, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((64, 96), (decoded.PixelWidth, decoded.PixelHeight));
        Assert.Equal(Pixels(export), Pixels(decoded));

        static byte[] Pixels(BitmapSource image)
        {
            var pixels = new byte[image.PixelWidth * image.PixelHeight * 4];
            new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0).CopyPixels(pixels, image.PixelWidth * 4, 0);
            return pixels;
        }
    });

    [Fact]
    public Task NamingCollisionPreservesExistingFiles() => OnSta(() => InScratchFolder(folder =>
    {
        var prefs = new Preferences { Pattern = "Result", Format = "PNG", Folder = folder };
        var original = Path.Combine(folder, "Result.png");
        File.WriteAllText(original, "keep");
        var source = EditedImage();
        Assert.Equal(Path.Combine(folder, "Result_1.png"), ImageOutput.Save(source, prefs));
        Assert.Equal(Path.Combine(folder, "Result_2.png"), ImageOutput.Save(source, prefs));
        Assert.Equal("keep", File.ReadAllText(original));
        Assert.Equal(3, Directory.GetFiles(folder).Length);
    }));

    [Fact]
    public void SettingsAndHistoryPersistAcrossIndependentReads() => InScratchFolder(folder =>
    {
        var path = Path.Combine(folder, "settings.json");
        var store = new PreferenceStore(path);
        var original = store.Read();
        Assert.True(original.AutoCopy);
        Assert.True(original.LowResourceMode);
        Assert.Empty(original.History);
        Assert.False(File.Exists(path));
        var prefs = new Preferences
        {
            CaptureKey = "Ctrl+Shift+A",
            OcrKey = "F8",
            Folder = folder,
            Pattern = "Test_{date}_{time}_{ms}",
            Format = "WebP",
            AutoCopy = false,
            Glass = false,
            LowResourceMode = false,
            Animate = false,
            Magnifier = false,
            Ink = "#FF2266CC",
            PenWidth = 12.5
        };
        prefs.Record("First.webp");
        prefs.Record("Second.webp");
        store.Write(prefs);
        prefs.Record("first.webp");
        store.Write(prefs);
        var saved = new PreferenceStore(path).Read();
        Assert.Equal("Ctrl+Shift+A", saved.CaptureKey);
        Assert.Equal("F8", saved.OcrKey);
        Assert.Equal(folder, saved.Folder);
        Assert.Equal("Test_20260809_100304_027", saved.FileStem(new DateTime(2026, 8, 9, 10, 3, 4, 27)));
        Assert.Equal("WebP", saved.Format);
        Assert.False(saved.AutoCopy);
        Assert.False(saved.LowResourceMode);
        Assert.False(saved.Glass);
        Assert.False(saved.Animate);
        Assert.False(saved.Magnifier);
        Assert.Equal("#FF2266CC", saved.Ink);
        Assert.Equal(12.5, saved.PenWidth);
        Assert.Equal(new[] { "first.webp", "Second.webp" }, saved.History);
        Assert.Single(Directory.GetFiles(folder));
    });

    [Theory]
    [InlineData("../outside")]
    [InlineData("bad:name")]
    [InlineData("unknown_{tag}")]
    [InlineData("trailing.")]
    public void InvalidFileNamePatternsAreRejected(string pattern)
    {
        var prefs = new Preferences { Pattern = pattern };
        Assert.Throws<ArgumentException>(() => prefs.FileStem(DateTime.Now));
    }

    [Theory]
    [InlineData(" alt+a ", "Alt+A")]
    [InlineData("Shift+Control+a", "Ctrl+Shift+A")]
    [InlineData("f8", "F8")]
    public void HotkeysHaveStableNormalizedValues(string raw, string expected)
    {
        Assert.Equal(expected, Hotkeys.Normalize(raw));
        Assert.Equal(expected, Hotkeys.Normalize(expected));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    public void IncompleteHotkeysAreRejected(string raw) =>
        Assert.Throws<ArgumentException>(() => Hotkeys.Normalize(raw));
}
