using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CSDViewer.DocuWorks;

internal sealed class DocuWorksSession : IDisposable
{
    private readonly Task<Dispatcher> worker;
    private DocuWorksDocument? document;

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

    internal Task<(int PageCount, RenderedPage FirstPage)> OpenAsync(string path, PageRenderTarget target) => RunAsync(() =>
    {
        var nextDocument = DocuWorksDocument.Open(path);
        try
        {
            var firstPage = RenderFittedPage(nextDocument, ViewerSettings.FirstPage, target);

            // 新しい文書の表示が成功してから、現在の文書を切り替える。
            document?.Dispose();
            document = nextDocument;
            return (nextDocument.PageCount, firstPage);
        }
        catch
        {
            nextDocument.Dispose();
            throw;
        }
    });

    internal Task<RenderedPage> RenderFittedPageAsync(int page, PageRenderTarget target) =>
        RunAsync(() => RenderFittedPage(ActiveDocument, page, target));

    internal Task<BitmapSource> RenderDetailAsync(int page, int dpi, CancellationToken cancellationToken) =>
        RunAsync(() => ActiveDocument.RenderPage(page, dpi, cancellationToken), DispatcherPriority.Background, cancellationToken);

    private DocuWorksDocument ActiveDocument => document ?? throw new InvalidOperationException("文書が開かれていません。");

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

internal sealed record RenderedPage(BitmapSource Image, Size ReferenceSize, int Dpi);
