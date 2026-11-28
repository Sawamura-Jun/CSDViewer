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
    public void PanStopsAtThePageEdgesAndCanImmediatelyMoveBack()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(600, 600));
        viewport.SetPageSize(new Size(1200, 1200));
        viewport.Zoom(new Point(300, 300), 120);

        Assert.True(viewport.CanPan);
        Assert.True(viewport.Pan(new Vector(-500, 500)));
        Assert.Equal(new Point(-150, 0), viewport.Offset);
        Assert.False(viewport.Pan(new Vector(-20, 20)));

        Assert.True(viewport.Pan(new Vector(20, -30)));
        Assert.Equal(new Point(-130, -30), viewport.Offset);
        Assert.Equal(0.625, viewport.Scale);
    }

    [Fact]
    public void PanMovesOnlyTheAxisThatOverflowsAndStopsAtFit()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(600, 600));
        viewport.SetPageSize(new Size(600, 1200));

        Assert.False(viewport.CanPan);
        Assert.False(viewport.Pan(new Vector(60, 60)));

        viewport.Zoom(new Point(300, 300), 120);
        Assert.True(viewport.CanPan);
        Assert.True(viewport.Pan(new Vector(90, -25)));
        Assert.Equal(new Point(112.5, -100), viewport.Offset);

        viewport.Zoom(new Point(300, 300), -120);
        Assert.False(viewport.CanPan);
        Assert.Equal(new Point(150, 0), viewport.Offset);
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

    [Fact]
    public void PreservingFitScaleDuringResizeKeepsThePageCentered()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(800, 600));
        viewport.SetPageSize(new Size(1200, 1200));

        viewport.Resize(new Size(601, 601), preserveScale: true);

        Assert.True(viewport.IsFit);
        Assert.Equal(0.5, viewport.Scale);
        Assert.Equal(new Point(0.5, 0.5), viewport.Offset);
    }

    [Fact]
    public void ZoomAfterResizeKeepsThePagePointUnderTheNewAnchor()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(600, 600));
        viewport.SetPageSize(new Size(1200, 1200));
        Point pagePoint = viewport.ViewToPage(new Point(350, 300));

        viewport.Resize(new Size(650, 650), preserveScale: true);
        var movedAnchor = new Point(375, 325);
        viewport.ZoomToScale(movedAnchor, 0.625, pagePoint);

        Assert.False(viewport.IsFit);
        Assert.Equal(0.625, viewport.Scale);
        Assert.Equal(pagePoint, viewport.ViewToPage(movedAnchor));
        viewport.Fit();
        Assert.True(viewport.IsFit);
        Assert.Equal(650.0 / 1200, viewport.Scale);
    }
}
