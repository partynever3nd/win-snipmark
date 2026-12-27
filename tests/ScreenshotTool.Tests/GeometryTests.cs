using System.Windows;
using Xunit;

namespace ScreenshotTool.Tests;

public class GeometryTests
{
    [Fact]
    public void ReversedDragProducesPositiveWidth()
    {
        var box = new Rect(new Point(800, 600), new Point(0, 0));
        Assert.Equal(800, box.Width);
        Assert.Equal(600, box.Height);
    }
}
