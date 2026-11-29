using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using CSDViewer.DocuWorks;

namespace CSDViewer.Ocr;

internal static class DocuWorksOcr
{
    // CSTViewerと同様に、大判ページを複数ウィンドウで同時に前処理しない。
    private static readonly SemaphoreSlim OcrGate = new(1);

    public static Task<DocuWorksOcrIndex> RecognizePagesAsync(int pageCount,
        Func<int, CancellationToken, Task<RenderedPage>> renderPage, CancellationToken token,
        IProgress<int>? preparedPages = null,
        Func<Stream, IReadOnlyList<Size>, CancellationToken, Task<OcrSearchPage[]>>? recognize = null) =>
        Task.Run(async () =>
        {
            await OcrGate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (recognize is null)
                {
                    var startInfo = TesseractOcr.CreateStartInfo();
                    recognize = (input, sizes, cancellationToken) =>
                        TesseractOcr.RecognizeSearchPagesAsync(input, startInfo, sizes, cancellationToken);
                }

                var frames = new BitmapFrame[pageCount];
                var sizes = new Size[pageCount];
                var referenceSizes = new Size[pageCount];
                for (int index = 0; index < frames.Length; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var page = await renderPage(ViewerSettings.FirstPage + index, token).ConfigureAwait(false);
                    BitmapFrame frame = DrawingLineRemoval.PrepareFrame(page.Image, page.Dpi, token);
                    frames[index] = frame;
                    sizes[index] = new Size(frame.PixelWidth, frame.PixelHeight);
                    referenceSizes[index] = page.ReferenceSize;
                    preparedPages?.Report(index + 1);
                }

                int workerCount = Math.Min(pageCount, Math.Min(OcrSearchSettings.MaxTesseractProcesses,
                    Environment.ProcessorCount));
                OcrSearchPage[] pages = await RecognizeBatchesAsync(frames, sizes, workerCount, recognize, token)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                return new DocuWorksOcrIndex(pages, referenceSizes);
            }
            finally
            {
                OcrGate.Release();
            }
        }, token);

    private static async Task<OcrSearchPage[]> RecognizeBatchesAsync(BitmapFrame[] frames, Size[] sizes, int workerCount,
        Func<Stream, IReadOnlyList<Size>, CancellationToken, Task<OcrSearchPage[]>> recognize, CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var tasks = new Task<OcrSearchPage[]>[workerCount];
        int firstPage = 0;
        int pagesPerWorker = frames.Length / workerCount;
        int remainder = frames.Length % workerCount;
        for (int worker = 0; worker < workerCount; worker++)
        {
            // 連続するページを均等に割り当て、各プロセスで認識モデルを使い回す。
            int count = pagesPerWorker + (worker < remainder ? 1 : 0);
            tasks[worker] = RecognizeBatchAsync(frames.AsMemory(firstPage, count),
                sizes[firstPage..(firstPage + count)], recognize, cancellation);
            firstPage += count;
        }

        // WhenAllの結果は完了順ではなく、渡したタスクの順に並ぶ。
        OcrSearchPage[][] batches = await Task.WhenAll(tasks).ConfigureAwait(false);
        return batches.SelectMany(batch => batch).ToArray();
    }

    private static async Task<OcrSearchPage[]> RecognizeBatchAsync(ReadOnlyMemory<BitmapFrame> frames, Size[] sizes,
        Func<Stream, IReadOnlyList<Size>, CancellationToken, Task<OcrSearchPage[]>> recognize,
        CancellationTokenSource cancellation)
    {
        try
        {
            cancellation.Token.ThrowIfCancellationRequested();
            string path = Path.Combine(Path.GetTempPath(), $"CSDViewer-OCR-{Guid.NewGuid():N}.tif");
            // ストリームを閉じると、キャンセルや失敗時にも一時TIFFが削除される。
            using var input = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read | FileShare.Delete,
                ViewerSettings.DesktopSaveBufferSize, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
            DrawingLineRemoval.WriteTiff(input, frames.Span, cancellation.Token);
            input.Position = 0;
            return await recognize(input, sizes, cancellation.Token).ConfigureAwait(false);
        }
        catch
        {
            // 一組でも失敗したら、残りのTesseractも終了させる。
            cancellation.Cancel();
            throw;
        }
    }
}

internal sealed record DocuWorksOcrIndex(OcrSearchPage[] Pages, Size[] ReferenceSizes)
{
    public DocuWorksSearchResults Search(string text, CancellationToken token)
    {
        Rect[][] matches = OcrTextSearch.FindMatches(Pages, text, token);
        var hits = new List<DocuWorksSearchHit>();
        for (int index = 0; index < matches.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            Size pageSize = ReferenceSizes[index];
            foreach (Rect area in matches[index])
            {
                // Tesseractの画像内の比率を、ページ表示の基準座標に戻す。
                var rect = new Rect(area.X * pageSize.Width, area.Y * pageSize.Height,
                    area.Width * pageSize.Width, area.Height * pageSize.Height);
                hits.Add(new DocuWorksSearchHit(ViewerSettings.FirstPage + index, [rect]));
            }
        }
        return new DocuWorksSearchResults(hits, UnsearchablePages: 0);
    }
}
