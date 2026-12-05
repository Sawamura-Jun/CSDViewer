using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using CSDViewer.DocuWorks;
using Microsoft.Win32;

namespace CSDViewer;

public partial class MainWindow : Window
{
    private const uint NonClientLeftButtonDownMessage = 0x00A1;
    private const int CaptionHitTest = 2;

    public static RoutedCommand OpenInDocuWorksCommand { get; } = new();
    public static RoutedCommand FitPageCommand { get; } = new();

    private readonly DocuWorksSession session = new();
    private readonly PageViewport viewport = new();
    private string? documentPath;
    private int currentPage;
    private int pageCount;
    private bool isBusy;
    private bool isLoadingDocument;
    private bool openInDocuWorksAfterLoad;
    private bool closeWhenReady;
    private bool isClosed;
    private nint windowHandle;
    private Point? panPointer;

    public MainWindow()
    {
        spreadController = SpreadController.ForDispatcher(Dispatcher);
        detailTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(ViewerSettings.DetailRenderDelayMilliseconds)
        };
        detailTimer.Tick += DetailTimer_Tick;
        AttachStartupDiagnostics();
        InitializeComponent();
        SearchTextBox.TextChanged += SearchTextBox_TextChanged;
        InitializeCropOverlay();
        FitWheelZoomButton.IsChecked = (Application.Current as App)?.LastClosedFitWheelZoomEnabled ?? false;
        FitWheelZoomButton.Checked += FitWheelZoomButton_StateChanged;
        FitWheelZoomButton.Unchecked += FitWheelZoomButton_StateChanged;
        UpdateZoomStatus();
        spreadController.Register(this);
        UpdateSyncControls();
    }

    private void CanOpenDocument(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = !isBusy;

    private void CanOpenInDocuWorks(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = !isBusy && documentPath is not null;

    private void CanGoToPreviousPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanStepPage(-1);

    private void CanGoToNextPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanStepPage(1);

    private bool CanStepPage(int step) => spreadController.CanInteract(this) && (CanGoToPage(currentPage + step)
        || (SyncPartner is { } partner && partner.CanGoToPage(partner.currentPage + step)));

    private bool CanGoToPage(int page) => !IsSyncBusy && page >= ViewerSettings.FirstPage && page <= pageCount;

    private async void OpenDocument(object sender, ExecutedRoutedEventArgs e)
    {
        if (isBusy)
            return;

        var dialog = new OpenFileDialog { Filter = ViewerSettings.DocumentFilter, RestoreDirectory = true };
        if (dialog.ShowDialog(this) != true)
            return;

        await OpenDocumentAsync(dialog.FileName);
    }

    private async void OpenInDocuWorks(object sender, ExecutedRoutedEventArgs e) => await OpenInDocuWorksAsync("command");

    private async Task OpenInDocuWorksAsync(string source)
    {
        if (isClosed || isBusy || documentPath is null)
        {
            LogInputState("viewer.launch.skipped", $"source={source} closed={isClosed}");
            return;
        }

        LogInputState("viewer.launch.begin", $"source={source}");
        var placement = WindowScreen.GetPlacement(windowHandle);
        string zoomArgument = DocuWorksViewer.GetZoomArgument(viewport.IsFit, viewport.Scale);
        int page = SelectedPageNumber;
        await RunDocumentOperationAsync("DocuWorks Viewerを起動しています…", "DocuWorks Viewerで開けませんでした。", async () =>
        {
            await session.OpenInViewerAsync(page, zoomArgument, placement);
            closeWhenReady = true;
        });
    }

    private async Task PrepareStartupDocumentAsync(string path, int startupIndex)
    {
        LogInputState("document.size.begin");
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
            LogInputState("document.size.failed", StartupDiagnostics.ErrorDetails(error));
            // 寸法を取得できない場合は既定サイズで起動し、通常の読み込み処理でエラーを表示する。
            return;
        }

        if (!isClosed && !closeWhenReady && !hasUserResizedWindow && WindowState == WindowState.Normal)
            ApplyAutomaticPageWindowSize(pageSize, startupIndex: startupIndex);
        LogInputState("document.size.end");
    }

    internal async Task OpenDocumentAsync(string path, int? startupIndex = null)
    {
        if (isBusy)
            return;

        if (!StartupDocumentPaths.IsSupported(path))
        {
            UpdateStatus("DocuWorksファイル（.xdw／.xbd）を指定してください。");
            return;
        }

        bool opened;
        bool openAfterLoad;
        isLoadingDocument = true;
        LogInputState("document.open.begin", $"sizeForStartup={startupIndex.HasValue}");
        try
        {
            opened = await RunDocumentOperationAsync("文書を読み込んでいます…", "ファイルを開けませんでした。", async () =>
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

                if (startupIndex is int index)
                    await PrepareStartupDocumentAsync(fullPath, index);

                var document = await session.OpenAsync(fullPath, GetPageRenderTarget());
                ClearPageThumbnails();
                currentPage = ViewerSettings.FirstPage;
                pageCount = document.PageCount;
                pageRotations.Clear();
                ocrIndex = null;
                ClearSearchResults();
                ShowPage(document.FirstPage);
                EmptyDocumentText.Visibility = Visibility.Collapsed;
                documentPath = fullPath;
                Title = $"{Path.GetFileName(fullPath)} — {ViewerSettings.ApplicationTitle}";
                UpdatePageNumber();
                _ = UpdateFileNavigationAsync(fullPath);
            });

            openAfterLoad = openInDocuWorksAfterLoad;
        }
        finally
        {
            isLoadingDocument = false;
            openInDocuWorksAfterLoad = false;
        }

        LogInputState("document.open.end", $"opened={opened} shortcutQueued={openAfterLoad}");
        if (opened && openAfterLoad)
            await OpenInDocuWorksAsync("after-load");
        else if (opened)
            spreadController.ScheduleView(this);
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
        ModifierKeys modifiers = Keyboard.Modifiers;
        bool inSearchBox = SearchTextBox.IsKeyboardFocusWithin;
        if ((modifiers == ModifierKeys.Control || (modifiers == ModifierKeys.None && !inSearchBox))
            && (e.Key is ViewerSettings.PreviousSearchShortcutKey or ViewerSettings.NextSearchShortcutKey))
        {
            e.Handled = true;
            if (!e.IsRepeat)
                await SearchAsync(e.Key == ViewerSettings.PreviousSearchShortcutKey ? -1 : 1,
                    modifiers == ModifierKeys.Control);
            return;
        }

        if (inSearchBox)
        {
            // 変換中のEnterと文字キーは、IMEと検索欄に処理を任せる。
            if (e.Key == Key.Enter && (modifiers is ModifierKeys.None or ModifierKeys.Control) && CanSearch)
            {
                e.Handled = true;
                if (!e.IsRepeat)
                    await SearchAsync(1, modifiers == ModifierKeys.Control);
            }
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == ViewerSettings.CopyCropShortcutKey
            && cropSelection.HasSelection)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                await ExportCropAsync(saveFile: false);
            return;
        }

        if (e.Key == Key.Escape && !isBusy && (cropSelection.HasSelection || cropSelection.IsDragging))
        {
            e.Handled = true;
            ClearCropSelection();
            return;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == ViewerSettings.SaveShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                await SaveCurrentFileAsync(chooseDestination: true);
            return;
        }

        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == ViewerSettings.NewWindowShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                CreateNewWindow();
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None)
        {
            if (e.Key == ViewerSettings.OpenInDocuWorksShortcutKey)
                LogInputState("key.e.ignored", "reason=modifiers");
            return;
        }

        if (e.Key == ViewerSettings.DiffShortcutKey)
        {
            e.Handled = true;
            if (!IsShortcutRepeat(e))
                await CreateDiffAsync();
            return;
        }

        if (e.Key == ViewerSettings.OpenInDocuWorksShortcutKey)
        {
            e.Handled = true;
            if (IsShortcutRepeat(e))
            {
                LogInputState("key.e.ignored", "reason=repeat");
                return;
            }

            // 読み込み中に押されたEは1回だけ受け付け、開いた文書を読み込み完了後に渡す。
            if (isLoadingDocument)
            {
                openInDocuWorksAfterLoad = true;
                LogInputState("key.e.queued");
                UpdateStatus("読み込み後にDocuWorks Viewerで開きます…");
            }
            else
            {
                await OpenInDocuWorksAsync("key");
            }
            return;
        }

        if (e.Key == ViewerSettings.FitShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat && FitPageCommand.CanExecute(null, this))
                FitPageCommand.Execute(null, this);
            return;
        }

        if (e.Key == ViewerSettings.ThumbnailShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                TogglePageThumbnails();
            return;
        }

        if (e.Key == ViewerSettings.FitWheelZoomShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                FitWheelZoomButton.IsChecked = !IsFitWheelZoomEnabled;
            return;
        }

        if (e.Key is ViewerSettings.SyncShortcutKey or ViewerSettings.CloseShortcutKey
            or ViewerSettings.RotateRightShortcutKey or ViewerSettings.RotateLeftShortcutKey)
        {
            e.Handled = true;
            if (e.IsRepeat)
                return;

            switch (e.Key)
            {
                case ViewerSettings.SyncShortcutKey: spreadController.Toggle(this); break;
                case ViewerSettings.CloseShortcutKey: spreadController.Close(this); break;
                case ViewerSettings.RotateRightShortcutKey when !IsShowingPageThumbnails: spreadController.Rotate(this, 1); break;
                case ViewerSettings.RotateLeftShortcutKey when !IsShowingPageThumbnails: spreadController.Rotate(this, -1); break;
            }
            return;
        }

        if (e.Key is ViewerSettings.PreviousFileShortcutKey or ViewerSettings.NextFileShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat)
                await GoToFileAsync(e.Key == ViewerSettings.PreviousFileShortcutKey ? -1 : 1);
            return;
        }

        if (e.Key == ViewerSettings.RefreshFileListShortcutKey)
        {
            e.Handled = true;
            if (!e.IsRepeat && !isBusy && documentPath is { } path
                && directoryDocumentCache.CurrentLoad is not { IsCompleted: false })
                await UpdateFileNavigationAsync(path, refresh: true);
            return;
        }

        if (IsShowingPageThumbnails && e.Key is (Key.PageUp or Key.PageDown))
            return;

        if (e.Key is not (Key.PageUp or Key.PageDown or ViewerSettings.PreviousPageShortcutKey or ViewerSettings.NextPageShortcutKey))
            return;

        e.Handled = true;
        var pageTurn = e.Key is Key.PageUp or Key.PageDown
            ? TrackPageTurnKey(e.Key, IsShortcutRepeat(e), e.Timestamp) : default;
        await GoToPageAsync(e.Key is Key.PageUp or ViewerSettings.PreviousPageShortcutKey ? -1 : 1, pageTurn);
    }

    private bool IsShortcutRepeat(KeyEventArgs e)
    {
        // WPFが現在処理しているWindowsメッセージから判定し、前の画面で失われたキーアップの影響を避ける。
        MSG message = ComponentDispatcher.CurrentKeyboardMessage;
        if (message.hwnd == windowHandle && App.GetShortcutRepeat(message, e.Key) is bool repeat)
        {
            if (repeat != e.IsRepeat && e.Key == ViewerSettings.OpenInDocuWorksShortcutKey)
                LogInputState("key.e.repeat.corrected", $"nativeRepeat={repeat} wpfRepeat={e.IsRepeat}");
            return repeat;
        }

        return e.IsRepeat;
    }

    [Conditional(StartupDiagnostics.BuildSymbol)]
    private void AttachStartupDiagnostics()
    {
        // 通常のショートカット処理より先に、WPFが受け取ったEの状態を記録する。
        AddHandler(Keyboard.PreviewKeyDownEvent, new KeyEventHandler(LogShortcutKey), handledEventsToo: true);
        Activated += (_, _) => LogInputState("window.activated");
        Deactivated += (_, _) => LogInputState("window.deactivated");
        IsKeyboardFocusWithinChanged += (_, _) => LogInputState("window.focus.changed");
    }

    private void LogShortcutKey(object sender, KeyEventArgs e)
    {
        Key originalKey = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            Key.DeadCharProcessed => e.DeadCharProcessedKey,
            _ => e.Key
        };
        if (originalKey == ViewerSettings.OpenInDocuWorksShortcutKey)
            LogInputState("key.e.preview", $"key={e.Key} modifiers={Keyboard.Modifiers} repeat={e.IsRepeat} handled={e.Handled}");
    }

    [Conditional(StartupDiagnostics.BuildSymbol)]
    internal void LogInputState(string eventName, string details = "") =>
        StartupDiagnostics.Write(eventName,
            $"window=0x{windowHandle.ToInt64():X} active={IsActive} focusWithin={IsKeyboardFocusWithin} busy={isBusy} loading={isLoadingDocument} hasDocument={documentPath is not null} {StartupDiagnostics.ForegroundWindow()} {details}");

    protected override void OnSourceInitialized(EventArgs e)
    {
        windowHandle = new WindowInteropHelper(this).Handle;
        base.OnSourceInitialized(e);
        syncWindowSource = HwndSource.FromHwnd(windowHandle);
        syncWindowSource?.AddHook(SyncWindowHook);
        LogInputState("window.source.initialized");
    }

    private async void GoToPreviousPage(object sender, ExecutedRoutedEventArgs e) => await GoToPageAsync(-1);

    private async void GoToNextPage(object sender, ExecutedRoutedEventArgs e) => await GoToPageAsync(1);

    private Task GoToPageAsync(int step, PageTurnOptions pageTurn = default) =>
        spreadController.NavigateAsync(this, step, moveFile: false, pageTurn);

    private async Task GoToPageLocallyAsync(int page, PageTurnOptions pageTurn = default)
    {
        if (!CanGoToPage(page))
            return;

        await RunDocumentOperationAsync($"{page}ページ目を描画しています…", "ページを表示できませんでした。",
            () => DisplayPageAsync(page, pageTurn));
    }

    private async Task DisplayPageAsync(int page, PageTurnOptions pageTurn = default)
    {
        var rendered = await session.RenderPreviewPageAsync(page, pageTurn.UseThumbnail && !pageTurn.KeyRelease.IsCancellationRequested);
        HidePageThumbnails();
        currentPage = page;
        ShowPage(rendered, pageRotations.GetValueOrDefault(page), isPageTurn: true);
        SetPageTurnDetailHold(pageTurn.KeyRelease);
        UpdatePageNumber();
    }

    private void ShowPage(RenderedPage page, int rotation = 0, bool isPageTurn = false)
    {
        SetPageTurnDetailHold(default);
        ClearCropSelection();
        Size previousPageSize = viewport.DisplayPageSize;
        fittedPage = page;
        displayedDpi = page.Dpi;
        DocumentPageImage.Source = page.Image;
        DocumentPageImage.Width = page.ReferenceSize.Width;
        DocumentPageImage.Height = page.ReferenceSize.Height;
        viewport.SetPageSize(page.ReferenceSize, rotation);
        if (isPageTurn)
            ResizeWindowForPageOrientation(previousPageSize, viewport.DisplayPageSize);

        ApplyPageTransform();
        UpdateSearchHighlight();
        UpdateZoomStatus();
        UpdateBitmapScaling();
        UpdatePanCursor();
    }

    private void PageCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        viewport.Resize(e.NewSize, preserveScale: isResizingToPage);
        if (!isResizingToPage)
        {
            RefreshPageView();
            if (!applyingSyncBounds)
                spreadController.ScheduleView(this);
        }
    }

    private void PageCanvas_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DocumentPageImage.Source is null || !spreadController.CanInteract(this))
            return;

        CancelCropDrag();
        double previousScale = viewport.Scale;
        Point previousOffset = viewport.Offset;
        bool wasFit = viewport.IsFit;
        Point anchor = e.GetPosition(PageCanvas);
        if (IsFitWheelZoomEnabled)
            ZoomWithWindow(anchor, e.Delta, viewport.DisplayPageSize);
        else
            viewport.Zoom(anchor, e.Delta);

        if (viewport.Scale != previousScale || viewport.Offset != previousOffset || viewport.IsFit != wasFit)
        {
            RefreshPageView();
            spreadController.ScheduleView(this);
        }

        e.Handled = true;
    }

    private void RefreshPageView()
    {
        ApplyPageTransform();
        UpdateZoomStatus();
        UpdatePanAvailability();
        ScheduleDetailRender(isInteracting: true);
    }

    private void PageViewport_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            e.Handled = true;
            spreadController.Close(this);
            return;
        }

        if (IsShowingPageThumbnails)
            return;

        if (SearchTextBox.IsKeyboardFocusWithin)
            PageCanvas.Focus();

        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            e.Handled = true;
            if (cropSelection.IsDragging || cropSelection.HitTest(e.GetPosition(PageCanvas), viewport) != CropHit.None)
                return;

            // ページのドラッグ処理より先に受け取り、元の位置とサイズへの復元はWPFに任せる。
            StopPanning();
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
    }

    private bool CanMoveWindowFromPage => !isBusy && fittedPage is not null && viewport.IsFit
        && WindowState == WindowState.Normal && !IsInActiveSyncLayout;

    private void PageCanvas_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (cropSelection.IsDragging)
        {
            e.Handled = true;
            return;
        }

        Point position = e.GetPosition(PageCanvas);
        if (CanEditCrop && cropSelection.BeginAdjustment(position, viewport))
        {
            e.Handled = CaptureCropDrag();
            return;
        }

        if (viewport.IsFit)
        {
            if (CanMoveWindowFromPage && e.OriginalSource == DocumentPageImage && e.ButtonState == MouseButtonState.Pressed)
            {
                e.Handled = true;
                BeginWindowCaptionDrag(DocumentPageImage.PointToScreen(e.GetPosition(DocumentPageImage)));
            }
            return;
        }

        // マウスをキャプチャして、表示領域の外でもドラッグ終了を受け取る。
        if (!spreadController.CanInteract(this) || !viewport.CanPan || !PageCanvas.CaptureMouse())
            return;

        panPointer = position;
        UpdatePanCursor();
        e.Handled = true;
    }

    private void BeginWindowCaptionDrag(Point screenPosition)
    {
        // 画面座標のXとYを16ビットずつ渡し、タイトルバーと同じ移動をWindowsに任せる。
        int packedPosition = ((int)screenPosition.X & 0xFFFF) | ((int)screenPosition.Y << 16);
        SendMessage(windowHandle, NonClientLeftButtonDownMessage, CaptionHitTest, packedPosition);
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageW", ExactSpelling = true)]
    private static extern nint SendMessage(nint handle, uint message, nint wParam, nint lParam);

    private void PageCanvas_MouseMove(object sender, MouseEventArgs e)
    {
        Point position = e.GetPosition(PageCanvas);
        if (cropSelection.IsDragging)
        {
            MouseButtonState button = cropSelection.Mode == CropHit.NewSelection ? e.RightButton : e.LeftButton;
            if (button == MouseButtonState.Pressed && CanEditCrop)
            {
                cropSelection.Update(position, viewport);
                UpdateCropOverlay();
                UpdatePanCursor(position);
            }
            else
                CancelCropDrag();

            e.Handled = true;
            return;
        }

        if (panPointer is not { } previous)
        {
            if (cropSelection.HasSelection)
                UpdatePanCursor(position);
            return;
        }

        if (e.LeftButton == MouseButtonState.Pressed)
            PanTo(position, previous);
        else
            StopPanning();

        e.Handled = true;
    }

    private async void PageCanvas_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (cropSelection.IsDragging && cropSelection.Mode != CropHit.NewSelection)
        {
            e.Handled = true;
            if (CompleteCropDrag(e.GetPosition(PageCanvas)))
                await ExportCropAsync(saveFile: true);
            return;
        }

        if (panPointer is not { } previous)
            return;

        PanTo(e.GetPosition(PageCanvas), previous);
        StopPanning();
        e.Handled = true;
    }

    private void PageCanvas_LostMouseCapture(object sender, MouseEventArgs e)
    {
        CancelCropDrag();
        StopPanning();
    }

    private void PanTo(Point position, Point previous)
    {
        // 端まで到達した後も差分の基準を更新し、逆方向へすぐ動けるようにする。
        panPointer = position;
        if (viewport.Pan(position - previous))
        {
            ApplyPageTransform();
            spreadController.ScheduleView(this);
        }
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
        bool canInteract = spreadController.CanInteract(this);
        if (!canInteract)
            CancelCropDrag();
        if ((!canInteract || !viewport.CanPan) && panPointer is not null)
            StopPanning();
        else
            UpdatePanCursor();
    }

    private void UpdatePanCursor(Point? position = null)
    {
        Cursor? cropCursor = cropSelection.HasSelection || cropSelection.IsDragging
            ? GetCropCursor(position ?? Mouse.GetPosition(PageCanvas)) : null;
        DocumentPageImage.Cursor = cropCursor is null && CanMoveWindowFromPage ? Cursors.Hand : null;
        PageCanvas.Cursor = cropCursor ?? (!spreadController.CanInteract(this) || !viewport.CanPan ? Cursors.Arrow
            : panPointer is null ? Cursors.Hand : Cursors.SizeAll);
    }

    private void ApplyPageTransform()
    {
        PageTransform.Matrix = viewport.PageToView;
        UpdateCropOverlay();
    }

    private async Task<bool> RunDocumentOperationAsync(string progress, string failure, Func<Task> operation,
        CancellationToken cancellationToken = default)
    {
        BeginDocumentOperation(progress);

        try
        {
            await operation();
            UpdateStatus(documentPath ?? ViewerSettings.OpenDocumentHint);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            UpdateStatus("処理を中止しました。");
        }
        catch (Exception error) when (IsDocuWorksApiUnavailable(error))
        {
            LogInputState("document.operation.failed", StartupDiagnostics.ErrorDetails(error));
            UpdateStatus($"{failure} 対応するDocuWorks x64 APIが見つかりません。");
        }
        catch (Exception error) when (IsDocumentOperationError(error))
        {
            LogInputState("document.operation.failed", StartupDiagnostics.ErrorDetails(error));
            UpdateStatus($"{failure} {error.Message}");
        }
        finally
        {
            EndDocumentOperation();
        }

        return false;
    }

    private void BeginDocumentOperation(string message)
    {
        isBusy = true;
        CancelDetailRender();
        CancelThumbnailLoad();
        UpdateStatus(message);
        DocumentProgressBar.Visibility = Visibility.Visible;
        DocumentProgressBar.IsIndeterminate = true;
        spreadController.RefreshControls(this);
    }

    private void EndDocumentOperation()
    {
        isBusy = false;
        DocumentProgressBar.IsIndeterminate = false;
        DocumentProgressBar.Visibility = Visibility.Collapsed;
        spreadController.RefreshControls(this);

        if (closeWhenReady)
            Close();
        else if (IsShowingPageThumbnails)
            StartThumbnailLoad();
        else
            ScheduleDetailRender();
    }

    private static bool IsDocuWorksApiUnavailable(Exception error) =>
        error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException;

    private static bool IsDocumentOperationError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or FileFormatException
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
            diffCancellation?.Cancel();
            saveCancellation?.Cancel();
            cropCancellation?.Cancel();
            searchCancellation?.Cancel();
            e.Cancel = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        isClosed = true;
        SetPageTurnDetailHold(default);
        EndPageTurnKeyHold();
        LogInputState("window.closed");
        spreadController.Unregister(this);
        syncWindowSource?.RemoveHook(SyncWindowHook);
        directoryDocumentCache.Dispose();
        ClearCropSelection();
        StopPanning();
        CancelDetailRender();
        ClearPageThumbnails();
        session.Dispose();
        fittedPage = null;
        DocumentPageImage.Source = null;
        base.OnClosed(e);
    }
}
