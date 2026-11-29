using System.Windows;
using CSDViewer.DocuWorks;

namespace CSDViewer.Tests;

public class DocuWorksSearchTests
{
    [Theory]
    [InlineData("aフオト", "Aフォト、aフォト、aフオト、Aふぉと、Aﾌｫﾄ", "Aフォト")]
    [InlineData("サィト", "サイト サィト", "サイト")]
    [InlineData("ｼﾖﾂﾌﾟ", "ｼｮｯﾌﾟ ショップ", "ｼｮｯﾌﾟ")]
    [InlineData("カケ", "かけ ヵヶ", "ヵヶ")]
    public void SearchFindsRealKatakanaSpellingsWithoutChangingCaseOrWidthOfTheNativeQuery(
        string query, string text, string expected)
    {
        var search = new DocuWorksSearchQuery(query);

        Assert.True(search.HasKanaVariants);
        Assert.Equal(expected, Assert.Single(search.FindKanaSpellings(text)));
    }

    [Theory]
    [InlineData("Photo", "Photo")]
    [InlineData("Photo fun!", "\"Photo fun!\"")]
    [InlineData("フォト　テクニック", "\"フォト　テクニック\"")]
    [InlineData("C:\\x \"A\"", "\"C:\\\\x \\\"A\\\"\"")]
    public void SearchPassesLiteralTextToTheSdk(string query, string expected) =>
        Assert.Equal(expected, DocuWorksSearchQuery.Escape(query));

    [Theory]
    [InlineData(2, -1, 1, 1)]
    [InlineData(2, -1, -1, 2)]
    [InlineData(2, 1, 1, 2)]
    [InlineData(2, 2, 1, 3)]
    [InlineData(6, 3, 1, 0)]
    [InlineData(1, 0, -1, 3)]
    [InlineData(4, 0, -1, 2)]
    [InlineData(7, -1, 1, 0)]
    public void SearchFollowsDocumentOrderAndWraps(int currentPage, int selected, int step, int expected)
    {
        var results = new DocuWorksSearchResults([new(1, []), new(2, []), new(2, []), new(6, [])], 0);

        Assert.Equal(expected, results.GetNextIndex(currentPage, selected, step));
    }

    [Fact]
    public void SearchWithNoMatchesHasNoSelection()
    {
        var results = new DocuWorksSearchResults([], 0);

        Assert.Equal(-1, results.GetNextIndex(1, -1, 1));
        Assert.Equal(-1, results.GetNextIndex(1, -1, -1));
    }

    [Theory]
    [InlineData(0, 0, 420, 297)]
    [InlineData(-1, -1, 422, 299)]
    public void PageSizedSearchResultHasNoHighlight(double x, double y, double width, double height)
    {
        var page = new Rect(0, 0, 420, 297);
        var hit = new DocuWorksSearchHit(1, [new Rect(x, y, width, height)]);

        Assert.Empty(hit.GetHighlightRectangles(page));
    }

    [Fact]
    public void SearchHighlightsOnlyTheVisiblePartOfATextRectangle()
    {
        var page = new Rect(0, 0, 420, 297);
        var hit = new DocuWorksSearchHit(1, [new Rect(410, 20, 40, 10), new Rect(440, 20, 10, 10)]);

        Assert.Equal(new Rect(410, 20, 10, 10), Assert.Single(hit.GetHighlightRectangles(page)));
    }
}
