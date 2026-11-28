using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class DocuWorksDiffTests
{
    [Fact]
    public Task ComparePage_UsesCstViewerColorsAndPadsTheRightAndBottomWithWhite() => RunOnSta(() =>
    {
        var oldPage = CreatePage(3, 1, Colors.Black, Colors.White, Colors.Cyan);
        var newPage = CreatePage(2, 2, Colors.White, Colors.Black, Colors.Black, Colors.White);
        BitmapSource diff = DocuWorksDiff.ComparePage(oldPage, newPage, ViewerSettings.DiffDpi);

        Assert.Equal(400, diff.DpiX);
        Assert.Equal(400, diff.DpiY);
        Assert.Equal(3, diff.PixelWidth);
        Assert.Equal(2, diff.PixelHeight);
        Assert.Equal(ToBgr(Colors.Blue, Colors.Red, Colors.Blue, Colors.Red, Colors.White, Colors.White), ReadPixels(diff));
    });

    [Fact]
    public Task ComparePage_KeepsUnchangedPixelsAndMarksEqualBrightnessColorChangesRed() => RunOnSta(() =>
    {
        var oldPage = CreatePage(2, 1, Colors.Blue, Colors.Black);
        var newPage = CreatePage(2, 1, Colors.Lime, Colors.Black);
        Assert.Equal(ToBgr(Colors.Red, Colors.Black), ReadPixels(DocuWorksDiff.ComparePage(oldPage, newPage, ViewerSettings.DiffDpi)));
    });

    [Fact]
    public Task ComparePage_TreatsMissingPageAsBlank() => RunOnSta(() =>
    {
        var page = CreatePage(2, 1, Colors.White, Colors.Black);
        Assert.Equal(ToBgr(Colors.White, Colors.Red), ReadPixels(DocuWorksDiff.ComparePage(null, page, ViewerSettings.DiffDpi)));
        Assert.Equal(ToBgr(Colors.White, Colors.Blue), ReadPixels(DocuWorksDiff.ComparePage(page, null, ViewerSettings.DiffDpi)));
    });

    [Fact]
    public Task ComparePage_MarksIdenticalPages() => RunOnSta(() =>
    {
        var page = CreatePage(240, 300, Enumerable.Repeat(Colors.White, 240 * 300).ToArray());
        byte[] pixels = ReadPixels(DocuWorksDiff.ComparePage(page, page, ViewerSettings.DiffDpi));
        Assert.Contains(Enumerable.Range(0, pixels.Length / 3),
            index => pixels[index * 3 + 2] > 240 && pixels[index * 3] < 100);
        Assert.Equal(ToBgr(Colors.White), pixels[..3]);
        Assert.Equal(ToBgr(Colors.White), pixels[^3..]);
    });

    [Fact]
    public void GetOutputPath_UsesPicturesAndNewDocumentBaseName()
    {
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolderOption.DoNotVerify);
        string? output = pictures.Length == 0 ? null : Path.Combine(pictures, "新版 図面_dif.xdw");
        string newPath = Path.Combine(Path.GetTempPath(), "新版 図面.xbd");
        Assert.Equal(output, DocuWorksDiff.GetOutputPath(newPath));
    }

    private static BitmapSource CreatePage(int width, int height, params Color[] colors) =>
        BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr24, null, ToBgr(colors), width * 3);

    private static byte[] ToBgr(params Color[] colors) => colors.SelectMany(color => new[] { color.B, color.G, color.R }).ToArray();

    private static byte[] ReadPixels(BitmapSource image)
    {
        int stride = image.PixelWidth * 3;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        return pixels;
    }

    private static Task RunOnSta(Action test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                test();
                completion.SetResult();
            }
            catch (Exception error)
            {
                completion.SetException(error);
            }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }
}
