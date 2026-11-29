using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CSDViewer;

public partial class MainWindow
{
    private bool isResizingToPage;
    internal bool IsFitWheelZoomEnabled => FitWheelZoomButton.IsChecked == true;

    private void FitWheelZoomButton_StateChanged(object sender, RoutedEventArgs e) => UpdateZoomStatus();

    private void CanFitPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = !IsShowingPageThumbnails && spreadController.CanInteract(this)
        && (fittedPage is not null || SyncPartner?.fittedPage is not null);

    private void FitPage(object sender, ExecutedRoutedEventArgs e) => spreadController.Fit(this);

    internal void FitPageLocally(bool resizeWindow = true)
    {
        if (IsShowingPageThumbnails || fittedPage is null)
            return;

        StopPanning();
        CancelCropDrag();
        // 全体表示中は余白を詰め、拡大中はウィンドウの寸法を保って全体表示へ戻す。
        if (resizeWindow && viewport.IsFit && HasPageCanvasSize)
            ResizeWindowToPage(viewport.DisplayPageSize);
        else
            viewport.Fit();

        RefreshPageView();
    }

    private bool HasPageCanvasSize => PageCanvas.ActualWidth > 0 && PageCanvas.ActualHeight > 0;

    private void Window_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        bool rightButtonResize = e.RightButton == MouseButtonState.Pressed && PageCanvas.IsMouseOver && CanEditCrop;
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0 && !rightButtonResize)
            return;

        // ページ側のホイール処理に届く前に、ウィンドウのサイズ変更として扱う。
        e.Handled = true;
        CancelCropDrag();
        if (isBusy || WindowState != WindowState.Normal || e.Delta == 0 || !HasPageCanvasSize)
            return;

        var (center, workArea, _) = WindowScreen.GetResizeArea(this);
        var currentSize = new Size(ActualWidth, ActualHeight);
        var maximumSize = new Size(Math.Min(MaxWidth, workArea.Width), Math.Min(MaxHeight, workArea.Height));
        Size size = WindowSizing.GetWheelSize(currentSize, PageCanvas.RenderSize,
            new Size(MinWidth, MinHeight), maximumSize, e.Delta);
        if (size == currentSize)
            return;

        StopPanning();
        ApplyWindowBounds(WindowSizing.CenteredBounds(center, size, workArea), userRequested: true);
    }

    private void ZoomWithWindow(Point anchor, int delta, Size pageSize)
    {
        if (delta == 0 || !HasPageCanvasSize)
            return;

        double scale = viewport.GetWheelZoomScale(delta);
        if (delta > 0 && scale == viewport.Scale)
            return;

        StopPanning();
        if (WindowState == WindowState.Maximized && (delta > 0
            || (pageSize.Width * scale >= PageCanvas.ActualWidth && pageSize.Height * scale >= PageCanvas.ActualHeight)))
        {
            viewport.ZoomToScale(anchor, scale);
            return;
        }

        Point pageAnchor = viewport.ViewToPage(anchor);
        Point screenOrigin = PageCanvas.PointToScreen(new Point());
        DpiScale dpi = VisualTreeHelper.GetDpi(PageCanvas);
        ResizeWindowToPage(pageSize, scale);

        double width = PageCanvas.ActualWidth;
        double height = PageCanvas.ActualHeight;
        if (pageSize.Width * scale <= width + ViewerSettings.FitWindowPaddingTolerance
            && pageSize.Height * scale <= height + ViewerSettings.FitWindowPaddingTolerance)
        {
            viewport.Fit();
            return;
        }

        // ウィンドウが移動しても、マウス直下のページ座標を保つ。
        Vector screenShift = screenOrigin - PageCanvas.PointToScreen(new Point());
        DpiScale newDpi = VisualTreeHelper.GetDpi(PageCanvas);
        var newAnchor = new Point(
            Math.Clamp((anchor.X * dpi.DpiScaleX + screenShift.X) / newDpi.DpiScaleX, 0, width),
            Math.Clamp((anchor.Y * dpi.DpiScaleY + screenShift.Y) / newDpi.DpiScaleY, 0, height));
        viewport.ZoomToScale(newAnchor, scale, pageAnchor);
    }

    private void ResizeWindowToPage(Size pageSize, double? zoomScale = null)
    {
        double scale = zoomScale ?? viewport.Scale;
        double pageWidth = pageSize.Width * scale;
        double pageHeight = pageSize.Height * scale;
        double padding = 0;
        if (zoomScale is null)
        {
            // 両辺に共通する余白を残し、縦横比の違いで生じた余白を詰める。
            padding = Math.Min(PageCanvas.ActualWidth - pageWidth, PageCanvas.ActualHeight - pageHeight);
            if (padding < ViewerSettings.FitWindowPaddingTolerance)
                padding = 0;
        }

        // 浮動小数点の微小な誤差で切り上げ後の寸法が1増えるのを防ぐ。
        double contentWidth = Math.Ceiling(Math.Round(pageWidth + padding, 6));
        double contentHeight = Math.Ceiling(Math.Round(pageHeight + padding, 6));
        var (center, workArea, _) = WindowScreen.GetResizeArea(this, alignVisibleFrame: zoomScale.HasValue);
        double maxWidth = zoomScale.HasValue ? Math.Max(MinWidth, workArea.Width) : MaxWidth;
        double maxHeight = zoomScale.HasValue ? Math.Max(MinHeight, workArea.Height) : MaxHeight;
        isResizingToPage = true;
        try
        {
            WindowState = WindowState.Normal;
            UpdateLayout();
            // ツールバーが折り返すなど、表示領域以外の高さが変わった場合は再計算する。
            for (int pass = 0; pass < 2; pass++)
            {
                double width = Math.Clamp(contentWidth + Math.Max(0, ActualWidth - PageCanvas.ActualWidth), MinWidth, maxWidth);
                double height = Math.Clamp(contentHeight + Math.Max(0, ActualHeight - PageCanvas.ActualHeight), MinHeight, maxHeight);
                Rect bounds = WindowSizing.CenteredBounds(center, new Size(width, height), workArea);
                if (Width == bounds.Width && Height == bounds.Height && Left == bounds.X && Top == bounds.Y)
                    break;

                ApplyWindowBounds(bounds, userRequested: true);
                UpdateLayout();
            }
        }
        finally
        {
            isResizingToPage = false;
        }
    }
}
