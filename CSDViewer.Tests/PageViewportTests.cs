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
    public void RevealScrollsToAnOffscreenResultOnARotatedPageWithoutChangingZoom()
    {
        var viewport = new PageViewport();
        var windowSize = new Size(600, 600);
        var visibleArea = new Rect(windowSize);
        viewport.Resize(windowSize);
        viewport.SetPageSize(new Size(1200, 900), rotation: 1);
        viewport.ZoomToScale(new Point(300, 300), 1);
        var result = new Rect(12, 12, 120, 40);

        Assert.False(visibleArea.Contains(viewport.GetViewBounds(result)));
        Assert.True(viewport.Reveal(result));
        Assert.True(visibleArea.Contains(viewport.GetViewBounds(result)));
        Assert.False(viewport.Reveal(result));
        Assert.Equal(1, viewport.Scale);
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

    [Fact]
    public void SyncKeepsRelativeZoomAndOriginalPageCenterAcrossDifferentSizesAndRotations()
    {
        var source = new PageViewport();
        source.Resize(new Size(600, 600));
        source.SetPageSize(new Size(1200, 1200));
        source.Zoom(new Point(300, 300), 480);
        source.Pan(new Vector(-50, 50));
        var target = new PageViewport();
        target.Resize(new Size(650, 650));
        target.SetPageSize(new Size(2400, 1200), rotation: 1);

        var state = source.GetSyncState()!.Value;
        Assert.True(target.ApplySyncState(state));
        var applied = target.GetSyncState()!.Value;

        Assert.Equal(state.ZoomRatio, applied.ZoomRatio, 10);
        Assert.Equal(state.Center.X, applied.Center.X, 10);
        Assert.Equal(state.Center.Y, applied.Center.Y, 10);
        Assert.Equal(1, target.Rotation);

        source.Fit();
        Assert.True(target.ApplySyncState(source.GetSyncState()!.Value));
        Assert.True(target.IsFit);
        Assert.Equal(650.0 / 2400, target.Scale, 10);
    }

    [Fact]
    public void SyncClampsZoomAndCenterToTheReceivingViewport()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(600, 600));
        var state = new PageSyncState(false, 4, new Point(0, 1));
        Assert.Null(viewport.GetSyncState());
        Assert.False(viewport.ApplySyncState(state));

        viewport.SetPageSize(new Size(24, 12));
        Assert.True(viewport.ApplySyncState(state));

        Assert.Equal(ViewerSettings.MaximumZoomScale, viewport.Scale);
        Assert.Equal(new Point(0, 108), viewport.Offset);
    }

    [Fact]
    public void RotationChangesFitBoundsAndKeepsThePagePointUnderTheZoomAnchor()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(600, 600));
        viewport.SetPageSize(new Size(1200, 600), rotation: -1);

        Assert.Equal(3, viewport.Rotation);
        Assert.Equal(new Size(600, 1200), viewport.DisplayPageSize);
        Assert.Equal(new Point(150, 600), viewport.PageToView.Transform(new Point()));

        var anchor = new Point(300, 220);
        Point pagePoint = viewport.ViewToPage(anchor);
        viewport.Zoom(anchor, 480);

        Point zoomedAnchor = viewport.PageToView.Transform(pagePoint);
        Assert.Equal(anchor.X, zoomedAnchor.X, 10);
        Assert.Equal(anchor.Y, zoomedAnchor.Y, 10);
    }
}
