using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace CSDViewer;

public partial class MainWindow
{
    private readonly DispatcherTimer detailTimer;
    private CancellationTokenSource? detailRequest;
    private BitmapSource? previewPage;
    private int displayedDpi = ViewerSettings.PreviewRenderDpi;

    private void ScheduleDetailRender()
    {
        CancelDetailRender();
        if (!isBusy && previewPage is not null)
            detailTimer.Start();
    }

    private void CancelDetailRender()
    {
        detailTimer.Stop();
        detailRequest?.Cancel();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ScheduleDetailRender();
    }

    private async void DetailTimer_Tick(object? sender, EventArgs e)
    {
        detailTimer.Stop();
        if (isBusy || previewPage is not { } preview)
            return;

        DpiScale screenDpi = VisualTreeHelper.GetDpi(PageCanvas);
        double screenScale = Math.Max(screenDpi.DpiScaleX, screenDpi.DpiScaleY);
        int dpi = viewport.IsFit ? ViewerSettings.PreviewRenderDpi
            : PageDetailResolution.SelectDpi(preview.PixelWidth, preview.PixelHeight, viewport.Scale * screenScale);

        if (dpi == ViewerSettings.PreviewRenderDpi)
        {
            if (displayedDpi != dpi)
            {
                DocumentPageImage.Source = preview;
                displayedDpi = dpi;
            }

            return;
        }

        if (dpi <= displayedDpi)
            return;

        using var request = new CancellationTokenSource();
        detailRequest = request;
        try
        {
            var image = await session.RenderDetailAsync(currentPage, dpi, request.Token);
            if (request.IsCancellationRequested)
                return;

            // プレビューと同じ表示寸法で画像だけを差し替え、倍率と位置を維持する。
            DocumentPageImage.Source = image;
            displayedDpi = dpi;
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // ホイール入力やページ移動で不要になった詳細描画を破棄する。
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException)
        {
            Trace.TraceWarning("DocuWorksの詳細描画に失敗しました。{0}", error.Message);
        }
        finally
        {
            if (detailRequest == request)
                detailRequest = null;
        }
    }
}
