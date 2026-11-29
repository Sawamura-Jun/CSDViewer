using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CSDViewer.DocuWorks;
using CSDViewer.Ocr;

namespace CSDViewer.Tests;

public class TesseractSearchTests
{
    [Theory]
    [InlineData("ティケット", "テイケツト")]
    [InlineData("Ｂｒａｃｋｅｔ", "bracket")]
    public void SearchUsesTheCstViewerNormalizationAndMapsTheWordToPageCoordinates(string word, string query)
    {
        string tsv = string.Join('\n', "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext",
            "1\t1\t0\t0\t0\t0\t0\t0\t400\t200\t-1\t",
            "1\t2\t0\t0\t0\t0\t0\t0\t400\t200\t-1\t",
            "4\t2\t1\t1\t1\t0\t40\t20\t100\t40\t-1\t",
            $"5\t2\t1\t1\t1\t1\t40\t20\t100\t40\t90\t{word}");
        OcrSearchPage[] pages = TesseractOcr.ParseTsv(tsv, [new Size(400, 200), new Size(400, 200)]);
        var index = new DocuWorksOcrIndex(pages, [new Size(200, 100), new Size(200, 100)]);

        DocuWorksSearchHit hit = Assert.Single(index.Search(query, CancellationToken.None).Hits);
        Assert.Equal(2, hit.Page);
        Assert.Equal(new Rect(20, 10, 50, 20), Assert.Single(hit.Rectangles));
    }

    [Fact]
    public async Task RecognitionSplitsContiguousPagesAcrossWorkersAndPreservesOrder()
    {
        const int pageCount = 9;
        const int firstWidth = 140;
        const int height = 110;
        int expectedWorkers = Math.Min(pageCount, Math.Min(OcrSearchSettings.MaxTesseractProcesses, Environment.ProcessorCount));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var allWorkersStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var laterBatchCompleted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int started = 0;

        DocuWorksOcrIndex index = await DocuWorksOcr.RecognizePagesAsync(pageCount, (page, _) =>
        {
            int width = firstWidth + page - ViewerSettings.FirstPage;
            var pixels = Enumerable.Repeat(byte.MaxValue, width * height).ToArray();
            var bitmap = BitmapSource.Create(width, height, 400, 400, PixelFormats.Gray8, null, pixels, width);
            bitmap.Freeze();
            return Task.FromResult(new RenderedPage(bitmap, new Size(width / 2.0, height / 2.0), 400));
        }, timeout.Token, recognize: async (input, sizes, token) =>
        {
            // TIFFを読み直して、分割したページの並びと解像度を確認する。
            var decoder = new TiffBitmapDecoder(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            Assert.Equal(sizes.ToArray(), decoder.Frames.Select(frame => new Size(frame.PixelWidth, frame.PixelHeight)).ToArray());
            Assert.All(decoder.Frames, frame => Assert.Equal(1, frame.Format.BitsPerPixel));
            Assert.Equal(Enumerable.Range((int)sizes[0].Width, sizes.Count), sizes.Select(size => (int)size.Width));
            if (Interlocked.Increment(ref started) == expectedWorkers)
                allWorkersStarted.SetResult();
            await allWorkersStarted.Task.WaitAsync(token);
            if (expectedWorkers > 1 && sizes[0].Width == firstWidth)
                await laterBatchCompleted.Task.WaitAsync(token);
            else
                laterBatchCompleted.TrySetResult();
            return sizes.Select(size => new OcrSearchPage([], size)).ToArray();
        });

        Assert.Equal(expectedWorkers, started);
        Assert.Equal(Enumerable.Range(firstWidth, pageCount), index.Pages.Select(page => (int)page.PixelSize.Width));
        Assert.Equal(new Size((firstWidth + pageCount - 1) / 2.0, height / 2.0), index.ReferenceSizes[^1]);
    }
}
