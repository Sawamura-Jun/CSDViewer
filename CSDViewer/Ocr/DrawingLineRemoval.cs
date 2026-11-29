using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using OpenCvSharp;
using VipsEnums = NetVips.Enums;
using VipsImage = NetVips.Image;

namespace CSDViewer.Ocr;

internal static class DrawingLineRemoval
{
    private static readonly Lazy<bool> VipsInitialized = new(() =>
    {
        NetVips.Cache.Max = 0;
        return true;
    });

    public static BitmapFrame PrepareFrame(BitmapSource source, int dpi, CancellationToken token)
    {
        try
        {
            _ = VipsInitialized.Value;
            // DocuWorksのページ画像を、CSTViewerと同じlibvipsのグレースケール変換に渡す。
            var rgb = new FormatConvertedBitmap(source, PixelFormats.Rgb24, null, 0);
            int stride = checked(rgb.PixelWidth * 3);
            var pixels = new byte[checked(stride * rgb.PixelHeight)];
            token.ThrowIfCancellationRequested();
            rgb.CopyPixels(pixels, stride, 0);
            using var bitmap = VipsImage.NewFromMemory(pixels, rgb.PixelWidth, rgb.PixelHeight, 3, VipsEnums.BandFormat.Uchar);
            using var srgb = bitmap.Copy(interpretation: VipsEnums.Interpretation.Srgb);
            return RemoveLines(srgb, dpi, token);
        }
        catch (Exception error) when (error is NetVips.VipsException or OpenCVException or TypeInitializationException
            or DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or OverflowException)
        {
            throw new IOException($"OCR用のページ画像を準備できませんでした。{error.GetBaseException().Message}", error);
        }
    }

    public static void WriteTiff(Stream output, ReadOnlySpan<BitmapFrame> frames, CancellationToken token)
    {
        var encoder = new TiffBitmapEncoder { Compression = TiffCompressOption.Ccitt4 };
        foreach (BitmapFrame frame in frames)
        {
            token.ThrowIfCancellationRequested();
            encoder.Frames.Add(frame);
        }
        token.ThrowIfCancellationRequested();
        encoder.Save(output);
    }

    private static BitmapFrame RemoveLines(VipsImage source, int dpi, CancellationToken token)
    {
        using var gray = source.Colourspace(VipsEnums.Interpretation.Bw);
        int width = gray.Width;
        int height = gray.Height;
        double scale = Math.Clamp(dpi / OcrSearchSettings.LineRemovalReferenceDpi, 0.25, 4);
        int stride = (width + 7) / 8;

        // libvipsの1バンド画像をOpenCVから直接参照し、大判図面の画素配列を複製しない。
        nint buffer = gray.WriteToMemory(out ulong length);
        try
        {
            if (length != (ulong)width * (ulong)height || gray.Bands != 1 || gray.Format != VipsEnums.BandFormat.Uchar)
                throw new InvalidDataException("ページ画像を8ビットのグレースケールに変換できませんでした。");
            token.ThrowIfCancellationRequested();
            using var ink = Mat.FromPixelData(height, width, MatType.CV_8UC1, buffer, width);
            Cv2.Threshold(ink, ink, OcrSearchSettings.LineRemovalInkThreshold, 1, ThresholdTypes.BinaryInv);
            byte[] pixels = DrawingTextMask.Create(ink, stride, scale, token);
            var bitmap = BitmapSource.Create(width, height, dpi, dpi, PixelFormats.BlackWhite, null, pixels, stride);
            var frame = BitmapFrame.Create(bitmap);
            frame.Freeze();
            return frame;
        }
        finally
        {
            NetVips.NetVips.Free(buffer);
        }
    }
}
