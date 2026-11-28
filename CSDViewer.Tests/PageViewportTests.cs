using System.Windows;

namespace CSDViewer.Tests;

public class PageViewportTests
{
    [Fact]
    public void ZoomUsesTheCstViewerStepAndKeepsThePointUnderTheMouse()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(600, 600));
        viewport.SetPageSize(new Size(1200, 1200));
        var anchor = new Point(100, 200);

        viewport.Zoom(anchor, 120);

        Assert.Equal(0.625, viewport.Scale);
        Assert.Equal(new Point(-25, -50), viewport.Offset);

        viewport.Zoom(anchor, -120);

        Assert.Equal(0.5, viewport.Scale);
        Assert.Equal(new Point(), viewport.Offset);
    }

    [Fact]
    public void ZoomSupportsPartialWheelStepsAndStopsAtTheMaximum()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(800, 600));
        viewport.SetPageSize(new Size(1200, 1200));
        var anchor = new Point(400, 300);

        viewport.Zoom(anchor, 60);

        Assert.Equal(0.5 * Math.Sqrt(1.25), viewport.Scale, 12);

        viewport.Zoom(anchor, 12000);

        Assert.Equal(32, viewport.Scale);
    }

    [Fact]
    public void FitUpdatesWhenTheWindowIsResizedOrThePageChanges()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(800, 600));
        viewport.SetPageSize(new Size(1200, 1200));

        viewport.Resize(new Size(1000, 800));
        Assert.Equal(800.0 / 1200, viewport.Scale);
        Assert.Equal(new Point(100, 0), viewport.Offset);

        viewport.Zoom(new Point(500, 400), 120);
        viewport.SetPageSize(new Size(2000, 1000));

        Assert.Equal(0.5, viewport.Scale);
        Assert.Equal(new Point(0, 150), viewport.Offset);
    }
}
