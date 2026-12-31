using System.Text;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace Kinoko.Markdown;

/// <summary>図の描画結果。描けなかった場合はSvgがnullで、Errorに理由が入る。</summary>
public sealed record DiagramImage(string? Svg, string? Error);

internal static class MarkdownDiagram
{
    public static bool IsDiagram(CodeBlock block) =>
        block is FencedCodeBlock fenced && string.Equals(fenced.Info, "mermaid", StringComparison.OrdinalIgnoreCase);

    public static string GetCode(CodeBlock block) => block.Lines.ToString();
}

// 図は画像として埋め込む。画像内のスクリプトや外部参照は、ブラウザー側でも実行・取得されない。
internal sealed class DiagramBlockRenderer(IReadOnlyDictionary<string, DiagramImage> images) : CodeBlockRenderer
{
    protected override void Write(HtmlRenderer renderer, CodeBlock block)
    {
        if (!MarkdownDiagram.IsDiagram(block) || !images.TryGetValue(MarkdownDiagram.GetCode(block), out var image))
        {
            base.Write(renderer, block);
            return;
        }
        renderer.Write("<div").WriteAttributes(block).Write(">");
        if (image.Svg is { } svg)
        {
            renderer.Write("<div class=\"diagram\"><img alt=\"Mermaidの図\" src=\"data:image/svg+xml;base64,")
                .Write(Convert.ToBase64String(Encoding.UTF8.GetBytes(svg))).Write("\"></div>");
        }
        else
        {
            renderer.Write("<p class=\"problem\">図を表示できません：").WriteEscape(image.Error ?? "").Write("</p><pre><code>");
            renderer.WriteEscape(MarkdownDiagram.GetCode(block)).Write("</code></pre>");
        }
        renderer.WriteLine("</div>");
    }
}
