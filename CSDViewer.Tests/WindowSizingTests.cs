using System.Windows;

namespace CSDViewer.Tests;

public class WindowSizingTests
{
    private static readonly Size MinimumSize = new(ViewerSettings.MinimumWindowWidth, ViewerSettings.MinimumWindowHeight);

    [Theory]
    [InlineData(2000, 1000, 1280, 720)]
    [InlineData(1200, 1600, 718.3, 1004.4)]
    [InlineData(1000, 1000, 1280, 1040)]
    [InlineData(10, 10000, 600, 1004.4)]
    [InlineData(10000, 10, 1280, 400)]
    public void StartupUsesTheFullMonitorRatioAndCentersWithinTheWorkArea(
        double pageWidth, double pageHeight, double width, double height)
    {
        var monitorSize = new Size(1920, 1080);
        var workArea = new Rect(-1920, 40, 1920, 1040);

        Rect bounds = WindowSizing.StartupBounds(new Size(pageWidth, pageHeight), new Size(40, 100),
            MinimumSize, monitorSize, workArea);

        Assert.Equal(width, bounds.Width, 8);
        Assert.Equal(height, bounds.Height, 8);
        Assert.Equal(-960, bounds.X + bounds.Width / 2, 8);
        Assert.Equal(560, bounds.Y + bounds.Height / 2, 8);
        Assert.True(workArea.Contains(bounds));
    }

    [Fact]
    public void StartupFitsTheOtherAxisAfterClampingTheMonitorRatio()
    {
        var monitorSize = new Size(800, 1000);
        var workArea = new Rect(0, 0, 800, 750);
        var chrome = new Size(40, 100);

        Rect landscape = WindowSizing.StartupBounds(new Size(1600, 1000), chrome, MinimumSize, monitorSize, workArea);
        Rect portrait = WindowSizing.StartupBounds(new Size(900, 1000), chrome, MinimumSize, monitorSize, workArea);

        Assert.Equal(new Size(600, 450), landscape.Size);
        Assert.Equal(new Size(625, 750), portrait.Size);
    }

    [Theory]
    [InlineData(1, 24, 24)]
    [InlineData(2, 48, 40)]
    [InlineData(5, 100, 40)]
    [InlineData(6, 0, 0)]
    public void StartupCascadeAppliesToThePageSizedWindowAndWrapsWithinTheWorkArea(int index, double x, double y)
    {
        var workArea = new Rect(-2000, -900, 800, 480);

        Rect bounds = WindowSizing.StartupBounds(new Size(1200, 800), new Size(), MinimumSize,
            new Size(900, 600), workArea, index);

        Assert.Equal(new Rect(-1900 + x, -860 + y, 600, 400), bounds);
        Assert.True(workArea.Contains(bounds));
    }

    [Theory]
    [InlineData(120, 1168, 772)]
    [InlineData(-120, 941, 636)]
    public void WheelResizesTheViewportAroundTheWindowCenter(int delta, double width, double height)
    {
        var workArea = new Rect(0, 0, 1920, 1040);
        var center = new Point(960, 520);
        Size size = WindowSizing.GetWheelSize(new Size(1048, 700), new Size(1000, 600), MinimumSize, workArea.Size, delta);

        Rect bounds = WindowSizing.CenteredBounds(center, size, workArea);

        Assert.Equal(new Rect(center.X - width / 2, center.Y - height / 2, width, height), bounds);
    }

    [Fact]
    public void WheelEnlargementFitsTheCurrentMonitor()
    {
        var workArea = new Rect(-1280, 30, 1280, 770);
        Size size = WindowSizing.GetWheelSize(new Size(1240, 600), new Size(1200, 500), MinimumSize, workArea.Size, 120);

        Rect bounds = WindowSizing.CenteredBounds(new Point(-660, 330), size, workArea);

        Assert.Equal(new Rect(-1280, 30, 1280, 660), bounds);
    }

    [Fact]
    public void WheelShrinkStopsAtTheFirstMinimumDimension()
    {
        var maximumSize = new Size(1920, 1040);
        Size size = WindowSizing.GetWheelSize(new Size(1048, 700), new Size(1000, 600), MinimumSize, maximumSize, -2400);

        Assert.Equal(new Size(600, 431), size);
        Assert.Equal(size, WindowSizing.GetWheelSize(size, new Size(552, 331), MinimumSize, maximumSize, -120));
    }
}
