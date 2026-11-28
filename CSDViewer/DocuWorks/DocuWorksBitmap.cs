using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;

namespace CSDViewer.DocuWorks;

internal static class DocuWorksBitmap
{
    private const int BitmapFileHeaderSize = 14;
    private const int BitmapInfoHeaderSize = 40;
    private const int PaletteEntrySize = 4;

    internal static BitmapSource Decode(IntPtr dib, nuint length)
    {
        if (length < BitmapInfoHeaderSize || Marshal.ReadInt32(dib) != BitmapInfoHeaderSize)
            throw new IOException("ページ画像のヘッダーを読み取れませんでした。");

        int width = Marshal.ReadInt32(dib, 4);
        int height = Marshal.ReadInt32(dib, 8);
        int bitsPerPixel = Marshal.ReadInt16(dib, 14);
        int compression = Marshal.ReadInt32(dib, 16);
        int paletteEntries = Marshal.ReadInt32(dib, 32);

        if (width <= 0 || height == 0 || compression != 0 || bitsPerPixel is not (1 or 4 or 8 or 24))
            throw new IOException("ページ画像の形式に対応していません。");

        // 低色数のディスプレイでは、SDKがパレット付きのDIBを返すことがある。
        int defaultColors = bitsPerPixel <= 8 ? 1 << bitsPerPixel : 0;
        if (paletteEntries < 0 || paletteEntries > defaultColors)
            throw new IOException("ページ画像のカラーパレットを読み取れませんでした。");

        int colors = paletteEntries == 0 ? defaultColors : paletteEntries;
        int dibPixelOffset = BitmapInfoHeaderSize + colors * PaletteEntrySize;
        long rowBytes = ((long)width * bitsPerPixel + 31) / 32 * 4;
        long rowCount = Math.Abs((long)height);
        long maximumPixels = Math.Min((long)length, Array.MaxLength - BitmapFileHeaderSize) - dibPixelOffset;
        if (rowBytes > maximumPixels / rowCount)
            throw new IOException("ページ画像のデータが不足しているか、画像が大きすぎます。");

        int dibSize = dibPixelOffset + (int)(rowBytes * rowCount);
        int fileSize = BitmapFileHeaderSize + dibSize;

        // SDKはファイルヘッダーを返さないため、BMPのヘッダーを付けてWPFでデコードする。
        var bitmap = GC.AllocateUninitializedArray<byte>(fileSize);
        var header = bitmap.AsSpan(0, BitmapFileHeaderSize);
        header.Clear();
        header[0] = (byte)'B';
        header[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(header[2..], fileSize);
        BinaryPrimitives.WriteInt32LittleEndian(header[10..], BitmapFileHeaderSize + dibPixelOffset);
        Marshal.Copy(dib, bitmap, BitmapFileHeaderSize, dibSize);

        using var stream = new MemoryStream(bitmap, writable: false);
        var image = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        image.Freeze(); // 別スレッドのWPF画面へ渡せるようにする。
        return image;
    }
}
