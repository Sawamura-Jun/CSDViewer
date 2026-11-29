using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using Microsoft.Win32.SafeHandles;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace CSDViewer.DocuWorks;

internal sealed partial class DocuWorksDocument : IDisposable
{
    private const string ApiLibrary = "xdwapi.dll";
    private const int ViewerPathInformation = 12; // SDKの XDW_GI_DWVIEWERPATH
    private const int OpenReadOnly = 0;
    private const int OpenUpdate = 1;
    private const int NoAuthenticationDialog = 1;
    private const int ColorImage = 1;
    private const int FitImageSize = 1; // SDKの XDW_CREATE_FIT
    private const int LosslessImageCompression = 1; // SDKの XDW_COMPRESS_LOSSLESS
    private const double HundredthsOfMillimeterPerInch = 2540;
    private const double ReferencePixelsPerSdkUnit = ViewerSettings.ReferenceDpi / HundredthsOfMillimeterPerInch;

    private readonly DocumentHandle handle;

    private DocuWorksDocument(DocumentHandle handle, int pageCount)
    {
        this.handle = handle;
        PageCount = pageCount;
    }

    internal int PageCount { get; }

    internal static string? GetViewerPath()
    {
        // 出力先を指定しない呼び出しで、Unicodeのパスに必要なバイト数を取得する。
        int size = GetInformation(ViewerPathInformation, null, 0, IntPtr.Zero);
        if (size <= 0)
            return null;

        var path = new StringBuilder(size / sizeof(char));
        return GetInformation(ViewerPathInformation, path, size, IntPtr.Zero) > 0 ? path.ToString() : null;
    }

    internal static DocuWorksDocument Open(string path) => Open(path, OpenReadOnly);

    internal static DocuWorksDocument OpenForUpdate(string path) => Open(path, OpenUpdate);

    private static DocuWorksDocument Open(string path, int openOption)
    {
        // Unicode版APIと拡張構造体を使い、認証が必要な場合はエラーとして扱う。
        var mode = new OpenMode
        {
            Size = Marshal.SizeOf<OpenMode>(),
            Option = openOption,
            Authentication = NoAuthenticationDialog
        };

        CheckResult(OpenDocumentHandle(path, out IntPtr nativeHandle, ref mode));
        var documentHandle = new DocumentHandle(nativeHandle);
        try
        {
            var info = new DocumentInfo { Size = Marshal.SizeOf<DocumentInfo>() };
            CheckResult(GetDocumentInformation(documentHandle, ref info));
            if (info.Pages < ViewerSettings.FirstPage)
                throw new IOException("表示できるページがありません。");

            return new DocuWorksDocument(documentHandle, info.Pages);
        }
        catch
        {
            documentHandle.Dispose();
            throw;
        }
    }

    internal static void CreateFromImage(string imagePath, string documentPath)
    {
        var options = CreateImageOptions();
        CheckResult(CreateFromImageFile(imagePath, documentPath, ref options));
    }

    internal void InsertImagePage(int page, string imagePath)
    {
        var options = CreateImageOptions();
        CheckResult(InsertImageFile(handle, page, imagePath, ref options, IntPtr.Zero));
    }

    internal void Save() => CheckResult(SaveDocument(handle, IntPtr.Zero));

    // EX2のFITは、A3より大きな画像も実寸のページとして取り込める。
    private static ImageCreationOptions CreateImageOptions() => new()
    {
        Size = Marshal.SizeOf<ImageCreationOptions>(),
        FitImage = FitImageSize,
        Compression = LosslessImageCompression
    };

    internal Size GetPageReferenceSize(int page)
    {
        var info = new PageInfo { Size = Marshal.SizeOf<PageInfo>() };
        CheckResult(GetPageInformation(handle, page, ref info));
        if (info.Width <= 0 || info.Height <= 0)
            throw new IOException("ページの寸法を取得できませんでした。");

        // SDKで取得した0.01 mm単位の寸法を、描画DPIに依存しない基準座標に換算する。
        return new Size(info.Width * ReferencePixelsPerSdkUnit, info.Height * ReferencePixelsPerSdkUnit);
    }

    internal BitmapSource RenderPage(int page, int dpi, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var options = new ImageOptions
        {
            Size = Marshal.SizeOf<ImageOptions>(),
            Dpi = dpi,
            Color = ColorImage
        };

        CheckResult(ConvertPageToImageHandle(handle, page, out IntPtr imageHandle, ref options));
        return DecodeImageHandle(imageHandle, cancellationToken);
    }

    internal BitmapSource ReadThumbnail(int page, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CheckResult(GetThumbnailImageHandle(handle, page, out IntPtr imageHandle, IntPtr.Zero));
        return DecodeImageHandle(imageHandle, cancellationToken);
    }

