using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class DocuWorksViewerTests
{
    [Theory]
    [InlineData(true, 1.5625, "/mp")]
    [InlineData(false, 0.01, "/m10")]
    [InlineData(false, 1, "/m160")]
    [InlineData(false, 1.5625, "/m250")]
    [InlineData(false, 1.761, "/m282")]
    [InlineData(false, 32, "/m1600")]
    public void ZoomArgument_ConvertsScaleOrUsesFit(bool isFit, double scale, string expected)
    {
        Assert.Equal(expected, DocuWorksViewer.GetZoomArgument(isFit, scale));
    }
}
