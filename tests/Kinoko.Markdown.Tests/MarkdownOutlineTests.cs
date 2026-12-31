using Xunit;

namespace Kinoko.Markdown.Tests;

public class MarkdownOutlineTests
{
    [Fact]
    public void ListsHeadingsWithSourceLines()
    {
        const string source = "---\r\ntitle: 対象外\r\n---\r\n\r\n# **概要** と `コード`\r\n\r\n```\r\n# 対象外\r\n```\r\n\r\n下線見出し\r\n---\r\n\r\n### [資料](a.md) &amp; 他\r\n";
        Assert.Equal([new(1, "概要 と コード", 4), new(2, "下線見出し", 10), new(3, "資料 & 他", 13)], MarkdownOutline.GetHeadings(source));
    }

    [Fact]
    public void EmptyDocumentHasNoHeadings() => Assert.Empty(MarkdownOutline.GetHeadings(""));
}
