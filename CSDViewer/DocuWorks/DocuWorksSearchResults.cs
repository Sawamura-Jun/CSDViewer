using System.Windows;

namespace CSDViewer.DocuWorks;

internal sealed record DocuWorksSearchHit(int Page, Rect[] Rectangles)
{
    internal IEnumerable<Rect> GetHighlightRectangles(Rect pageBounds)
    {
        foreach (Rect rect in Rectangles)
        {
            Rect clipped = Rect.Intersect(rect, pageBounds);
            // ページ全体を示す矩形は文字の位置として扱わない。
            if (!clipped.IsEmpty && clipped != pageBounds)
                yield return clipped;
        }
    }
}

internal sealed record DocuWorksSearchResults(List<DocuWorksSearchHit> Hits, int UnsearchablePages)
{
    internal int GetNextIndex(int page, int selectedIndex, int step)
    {
        if (Hits.Count == 0)
            return -1;

        if (selectedIndex >= 0 && Hits[selectedIndex].Page == page)
            return (selectedIndex + step + Hits.Count) % Hits.Count;

        // 初回と手動でページを移動した後は、表示ページを起点に検索する。
        int index = step > 0 ? Hits.FindIndex(hit => hit.Page >= page) : Hits.FindLastIndex(hit => hit.Page <= page);
        return index >= 0 ? index : step > 0 ? 0 : Hits.Count - 1;
    }
}
