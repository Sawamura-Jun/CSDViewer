using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace CSDViewer.DocuWorks;

internal sealed partial class DocuWorksDocument
{
    private const int IgnoreCase = 2; // SDKの XDW_IGNORE_CASE
    private const int FoundTextRectangle = 0; // SDKの XDW_FOUND_RECT_STATUS_HIT
    private const int SearchAccessDenied = unchecked((int)0x80070005);
    private const int SearchBufferLimit = 256; // 終端のNULL文字を含むSDKの上限。

    // 検索APIにはUnicode版がなく、WindowsのANSIコードページのバイト列を渡す。
    private static readonly Encoding SearchEncoding = CodePagesEncodingProvider.Instance.GetEncoding(0,
        EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback) ?? Encoding.UTF8;

    internal DocuWorksSearchResults Search(string text, CancellationToken token)
    {
        if (text.AsSpan().ContainsAny('\0', '\r', '\n') || text.Contains('\t'))
            throw new IOException("検索文字列に改行やタブなどの制御文字は使用できません。");

        var query = new DocuWorksSearchQuery(text);
        byte[]? primaryPattern = EncodeSearchPattern(query.Text);
        byte[] pattern = primaryPattern ?? EncodeSearchPattern(query.FoldedText)
            ?? throw new IOException("検索文字列が長すぎるか、DocuWorks APIで扱えない文字が含まれています。");

        var hits = new List<DocuWorksSearchHit>();
        int unsearchablePages = 0;
        for (int page = ViewerSettings.FirstPage; page <= PageCount; page++)
        {
            token.ThrowIfCancellationRequested();
            var pageHits = new List<DocuWorksSearchHit>();
            if (!FindPageMatches(page, pattern, pageHits, token))
            {
                unsearchablePages++;
                continue;
            }

            if (query.HasKanaVariants && TryGetPageText(page) is { Length: > 0 } pageText)
            {
                bool mergeSpellings = false;
                foreach (string spelling in query.FindKanaSpellings(pageText))
                {
                    token.ThrowIfCancellationRequested();
                    if (primaryPattern is null && spelling.Equals(query.FoldedText, StringComparison.OrdinalIgnoreCase))
                        continue;
                    int earlierHitCount = pageHits.Count;
                    if (EncodeSearchPattern(spelling) is { } variant)
                        FindPageMatches(page, variant, pageHits, token);
                    mergeSpellings |= earlierHitCount > 0 && pageHits.Count > earlierHitCount;
                }

                // 別々に取得したカタカナ表記の結果を、同じページ内の表示順にまとめる。
                if (mergeSpellings)
                {
                    hits.AddRange(pageHits.OrderBy(hit => hit.Rectangles.FirstOrDefault(Rect.Empty).Top)
                        .ThenBy(hit => hit.Rectangles.FirstOrDefault(Rect.Empty).Left));
                    continue;
                }
            }

            hits.AddRange(pageHits);
        }
        return new DocuWorksSearchResults(hits, unsearchablePages);
    }

    private bool FindPageMatches(int page, byte[] pattern, List<DocuWorksSearchHit> hits, CancellationToken token)
    {
        var options = new FindOptions { Size = Marshal.SizeOf<FindOptions>(), IgnoreMode = IgnoreCase };
        int result = FindTextInPage(handle, page, pattern, ref options, out IntPtr found, IntPtr.Zero);
        try
        {
            // OCRモジュールによっては、このページのテキスト検索が許可されない。
            if (result == SearchAccessDenied)
                return false;
            CheckResult(result);
            while (found != IntPtr.Zero)
            {
                token.ThrowIfCancellationRequested();
                hits.Add(new DocuWorksSearchHit(page, ReadSearchRectangles(found, token)));
                // XDW_FindNextは前のハンドルを解放し、次のハンドルに置き換える。
                CheckResult(FindNext(ref found, IntPtr.Zero));
            }
            return true;
        }
        finally
        {
            if (found != IntPtr.Zero)
                CloseFoundHandle(found);
        }
    }

    private static Rect[] ReadSearchRectangles(IntPtr found, CancellationToken token)
    {
        int count = GetNumberOfRectsInFoundObject(found, IntPtr.Zero);
        CheckResult(count);
        var rects = new List<Rect>(count);
        for (int index = 1; index <= count; index++)
        {
            token.ThrowIfCancellationRequested();
            // OCRページではSDKが種別を書き込まないことがある。未設定を一致（0）と区別する。
            int status = -1;
            CheckResult(GetRectInFoundObject(found, index, out SearchRectangle rect, ref status, IntPtr.Zero));
            if (status == FoundTextRectangle && rect.Right > rect.Left && rect.Bottom > rect.Top)
                rects.Add(new Rect(rect.Left * ReferencePixelsPerSdkUnit, rect.Top * ReferencePixelsPerSdkUnit,
                    ((double)rect.Right - rect.Left) * ReferencePixelsPerSdkUnit,
                    ((double)rect.Bottom - rect.Top) * ReferencePixelsPerSdkUnit));
        }
        return [.. rects];
    }

    private string? TryGetPageText(int page)
    {
        int length = GetPageTextToMemory(handle, page, null, 0, IntPtr.Zero);
        if (length == SearchAccessDenied)
            return null;
        CheckResult(length);
        if (length <= 1)
            return null;

        var text = new StringBuilder(length);
        int result = GetPageTextToMemory(handle, page, text, length, IntPtr.Zero);
        if (result == SearchAccessDenied)
            return null;
        CheckResult(result);
        return text.ToString();
    }

    private static byte[]? EncodeSearchPattern(string text)
    {
        try
        {
            byte[] bytes = SearchEncoding.GetBytes(DocuWorksSearchQuery.Escape(text) + '\0');
            return bytes.Length <= SearchBufferLimit ? bytes : null;
        }
        catch (EncoderFallbackException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FindOptions
    {
        public int Size;
        public int IgnoreMode;
        public int Reserved;
        public int Reserved2;
    }

    // WindowsのC言語のlongはx64でも32ビット。
    [StructLayout(LayoutKind.Sequential)]
    private struct SearchRectangle
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetPageTextToMemoryW", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetPageTextToMemory(DocumentHandle document, int page, StringBuilder? text, int length, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_FindTextInPage", ExactSpelling = true)]
    private static extern int FindTextInPage(DocumentHandle document, int page, byte[] text, ref FindOptions options,
        out IntPtr found, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_FindNext", ExactSpelling = true)]
    private static extern int FindNext(ref IntPtr found, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetNumberOfRectsInFoundObject", ExactSpelling = true)]
    private static extern int GetNumberOfRectsInFoundObject(IntPtr found, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_GetRectInFoundObject", ExactSpelling = true)]
    private static extern int GetRectInFoundObject(IntPtr found, int index, out SearchRectangle rect, ref int status, IntPtr reserved);

    [DllImport(ApiLibrary, EntryPoint = "XDW_CloseFoundHandle", ExactSpelling = true)]
    private static extern int CloseFoundHandle(IntPtr found);
}
