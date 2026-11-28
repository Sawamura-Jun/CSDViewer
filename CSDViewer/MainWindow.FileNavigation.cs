using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Input;

namespace CSDViewer;

public partial class MainWindow
{
    public static RoutedCommand PreviousFileCommand { get; } = new();
    public static RoutedCommand NextFileCommand { get; } = new();

    private readonly DirectoryDocumentListCache directoryDocumentCache = new();

    private void CanGoToPreviousFile(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanStepFile(-1);
    private void CanGoToNextFile(object sender, CanExecuteRoutedEventArgs e) => e.CanExecute = CanStepFile(1);

    private bool CanStepFile(int step) => spreadController.CanInteract(this)
        && (GetAdjacentFile(step) is not null || SyncPartner?.GetAdjacentFile(step) is not null);

    private async void GoToPreviousFile(object sender, ExecutedRoutedEventArgs e) => await GoToFileAsync(-1);
    private async void GoToNextFile(object sender, ExecutedRoutedEventArgs e) => await GoToFileAsync(1);

    private string? GetAdjacentFile(int step) =>
        !isClosed && !isBusy && documentPath is { } path
        && directoryDocumentCache.CurrentLoad is { IsCompletedSuccessfully: true } load
            ? load.Result?.GetNeighbor(Path.GetFileName(path), step) : null;

    private Task GoToFileAsync(int step) => spreadController.NavigateAsync(this, step, moveFile: true);

    private async Task GoToFileLocallyAsync(int step)
    {
        if (GetAdjacentFile(step) is { } path)
            await OpenDocumentAsync(path);
    }

    private async Task UpdateFileNavigationAsync(string path, bool refresh = false)
    {
        var previousLoad = directoryDocumentCache.CurrentLoad;
        var loading = directoryDocumentCache.GetAsync(Path.GetDirectoryName(path)!, refresh);
        if (loading == previousLoad)
            return;

        SetFileNavigationStatus("ファイル一覧を取得中…");
        CommandManager.InvalidateRequerySuggested();

        DirectoryDocumentList? documents;
        try
        {
            documents = await loading;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // 切り替え前のフォルダーから遅れて結果が届いても、現在の表示を更新しない。
        if (isClosed || loading != directoryDocumentCache.CurrentLoad)
            return;

        SetFileNavigationStatus(documents is null ? "ファイル一覧を取得できません (F5で再試行)" : null);
        CommandManager.InvalidateRequerySuggested();
    }

    private void SetFileNavigationStatus(string? message)
    {
        FileNavigationStatusText.Text = message ?? string.Empty;
        FileNavigationStatusText.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
        UIElementAutomationPeer.FromElement(FileNavigationStatusText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
