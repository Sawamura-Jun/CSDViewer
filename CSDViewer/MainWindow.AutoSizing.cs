using System.Windows;

namespace CSDViewer;

public partial class MainWindow
{
    private bool hasUserResizedWindow;
    private bool isApplyingAutomaticWindowSize;
    private Size? lastWindowSize;

    internal void PrepareEmptyStartup(MainWindow? near = null) =>
        ApplyAutomaticPageWindowSize(new Size(ViewerSettings.WindowWidth, ViewerSettings.WindowHeight), near);

    private void ResizeWindowForPageOrientation(Size previousPageSize, Size newPageSize)
    {
        if (IsSyncArranged || hasUserResizedWindow || WindowState != WindowState.Normal
            || WindowSizing.IsLandscape(previousPageSize) == WindowSizing.IsLandscape(newPageSize))
            return;

        ApplyAutomaticPageWindowSize(newPageSize);
    }

    private void ApplyAutomaticPageWindowSize(Size pageSize, MainWindow? near = null)
    {
        isApplyingAutomaticWindowSize = true;
        try
        {
            Size chromeSize = MeasureWindowChrome();
            var (_, workArea, monitorSize) = WindowScreen.GetResizeArea(near ?? this);
            var minimumSize = new Size(MinWidth, MinHeight);
            WindowStartupLocation = WindowStartupLocation.Manual;
            // ツールバーの折り返しなどを反映し、自動調整中にサイズ通知を確定する。
            for (int pass = 0; pass < 2; pass++)
            {
                Rect bounds = WindowSizing.StartupBounds(pageSize, chromeSize, minimumSize, monitorSize, workArea);
                ApplyWindowBounds(bounds);
                UpdateLayout();
                if (pass == 0)
                    chromeSize = MeasureWindowChrome();
            }
        }
        finally
        {
            isApplyingAutomaticWindowSize = false;
        }
    }

    private Size MeasureWindowChrome()
    {
        Size clientSize = WindowScreen.GetClientSize(this);
        // 表示前もクライアント領域でレイアウトし、ツールバーなどが占める寸法を測る。
        var content = (FrameworkElement)Content;
        content.Measure(clientSize);
        content.Arrange(new Rect(clientSize));
        content.UpdateLayout();
        return new Size(Math.Max(0, Width - PageCanvas.ActualWidth), Math.Max(0, Height - PageCanvas.ActualHeight));
    }

    private void ApplyWindowBounds(Rect bounds, bool userRequested = false)
    {
        // レイアウト通知を待たずに、ホイールや全体表示で指定された寸法を優先する。
        if (userRequested && (Width != bounds.Width || Height != bounds.Height))
            hasUserResizedWindow = true;

        Width = bounds.Width;
        Height = bounds.Height;
        Left = bounds.Left;
        Top = bounds.Top;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo sizeInfo)
    {
        base.OnRenderSizeChanged(sizeInfo);
        // 復元時は最小化前の寸法と比較する。
        if (WindowState == WindowState.Minimized)
            return;

        if (IsLoaded && !isApplyingAutomaticWindowSize && !applyingSyncBounds
            && lastWindowSize is { } previous && previous != sizeInfo.NewSize)
            hasUserResizedWindow = true;

        if (!applyingSyncBounds && WindowState == WindowState.Normal)
            CheckSyncPlacementSize(sizeInfo.NewSize);
        lastWindowSize = sizeInfo.NewSize;
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (!IsLoaded)
            return;

        if (!applyingSyncBounds && WindowState == WindowState.Maximized)
        {
            hasUserResizedWindow = true;
            ClearSyncPlacement();
        }

        UpdatePanCursor();
    }
}
