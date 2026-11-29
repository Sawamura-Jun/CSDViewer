using System.Buffers;

namespace CSDViewer.DocuWorks;

internal sealed class DocuWorksSearchQuery(string text)
{
    private const string SmallKatakana = "ァィゥェォッャュョヮヵヶㇰㇱㇲㇳㇴㇵㇶㇷㇸㇹㇺㇻㇼㇽㇾㇿｧｨｩｪｫｯｬｭｮ";
    private const string LargeKatakana = "アイウエオツヤユヨワカケクシストヌハヒフヘホムラリルレロｱｲｳｴｵﾂﾔﾕﾖ";
    private static readonly SearchValues<char> KatakanaVariants = SearchValues.Create(SmallKatakana + LargeKatakana);

    internal string Text { get; } = text;
    internal bool HasKanaVariants => Text.AsSpan().ContainsAny(KatakanaVariants);
    internal string FoldedText { get; } = FoldKatakana(text);

    internal IEnumerable<string> FindKanaSpellings(string pageText)
    {
        // ページ内に実在する表記だけを探し、小書き文字の組み合わせを総当たりしない。
        string foldedPage = FoldKatakana(pageText);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Text };
        for (int offset = 0; offset <= foldedPage.Length - FoldedText.Length;)
        {
            int index = foldedPage.IndexOf(FoldedText, offset, StringComparison.OrdinalIgnoreCase);
            if (index < 0)
                yield break;

            string spelling = pageText.Substring(index, Text.Length);
            if (seen.Add(spelling))
                yield return spelling;
            offset = index + 1;
        }
    }

    internal static string Escape(string text)
    {
        // SDKでは空白が複数語の区切りになるため、空白を含む検索語は引用符で囲む。
        string escaped = text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
        return text.AsSpan().ContainsAny(' ', '　') ? $"\"{escaped}\"" : escaped;
    }

    private static string FoldKatakana(string value) => string.Create(value.Length, value, static (target, source) =>
    {
        for (int index = 0; index < source.Length; index++)
        {
            int smallIndex = SmallKatakana.IndexOf(source[index]);
            target[index] = smallIndex >= 0 ? LargeKatakana[smallIndex] : source[index];
        }
    });
}
