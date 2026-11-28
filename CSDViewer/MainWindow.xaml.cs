using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CSDViewer.DocuWorks;
using Microsoft.Win32;

namespace CSDViewer;

public partial class MainWindow : Window
{
    private readonly DocuWorksSession session = new();
    private readonly PageViewport viewport = new();
    private int currentPage;
    private int pageCount;
    private bool isBusy;
    private bool closeWhenReady;

    public MainWindow()
    {
        detailTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(ViewerSettings.DetailRenderDelayMilliseconds)
        };
        detailTimer.Tick += DetailTimer_Tick;
        InitializeComponent();
    }

    private void CanOpenDocument(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = !isBusy;

    private void CanGoToPreviousPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanGoToPage(currentPage - 1);

    private void CanGoToNextPage(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanGoToPage(currentPage + 1);

    private bool CanGoToPage(int page) => !isBusy && page >= ViewerSettings.FirstPage && page <= pageCount;

    private async void OpenDocument(object sender, ExecutedRoutedEventArgs e)
    {
        if (isBusy)
            return;

        var dialog = new OpenFileDialog { Filter = ViewerSettings.DocumentFilter };
        if (dialog.ShowDialog(this) != true)
            return;

        await OpenDocumentAsync(dialog.FileName);
    }

    internal async Task OpenDocumentAsync(string path)
    {
        if (isBusy)
            return;

        if (!IsSupportedDocument(path))
        {
            UpdateStatus("DocuWorksファイル（.xdw／.xbd）を指定してください。");
            return;
        }

        await RunDocumentOperationAsync("文書を読み込んでいます…", "ファイルを開けませんでした。", async () =>
        {
            string fullPath;
            try
            {
                // 起動引数の相対パスを、起動元のフォルダーを基準に解決する。
                fullPath = Path.GetFullPath(path);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException)
            {
                throw new IOException("ファイルのパスが無効です。", error);
            }

            var opened = await session.OpenAsync(fullPath);
            currentPage = ViewerSettings.FirstPage;
            pageCount = opened.PageCount;
            ShowPage(opened.FirstPage);
            EmptyDocumentText.Visibility = Visibility.Collapsed;
            DocumentNameText.Text = Path.GetFileName(fullPath);
            DocumentNameText.ToolTip = fullPath;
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
            ? paths.FirstOrDefault(IsSupportedDocument)
            : null;

    private static bool IsSupportedDocument(string path)
    {
        string? extension = Path.GetExtension(path);
        return string.Equals(extension, ".xdw", StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, ".xbd", StringComparison.OrdinalIgnoreCase);
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.PageUp or Key.PageDown))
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
            ShowPage(await session.RenderPageAsync(page));
            currentPage = page;
            UpdatePageNumber();
        });
    }

    private void ShowPage(BitmapSource image)
    {
        previewPage = image;
        displayedDpi = ViewerSettings.PreviewRenderDpi;
        DocumentPageImage.Source = image;
        DocumentPageImage.Width = image.PixelWidth;
        DocumentPageImage.Height = image.PixelHeight;
        viewport.SetPageSize(new Size(image.PixelWidth, image.PixelHeight));
        ApplyPageTransform();
    }

    private void PageCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        viewport.Resize(e.NewSize);
        ApplyPageTransform();
        ScheduleDetailRender();
    }

    private void PageCanvas_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (DocumentPageImage.Source is null)
            return;

        viewport.Zoom(e.GetPosition(PageCanvas), e.Delta);
        ApplyPageTransform();
        ScheduleDetailRender();
        e.Handled = true;
    }

    private void ApplyPageTransform() =>
        PageTransform.Matrix = new Matrix(viewport.Scale, 0, 0, viewport.Scale, viewport.Offset.X, viewport.Offset.Y);

    private async Task RunDocumentOperationAsync(string progress, string failure, Func<Task> operation)
    {
        isBusy = true;
        CancelDetailRender();
        UpdateStatus(progress);
        DocumentProgressBar.Visibility = Visibility.Visible;
        DocumentProgressBar.IsIndeterminate = true;
        CommandManager.InvalidateRequerySuggested();

        try
        {
            await operation();
            UpdateStatus(string.Empty);
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or EntryPointNotFoundException)
        {
            UpdateStatus($"{failure} 対応するDocuWorks x64 APIが見つかりません。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException)
        {
            UpdateStatus($"{failure} {error.Message}");
        }
        finally
        {
            isBusy = false;
            DocumentProgressBar.IsIndeterminate = false;
            DocumentProgressBar.Visibility = Visibility.Collapsed;
            CommandManager.InvalidateRequerySuggested();

            if (closeWhenReady)
                Close();
            else if (!viewport.IsFit || displayedDpi != ViewerSettings.PreviewRenderDpi)
                ScheduleDetailRender();
        }
    }

    private void UpdatePageNumber()
    {
        PageNumberText.Text = $"{currentPage} / {pageCount}";
        AutomationProperties.SetName(PageNumberText, $"{pageCount}ページ中{currentPage}ページ目");
        UIElementAutomationPeer.FromElement(PageNumberText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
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
        CancelDetailRender();
        session.Dispose();
        base.OnClosed(e);
    }
}
