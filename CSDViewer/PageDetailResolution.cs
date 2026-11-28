namespace CSDViewer;

internal static class PageDetailResolution
{
    internal static int SelectDpi(int previewWidth, int previewHeight, double screenPixelsPerPreviewPixel)
    {
        double neededDpi = ViewerSettings.PreviewRenderDpi * screenPixelsPerPreviewPixel * ViewerSettings.DetailOversamplingFactor;
        if (neededDpi <= ViewerSettings.PreviewRenderDpi)
            return ViewerSettings.PreviewRenderDpi;

        double roundedDpi = Math.Ceiling(neededDpi / ViewerSettings.DetailDpiStep) * ViewerSettings.DetailDpiStep;

        // SDKで画像化する前に、プレビューから大判ページの画素数を見積もる。
        // プレビュー時の端数切り捨てを見込んで各辺を1画素大きく扱う。
        double previewPixels = (previewWidth + 1.0) * (previewHeight + 1.0);
        double scaleWithinBudget = Math.Sqrt(ViewerSettings.MaximumDetailPixels / previewPixels);
        double dpiWithinBudget = Math.Floor(ViewerSettings.PreviewRenderDpi * scaleWithinBudget);

        double cappedDpi = Math.Min(roundedDpi, Math.Min(ViewerSettings.MaximumDetailDpi, dpiWithinBudget));
        return (int)Math.Max(ViewerSettings.PreviewRenderDpi, cappedDpi);
    }
}
