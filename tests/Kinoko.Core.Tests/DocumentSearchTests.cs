using Xunit;

namespace Kinoko.Core.Tests;

public class DocumentSearchTests
{
    private static readonly SearchSegment[] Segments = [new("予約の流れ Abc", false), new("図の予約", true), new("abc\n予約確認", false)];

    [Theory]
    [InlineData("予約", false, false, 3)]
    [InlineData("abc", false, false, 2)]
    [InlineData("abc", true, false, 1)]
    [InlineData("a.c", false, false, 0)]
    [InlineData("a.c", false, true, 2)]
    [InlineData("^予約", false, true, 2)]
    [InlineData("x*", false, true, 0)]
    [InlineData("", false, false, 0)]
    public void FindsMatches(string text, bool matchCase, bool regex, int count) =>
        Assert.Equal(count, DocumentSearch.Find(Segments, new(text, matchCase, regex)).Count);

    [Fact]
    public void ProtectsUnsupportedPartsAndObjects()
    {
        Assert.Equal([false, true, false], DocumentSearch.Find(Segments, new("予約", false, false)).Select(m => m.IsProtected));
        Assert.True(DocumentSearch.Find([new("前\uFFFC後", false)], new("前.", false, true))[0].IsProtected);
    }

    [Fact]
    public void ExpandsGroupsOnlyForRegularExpressions()
    {
        var regex = new SearchQuery("(予約)(確認)", false, true);
        Assert.Equal("確認予約", DocumentSearch.Expand(regex, DocumentSearch.Find(Segments, regex)[0], "$2$1"));
        var plain = new SearchQuery("予約", false, false);
        Assert.Equal("$1", DocumentSearch.Expand(plain, DocumentSearch.Find(Segments, plain)[0], "$1"));
    }

    [Fact]
    public void ReportsInvalidAndSlowExpressions()
    {
        Assert.Contains("正規表現", Assert.Throws<SearchException>(() => DocumentSearch.Find(Segments, new("(", false, true))).Message);
        Assert.Contains("時間", Assert.Throws<SearchException>(() =>
            DocumentSearch.Find([new(new string('a', 40) + "!", false)], new("^(a+)+$", false, true))).Message);
    }

    [Fact]
    public void StartsFromPositionAndWrapsAround()
    {
        var matches = DocumentSearch.Find(Segments, new("予約", false, false));
        Assert.Equal(0, DocumentSearch.FindIndex(matches, 0, 0));
        Assert.Equal(1, DocumentSearch.FindIndex(matches, 0, 1));
        Assert.Equal(0, DocumentSearch.FindIndex(matches, 2, 9));
        Assert.Equal(-1, DocumentSearch.FindIndex([], 0, 0));
    }

    [Fact]
    public void DescribesOnlyTheMatchedLine()
    {
        var match = DocumentSearch.Find(Segments, new("予約", false, false))[2];
        Assert.Equal(("予約確認", "貸出予約確認"), DocumentSearch.Describe(Segments, match, "貸出予約"));
    }
}
