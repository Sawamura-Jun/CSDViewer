using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CSDViewer.DocuWorks;

namespace CSDViewer;

public partial class MainWindow
{
    private readonly DispatcherTimer detailTimer;
    private CancellationTokenSource? detailRequest;
    private RenderedPage? fittedPage;
    private int displayedDpi;
    private bool usePageTurnFitDpi;

    private PageRenderTarget GetPageRenderTarget()
    {
        DpiScale screenDpi = VisualTreeHelper.GetDpi(PageCanvas);
        return new PageRenderTarget(PageCanvas.RenderSize, Math.Max(screenDpi.DpiScaleX, screenDpi.DpiScaleY));
    }

    private void ScheduleDetailRender(bool isInteracting = false)
    {
        CancelDetailRender();
        if (isBusy || IsShowingPageThumbnails || fittedPage is null)
            return;

        // ホイール操作とウィンドウのリサイズ中は、応答性を優先する。
        if (isInteracting)
            RenderOptions.SetBitmapScalingMode(DocumentPageImage, BitmapScalingMode.LowQuality);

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
        if (isBusy || fittedPage is not { } fit)
            return;

        int dpi = GetPageRenderTarget().SelectDpi(viewport.Scale);
        // ページめくり後の全体表示は240 DPIとし、拡大中は必要に応じて解像度を上げる。
        if (usePageTurnFitDpi)
            dpi = viewport.IsFit ? ViewerSettings.PageTurnFitDpi : Math.Max(ViewerSettings.PageTurnFitDpi, dpi);

        // 縮小後も現在の表示に合うDPIを選ぶ。全体表示の画像は同じDPIのときに再利用する。
        BitmapSource? cachedImage = dpi == fit.Dpi ? fit.Image
            : dpi == displayedDpi ? DocumentPageImage.Source as BitmapSource : null;
        if (cachedImage is not null)
        {
            ShowSettledPageImage(cachedImage, dpi);
            return;
        }

        UpdateSettledBitmapScaling();

        using var request = new CancellationTokenSource();
        detailRequest = request;
        try
        {
            var image = await session.RenderDetailAsync(currentPage, dpi, request.Token);
            if (request.IsCancellationRequested)
                return;

            ShowSettledPageImage(image, dpi);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // ホイール入力やページ移動で不要になった詳細描画を破棄する。
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or FileFormatException or NotSupportedException or OutOfMemoryException)
        {
            Trace.TraceWarning("DocuWorksの詳細描画に失敗しました。{0}", error.Message);
        }
        finally
        {
            if (detailRequest == request)
                detailRequest = null;
        }
    }

    private void ShowSettledPageImage(BitmapSource image, int dpi)
    {
        // 表示寸法を基準座標のまま保ち、画像だけを差し替える。
        DocumentPageImage.Source = image;
        displayedDpi = dpi;

        // ウィンドウをリサイズした後の全体表示も保持し、ズームを戻すときに使う。
        if (viewport.IsFit && fittedPage is { } fit && fit.Dpi != dpi)
            fittedPage = fit with { Image = image, Dpi = dpi };

        UpdateSettledBitmapScaling();
    }

    private void UpdateSettledBitmapScaling()
    {
        if (DocumentPageImage.Source is not BitmapSource image)
            return;

        // 細線が画素の間に落ちないよう、縮小表示には周囲の画素を取り込む補間を使う。
        DpiScale screenDpi = VisualTreeHelper.GetDpi(PageCanvas);
        double displayWidth = DocumentPageImage.Width * viewport.Scale * screenDpi.DpiScaleX;
        double displayHeight = DocumentPageImage.Height * viewport.Scale * screenDpi.DpiScaleY;
        bool isDownsampling = displayWidth < image.PixelWidth || displayHeight < image.PixelHeight;
        RenderOptions.SetBitmapScalingMode(DocumentPageImage,
            isDownsampling ? BitmapScalingMode.HighQuality : BitmapScalingMode.Linear);
    }
}
