using Xunit;

namespace Kinoko.Markdown.Tests;

public class MarkdownPreviewTests
{
    [Theory]
    [InlineData("# 見出し", "<h1>見出し</h1>")]
    [InlineData("###### 末端", "<h6>末端</h6>")]
    [InlineData("**強調**", "<strong>強調</strong>")]
    [InlineData("*斜体*", "<em>斜体</em>")]
    [InlineData("~~取消~~", "<del>取消</del>")]
    [InlineData("1. 順序", "<ol>")]
    [InlineData("- [x] 済", "disabled")]
    [InlineData("> 引用", "<blockquote>")]
    [InlineData("---", "<hr")]
    [InlineData("| A | B |\n| --- | --- |\n| 甲 | 乙 |", "<td>乙</td>")]
    [InlineData("`<b>`", "<code>&lt;b&gt;</code>")]
    [InlineData("```cs\nvar a = 1;\n```", "language-cs")]
    [InlineData("参照[^1]\n\n[^1]: 注釈", "footnotes")]
    [InlineData("[資料](https://example.org)", "<span class=\"link\">資料</span>")]
    public void FormatsMarkdown(string source, string expected)
    {
        Assert.Contains(expected, MarkdownPreview.Render(source));
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void IncludesSourceLinesOnlyWhenRequested(string newline)
    {
        var source = string.Join(newline, "# 見出し", "", "一行目", "二行目", "", "```cs", "a", "```", "", "| A |", "| --- |", "| 甲 |", "");
        var html = MarkdownPreview.Render(source, includeLines: true);
        Assert.Contains("<h1 data-line=\"0\" data-end=\"1\">", html);
        Assert.Contains("<p data-line=\"2\" data-end=\"4\">", html);
        Assert.Contains("data-line=\"5\" data-end=\"8\"", html);
        Assert.Contains("<table data-line=\"9\" data-end=\"12\">", html);
        Assert.DoesNotContain("data-line", MarkdownPreview.Render(source));
    }

    [Fact]
    public void TasksAreReadOnly()
    {
        var html = MarkdownPreview.Render("- [x] 完了\n- [ ] 未完了");
        Assert.Equal(2, html.Split("<input").Length - 1);
        foreach (var input in html.Split("<input").Skip(1))
            Assert.Contains("disabled", input.Split('>')[0]);
    }

    [Fact]
    public void PreservesUnsupportedBlocksAsText()
    {
        var html = MarkdownPreview.Render("```mermaid\ngraph TD\nA --> B\n```\n\n<!-- 保持 -->\n\n$x+y$");
        Assert.Contains("language-mermaid", html);
        Assert.Contains("A --&gt; B", html);
        Assert.Contains("&lt;!-- 保持", html);
        Assert.Contains("$x+y$", html);
    }

    [Fact]
    public void KeepsDocumentContentInert()
    {
        var html = MarkdownPreview.Render("""
            <script>alert(1)</script>
            <img src="https://example.org/a" onerror="alert(1)">
            [実行](javascript:alert)
            https://example.org
            """);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("default-src 'none'", html);
        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.DoesNotContain("<a ", html);
        Assert.DoesNotContain("javascript:", html);
    }

    [Theory]
    [InlineData("https://example.org/a.png")]
    [InlineData("//server/share/a.png")]
    [InlineData("file:///C:/a.png")]
    [InlineData("data:image/svg+xml,abc")]
    [InlineData("../a.png")]
    [InlineData("%2e%2e%2fa.png")]
    public void RejectsDisallowedImage(string path)
    {
        var html = MarkdownPreview.Render($"![代替]({path})", AppContext.BaseDirectory);
        Assert.Contains("［画像：代替］", html);
        Assert.DoesNotContain("<img", html);
    }

    [Theory]
    [InlineData(20_971_520, true)]
    [InlineData(20_971_521, false)]
    public void AppliesLimitToFileBytesBeforeBase64Encoding(int bytes, bool allowed)
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            using (var file = File.Create(Path.Combine(folder.FullName, "limit.png")))
                file.SetLength(bytes);

            var html = MarkdownPreview.Render("![境界](limit.png)", folder.FullName);
            if (allowed)
                Assert.Contains("data:image/png;base64,", html);
            else
                Assert.Contains("［画像：境界］", html);
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void OnlyEmbedsRelativeImageWithDocumentDirectory()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(folder.FullName, "image.png");
            File.WriteAllBytes(file, Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII="));
            const string source = "![例](image.png)";
            Assert.Contains("data:image/png;base64,", MarkdownPreview.Render(source, folder.FullName));
            Assert.DoesNotContain("<img", MarkdownPreview.Render(source));
            var child = folder.CreateSubdirectory("child");
            File.Copy(file, Path.Combine(child.FullName, "例.png"));
            Assert.Contains("data:image/png;base64,", MarkdownPreview.Render("![例](child/例.png)", folder.FullName));
            Assert.DoesNotContain("<img", MarkdownPreview.Render("![例](../image.png)", child.FullName));
            Assert.DoesNotContain("<img", MarkdownPreview.Render("![例](%2E%2E%2Fimage.png)", child.FullName));
            Assert.DoesNotContain("<img", MarkdownPreview.Render($"![例](<{file}>)", folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }
}
