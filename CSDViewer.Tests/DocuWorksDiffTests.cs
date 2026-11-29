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
    public void GetOutputDirectory_UsesWindowsPicturesFolder()
    {
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolderOption.DoNotVerify);
        Assert.Equal(pictures, DocuWorksDiff.GetOutputDirectory());
    }

    [Fact]
    public void Publish_AppendsTimestampAndKeepsAnOpenResultWithTheSameName()
    {
        var directory = Directory.CreateTempSubdirectory("CSDViewer-diff-test-");
        try
        {
            string newPath = Path.Combine(Path.GetTempPath(), "新版 図面.xbd");
            var timestamp = new DateTime(2026, 11, 29, 16, 30, 45, 123);
            string staging = DocuWorksDiff.GetStagingPath(directory.FullName);
            File.WriteAllText(staging, "first result");
            string first;
            using (File.Open(staging, FileMode.Open, FileAccess.Write, FileShare.Delete))
                first = DocuWorksDiff.Publish(staging, newPath, timestamp, CancellationToken.None);
            Assert.Equal(Path.Combine(directory.FullName, "新版 図面_dif_20261129_163045_123.xdw"), first);

            string second;
            using (File.Open(first, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                File.WriteAllText(staging, "second result");
                using var stagingHandle = File.Open(staging, FileMode.Open, FileAccess.Write, FileShare.Delete);
                second = DocuWorksDiff.Publish(staging, newPath, timestamp, CancellationToken.None);
            }

            Assert.Equal(Path.Combine(directory.FullName, "新版 図面_dif_20261129_163045_124.xdw"), second);
            Assert.Equal("first result", File.ReadAllText(first));
            Assert.Equal("second result", File.ReadAllText(second));
            Assert.False(File.Exists(staging));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Theory]
    [InlineData("図面_dif.xdw", true)]
    [InlineData("図面_DIF_20261129_163045_123.XDW", true)]
    [InlineData("図面_dif_20261129_163045_123.xbd", false)]
    [InlineData("図面_dif_不明.xdw", false)]
    [InlineData("図面.xdw", false)]
    public void IsOutputPath_RecognizesCurrentAndLegacyResultsInTheOutputDirectory(string fileName, bool expected)
    {
        string directory = Path.Combine(Path.GetTempPath(), "Pictures");
        Assert.Equal(expected, DocuWorksDiff.IsOutputPath(Path.Combine(directory, fileName), directory));
        Assert.False(DocuWorksDiff.IsOutputPath(Path.Combine(directory, "AnotherFolder", fileName), directory));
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
