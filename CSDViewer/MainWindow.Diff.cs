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
        if (DocuWorksDiff.GetOutputPath(newPath) is not { } output)
        {
            UpdateStatus("差分の保存先となるピクチャフォルダーを取得できませんでした。");
            return;
        }
        if (spreadController.NearestDocumentWindow(this, output)?.DiffDocumentPath is not { } oldPath)
        {
            UpdateStatus("比較する旧版を別のウィンドウで開いてください。");
            return;
        }

        string stagingPath = DocuWorksDiff.GetStagingPath(output);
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

        MainWindow[] resultWindows = [];
        try
        {
            bool saved = await RunDocumentOperationAsync($"差分を準備しています…　{comparison}",
                "差分ファイルを保存できませんでした。", async () =>
                {
                    await session.WriteDiffAsync(oldPath, stagingPath, progress, cancellation.Token);
                    resultWindows = await PublishDiffAsync(stagingPath, output, cancellation.Token);
                }, cancellation.Token);

            if (saved && !isClosed)
            {
                UpdateStatus($"差分を保存しました。{output}");
                var existing = resultWindows.FirstOrDefault(window => !window.isClosed);
                if (existing is not null)
                    existing.Activate();
                else if (Application.Current is App app)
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

    private async Task<MainWindow[]> PublishDiffAsync(string stagingPath, string output, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        MainWindow[] resultWindows = spreadController.FindDocumentWindows(output);
        if (resultWindows.Any(window => window.isBusy))
            throw new IOException("差分を表示しているウィンドウの処理が終わってから、もう一度実行してください。");

        // SDKが開いている差分は置き換えられないため、表示を保ったままハンドルだけを解放する。
        foreach (var window in resultWindows)
            window.BeginDocumentOperation("差分ファイルを更新しています…");
        try
        {
            await Task.WhenAll(resultWindows.Select(window => window.session.ReleaseDocumentHandleAsync()));
            await Task.Run(() => File.Move(stagingPath, output, overwrite: true), token);
        }
        finally
        {
            foreach (var window in resultWindows)
            {
                window.UpdateStatus(output);
                window.EndDocumentOperation();
            }
        }

        await Task.WhenAll(resultWindows.Where(window => !window.isClosed).Select(window => window.OpenDocumentAsync(output)));
        return resultWindows;
    }
}
