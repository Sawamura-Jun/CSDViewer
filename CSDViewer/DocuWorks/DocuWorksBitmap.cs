using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CSDViewer.DocuWorks;

internal static class DocuWorksBitmap
{
    private const int BitmapInfoHeaderSize = 40;
    private const int PaletteEntrySize = 4;
    private const double MetersPerInch = 0.0254;
    private const double DefaultBitmapDpi = 96;

    internal static BitmapSource Decode(IntPtr dib, nuint length)
    {
        if (length < BitmapInfoHeaderSize || Marshal.ReadInt32(dib) != BitmapInfoHeaderSize)
            throw new IOException("ページ画像のヘッダーを読み取れませんでした。");

        int width = Marshal.ReadInt32(dib, 4);
        int height = Marshal.ReadInt32(dib, 8);
        int bitsPerPixel = Marshal.ReadInt16(dib, 14);
        int compression = Marshal.ReadInt32(dib, 16);
        int paletteEntries = Marshal.ReadInt32(dib, 32);

        if (width <= 0 || height == 0 || compression != 0)
            throw new IOException("ページ画像の形式に対応していません。");

        PixelFormat format = bitsPerPixel switch
        {
            1 => PixelFormats.Indexed1,
            4 => PixelFormats.Indexed4,
            8 => PixelFormats.Indexed8,
            24 => PixelFormats.Bgr24,
            // サムネイルAPIが返す32ビットDIBの4バイト目はアルファとして扱わない。
            32 => PixelFormats.Bgr32,
            _ => throw new IOException("ページ画像の形式に対応していません。")
        };

        // 低色数のディスプレイでは、SDKがパレット付きのDIBを返すことがある。
        int defaultColors = bitsPerPixel <= 8 ? 1 << bitsPerPixel : 0;
        if (paletteEntries < 0 || paletteEntries > defaultColors)
            throw new IOException("ページ画像のカラーパレットを読み取れませんでした。");

        int colors = paletteEntries == 0 ? defaultColors : paletteEntries;
        int dibPixelOffset = BitmapInfoHeaderSize + colors * PaletteEntrySize;
        long rowBytes = ((long)width * bitsPerPixel + 31) / 32 * 4;
        long rowCount = Math.Abs((long)height);
        long maximumPixels = (long)Math.Min((ulong)length, (ulong)Array.MaxLength) - dibPixelOffset;
        if (rowBytes > maximumPixels / rowCount)
            throw new IOException("ページ画像のデータが不足しているか、画像が大きすぎます。");

        int stride = (int)rowBytes;
        int pixelHeight = (int)rowCount;
        int pixelBytes = stride * pixelHeight;
        IntPtr pixels = IntPtr.Add(dib, dibPixelOffset);
        double dpiX = ToDpi(Marshal.ReadInt32(dib, 24));
        double dpiY = ToDpi(Marshal.ReadInt32(dib, 28));
        BitmapPalette? palette = colors == 0 ? null : ReadPalette(dib, colors);

        BitmapSource image;
        if (height > 1)
        {
            var buffer = ArrayPool<byte>.Shared.Rent(pixelBytes);
            try
            {
                // 高さが正のDIBは下の行から並ぶため、WPFへ渡す前に上からの行順にする。
                for (int row = 0; row < pixelHeight; row++)
                    Marshal.Copy(IntPtr.Add(pixels, (pixelHeight - 1 - row) * stride), buffer, row * stride, stride);

                image = BitmapSource.Create(width, pixelHeight, dpiX, dpiY, format, palette, buffer, stride);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        else
        {
            // 行順が合っていれば、SDKのバッファーから直接WPFの画像を作る。
            image = BitmapSource.Create(width, pixelHeight, dpiX, dpiY, format, palette, pixels, pixelBytes, stride);
        }

        image.Freeze(); // 別スレッドのWPF画面へ渡せるようにする。
        return image;
    }

    private static double ToDpi(int pixelsPerMeter) =>
        pixelsPerMeter > 0 ? pixelsPerMeter * MetersPerInch : DefaultBitmapDpi;

    private static BitmapPalette ReadPalette(IntPtr dib, int count)
    {
        var colors = new Color[count];
        for (int index = 0; index < count; index++)
        {
            int offset = BitmapInfoHeaderSize + index * PaletteEntrySize;
            // DIBの各色は青、緑、赤、予約バイトの順に並ぶ。
            colors[index] = Color.FromRgb(Marshal.ReadByte(dib, offset + 2),
                Marshal.ReadByte(dib, offset + 1), Marshal.ReadByte(dib, offset));
        }

        return new BitmapPalette(colors);
    }
}
