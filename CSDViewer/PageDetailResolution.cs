using System.Windows;

namespace CSDViewer;

internal static class PageDetailResolution
{
    internal static int SelectDpi(double screenPixelsPerReferencePixel)
    {
        double neededDpi = ViewerSettings.ReferenceDpi * screenPixelsPerReferencePixel * ViewerSettings.DetailOversamplingFactor;
        double roundedDpi = Math.Ceiling(neededDpi / ViewerSettings.DetailDpiStep) * ViewerSettings.DetailDpiStep;
        return (int)Math.Clamp(roundedDpi, ViewerSettings.ReferenceDpi, ViewerSettings.MaximumSdkRenderDpi);
    }
}

internal readonly record struct PageRenderTarget(Size ViewportSize, double ScreenScale)
{
    internal int SelectDpi(double scale) => PageDetailResolution.SelectDpi(scale * ScreenScale);

    internal int SelectFitDpi(Size pageSize) => SelectDpi(PageViewport.CalculateFitScale(pageSize, ViewportSize));
}