    private static BitmapSource DecodeImageHandle(IntPtr imageHandle, CancellationToken cancellationToken)
    {
        try
        {
            // SDKの描画中にキャンセルされた場合は、画像のコピーやデコードを省略する。
            cancellationToken.ThrowIfCancellationRequested();
            IntPtr dib = GlobalLock(imageHandle);
            if (dib == IntPtr.Zero)
                throw new IOException("ページ画像を読み取れませんでした。");

            try
            {
                return DocuWorksBitmap.Decode(dib, GlobalSize(imageHandle));
            }
            finally
            {
                GlobalUnlock(imageHandle);
            }
        }
        finally
        {
            // SDKが確保したDIBはWindows APIで解放する。
            GlobalFree(imageHandle);
        }
    }

    public void Dispose() => handle.Dispose();

    private static void CheckResult(int result)
    {
        if (result >= 0)
            return;

        string message = unchecked((uint)result) switch
        {
            0x80040001 => "このPCのDocuWorksのインストール状態を確認してください。",
            0x80070002 => "指定されたファイルが見つかりません。",
            0x80070005 => "ファイルへのアクセスや画像化が文書の保護設定などで制限されています。",
            0x8007000B => "有効なDocuWorksファイルとして読み取れませんでした。",
            0x8007000E => "ページを描画するためのメモリが不足しています。",
            0x80070020 => "他のアプリでファイルが使用されています。",
            0x800E0004 => "インストール済みのDocuWorksで扱える形式か確認してください。",
            _ => "DocuWorks APIで処理に失敗しました。"
        };

        throw new IOException($"{message} (0x{result:X8})");
    }

    private sealed class DocumentHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        internal DocumentHandle(IntPtr nativeHandle) : base(ownsHandle: true) => SetHandle(nativeHandle);

        protected override bool ReleaseHandle() => CloseDocumentHandle(handle, IntPtr.Zero) >= 0;
    }

    // ネイティブ構造体のフィールド順はSDKの xdw_api.h に合わせる。
    [StructLayout(LayoutKind.Sequential)]
    private struct OpenMode
    {
        public int Size;
        public int Option;
        public int Authentication;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DocumentInfo
    {
        public int Size;
        public int Pages;
        public int Version;
        public int OriginalData;
        public int DocumentType;
        public int Permission;
        public int ShowAnnotations;
        public int Documents;
        public int BinderColor;
        public int BinderSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PageInfo
    {
        public int Size;
        public int Width;
        public int Height;
        public int PageType;
        public int HorizontalResolution;
        public int VerticalResolution;
        public int CompressionType;
        public int Annotations;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ImageOptions
    {
        public int Size;
        public int Dpi;
        public int Color;
    }

    // XDW_CREATE_OPTION_EX2。未指定の倍率や位置などはSDKの既定値を使う。
    [StructLayout(LayoutKind.Sequential)]
    private struct ImageCreationOptions
    {
        public int Size;
        public int FitImage;
        public int Compression;
        public int Zoom;
        public int Width;
        public int Height;
        public int HorizontalPosition;
        public int VerticalPosition;
        public int DetailedZoom;
        public int MaximumPaperSize;
    }

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetInformationW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetInformation(int index, StringBuilder? output, int size, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_OpenDocumentHandleExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int OpenDocumentHandle(string path, out IntPtr handle, ref OpenMode mode);

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetDocumentInformation", ExactSpelling = true)]
    private static extern int GetDocumentInformation(DocumentHandle handle, ref DocumentInfo info);

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetPageInformation", ExactSpelling = true)]
    private static extern int GetPageInformation(DocumentHandle handle, int page, ref PageInfo info);

    [DllImport(ApiLibrary, EntryPoint = "XDW_ConvertPageToImageHandle", ExactSpelling = true)]
    private static extern int ConvertPageToImageHandle(DocumentHandle handle, int page, out IntPtr image, ref ImageOptions options);

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetThumbnailImageHandle", ExactSpelling = true)]
    private static extern int GetThumbnailImageHandle(DocumentHandle handle, int page, out IntPtr image, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_CreateXdwFromImageFileW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int CreateFromImageFile(string imagePath, string documentPath, ref ImageCreationOptions options);

    [DllImport(ApiLibrary, EntryPoint = "XDW_CreateXdwFromImageFileAndInsertDocumentW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int InsertImageFile(DocumentHandle handle, int page, string imagePath,
        ref ImageCreationOptions options, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_SaveDocument", ExactSpelling = true)]
    private static extern int SaveDocument(DocumentHandle handle, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_CloseDocumentHandle", ExactSpelling = true)]
    private static extern int CloseDocumentHandle(IntPtr handle, IntPtr reserved);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern nuint GlobalSize(IntPtr handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GlobalFree(IntPtr handle);
}
