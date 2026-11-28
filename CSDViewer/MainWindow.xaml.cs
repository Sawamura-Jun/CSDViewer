using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Input;
using CSDViewer.DocuWorks;
using Microsoft.Win32;

namespace CSDViewer;

public partial class MainWindow : Window
{
    private readonly DocuWorksSession session = new();
    private int currentPage;
    private int pageCount;
    private bool isBusy;
    private bool closeWhenReady;

    public MainWindow()
    {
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

        await RunDocumentOperationAsync("文書を読み込んでいます…", "ファイルを開けませんでした。", async () =>
        {
            var opened = await session.OpenAsync(dialog.FileName);
            currentPage = ViewerSettings.FirstPage;
            pageCount = opened.PageCount;
            DocumentPageImage.Source = opened.FirstPage;
            EmptyDocumentText.Visibility = Visibility.Collapsed;
            DocumentNameText.Text = Path.GetFileName(dialog.FileName);
            DocumentNameText.ToolTip = dialog.FileName;
            UpdatePageNumber();
        });
    }

    private async void GoToPreviousPage(object sender, ExecutedRoutedEventArgs e) => await GoToPageAsync(currentPage - 1);

    private async void GoToNextPage(object sender, ExecutedRoutedEventArgs e) => await GoToPageAsync(currentPage + 1);

    private async Task GoToPageAsync(int page)
    {
        if (!CanGoToPage(page))
            return;

        await RunDocumentOperationAsync($"{page}ページ目を描画しています…", "ページを表示できませんでした。", async () =>
        {
            DocumentPageImage.Source = await session.RenderPageAsync(page);
            currentPage = page;
            UpdatePageNumber();
        });
    }

    private async Task RunDocumentOperationAsync(string progress, string failure, Func<Task> operation)
    {
        isBusy = true;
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
        session.Dispose();
        base.OnClosed(e);
    }
}
