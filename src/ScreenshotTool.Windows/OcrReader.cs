using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace ScreenshotTool.Windows;

/// <summary>Bounds are in the exported image's pixel space, independent of view zoom and DPI.</summary>
public sealed record RecognizedWord(string Text, Rect Bounds, int Line);

public static class OcrReader
{
    public static Task<IReadOnlyList<RecognizedWord>> ReadAsync(BitmapSource image, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var snapshot = image.IsFrozen ? image : (BitmapSource)image.GetAsFrozen();
        return Task.Run(() => RecognizeAsync(snapshot, token), token);
    }

    private static async Task<IReadOnlyList<RecognizedWord>> RecognizeAsync(BitmapSource source, CancellationToken token)
    {
        var languages = OcrEngine.AvailableRecognizerLanguages;
        var zh = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase))
                 ?? languages.FirstOrDefault(l => l.LanguageTag.StartsWith("zh-", StringComparison.OrdinalIgnoreCase));
        var en = languages.FirstOrDefault(l => l.LanguageTag.StartsWith("en-", StringComparison.OrdinalIgnoreCase));
        var chinese = zh == null ? null : OcrEngine.TryCreateFromLanguage(zh);
        var english = en == null ? null : OcrEngine.TryCreateFromLanguage(en);
        var engine = chinese ?? english ?? OcrEngine.TryCreateFromUserProfileLanguages()
            ?? throw new InvalidOperationException("请先在 Windows 语言选项中安装中文或英文的光学字符识别组件。");

        // Leave headroom for a margin, including on long thin selections. Enlargement
        // helps the Simplified Chinese recognizer with small UI type.
        const int pad = 16;
        int longest = Math.Max(source.PixelWidth, source.PixelHeight);
        double scale = Math.Min(longest < 1500 ? 1.6 : 1.0,
            (OcrEngine.MaxImageDimension - 2.0 * pad) / longest);
        BitmapSource scaled = scale == 1 ? source : new TransformedBitmap(source, new ScaleTransform(scale, scale));
        int width = scaled.PixelWidth + 2 * pad;
        int height = scaled.PixelHeight + 2 * pad;
        var gray = new FormatConvertedBitmap(scaled, PixelFormats.Gray8, null, 0);
        var pixels = new byte[checked(width * height)];
        Array.Fill(pixels, (byte)255);
        gray.CopyPixels(Int32Rect.Empty, pixels, width, pad * width + pad);
        PrepareContrast(pixels, width, height, pad, token);
        token.ThrowIfCancellationRequested();
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(
            CryptographicBuffer.CreateFromByteArray(pixels), BitmapPixelFormat.Gray8, width, height);
        double mapX = (double)source.PixelWidth / scaled.PixelWidth;
        double mapY = (double)source.PixelHeight / scaled.PixelHeight;
        async Task<List<RecognizedWord>> Scan(OcrEngine reader)
        {
            var result = await reader.RecognizeAsync(bitmap).AsTask(token).ConfigureAwait(false);
            var items = new List<RecognizedWord>();
            int line = 0;
            foreach (var row in result.Lines)
            {
                foreach (var word in row.Words)
                {
                    var r = word.BoundingRect;
                    var bounds = new Rect((r.X - pad) * mapX, (r.Y - pad) * mapY, r.Width * mapX, r.Height * mapY);
                    bounds.Intersect(new Rect(0, 0, source.PixelWidth, source.PixelHeight));
                    if (!bounds.IsEmpty && bounds.Width > 0 && bounds.Height > 0 && !string.IsNullOrWhiteSpace(word.Text))
                        items.Add(new RecognizedWord(word.Text, bounds, line));
                }
                line++;
            }
            return items;
        }
        var words = await Scan(engine).ConfigureAwait(false);
        if (chinese == null || english == null) return words;
        token.ThrowIfCancellationRequested();
        // Windows often mistakes Latin UI strings for similar Han characters.
        // Keep CJK positions, preferring Latin results only for matching ASCII runs.
        var englishWords = await Scan(english).ConfigureAwait(false);
        if (words.Count == 0) return englishWords;
        MergeLatin(words, englishWords);
        return words;
    }

    // Only adjust the disposable OCR buffer. Keep the white recognition margin
    // and the original pixels used by the editor and image clipboard untouched.
    internal static void PrepareContrast(byte[] pixels, int width, int height, int pad, CancellationToken token)
    {
        Span<int> bins = stackalloc int[256];
        bins.Clear();
        for (int y = pad; y < height - pad; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = y * width + pad; i < (y + 1) * width - pad; i++) bins[pixels[i]]++;
        }
        int count = (width - 2 * pad) * (height - 2 * pad);
        int low = 0, high = 255, median = 0;
        int trim = count / 1000;
        while (low < 255 && (trim -= bins[low]) >= 0) low++;
        trim = count / 1000;
        while (high > 0 && (trim -= bins[high]) >= 0) high--;
        int half = count / 2;
        while (median < 255 && (half -= bins[median]) >= 0) median++;
        bool invert = median < 100;
        if (high - low < 32 || high - low > 220) { low = 0; high = 255; }
        if (!invert && low == 0 && high == 255) return;
        Span<byte> map = stackalloc byte[256];
        for (int i = 0; i < 256; i++)
        {
            var value = Math.Clamp((i - low) * 255 / (high - low), 0, 255);
            map[i] = (byte)(invert ? 255 - value : value);
        }
        for (int y = pad; y < height - pad; y++)
        {
            token.ThrowIfCancellationRequested();
            for (int i = y * width + pad; i < (y + 1) * width - pad; i++) pixels[i] = map[pixels[i]];
        }
    }

    private static void MergeLatin(List<RecognizedWord> words, List<RecognizedWord> latin)
    {
        // Bucket by row so a large screen does not incur a full pairwise scan.
        var byRow = latin.ToLookup(w => (int)((w.Bounds.Top + w.Bounds.Height / 2) / 32));
        for (int i = 0; i < words.Count; i++)
        {
            var first = words[i];
            if (!char.IsAsciiLetterOrDigit(first.Text[0])) continue;
            var r = first.Bounds;
            var bucket = (int)((r.Top + r.Height / 2) / 32);
            var row = byRow[bucket].Concat(byRow[bucket - 1]).Concat(byRow[bucket + 1]);
            var match = row.FirstOrDefault(w => Math.Abs(w.Bounds.Left - r.Left) < 3
                && Math.Abs(w.Bounds.Top - r.Top) < 3
                && w.Text.All(char.IsAscii) && w.Text.Any(char.IsAsciiLetterOrDigit));
            if (match == null) continue;
            int last = i;
            while (last + 1 < words.Count && words[last + 1].Line == first.Line
                && words[last + 1].Bounds.Right <= match.Bounds.Right + 2)
                last++;
            if (Math.Abs(words[last].Bounds.Right - match.Bounds.Right) > 3) continue;
            words[i] = match with { Line = first.Line };
            words.RemoveRange(i + 1, last - i);
        }
    }

    public static string JoinWords(IEnumerable<RecognizedWord> words)
    {
        var text = new StringBuilder();
        RecognizedWord? previous = null;
        foreach (var word in words)
        {
            if (previous != null)
            {
                if (previous.Line != word.Line) text.AppendLine();
                else if (NeedsSpace(previous.Text[^1], word.Text[0])) text.Append(' ');
            }
            text.Append(word.Text);
            previous = word;
        }
        return text.ToString();
    }

    private static bool NeedsSpace(char left, char right)
    {
        if ("，。？！、：；）】”’.,?!:;)]}".Contains(right) || "（【“‘([{".Contains(left)) return false;
        return left < 0x2e80 || right < 0x2e80;
    }
}
