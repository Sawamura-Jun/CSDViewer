using System.IO;
using System.Windows;
using System.Windows.Input;
using CSDViewer.DocuWorks;

namespace CSDViewer;

public partial class MainWindow
{
    public static RoutedCommand CreateDiffCommand { get; } = new();

    private CancellationTokenSource? diffCancellation;

    internal string? DiffDocumentPath => !isClosed && fittedPage is not null ? documentPath : null;

    private void CanCreateDiff(object sender, CanExecuteRoutedEventArgs e) =>
        e.CanExecute = !spreadController.IsCreatingDiff && spreadController.CanInteract(this) && DiffDocumentPath is not null;

    private async void CreateDiff(object sender, ExecutedRoutedEventArgs e) => await CreateDiffAsync();

    private async Task CreateDiffAsync()
    {
        if (spreadController.IsCreatingDiff || !spreadController.CanInteract(this))
            return;
        if (DiffDocumentPath is not { } newPath)
        {
            UpdateStatus("新版の文書を開いてください。");
            return;
        }

        string outputDirectory = DocuWorksDiff.GetOutputDirectory();
        if (outputDirectory.Length == 0)
        {
            UpdateStatus("差分の保存先となるピクチャフォルダーを取得できませんでした。");
            return;
        }
        if (spreadController.NearestDocumentWindow(this, outputDirectory)?.DiffDocumentPath is not { } oldPath)
        {
            UpdateStatus("比較する旧版を別のウィンドウで開いてください。");
            return;
        }

        string stagingPath = DocuWorksDiff.GetStagingPath(outputDirectory);
        using var cancellation = new CancellationTokenSource();
        diffCancellation = cancellation;
        spreadController.IsCreatingDiff = true;
        StopPanning();

        string comparison = $"旧版 {Path.GetFileName(oldPath)} ／ 新版 {Path.GetFileName(newPath)}";
        var progress = new Progress<(int Completed, int Total)>(value =>
        {
            if (diffCancellation != cancellation || !isBusy)
                return;
            DocumentProgressBar.Maximum = value.Total;
            DocumentProgressBar.Value = value.Completed;
            DocumentProgressBar.IsIndeterminate = false;
            UpdateStatus(value.Completed == value.Total
                ? "差分ファイルを保存しています…"
                : $"差分を比較しています ({value.Completed + 1} / {value.Total})　{comparison}");
        });

        string? output = null;
        try
        {
            bool saved = await RunDocumentOperationAsync($"差分を準備しています…　{comparison}",
                "差分ファイルを保存できませんでした。", async () =>
                {
                    output = await session.WriteDiffAsync(oldPath, stagingPath, progress, cancellation.Token);
                }, cancellation.Token);

            if (saved && output is not null && !isClosed)
            {
                UpdateStatus($"差分を保存しました。{output}");
                if (Application.Current is App app)
                    app.OpenWindow(output);
            }
        }
        finally
        {
            await Task.Run(() => DocuWorksDiff.DeleteStagingFile(stagingPath));
            diffCancellation = null;
            spreadController.IsCreatingDiff = false;
            CommandManager.InvalidateRequerySuggested();
        }
    }
}
