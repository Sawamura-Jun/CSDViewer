using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CSDViewer.DocuWorks;
using Microsoft.Win32;

namespace CSDViewer;

public partial class MainWindow : Window
{
    public static RoutedCommand OpenInDocuWorksCommand { get; } = new();
    public static RoutedCommand FitPageCommand { get; } = new();

    private readonly DocuWorksSession session = new();
    private readonly PageViewport viewport = new();
    private string? documentPath;
    private int currentPage;
    private int pageCount;
    private bool isBusy;
    private bool closeWhenReady;
    private bool isClosed;
    private Point? panPointer;

    public MainWindow()
    {
        detailTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(ViewerSettings.DetailRenderDelayMilliseconds)
        };
        detailTimer.Tick += DetailTimer_Tick;
        InitializeComponent();
        FitWheelZoomButton.IsChecked = (Application.Current as App)?.LastClosedFitWheelZoomEnabled ?? false;
        FitWheelZoomButton.Checked += FitWheelZoomButton_StateChanged;
        FitWheelZoomButton.Unchecked += FitWheelZoomButton_StateChanged;
        UpdateZoomStatus();
    }

    private void CanOpenDocument(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = !isBusy;

    private void CanOpenInDocuWorks(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = !isBusy && documentPath is not null;

    private void CanGoToPreviousPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanGoToPage(currentPage - 1);

    private void CanGoToNextPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanGoToPage(currentPage + 1);

    private bool CanGoToPage(int page) => !isBusy && page >= ViewerSettings.FirstPage && page <= pageCount;

    private async void OpenDocument(object sender, ExecutedRoutedEventArgs e)
    {
        if (isBusy)
            return;

        var dialog = new OpenFileDialog { Filter = ViewerSettings.DocumentFilter, RestoreDirectory = true };
        if (dialog.ShowDialog(this) != true)
            return;

        await OpenDocumentAsync(dialog.FileName);
    }

    private async void OpenInDocuWorks(object sender, ExecutedRoutedEventArgs e)
    {
        if (isBusy || documentPath is null)
            return;

        await RunDocumentOperationAsync("DocuWorks Viewerを起動しています…", "DocuWorks Viewerで開けませんでした。", async () =>
        {
            await session.OpenInViewerAsync();
            closeWhenReady = true;
        });
    }

    internal async Task PrepareStartupDocumentAsync(string path)
    {
        Size pageSize;
        try
        {
            pageSize = await session.ReadFirstPageSizeAsync(path);
        }
        catch (OperationCanceledException) when (isClosed)
        {
            return;
        }
        catch (Exception error) when (IsDocuWorksApiUnavailable(error) || IsDocumentOperationError(error))
        {
            // 寸法を取得できない場合は既定サイズで起動し、通常の読み込み処理でエラーを表示する。
            return;
        }

        if (!isClosed)
            ApplyAutomaticPageWindowSize(pageSize);
    }

    internal async Task OpenDocumentAsync(string path)
    {
        if (isBusy)
            return;

        if (!StartupDocumentPaths.IsSupported(path))
        {
            UpdateStatus("DocuWorksファイル（.xdw／.xbd）を指定してください。");
            return;
        }

        await RunDocumentOperationAsync("文書を読み込んでいます…", "ファイルを開けませんでした。", async () =>
        {
            string fullPath;
            try
            {
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            {
                throw new IOException("ファイルのパスが無効です。", error);
            }

            var opened = await session.OpenAsync(fullPath, GetPageRenderTarget());
            currentPage = ViewerSettings.FirstPage;
            pageCount = opened.PageCount;
            ShowPage(opened.FirstPage);
            EmptyDocumentText.Visibility = Visibility.Collapsed;
            documentPath = fullPath;
            Title = $"{Path.GetFileName(fullPath)} — {ViewerSettings.ApplicationTitle}";
            UpdatePageNumber();
        });
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = GetDroppedDocument(e) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        string? path = GetDroppedDocument(e);
        e.Effects = path is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;

        if (path is not null)
            await OpenDocumentAsync(path);
    }

    private string? GetDroppedDocument(DragEventArgs e) =>
        !isBusy && (e.AllowedEffects & DragDropEffects.Copy) != 0
            && e.Data.GetDataPresent(DataFormats.FileDrop)
            && e.Data.GetData(DataFormats.FileDrop) is string[] paths
            ? paths.FirstOrDefault(StartupDocumentPaths.IsSupported)
            : null;

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None)
            return;

        if (e.Key == Key.D)
        {
            e.Handled = true;
            if (!e.IsRepeat && OpenInDocuWorksCommand.CanExecute(null, this))
                OpenInDocuWorksCommand.Execute(null, this);
            return;
        }

        if (e.Key == ViewerSettings.FitShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat && FitPageCommand.CanExecute(null, this))
                FitPageCommand.Execute(null, this);
            return;
        }

        if (e.Key == ViewerSettings.FitWheelZoomShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                FitWheelZoomButton.IsChecked = !IsFitWheelZoomEnabled;
            return;
        }

        if (e.Key is not (Key.PageUp or Key.PageDown))
            return;

        e.Handled = true;
        await GoToPageAsync(e.Key == Key.PageUp ? currentPage - 1 : currentPage + 1);
    }

    private async void GoToPreviousPage(object sender, ExecutedRoutedEventArgs e) => await GoToPageAsync(currentPage - 1);

    private async void GoToNextPage(object sender, ExecutedRoutedEventArgs e) => await GoToPageAsync(currentPage + 1);

    private async Task GoToPageAsync(int page)
    {
        if (!CanGoToPage(page))
            return;

        await RunDocumentOperationAsync($"{page}ページ目を描画しています…", "ページを表示できませんでした。", async () =>
        {
            ShowPage(await session.RenderFittedPageAsync(page, GetPageRenderTarget()), resizeForOrientationChange: true);
            currentPage = page;
            UpdatePageNumber();
        });
    }

    private void ShowPage(RenderedPage page, bool resizeForOrientationChange = false)
    {
        Size? previousPageSize = fittedPage?.ReferenceSize;
        fittedPage = page;
        displayedDpi = page.Dpi;
        DocumentPageImage.Source = page.Image;
        DocumentPageImage.Width = page.ReferenceSize.Width;
        DocumentPageImage.Height = page.ReferenceSize.Height;
        viewport.SetPageSize(page.ReferenceSize);
        if (resizeForOrientationChange && previousPageSize is { } previous)
            ResizeWindowForPageOrientation(previous, page.ReferenceSize);

        ApplyPageTransform();
        UpdateZoomStatus();
        UpdateSettledBitmapScaling();
        UpdatePanCursor();
    }

    private void PageCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        viewport.Resize(e.NewSize, preserveScale: isResizingToPage);
        if (!isResizingToPage)
            RefreshPageView();
    }

    private void PageCanvas_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DocumentPageImage.Source is null)
            return;

        double previousScale = viewport.Scale;
        Point previousOffset = viewport.Offset;
        bool wasFit = viewport.IsFit;
        Point anchor = e.GetPosition(PageCanvas);
        if (IsFitWheelZoomEnabled && fittedPage is { } page)
            ZoomWithWindow(anchor, e.Delta, page.ReferenceSize);
        else
            viewport.Zoom(anchor, e.Delta);

        if (viewport.Scale != previousScale || viewport.Offset != previousOffset || viewport.IsFit != wasFit)
            RefreshPageView();

        e.Handled = true;
    }

    private void RefreshPageView()
    {
        ApplyPageTransform();
        UpdateZoomStatus();
        UpdatePanAvailability();
        ScheduleDetailRender(isInteracting: true);
    }

    private void PageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // マウスをキャプチャして、表示領域の外でもドラッグ終了を受け取る。
        if (isBusy || !viewport.CanPan || !PageCanvas.CaptureMouse())
            return;

        panPointer = e.GetPosition(PageCanvas);
        UpdatePanCursor();
        e.Handled = true;
    }

    private void PageCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        if (panPointer is not { } previous)
            return;

        if (e.LeftButton == MouseButtonState.Pressed)
            PanTo(e.GetPosition(PageCanvas), previous);
        else
            StopPanning();

        e.Handled = true;
    }

    private void PageCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (panPointer is not { } previous)
            return;

        PanTo(e.GetPosition(PageCanvas), previous);
        StopPanning();
        e.Handled = true;
    }

    private void PageCanvas_LostMouseCapture(object sender, MouseEventArgs e) => StopPanning();

    private void PanTo(Point position, Point previous)
    {
        // 端まで到達した後も差分の基準を更新し、逆方向へすぐ動けるようにする。
        panPointer = position;
        if (viewport.Pan(position - previous))
            ApplyPageTransform();
    }

    private void StopPanning()
    {
        if (panPointer is null)
            return;

        panPointer = null;
        if (PageCanvas.IsMouseCaptured)
            PageCanvas.ReleaseMouseCapture();

        UpdatePanCursor();
    }

    private void UpdatePanAvailability()
    {
        if ((isBusy || !viewport.CanPan) && panPointer is not null)
            StopPanning();
        else
            UpdatePanCursor();
    }

    private void UpdatePanCursor() =>
        PageCanvas.Cursor = isBusy || !viewport.CanPan ? Cursors.Arrow
            : panPointer is null ? Cursors.Hand : Cursors.SizeAll;

    private void ApplyPageTransform() =>
        PageTransform.Matrix = new Matrix(viewport.Scale, 0, 0, viewport.Scale, viewport.Offset.X, viewport.Offset.Y);

    private async Task RunDocumentOperationAsync(string progress, string failure, Func<Task> operation)
    {
        isBusy = true;
        UpdatePanAvailability();
        CancelDetailRender();
        UpdateStatus(progress);
        DocumentProgressBar.Visibility = Visibility.Visible;
        DocumentProgressBar.IsIndeterminate = true;
        CommandManager.InvalidateRequerySuggested();

        try
        {
            await operation();
            UpdateStatus(documentPath ?? ViewerSettings.OpenDocumentHint);
        }
        catch (Exception error) when (IsDocuWorksApiUnavailable(error))
        {
            UpdateStatus($"{failure} 対応するDocuWorks x64 APIが見つかりません。");
        }
        catch (Exception error) when (IsDocumentOperationError(error))
        {
            UpdateStatus($"{failure} {error.Message}");
        }
        finally
        {
            isBusy = false;
            UpdatePanCursor();
            DocumentProgressBar.IsIndeterminate = false;
            DocumentProgressBar.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();

            if (closeWhenReady)
                Close();
            else
                ScheduleDetailRender();
        }
    }

    private static bool IsDocuWorksApiUnavailable(Exception error) =>
        error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException;

    private static bool IsDocumentOperationError(Exception error) =>
        error is IOException or UnauthorizedAccessException or FileFormatException
            or OutOfMemoryException or Win32Exception or System.Security.SecurityException;

    private void UpdatePageNumber()
    {
        PageNumberText.Text = $"{currentPage} / {pageCount}";
        AutomationProperties.SetName(PageNumberText, $"{pageCount}ページ中{currentPage}ページ目");
        UIElementAutomationPeer.FromElement(PageNumberText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void UpdateZoomStatus()
    {
        string status = DocumentPageImage.Source is null ? "—"
            : viewport.IsFit ? $"{viewport.Scale:P0} (全体表示)" : $"{viewport.Scale:P0}";
        ZoomStatusText.Text = IsFitWheelZoomEnabled ? $"{status} · 連動ズーム" : status;
    }

    private void UpdateStatus(string message)
    {
        DocumentStatusText.Text = message;
        UIElementAutomationPeer.FromElement(DocumentStatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        // ネイティブAPIが使用中の文書を閉じないよう、描画の完了を待つ。
        if (isBusy)
        {
            closeWhenReady = true;
            e.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        isClosed = true;
        StopPanning();
        CancelDetailRender();
        session.Dispose();
        fittedPage = null;
        DocumentPageImage.Source = null;
        base.OnClosed(e);
    }
}
