using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CSDViewer.Ocr;

namespace CSDViewer.DocuWorks;

internal sealed class DocuWorksSession : IDisposable
{
    private readonly Task<Dispatcher> worker;
    private DocuWorksDocument? document;
    private string? documentPath;

    internal DocuWorksSession()
    {
        var ready = new TaskCompletionSource<Dispatcher>(TaskCreationOptions.RunContinuationsAsynchronously);
        // 文書ハンドルの作成から解放までを専用スレッドで直列に実行する。
        var thread = new Thread(() =>
        {
            ready.SetResult(Dispatcher.CurrentDispatcher);
            Dispatcher.Run();
        })
        {
            IsBackground = true,
            Name = "DocuWorks document"
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        worker = ready.Task;
    }

    internal Task<Size> ReadFirstPageSizeAsync(string path) => RunAsync(() =>
    {
        using var startupDocument = DocuWorksDocument.Open(path);
        return startupDocument.GetPageReferenceSize(ViewerSettings.FirstPage);
    });

    internal Task<(int PageCount, RenderedPage FirstPage)> OpenAsync(string path, PageRenderTarget target) => RunAsync(() =>
    {
        var nextDocument = DocuWorksDocument.Open(path);
        try
        {
            var firstPage = RenderFittedPage(nextDocument, ViewerSettings.FirstPage, target);

            // 新しい文書の表示が成功してから、現在の文書を切り替える。
            document?.Dispose();
            document = nextDocument;
            documentPath = path;
            return (nextDocument.PageCount, firstPage);
        }
        catch
        {
            nextDocument.Dispose();
            throw;
        }
    });

    internal Task<RenderedPage> RenderPreviewPageAsync(int page, bool useThumbnail) => RunAsync(() =>
    {
        var activeDocument = ActiveDocument;
        Size referenceSize = activeDocument.GetPageReferenceSize(page);
        if (useThumbnail)
        {
            try
            {
                // サムネイルは描画DPIを指定して取得する画像ではない。
                return new RenderedPage(activeDocument.ReadThumbnail(page, CancellationToken.None), referenceSize, RenderedPage.UnspecifiedDpi);
            }
            catch (Exception error) when (error is IOException or NotSupportedException or EntryPointNotFoundException)
            {
                // サムネイルが取得できないページも、通常の描画で表示する。
            }
        }

        const int dpi = ViewerSettings.PageTurnPreviewDpi;
        return new RenderedPage(activeDocument.RenderPage(page, dpi), referenceSize, dpi);
    });

    internal Task<BitmapSource> RenderDetailAsync(int page, int dpi, CancellationToken cancellationToken) =>
        RunAsync(() => ActiveDocument.RenderPage(page, dpi, cancellationToken), DispatcherPriority.Background, cancellationToken);

    internal Task<BitmapSource> ReadThumbnailAsync(int page, CancellationToken cancellationToken) =>
        RunAsync(() => ActiveDocument.ReadThumbnail(page, cancellationToken), DispatcherPriority.Background, cancellationToken);

    internal Task<DocuWorksSearchResults> SearchAsync(string text, CancellationToken token) =>
        RunAsync(() => ActiveDocument.Search(text, token), cancellationToken: token);

    internal Task<DocuWorksOcrIndex> RecognizePagesAsync(int pageCount, CancellationToken token, IProgress<int> preparedPages) =>
        DocuWorksOcr.RecognizePagesAsync(pageCount, RenderOcrPageAsync, token, preparedPages);

    private Task<RenderedPage> RenderOcrPageAsync(int page, CancellationToken token) => RunAsync(() =>
    {
        var activeDocument = ActiveDocument;
        Size referenceSize = activeDocument.GetPageReferenceSize(page);
        const int dpi = OcrSearchSettings.RasterDpi;
        return new RenderedPage(activeDocument.RenderPage(page, dpi, token), referenceSize, dpi);
    }, cancellationToken: token);

    internal Task<PageCropPng> RenderCropAsync(int page, Size referenceSize, Rect selection, int rotation,
        CancellationToken token) => RunAsync(() =>
    {
        BitmapSource image = ActiveDocument.RenderPage(page, ViewerSettings.CropDpi, token);
        token.ThrowIfCancellationRequested();
        return PageCropPng.Encode(image, referenceSize, selection, rotation);
    }, cancellationToken: token);

    internal Task<string> WriteDiffAsync(string oldPath, string stagingPath, IProgress<(int Completed, int Total)> progress,
        CancellationToken token) => RunAsync(() =>
    {
        using var oldDocument = string.Equals(oldPath, ActiveDocumentPath, StringComparison.OrdinalIgnoreCase)
            ? null : DocuWorksDocument.Open(oldPath);
        var newDocument = ActiveDocument;
        return DocuWorksDiff.Write(oldDocument ?? newDocument, newDocument, ActiveDocumentPath, stagingPath, progress, token);
    }, cancellationToken: token);

    internal async Task OpenInViewerAsync(int page, string zoomArgument, WindowScreen.WindowPlacement? placement)
    {
        var (process, path) = await RunAsync(() =>
        {
            string path = ActiveDocumentPath;
            var startInfo = DocuWorksViewer.CreateStartInfo(path, page, zoomArgument);
            // 元ファイルのハンドルを閉じ、標準ビューアーが複製の確認なしで開けるようにする。
            ReleaseDocumentHandle();
            return (DocuWorksViewer.Start(startInfo), path);
        }).ConfigureAwait(false);

        using (process)
        {
            if (placement is { } bounds)
                await DocuWorksViewer.ApplyPlacementAsync(process, path, bounds).ConfigureAwait(false);
        }
    }

    private void ReleaseDocumentHandle()
    {
        document?.Dispose();
        document = null;
    }

    private string ActiveDocumentPath => documentPath ?? throw new InvalidOperationException("文書が開かれていません。");

    // ハンドルを一時的に解放した場合は、次の描画時に文書を開き直す。
    private DocuWorksDocument ActiveDocument => document ??= DocuWorksDocument.Open(ActiveDocumentPath);

    private static RenderedPage RenderFittedPage(DocuWorksDocument document, int page, PageRenderTarget target)
    {
        Size referenceSize = document.GetPageReferenceSize(page);
        int dpi = target.SelectFitDpi(referenceSize);
        return new RenderedPage(document.RenderPage(page, dpi), referenceSize, dpi);
    }

    private async Task<T> RunAsync<T>(Func<T> operation, DispatcherPriority priority = DispatcherPriority.Normal,
        CancellationToken cancellationToken = default)
    {
        var dispatcher = await worker.ConfigureAwait(false);
        // 未実行の詳細描画は取り消せるようにし、通常のページ描画を優先する。
        return await dispatcher.InvokeAsync(operation, priority, cancellationToken).Task.ConfigureAwait(false);
    }

    private async Task RunAsync(Action operation, CancellationToken cancellationToken = default)
    {
        var dispatcher = await worker.ConfigureAwait(false);
        await dispatcher.InvokeAsync(operation, DispatcherPriority.Normal, cancellationToken).Task.ConfigureAwait(false);
    }

    public void Dispose()
    {
        var dispatcher = worker.GetAwaiter().GetResult();
        dispatcher.Invoke(() =>
        {
            document?.Dispose();
            dispatcher.BeginInvokeShutdown(DispatcherPriority.Normal);
        });
    }
}

internal sealed record RenderedPage(BitmapSource Image, Size ReferenceSize, int Dpi)
{
    internal const int UnspecifiedDpi = 0;
}
