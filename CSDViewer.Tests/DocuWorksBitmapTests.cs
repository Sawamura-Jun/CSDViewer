using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class DocuWorksBitmapTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(-2)]
    public void DecodePreservesRowsAndColors(int dibHeight)
    {
        byte[] dib = CreateDib(2, dibHeight, 24, 0, 16);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(24), 5000);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(28), 10000);
        byte[] topRow = [0, 0, 255, 0, 255, 0, 0, 0];
        byte[] bottomRow = [255, 0, 0, 255, 255, 255, 0, 0];

        // 2ピクセルの行には、4バイト境界にそろえるための余白が2バイト入る。
        int topRowOffset = dibHeight > 0 ? 48 : 40;
        int bottomRowOffset = dibHeight > 0 ? 40 : 48;
        topRow.CopyTo(dib, topRowOffset);
        bottomRow.CopyTo(dib, bottomRowOffset);

        BitmapSource image = WithDib(dib, DocuWorksBitmap.Decode);
        // 呼び出し元がDIBを解放・再利用しても、生成した画像の画素は変わらない。
        Array.Clear(dib);
        byte[] pixels = ReadPixels(image);

        Assert.True(image.IsFrozen);
        Assert.Equal(2, image.PixelWidth);
        Assert.Equal(2, image.PixelHeight);
        Assert.Equal(127, image.DpiX, 4);
        Assert.Equal(254, image.DpiY, 4);
        Assert.Equal(new byte[] { 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255 }, pixels);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(4, 2)]
    [InlineData(4, 16)]
    [InlineData(4, 0)]
    [InlineData(8, 2)]
    [InlineData(8, 256)]
    [InlineData(8, 0)]
    public void DecodeUsesTheDibPalette(int bitsPerPixel, int colorCount)
    {
        int paletteSize = (colorCount == 0 ? 1 << bitsPerPixel : colorCount) * 4;
        byte[] dib = CreateDib(1, 1, bitsPerPixel, colorCount, paletteSize + 4);
        dib[46] = 255;
        dib[40 + paletteSize] = bitsPerPixel switch
        {
            1 => 0x80,
            4 => 0x10,
            _ => 0x01
        };

        BitmapSource image = WithDib(dib, DocuWorksBitmap.Decode);

        Assert.Equal(new byte[] { 0, 0, 255 }, ReadPixels(image));
    }

    [Fact]
    public void DecodeIgnoresReservedByteIn32BitThumbnail()
    {
        byte[] dib = CreateDib(2, 1, 32, 0, 8);
        byte[] row = [0, 0, 255, 0, 0, 255, 0, 127];
        row.CopyTo(dib, 40);

        BitmapSource image = WithDib(dib, DocuWorksBitmap.Decode);

        Assert.Equal(PixelFormats.Bgr32, image.Format);
        Assert.Equal(new byte[] { 0, 0, 255, 0, 255, 0 }, ReadPixels(image));
    }

    [Fact]
    public void DecodeRejectsATruncatedPixelBuffer()
    {
        byte[] dib = CreateDib(2, 2, 24, 0, 15);

        Assert.Throws<IOException>(() => WithDib(dib, DocuWorksBitmap.Decode));
    }

    private static byte[] CreateDib(int width, int height, int bitsPerPixel, int colorCount, int dataSize)
    {
        var dib = new byte[40 + dataSize];
        BinaryPrimitives.WriteInt32LittleEndian(dib, 40);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(8), height);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(12), 1);
        BinaryPrimitives.WriteInt16LittleEndian(dib.AsSpan(14), (short)bitsPerPixel);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(32), colorCount);
        return dib;
    }

    private static BitmapSource WithDib(byte[] dib, Func<IntPtr, nuint, BitmapSource> read)
    {
        GCHandle pinned = GCHandle.Alloc(dib, GCHandleType.Pinned);
        try
        {
            return read(pinned.AddrOfPinnedObject(), (nuint)dib.Length);
        }
        finally
        {
            pinned.Free();
        }
    }

    private static byte[] ReadPixels(BitmapSource image)
    {
        var colorImage = new FormatConvertedBitmap(image, PixelFormats.Bgr24, null, 0);
        int stride = colorImage.PixelWidth * 3;
        var pixels = new byte[stride * colorImage.PixelHeight];
        colorImage.CopyPixels(pixels, stride, 0);
        return pixels;
    }
}
