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

    internal Task<(int PageCount, BitmapSource FirstPage)> OpenAsync(string path) => RunAsync(() =>
    {
        var nextDocument = DocuWorksDocument.Open(path);
        try
        {
            var firstPage = nextDocument.RenderPage(ViewerSettings.FirstPage);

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

    internal Task<BitmapSource> RenderPageAsync(int page) => RunAsync(() =>
    {
        var activeDocument = document ?? throw new InvalidOperationException("文書が開かれていません。");
        return activeDocument.RenderPage(page);
    });

    private async Task<T> RunAsync<T>(Func<T> operation)
    {
        var dispatcher = await worker.ConfigureAwait(false);
        return await dispatcher.InvokeAsync(operation).Task.ConfigureAwait(false);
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
