using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CSDViewer.Tests;

public class PageCropTests
{
    [Fact]
    public void NewSelection_ClampsReverseDragToThePageAndRetainsPageCoordinatesWhenZoomed()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(200, 200));
        viewport.SetPageSize(new Size(100, 60));
        var selection = new PageCropSelection();

        Assert.True(selection.BeginSelection(new Point(180, 120), viewport));
        Assert.False(selection.End(new Point(-50, -40), viewport));
        Assert.Equal(new Rect(0, 0, 90, 40), selection.Rectangle);

        viewport.ZoomToScale(new Point(100, 100), 4);
        Assert.True(viewport.Pan(new Vector(20, -10)));
        Assert.Equal(new Rect(0, 0, 90, 40), selection.Rectangle);
        Assert.Equal(new Rect(-80, -30, 360, 160), viewport.GetViewBounds(selection.Rectangle));
    }

    [Fact]
    public void RotatedSelection_ResizesTheVisibleEdgeAndOnlySavesOnAnInsideClick()
    {
        var viewport = new PageViewport();
        viewport.Resize(new Size(100, 100));
        viewport.SetPageSize(new Size(100, 100), rotation: 1);
        var selection = new PageCropSelection();
        Assert.True(selection.BeginSelection(new Point(20, 30), viewport));
        Assert.False(selection.End(new Point(60, 70), viewport));

        Assert.Equal(CropHit.Left, selection.HitTest(new Point(20, 50), viewport));
        Assert.True(selection.BeginAdjustment(new Point(20, 50), viewport));
        Assert.False(selection.End(new Point(10, 50), viewport));
        Assert.Equal(new Rect(30, 40, 40, 50), selection.Rectangle);

        Point inside = new(40, 50);
        Assert.True(selection.BeginAdjustment(inside, viewport));
        Assert.False(selection.End(inside + new Vector(5, 5), viewport));
        Assert.Equal(new Rect(35, 35, 40, 50), selection.Rectangle);
        Assert.True(selection.BeginAdjustment(inside, viewport));
        Assert.True(selection.End(inside, viewport));

        Assert.True(selection.BeginSelection(new Point(2, 2), viewport));
        selection.Update(new Point(70, 80), viewport);
        selection.CancelDrag();
        Assert.Equal(new Rect(35, 35, 40, 50), selection.Rectangle);
        Assert.True(selection.BeginSelection(new Point(2, 2), viewport));
        Assert.False(selection.End(new Point(3, 3), viewport));
        Assert.False(selection.HasSelection);
    }

    [Fact]
    public void PngOutput_PreservesColorsOfTheRotatedIndexedPage()
    {
        var palette = new BitmapPalette([Colors.Black, Colors.White]);
        BitmapSource page = BitmapSource.Create(8, 2, 400, 400, PixelFormats.Indexed1, palette,
            new byte[] { 0b10101010, 0b11100010 }, 1);

        PageCropPng crop = PageCropPng.Encode(page, new Size(8, 2), new Rect(1, 0, 4, 2), rotation: 1);
        AssertMonochromePngHeader(crop.Bytes);
        using var stream = new MemoryStream(crop.Bytes);
        var image = PngBitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((2, 4), (image.PixelWidth, image.PixelHeight));
        var grayscale = new FormatConvertedBitmap(image, PixelFormats.Gray8, null, 0);
        var pixels = new byte[8];
        grayscale.CopyPixels(pixels, 2, 0);
        Assert.Equal(new byte[] { 255, 0, 255, 255, 0, 0, 0, 255 }, pixels);
    }

    [Fact]
    public void PngOutput_PacksMonochromeCropWithoutChangingPixels()
    {
        const int width = 513;
        const int height = 320;
        const int pageStride = (width + 1) * 3;
        var pixels = new byte[pageStride * height];
        var expected = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                byte value = (x + y) % 47 == 0 || (x + y * 3) % 61 == 0 ? (byte)0 : (byte)255;
                expected[y * width + x] = value;
                pixels.AsSpan(y * pageStride + x * 3, 3).Fill(value);
            }
        }

        // 選択範囲の外に色があっても、切り抜いた範囲だけで白黒2値かを判定する。
        pixels[width * 3] = 255;
        BitmapSource page = BitmapSource.Create(width + 1, height, 400, 400, PixelFormats.Bgr24, null, pixels, pageStride);
        var bounds = new Int32Rect(0, 0, width, height);
        PageCropPng crop = PageCropPng.Encode(page, new Size(width + 1, height), new Rect(0, 0, width, height), rotation: 0);

        using var stream = new MemoryStream(crop.Bytes, writable: false);
        DataObject data = crop.CreateClipboardData(stream);
        var png = Assert.IsType<MemoryStream>(data.GetData("PNG", autoConvert: false));
        AssertMonochromePngHeader(png.ToArray());
        var image = PngBitmapDecoder.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        Assert.Equal((width, height), (image.PixelWidth, image.PixelHeight));
        Assert.InRange(image.DpiX, 399.98, 400.02);
        Assert.InRange(image.DpiY, 399.98, 400.02);
        var grayscale = new FormatConvertedBitmap(image, PixelFormats.Gray8, null, 0);
        var actual = new byte[expected.Length];
        grayscale.CopyPixels(actual, width, 0);
        Assert.Equal(expected, actual);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(page, bounds)));
        using var colorPng = new MemoryStream();
        encoder.Save(colorPng);
        Assert.True(crop.Bytes.Length < colorPng.Length);
    }

    [Theory]
    [InlineData(254, 254, 254)]
    [InlineData(255, 255, 254)]
    public void PngOutput_PreservesAnyIntermediateOrColoredPixel(byte blue, byte green, byte red)
    {
        byte[] pixels = [0, 0, 0, 255, 255, 255, blue, green, red];
        BitmapSource page = BitmapSource.Create(3, 1, 400, 400, PixelFormats.Bgr24, null, pixels, 9);
        PageCropPng crop = PageCropPng.Encode(page, new Size(3, 1), new Rect(0, 0, 3, 1), rotation: 0);
        using var stream = new MemoryStream(crop.Bytes);
        var image = PngBitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var rgb = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var actual = new byte[pixels.Length];
        rgb.CopyPixels(actual, 9, 0);
        Assert.Equal(pixels, actual);
    }

    [Fact]
    public async Task PngOutput_SavesTheSame400DpiPngThatGoesToTheClipboard()
    {
        var work = Directory.CreateTempSubdirectory("CSDViewer-crop-tests-");
        try
        {
            var timestamp = new DateTime(2026, 11, 29, 10, 20, 30, 456);
            string source = Path.Combine(work.FullName, "元の文書.xdw");
            Assert.Equal(Path.Combine(work.FullName, "元の文書_20261129_102030_456.png"),
                PageCropPng.ResolveDestination(source, "", timestamp));
            Assert.Equal(Path.Combine(work.FullName, "新しいフォルダー", "元の文書_20261129_102030_456.png"),
                PageCropPng.ResolveDestination(source, "新しいフォルダー\\", timestamp));
            string target = PageCropPng.ResolveDestination(source, "出力\\選択範囲.tif", timestamp);
            Assert.Equal(Path.Combine(work.FullName, "出力", "選択範囲.png"), target);

            // 画面の基準寸法と元の画像の画素数を変え、回転後の画素の順番も検証する。
            byte[] pixels = [0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 0, 0, 0, 0, 255, 255];
            BitmapSource page = BitmapSource.Create(3, 2, 96, 96, PixelFormats.Bgr24, null, pixels, 9);
            PageCropPng crop = PageCropPng.Encode(page, new Size(6, 4), new Rect(2.1, 0, 3.9, 4), rotation: 1);
            using var pngStream = new MemoryStream(crop.Bytes, writable: false);
            DataObject data = crop.CreateClipboardData(pngStream);
            var clipboardPng = Assert.IsType<MemoryStream>(data.GetData("PNG", autoConvert: false));
            Assert.True(data.GetDataPresent(DataFormats.Bitmap));
            AssertBitmap(PngBitmapDecoder.Create(clipboardPng, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad).Frames[0]);

            string destination = Path.GetDirectoryName(target)!;
            Directory.CreateDirectory(destination);
            using var watcher = new FileSystemWatcher(destination) { NotifyFilter = NotifyFilters.FileName };
            var firstCreatedFile = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            watcher.Created += (_, file) => firstCreatedFile.TrySetResult(file.Name);
            watcher.EnableRaisingEvents = true;
            await crop.SaveAsync(target, overwrite: false, CancellationToken.None);
            Assert.Equal(Path.GetFileName(target), await firstCreatedFile.Task.WaitAsync(TimeSpan.FromSeconds(5)));
            watcher.EnableRaisingEvents = false;

            Assert.Equal(clipboardPng.ToArray(), await File.ReadAllBytesAsync(target));
            await Assert.ThrowsAsync<IOException>(() => crop.SaveAsync(target, overwrite: false, CancellationToken.None));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => crop.SaveAsync(target, overwrite: true, new CancellationToken(true)));
            Assert.Equal(crop.Bytes, await File.ReadAllBytesAsync(target));
            Assert.Equal(target, Assert.Single(Directory.GetFiles(destination)));
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task PngOutput_LeavesTheExistingFileAndCleansUpWhenOverwriteIsBlocked()
    {
        var work = Directory.CreateTempSubdirectory("CSDViewer-crop-overwrite-");
        try
        {
            string target = Path.Combine(work.FullName, "切り抜き.png");
            var page = BitmapSource.Create(1, 1, 400, 400, PixelFormats.Bgr24, null, new byte[] { 0, 0, 0 }, 3);
            PageCropPng crop = PageCropPng.Encode(page, new Size(1, 1), new Rect(0, 0, 1, 1), rotation: 0);
            byte[] original = [1, 2, 3];
            await File.WriteAllBytesAsync(target, original);

            // 削除の共有を許可しない状態では置き換えが失敗する。
            using (File.Open(target, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Exception? error = await Record.ExceptionAsync(() => crop.SaveAsync(target, overwrite: true, CancellationToken.None));
                Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
                Assert.Equal(original, await File.ReadAllBytesAsync(target));
                Assert.Equal(target, Assert.Single(Directory.GetFiles(work.FullName)));
            }

            await crop.SaveAsync(target, overwrite: true, CancellationToken.None);
            Assert.Equal(crop.Bytes, await File.ReadAllBytesAsync(target));
            Assert.Equal(target, Assert.Single(Directory.GetFiles(work.FullName)));
        }
        finally
        {
            work.Delete(recursive: true);
        }
    }

    private static void AssertBitmap(BitmapSource image)
    {
        Assert.Equal((2, 2), (image.PixelWidth, image.PixelHeight));
        // PNGはDPIを1メートル当たりの整数画素数で記録する。
        Assert.InRange(image.DpiX, 399.98, 400.02);
        Assert.InRange(image.DpiY, 399.98, 400.02);
        var rgb = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        var pixels = new byte[12];
        rgb.CopyPixels(pixels, 6, 0);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 255, 0, 0, 255, 255, 255, 0, 0 }, pixels);
    }

    private static void AssertMonochromePngHeader(byte[] png)
    {
        // IHDRのビット深度が1、カラータイプが0（グレースケール）であることを検証する。
        Assert.Equal(1, png[24]);
        Assert.Equal(0, png[25]);
    }
}
