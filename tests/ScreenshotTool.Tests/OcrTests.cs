using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenshotTool.Windows;
using Xunit;

namespace ScreenshotTool.Tests;

public class OcrTests
{
    [Fact]
    public void JoinsChineseCharactersAndPreservesEnglishWordBreaks()
    {
        var words = new[] { "截", "图", "测", "试", "Test", "2026", "!" }
            .Select(t => new RecognizedWord(t, Rect.Empty, 0))
            .Append(new RecognizedWord("第二行", Rect.Empty, 1));
        Assert.Equal("截图测试 Test 2026!" + Environment.NewLine + "第二行", OcrReader.JoinWords(words));
    }

    [Fact]
    public async Task CancelledRequestNeverStartsRecognition()
    {
        var image = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Gray8, null, new byte[] { 255 }, 1);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => OcrReader.ReadAsync(image, new CancellationToken(true)));
    }

    [Fact]
    [Trait("Category", "WindowsOcr")]
    public async Task ReadsMixedSampleAndMapsTestBackToImagePixels()
    {
        // Local integration test. Requires Windows simplified Chinese and English OCR resources.
        var completion = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sta = new Thread(() =>
        {
            try
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 420, 88));
                    dc.DrawText(new FormattedText("截图测试 Test 2026!", CultureInfo.GetCultureInfo("zh-CN"),
                        FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), 28, Brushes.Black, 1),
                        new Point(16, 16));
                }
                var image = new RenderTargetBitmap(420, 88, 96, 96, PixelFormats.Pbgra32);
                image.Render(visual);
                image.Freeze();
                completion.SetResult(image);
            }
            catch (Exception ex) { completion.SetException(ex); }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        var words = await OcrReader.ReadAsync(await completion.Task, CancellationToken.None);
        Assert.Equal("截图测试 Test 2026!", OcrReader.JoinWords(words));
        var test = Assert.Single(words, word => word.Text == "Test");
        Assert.True(test.Bounds.Contains(new Point(160, 33)), test.Bounds.ToString());
        Assert.All(words, word => Assert.True(new Rect(0, 0, 420, 88).Contains(word.Bounds)));
    }
}
