using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CSDViewer;

public static class ViewerSettings
{
    public const string ApplicationName = "CSDViewer";
    public const string ApplicationTitle = ApplicationName + " v1.1.5";
    public const double WindowWidth = 1000;
    public const double WindowHeight = 708;
    public const double MinimumWindowWidth = 600;
    public const double MinimumWindowHeight = 400;
    // タスクバーを含むモニター全体に対する、起動時のウィンドウ寸法の割合。
    internal const double StartupLandscapeWindowWidthRatio = 2.0 / 3.0;
    internal const double StartupPortraitWindowHeightRatio = 0.93;
    // 追加起動したウィンドウを右下へずらす間隔（DIP）。
    internal const double StartupWindowCascadeStep = 24;
    internal const double CtrlWheelWindowScaleFactor = 1.12;

    public const double UiFontSize = 12;
    public const double TitleBarSeparatorHeight = 1;
    public const double ToolbarButtonHeight = 24;
    public const string ToolbarIconFontFamily = "Segoe Fluent Icons";
    public const double ToolbarIconSize = 18;
    public const double ThumbnailCardWidth = 144;
    public const double ThumbnailImageHeight = 124;
    public const double SearchBoxWidth = 128;
    public const string OpenDocumentHint = "DocuWorksファイルを開いてください。";
    public const double CropSaveDestinationWindowWidth = 440;
    public const double CropBorderWidth = 2;
    internal const double CropHandleSize = 9;
    internal const double CropEdgeGrabWidth = 10;
    internal const double CropDragStartDistance = 3;
    internal const double CropMinimumViewSize = 2;
    internal const int CropDpi = 400;
    internal const string CropExtension = ".png";
    internal const string CropTimestampFormat = "yyyyMMdd_HHmmss_fff";

    internal const string TrayIconResourceName = "CSDViewer.Assets.CSDViewer.ico";
    internal const string TrayMenuFontFamily = "Segoe UI";
    internal const string TrayMenuBackground = "#2B2B2B";
    internal const string TrayMenuForeground = "#E6E6E6";
    internal const string TrayMenuHoverBackground = "#3D3D3D";
    internal const string TrayMenuBorder = "#454545";

    public static Color ToolbarButtonHoverBackground { get; } = Color.FromRgb(61, 61, 61);
    public static Color ToolbarCheckedButtonHoverBackground { get; } = Color.FromRgb(120, 213, 255);
    public static Color ThumbnailButtonCheckedBackground { get; } = Color.FromRgb(96, 205, 255);
    public static Color ThumbnailSearchHitColor { get; } = Color.FromRgb(255, 107, 107);
    public static Color SearchHighlightColor { get; } = Color.FromArgb(96, 255, 0, 0);
    public static Thickness MainToolbarMargin { get; } = new(12, 10, 12, 6);
    public static Thickness ToolbarButtonMargin { get; } = new(0, 0, 4, 4);
    public static Thickness ToolbarButtonPadding { get; } = new(10, 1, 10, 1);
    public static Thickness StatusBarMargin { get; } = new(14, 6, 14, 12);

    internal const string DocumentFilter = "DocuWorksファイル (*.xdw;*.xbd)|*.xdw;*.xbd";
    internal const int DesktopSaveBufferSize = 128 * 1024;
    internal const int FirstPage = 1;
    // 表示倍率1.0の座標基準と、描画DPIの下限。
    internal const int ReferenceDpi = 120;
    // 標準ビューアーの100%表示は、実機で1インチあたり75論理ピクセルに相当した。
    internal const int DocuWorksViewerReferenceDpi = 75;
    internal const int DocuWorksViewerMinimumZoom = 10;
    internal const int DocuWorksViewerMaximumZoom = 1600;
    internal const int DocuWorksViewerWindowPollMilliseconds = 40;
    internal const int DocuWorksViewerWindowTimeoutMilliseconds = 3000;
    internal const int PageTurnPreviewDpi = 120;
    internal const int ThumbnailPageTurnHoldMilliseconds = 1500;
    internal const bool DefaultUseThumbnailsDuringPageTurn = true;
    internal const int DetailRenderDelayMilliseconds = 220;
    internal const int DetailDpiStep = 60;
    // DocuWorks SDKの XDW_IMAGE_OPTION.nDpi が受け付ける上限。
    internal const int MaximumSdkRenderDpi = 600;
    internal const int DiffDpi = 400;
    internal const string DiffFileMarker = "_dif";
    internal const string DiffFileExtension = ".xdw";
    internal const string DiffTimestampFormat = "yyyyMMdd_HHmmss_fff";
    internal const string DiffNoChangeText = "差分はありません";
    internal const string DiffNoChangeFontFamily = "Meiryo";
    internal const double DiffNoChangeFontSizeRatio = 1.0 / 15;
    internal static Color DiffAddedColor { get; } = Colors.Red;
    internal static Color DiffDeletedColor { get; } = Colors.Blue;
    internal const double DetailOversamplingFactor = 1.8;
    internal const bool DefaultHighQualityDownsampling = true;
    internal const double WheelZoomFactor = 1.25;
    internal const double MouseWheelDeltaPerStep = 120;
    internal const double MaximumZoomScale = 32;
    internal const double FitSnapToleranceRatio = 1.01;
    internal const Key FitShortcutKey = Key.F;
    internal const Key FitWheelZoomShortcutKey = Key.A;
    internal const Key SyncShortcutKey = Key.S;
    internal const Key SaveShortcutKey = Key.S;
    internal const Key CopyCropShortcutKey = Key.C;
    internal const Key NewWindowShortcutKey = Key.N;
    internal const Key RotateRightShortcutKey = Key.R;
    internal const Key RotateLeftShortcutKey = Key.L;
    internal const Key CloseShortcutKey = Key.C;
    internal const Key DiffShortcutKey = Key.D;
    internal const Key OpenInDocuWorksShortcutKey = Key.E;
    internal const Key ThumbnailShortcutKey = Key.V;
    internal const Key PreviousPageShortcutKey = Key.D1;
    internal const Key NextPageShortcutKey = Key.D2;
    internal const Key PreviousFileShortcutKey = Key.Q;
    internal const Key NextFileShortcutKey = Key.W;
    internal const Key PreviousSearchShortcutKey = Key.B;
    internal const Key NextSearchShortcutKey = Key.N;
    internal const Key RefreshFileListShortcutKey = Key.F5;
    internal const int DirectoryEnumerationBufferSize = 16 * 1024;
    // DPI変換による表示領域の丸めを許容する幅（DIP）。
    internal const double FitWindowPaddingTolerance = 1;
    internal const double SyncMinimumWindowWidth = 480;
    internal const double SyncWindowSizeTolerance = 1;
    internal const int SyncViewIntervalMilliseconds = 16;
    internal const double SyncZoomToleranceRatio = 1e-4;
}
