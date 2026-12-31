using Xunit;

namespace Kinoko.Markdown.Tests;

public class MarkdownDiagramTests
{
    private const string Source = "前\r\n\r\n~~~Mermaid\r\nA-->B\r\n~~~\r\n\r\n```cs\r\nvar mermaid = 1;\r\n```\r\n";

    [Fact]
    public void FindsOnlyDiagrams()
    {
        Assert.Equal(["A-->B"], MarkdownPreview.GetDiagrams(Source));
        Assert.Empty(MarkdownPreview.GetDiagrams("本文"));
    }

    [Fact]
    public void EmbedsDiagramAsImage()
    {
        var html = MarkdownPreview.Render(Source, includeLines: true, diagrams: Images(new("<svg/>", null)));
        Assert.Contains("src=\"data:image/svg+xml;base64,PHN2Zy8+\"", html);
        Assert.Contains("data-line=\"2\"", html);
        Assert.Contains("<code class=\"language-cs\"", html);
        Assert.DoesNotContain("A--", html);
    }

    [Fact]
    public void ShowsReasonAndSourceWhenDiagramFails()
    {
        var html = MarkdownPreview.Render(Source, diagrams: Images(new(null, "<b>誤り")));
        Assert.Contains("図を表示できません：&lt;b&gt;誤り", html);
        Assert.Contains("A--&gt;B", html);
        Assert.DoesNotContain("<img", html);
    }

    private static Dictionary<string, DiagramImage> Images(DiagramImage image) => new() { ["A-->B"] = image };
}
