using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CSDViewer;

internal sealed record PageCropPng(BitmapSource Image, byte[] Bytes)
{
    internal static string DefaultDestination
    {
        get
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string? oneDrive = Environment.GetEnvironmentVariable("OneDrive");
            string[] candidates = [Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                string.IsNullOrWhiteSpace(oneDrive) ? "" : Path.Combine(oneDrive, "Pictures"),
                Path.Combine(profile, "Pictures"), profile];
            string? directory = candidates.FirstOrDefault(Directory.Exists);
            return directory is null || Path.EndsInDirectorySeparator(directory) ? directory ?? ""
                : directory + Path.DirectorySeparatorChar;
        }
    }

    internal static string ResolveDestination(string documentPath, string destination, DateTime timestamp)
    {
        string sourceDirectory = Path.GetDirectoryName(documentPath)!;
        string name = Path.GetFileNameWithoutExtension(documentPath);
        string date = timestamp.ToString(ViewerSettings.CropTimestampFormat, CultureInfo.InvariantCulture);
        string automaticName = $"{name}_{date}{ViewerSettings.CropExtension}";
        string path = Environment.ExpandEnvironmentVariables(destination.Trim().Trim('"'));
        if (path.Length == 0)
            return Path.Combine(sourceDirectory, automaticName);

        string fullPath = Path.GetFullPath(path, sourceDirectory);
        return Path.EndsInDirectorySeparator(path) || Directory.Exists(fullPath)
            ? Path.Combine(fullPath, automaticName)
            : Path.ChangeExtension(fullPath, ViewerSettings.CropExtension);
    }

    internal static PageCropPng Encode(BitmapSource page, Size referenceSize, Rect selection, int rotation)
    {
        Int32Rect pixels = GetPixelBounds(page, referenceSize, selection);
        BitmapSource crop = new CroppedBitmap(page, pixels);
        if (rotation != 0)
            crop = new TransformedBitmap(crop, new RotateTransform(rotation * 90));

        // 切り抜いた画素だけを取り出し、PNGにもSDKの指定と同じ400 DPIを記録する。
        long rowBytes = ((long)crop.PixelWidth * crop.Format.BitsPerPixel + 7) / 8;
        long length = rowBytes * crop.PixelHeight;
        if (length > Array.MaxLength)
            throw new IOException("切り抜き画像が大きすぎます。");

        int stride = (int)rowBytes;
        byte[] buffer = GC.AllocateUninitializedArray<byte>((int)length);
        crop.CopyPixels(buffer, stride, 0);
        PixelFormat format = crop.Format;
        BitmapPalette? palette = crop.Palette;
        int monochromeStride = (int)((crop.PixelWidth + 7L) / 8);
        if (TryPackMonochrome(crop, buffer, stride, monochromeStride) is { } monochrome)
        {
            buffer = monochrome;
            stride = monochromeStride;
            format = PixelFormats.BlackWhite;
            palette = null;
        }

        var image = BitmapSource.Create(crop.PixelWidth, crop.PixelHeight, ViewerSettings.CropDpi,
            ViewerSettings.CropDpi, format, palette, buffer, stride);
        image.Freeze();

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return new PageCropPng(image, stream.ToArray());
    }

    private static byte[]? TryPackMonochrome(BitmapSource crop, byte[] source, int stride, int monochromeStride)
    {
        int width = crop.PixelWidth;
        int height = crop.PixelHeight;
        int bitsPerPixel = crop.Format.BitsPerPixel;
        bool isBgr24 = crop.Format == PixelFormats.Bgr24;
        IList<Color> palette = crop.Palette?.Colors ?? [];
        if (!isBgr24 && (palette.Count == 0 || bitsPerPixel is not (1 or 4 or 8)))
            return null;

        int pixelsPerByte = Math.Max(1, 8 / bitsPerPixel);
        int paletteMask = (1 << bitsPerPixel) - 1;
        var result = new byte[monochromeStride * height];
        for (int y = 0; y < height; y++)
        {
            int inputRow = y * stride;
            int outputRow = y * monochromeStride;
            for (int x = 0; x < width; x++)
            {
                bool white;
                if (isBgr24)
                {
                    int offset = inputRow + x * 3;
                    byte value = source[offset];
                    if (value is not (0 or 255) || value != source[offset + 1] || value != source[offset + 2])
                        return null;
                    white = value == 255;
                }
                else
                {
                    int shift = 8 - bitsPerPixel * (x % pixelsPerByte + 1);
                    int index = (source[inputRow + x / pixelsPerByte] >> shift) & paletteMask;
                    if (index >= palette.Count)
                        return null;
                    Color color = palette[index];
                    if (color != Colors.Black && color != Colors.White)
                        return null;
                    white = color == Colors.White;
                }

                // PNGの1ビット画像は、各行の左から上位ビットに詰める。0が黒で1が白。
                if (white)
                    result[outputRow + x / 8] |= (byte)(0x80 >> (x % 8));
            }
        }

        return result;
    }

    private static Int32Rect GetPixelBounds(BitmapSource page, Size referenceSize, Rect selection)
    {
        double scaleX = page.PixelWidth / referenceSize.Width;
        double scaleY = page.PixelHeight / referenceSize.Height;
        // 座標変換の丸め誤差を除き、選択範囲にかかる外側の画素まで含める。
        int left = Math.Clamp((int)Math.Floor(Math.Round(selection.Left * scaleX, 8)), 0, page.PixelWidth - 1);
        int top = Math.Clamp((int)Math.Floor(Math.Round(selection.Top * scaleY, 8)), 0, page.PixelHeight - 1);
        int right = Math.Clamp((int)Math.Ceiling(Math.Round(selection.Right * scaleX, 8)), left + 1, page.PixelWidth);
        int bottom = Math.Clamp((int)Math.Ceiling(Math.Round(selection.Bottom * scaleY, 8)), top + 1, page.PixelHeight);
        return new Int32Rect(left, top, right - left, bottom - top);
    }

    internal DataObject CreateClipboardData(MemoryStream pngStream)
    {
        // PNGを優先し、Bitmap形式も付けてPNGを受け取れないアプリに対応する。
        var data = new DataObject();
        data.SetData("PNG", pngStream, autoConvert: false);
        data.SetImage(Image);
        return data;
    }

    internal Task SaveAsync(string path, bool overwrite, CancellationToken token) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);

        // 新規保存は .png に直接書き込む。上書き時は書き込みが終わるまで既存のPNGを保つ。
        string outputPath = overwrite ? Path.Combine(directory, $".CSDViewer-crop-{Guid.NewGuid():N}.tmp") : path;
        bool removeIncompleteOutput = false;
        try
        {
            FileShare share = overwrite ? FileShare.Delete : FileShare.None;
            await using (var output = new FileStream(outputPath, FileMode.CreateNew, FileAccess.Write, share,
                bufferSize: ViewerSettings.DesktopSaveBufferSize, useAsync: true))
            {
                removeIncompleteOutput = true;
                await output.WriteAsync(Bytes, token).ConfigureAwait(false);
                await output.FlushAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();

                // 他のプロセスが一時ファイルを読み書き用に開く前に、ハンドルを保持したまま名前を変える。
                if (overwrite)
                    File.Move(outputPath, path, overwrite: true);
            }

            removeIncompleteOutput = false;
        }
        finally
        {
            if (removeIncompleteOutput)
                File.Delete(outputPath);
        }
    }, token);
}
