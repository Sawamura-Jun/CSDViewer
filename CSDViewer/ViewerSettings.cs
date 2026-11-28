using System.Windows;

namespace CSDViewer;

public static class ViewerSettings
{
    public const double WindowWidth = 1080;
    public const double WindowHeight = 760;
    public const double MinimumWindowWidth = 480;
    public const double MinimumWindowHeight = 320;

    public static Thickness PageMargin { get; } = new(20);

    internal const string DocumentFilter = "DocuWorksファイル (*.xdw;*.xbd)|*.xdw;*.xbd";
    internal const int FirstPage = 1;
    internal const int PreviewRenderDpi = 120;
    internal const int DetailRenderDelayMilliseconds = 220;
    internal const int DetailDpiStep = 60;
    internal const int MaximumDetailDpi = 300;
    internal const long MaximumDetailPixels = 20_000_000;
    internal const double DetailOversamplingFactor = 1.2;
    internal const double WheelZoomFactor = 1.25;
    internal const double MouseWheelDeltaPerStep = 120;
    internal const double MaximumZoomScale = 32;
    internal const double FitSnapToleranceRatio = 1.01;
}
