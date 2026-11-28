using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class PageDetailResolutionTests
{
    [Theory]
    [InlineData(0.5, 120)]
    [InlineData(1.0, 180)]
    [InlineData(1.6, 240)]
    [InlineData(2.0, 300)]
    [InlineData(4.0, 300)]
    public void SelectDpiIncreasesWithScreenScaleUpToTheDetailLimit(double screenScale, int expected)
    {
        Assert.Equal(expected, PageDetailResolution.SelectDpi(992, 1403, screenScale));
    }

    [Theory]
    [InlineData(2806, 1984, 227)]
    [InlineData(4900, 4500, 120)]
    public void SelectDpiLimitsDetailPixelsForLargePages(int width, int height, int expected)
    {
        Assert.Equal(expected, PageDetailResolution.SelectDpi(width, height, 4));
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
