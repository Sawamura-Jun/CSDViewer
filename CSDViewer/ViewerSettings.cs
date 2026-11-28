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
    internal const int RenderDpi = 120;
}
