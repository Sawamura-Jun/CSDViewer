using System.Windows;
using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class PageDetailResolutionTests
{
    [Theory]
    [InlineData(0.5, 120)]
    [InlineData(1.0, 180)]
    [InlineData(1.6, 240)]
    [InlineData(2.0, 300)]
    [InlineData(2.5, 360)]
    [InlineData(3.0, 480)]
    [InlineData(3.5, 540)]
    [InlineData(4.0, 600)]
    [InlineData(32.0, 600)]
    public void SelectDpiIncreasesWithScreenScaleUpToTheSdkLimit(double screenScale, int expected)
    {
        Assert.Equal(expected, PageDetailResolution.SelectDpi(screenScale));
    }

    [Theory]
    [InlineData(920, 690, 1.0, 180, 180)]
    [InlineData(920, 690, 1.5, 240, 240)]
    [InlineData(992, 1403, 1.0, 120, 120)]
    [InlineData(920, 730, 1.0, 120, 180)]
    public void SelectFitDpiUsesTheSameScaleAndScreenDpiAsZoom(
        int pageWidth, int pageHeight, double screenScale, int fitDpi, int zoomedDpi)
    {
        var pageSize = new Size(pageWidth, pageHeight);
        var target = new PageRenderTarget(new Size(1020, 600), screenScale);
        var viewport = new PageViewport();
        viewport.Resize(target.ViewportSize);
        viewport.SetPageSize(pageSize);

        Assert.Equal(fitDpi, target.SelectFitDpi(pageSize));
        Assert.Equal(target.SelectFitDpi(pageSize), target.SelectDpi(viewport.Scale));

        viewport.Zoom(new Point(500, 300), 120);

        Assert.Equal(zoomedDpi, target.SelectDpi(viewport.Scale));
    }

    [Fact]
    public async Task AlreadyCanceledDetailDoesNotAccessTheDocument()
    {
        // 文書を開く前に取り消された描画は、SDKの処理を始めずに終了する。
        using var session = new DocuWorksSession();
        var cancellationToken = new CancellationToken(canceled: true);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => session.RenderDetailAsync(1, 240, cancellationToken));
    }
}
