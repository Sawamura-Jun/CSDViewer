using System.Windows;
using System.Windows.Media;

namespace CSDViewer;

public static class ViewerSettings
{
    public const string ApplicationTitle = "CSDViewer v0.1.0";
    public const double WindowWidth = 1080;
    public const double WindowHeight = 760;
    public const double MinimumWindowWidth = 480;
    public const double MinimumWindowHeight = 320;

    public const double UiFontSize = 12;
    public const double TitleBarSeparatorHeight = 1;
    public const double ToolbarButtonHeight = 24;
    public const string ToolbarIconFontFamily = "Segoe Fluent Icons";
    public const double ToolbarIconSize = 18;
    public const string OpenDocumentHint = "DocuWorksファイルを開いてください。";

    public static Color ToolbarButtonHoverBackground { get; } = Color.FromRgb(61, 61, 61);
    public static Thickness MainToolbarMargin { get; } = new(12, 10, 12, 6);
    public static Thickness ToolbarButtonMargin { get; } = new(0, 0, 4, 4);
    public static Thickness ToolbarButtonPadding { get; } = new(10, 1, 10, 1);
    public static Thickness StatusBarMargin { get; } = new(14, 6, 14, 12);

    internal const string DocumentFilter = "DocuWorksファイル (*.xdw;*.xbd)|*.xdw;*.xbd";
    internal const int FirstPage = 1;
    // 表示倍率1.0の座標基準と、描画DPIの下限。
    internal const int ReferenceDpi = 120;
    internal const int DetailRenderDelayMilliseconds = 220;
    internal const int DetailDpiStep = 60;
    // DocuWorks SDKの XDW_IMAGE_OPTION.nDpi が受け付ける上限。
    internal const int MaximumSdkRenderDpi = 600;
    internal const double DetailOversamplingFactor = 1.2;
    internal const double WheelZoomFactor = 1.25;
    internal const double MouseWheelDeltaPerStep = 120;
    internal const double MaximumZoomScale = 32;
    internal const double FitSnapToleranceRatio = 1.01;
}
