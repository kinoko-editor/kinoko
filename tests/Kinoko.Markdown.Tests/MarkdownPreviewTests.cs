using System.Text.RegularExpressions;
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

    [Theory]
    [InlineData("b<br>c", "<td>b<br />\nc</td>")]
    [InlineData("b<br/>c", "<td>b<br />\nc</td>")]
    [InlineData("b<BR />c", "<td>b<br />\nc</td>")]
    [InlineData("b<br><br>c", "<td>b<br />\n<br />\nc</td>")]
    [InlineData("**b<br>** c", "<td><strong>b<br />\n</strong> c</td>")]
    [InlineData("[b<br>c](a.md)", "<span class=\"link\">b<br />\nc</span>")]
    [InlineData("`x`<br>\\|", "<td><code>x</code><br />\n|</td>")]
    public void BreaksLinesInTableCells(string cell, string expected)
    {
        Assert.Contains(expected, MarkdownPreview.Render($"| a |\n| --- |\n| {cell} |").ReplaceLineEndings("\n"));
        Assert.Contains(expected.Replace("td>", "th>"), MarkdownPreview.Render($"| {cell} |\n| --- |\n| a |").ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData("| a |\n| --- |\n| b<br onclick=\"alert(1)\">c |", "b&lt;br onclick=&quot;alert(1)&quot;&gt;c")]
    [InlineData("| a |\n| --- |\n| b<br class=x />c |", "b&lt;br class=x /&gt;c")]
    [InlineData("| a |\n| --- |\n| b</br>c |", "b&lt;/br&gt;c")]
    [InlineData("| a |\n| --- |\n| <script>alert(1)</script> |", "&lt;script&gt;alert(1)&lt;/script&gt;")]
    [InlineData("| a |\n| --- |\n| `b<br>c` |", "<code>b&lt;br&gt;c</code>")]
    [InlineData("| a |\n| --- |\n| b\\<br>c |", "b&lt;br&gt;c")]
    [InlineData("| a |\n| --- |\n| b&lt;br&gt;c |", "b&lt;br&gt;c")]
    [InlineData("| a |\n| --- |\n| ![b<br>c](x.png) |", "［画像：b&lt;br&gt;c］")]
    [InlineData("段落<br>続き", "段落&lt;br&gt;続き")]
    [InlineData("- 項目<br>続き", "項目&lt;br&gt;続き")]
    [InlineData("# 見出し<br>続き", "見出し&lt;br&gt;続き")]
    [InlineData("```\n| a |\n| --- |\n| b<br>c |\n```", "b&lt;br&gt;c")]
    public void KeepsOtherHtmlAsText(string source, string expected)
    {
        var html = MarkdownPreview.Render(source);
        Assert.Contains(expected, html);
        Assert.DoesNotContain("<br", html);
        Assert.DoesNotContain("<script", html);
    }

    [Fact]
    public void KeepsOtherHtmlNextToLineBreak()
    {
        var html = MarkdownPreview.Render("| a |\n| --- |\n| b<br><img src=x onerror=alert(1)><br onclick=x> |").ReplaceLineEndings("\n");
        Assert.Contains("<td>b<br />\n&lt;img src=x onerror=alert(1)&gt;&lt;br onclick=x&gt;</td>", html);
        Assert.DoesNotContain("<img", html);
    }

    [Fact]
    public void BreaksLinesInPrintedTables() =>
        Assert.Contains("b<br />", MarkdownPreview.Render("| a |\n| --- |\n| b<br>c |", print: new(false, false)));

    [Theory]
    [InlineData(false, DocumentStyle.LightColors)]
    [InlineData(true, DocumentStyle.DarkColors)]
    public void UsesStyleSharedWithEditor(bool dark, string colors)
    {
        var html = MarkdownPreview.Render("本文", dark: dark);
        Assert.Contains(DocumentStyle.Get("body").ReplaceLineEndings("\n"), html.ReplaceLineEndings("\n"));
        Assert.Contains(colors, html);
    }

    [Theory]
    [InlineData("一行目\n二行目", "<p>一行目<br />\n二行目</p>")]
    [InlineData("一行目\r\n二行目", "<p>一行目<br />\n二行目</p>")]
    [InlineData("一行目  \n二行目", "<p>一行目<br />\n二行目</p>")]
    [InlineData("- 一行目\n  二行目", "<li>一行目<br />\n二行目</li>")]
    [InlineData("> 一行目\n> 二行目", "<p>一行目<br />\n二行目</p>")]
    [InlineData("```\n一行目\n二行目\n```", "<code>一行目\n二行目\n</code>")]
    public void ShowsLineBreaksInParagraphs(string source, string expected)
    {
        Assert.Contains(expected, MarkdownPreview.Render(source).ReplaceLineEndings("\n"));
        Assert.Contains(expected, MarkdownPreview.Render(source, print: new(false, false)).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void PrintStyleFollowsSharedStyle()
    {
        var html = MarkdownPreview.Render("本文", print: new(false, false)).ReplaceLineEndings("\n");
        Assert.True(html.IndexOf(DocumentStyle.Get("body").ReplaceLineEndings("\n"), StringComparison.Ordinal) < html.IndexOf("@page", StringComparison.Ordinal));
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
            Assert.Contains("data:image/png;base64,", MarkdownPreview.Render("![例](<child\\例.png>)", folder.FullName));
            File.Create(Path.Combine(folder.FullName, "empty.png")).Dispose();
            Assert.DoesNotContain("<img", MarkdownPreview.Render("![例](empty.png)", folder.FullName));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Fact]
    public void RejectsImageReachedThroughLink()
    {
        // Windowsでは、リンクの作成に管理者の権限が必要なことがある。
        if (OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var outside = folder.CreateSubdirectory("outside");
            var document = folder.CreateSubdirectory("document");
            File.WriteAllBytes(Path.Combine(outside.FullName, "secret.png"), [1]);
            File.CreateSymbolicLink(Path.Combine(document.FullName, "file.png"), Path.Combine(outside.FullName, "secret.png"));
            Directory.CreateSymbolicLink(Path.Combine(document.FullName, "link"), outside.FullName);
            Assert.DoesNotContain("<img", MarkdownPreview.Render("![例](file.png)", document.FullName));
            Assert.DoesNotContain("<img", MarkdownPreview.Render("![例](link/secret.png)", document.FullName));
            Assert.DoesNotContain("<img", MarkdownPreview.Render("![例](/etc/hosts.png)", document.FullName));
            // 文書のフォルダー自体がリンクの場合は、その中の画像を表示する。
            Assert.Contains("<img", MarkdownPreview.Render("![例](secret.png)", Path.Combine(document.FullName, "link")));
        }
        finally
        {
            folder.Delete(true);
        }
    }

    [Theory]
    [InlineData("あ\n\nい\n", 0)]
    [InlineData("あ\nい\n", 0)]
    [InlineData("あ\n\n\n\nい", 2)]
    [InlineData("あ\r\n\r\n\r\nい\r\n", 1)]
    [InlineData("あ\n  \n\t\nい\n", 1)]
    [InlineData("\n\nあ\n", 2)]
    [InlineData("あ\n\n\n\n", 2)]
    [InlineData("# あ\n\n\nい\n===\n\n\n- う\n", 2)]
    [InlineData("- あ\n\n\n- い\n", 0)]
    [InlineData("```\nあ\n\n\n\nい\n```\n", 0)]
    [InlineData("```\nあ\n\n\n", 0)]
    [InlineData("あ[^1]\n\n\n[^1]: 注\n\n\nい\n", 1)]
    [InlineData("\n\n\n", 0)]
    public void ConsecutiveBlankLinesAreKept(string source, int expected)
    {
        foreach (var lines in new[] { false, true })
            Assert.Equal(expected, Regex.Count(MarkdownPreview.Render(source, includeLines: lines), "<p[^>]*><br /></p>"));
    }

    [Fact]
    public void BlankLinesKeepSourcePositions()
    {
        var html = MarkdownPreview.Render("あ\n\n\n\nい\n", includeLines: true);
        Assert.Contains("<p data-line=\"2\" data-end=\"3\"><br /></p>", html);
        Assert.Contains("<p data-line=\"3\" data-end=\"4\"><br /></p>", html);
        Assert.Contains("<p data-line=\"4\" data-end=\"5\">い</p>", html);
    }

    [Fact]
    public void SpacingIsUsedForViewingAndPrinting()
    {
        foreach (var print in new[] { null, new PrintLayout(false, true) })
        {
            Assert.Contains("--line:1.5;--gap:0.5;--align:justify", MarkdownPreview.Render("あ", print: print));
            var html = MarkdownPreview.Render("あ", print: print, spacing: new(1.25, 0, false));
            Assert.Contains("--line:1.25;--gap:0;--align:start", html);
            Assert.DoesNotContain("line-height:1.7", html);
        }
    }

    [Fact]
    public void SpacingOutsideTheRangeIsLimited()
    {
        Assert.Equal(DocumentSpacing.Default, DocumentSpacing.Create(null, null, null));
        Assert.Equal(new(1, 0, false), DocumentSpacing.Create(0.2, -1, false));
        Assert.Equal(new(2.5, 2, true), DocumentSpacing.Create(9, 9, null));
    }
}
