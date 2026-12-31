using Xunit;

namespace Kinoko.Markdown.Tests;

public class PrintLayoutTests
{
    [Theory]
    [InlineData(false, true, "size:A4 portrait")]
    [InlineData(true, false, "size:A4 landscape")]
    public void AppliesPaperAndPageNumbers(bool landscape, bool numbers, string size)
    {
        var html = MarkdownPreview.Render("本文", print: new(landscape, numbers));
        Assert.Contains(size, html);
        Assert.Equal(numbers, html.Contains("counter(page)"));
        Assert.Contains("background:white", html);
    }

    [Fact]
    public void ScreenHasNoPrintStyle() => Assert.DoesNotContain("@page", MarkdownPreview.Render("本文"));
}
