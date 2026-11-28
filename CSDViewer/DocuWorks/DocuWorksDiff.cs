using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CSDViewer.DocuWorks;

internal static class DocuWorksDiff
{
    internal static string? GetOutputPath(string newPath)
    {
        // Windowsでピクチャの場所を変更している場合は、変更先に保存する。
        string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolderOption.DoNotVerify);
        return pictures.Length == 0 ? null
            : Path.Combine(pictures, Path.GetFileNameWithoutExtension(newPath) + ViewerSettings.DiffFileSuffix);
    }

    internal static string GetStagingPath(string output) =>
        Path.Combine(Path.GetDirectoryName(output)!, $".CSDViewer-diff-{Guid.NewGuid():N}.tmp");

    internal static void Write(DocuWorksDocument oldDocument, DocuWorksDocument newDocument, string stagingPath,
        IProgress<(int Completed, int Total)> progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(stagingPath)!);
        int pages = Math.Max(oldDocument.PageCount, newDocument.PageCount);
        var work = Directory.CreateTempSubdirectory("CSDViewer-diff-");
        string image = Path.Combine(work.FullName, "page.tif");
        string document = Path.Combine(work.FullName, "diff.xdw");
        try
        {
            WritePage(ViewerSettings.FirstPage);
            DocuWorksDocument.CreateFromImage(image, document);
            if (pages > ViewerSettings.FirstPage)
            {
                using var result = DocuWorksDocument.OpenForUpdate(document);
                for (int page = ViewerSettings.FirstPage + 1; page <= pages; page++)
                {
                    WritePage(page);
                    result.InsertImagePage(page, image);
                }
                token.ThrowIfCancellationRequested();
                result.Save();
            }

            // 保存先と同じフォルダーに完成品を用意し、最後の名前変更で公開する。
            token.ThrowIfCancellationRequested();
            progress.Report((pages, pages));
            File.Copy(document, stagingPath);
        }
        finally
        {
            try
            {
                work.Delete(recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                Trace.TraceWarning("差分の一時ファイルを削除できませんでした。{0}", error.Message);
            }
        }

        void WritePage(int page)
        {
            token.ThrowIfCancellationRequested();
            progress.Report((page - ViewerSettings.FirstPage, pages));
            BitmapSource? oldPage = page <= oldDocument.PageCount
                ? oldDocument.RenderPage(page, ViewerSettings.DiffDpi, token) : null;
            BitmapSource? newPage = page <= newDocument.PageCount
                ? ReferenceEquals(oldDocument, newDocument) ? oldPage : newDocument.RenderPage(page, ViewerSettings.DiffDpi, token)
                : null;
            BitmapSource diff = ComparePage(oldPage, newPage, ViewerSettings.DiffDpi, token);
            // SDKのTIFF取り込みに合わせ、非圧縮の中間画像を1ページずつ使い回す。
            var encoder = new TiffBitmapEncoder { Compression = TiffCompressOption.None };
            encoder.Frames.Add(BitmapFrame.Create(diff));
            using var target = File.Create(image);
            encoder.Save(target);
            token.ThrowIfCancellationRequested();
        }
    }

    internal static void DeleteStagingFile(string path)
    {
        try { File.Delete(path); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("差分の一時ファイルを削除できませんでした。{0}", error.Message);
        }
    }

    internal static BitmapSource ComparePage(BitmapSource? oldPage, BitmapSource? newPage, int dpi,
        CancellationToken token = default)
    {
        const int bytesPerPixel = 3;
        token.ThrowIfCancellationRequested();
        int width = Math.Max(oldPage?.PixelWidth ?? 0, newPage?.PixelWidth ?? 0);
        int height = Math.Max(oldPage?.PixelHeight ?? 0, newPage?.PixelHeight ?? 0);
        long bufferSize = (long)width * height * bytesPerPixel;
        if (bufferSize > Array.MaxLength)
            throw new IOException("差分ページの画像が大きすぎます。");

        int stride = width * bytesPerPixel;
        byte[] pixels = GC.AllocateUninitializedArray<byte>((int)bufferSize);
        var oldRow = new byte[stride];
        Array.Fill(oldRow, byte.MaxValue);
        if (newPage?.PixelWidth != width || newPage?.PixelHeight != height)
            Array.Fill(pixels, byte.MaxValue);
        BitmapSource? oldRgb = ToBgr24(oldPage);
        ToBgr24(newPage)?.CopyPixels(pixels, stride, 0);

        int oldWidth = oldRgb?.PixelWidth ?? 0;
        int oldHeight = oldRgb?.PixelHeight ?? 0;
        bool changed = false;
        for (int y = 0; y < height; y++)
        {
            token.ThrowIfCancellationRequested();
            if (y < oldHeight)
                oldRgb!.CopyPixels(new Int32Rect(0, y, oldWidth, 1), oldRow, stride, 0);
            else if (y == oldHeight)
                Array.Fill(oldRow, byte.MaxValue);

            Span<byte> row = pixels.AsSpan(y * stride, stride);
            for (int x = 0; x < stride; x += bytesPerPixel)
            {
                byte blue = row[x], green = row[x + 1], red = row[x + 2];
                byte oldBlue = oldRow[x], oldGreen = oldRow[x + 1], oldRed = oldRow[x + 2];
                if (blue == oldBlue && green == oldGreen && red == oldRed)
                    continue;

                // CSTViewerと同じく、暗くなった画素と明るさが同じ色変更は赤、明るくなった画素は青。
                Color color = blue + green + red <= oldBlue + oldGreen + oldRed
                    ? ViewerSettings.DiffAddedColor : ViewerSettings.DiffDeletedColor;
                row[x] = color.B;
                row[x + 1] = color.G;
                row[x + 2] = color.R;
                changed = true;
            }
        }

        var image = BitmapSource.Create(width, height, dpi, dpi, PixelFormats.Bgr24, null, pixels, stride);
        if (changed || oldPage is null || newPage is null
            || oldPage.PixelWidth != newPage.PixelWidth || oldPage.PixelHeight != newPage.PixelHeight)
            return image;

        DrawNoChangeText(image, pixels, stride);
        return BitmapSource.Create(width, height, dpi, dpi, PixelFormats.Bgr24, null, pixels, stride);
    }

    private static BitmapSource? ToBgr24(BitmapSource? image) => image is null || image.Format == PixelFormats.Bgr24
        ? image : new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);

    private static void DrawNoChangeText(BitmapSource image, byte[] pixels, int stride)
    {
        // 文字の周囲だけを描画し、大判ページ全体の描画先を追加で確保しない。
        double fontSize = Math.Max(1, Math.Min(image.PixelHeight * ViewerSettings.DiffNoChangeFontSizeRatio,
            (double)image.PixelWidth / ViewerSettings.DiffNoChangeText.Length));
        var text = new FormattedText(ViewerSettings.DiffNoChangeText, CultureInfo.GetCultureInfo("ja-JP"),
            FlowDirection.LeftToRight, new Typeface(ViewerSettings.DiffNoChangeFontFamily), fontSize,
            new SolidColorBrush(ViewerSettings.DiffAddedColor), 1);
        int width = Math.Min(image.PixelWidth, (int)Math.Ceiling(text.Width));
        int height = Math.Min(image.PixelHeight, (int)Math.Ceiling(text.Height));
        int x = (image.PixelWidth - width) / 2;
        int y = (image.PixelHeight - height) / 2;
        var visual = new DrawingVisual();
        using (DrawingContext drawing = visual.RenderOpen())
        {
            drawing.DrawImage(new CroppedBitmap(image, new Int32Rect(x, y, width, height)), new Rect(0, 0, width, height));
            drawing.DrawText(text, new Point());
        }
        var label = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        label.Render(visual);
        ToBgr24(label)!.CopyPixels(pixels, stride, y * stride + x * 3);
    }
}
