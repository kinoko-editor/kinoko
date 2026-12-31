using System.Globalization;
using Markdig;
using Markdig.Extensions.Footnotes;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Kinoko.Markdown;

/// <summary>印刷とPDF出力の用紙設定。</summary>
public sealed record PrintLayout(bool Landscape, bool PageNumbers);

public static class MarkdownPreview
{
    private const int MaxImageBytes = 20 * 1024 * 1024;

    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseFootnotes()
        .Build();

    /// <summary>文書に含まれるMermaidの記述。Renderに渡す図を作るために使う。</summary>
    public static IReadOnlyList<string> GetDiagrams(string source) =>
        source.Contains("mermaid", StringComparison.OrdinalIgnoreCase)
            ? [.. Markdig.Markdown.Parse(source, Pipeline).Descendants<CodeBlock>().Where(MarkdownDiagram.IsDiagram).Select(MarkdownDiagram.GetCode)]
            : [];

    private static string GetCodeColors(bool dark)
    {
        var (keyword, text, number, comment, title, type) = dark
            ? ("#e3a6ef", "#9bdba0", "#f3b27a", "#a3b1b6", "#9cc4ff", "#f0d08a")
            : ("#8a2f7d", "#0b6b2e", "#9a4a00", "#56656a", "#1f55a5", "#735000");
        return $$"""
            .hljs-keyword,.hljs-selector-tag,.hljs-literal,.hljs-section,.hljs-name{color:{{keyword}}}
            .hljs-string,.hljs-regexp,.hljs-addition,.hljs-attribute{color:{{text}}}
            .hljs-number,.hljs-symbol,.hljs-meta,.hljs-deletion{color:{{number}}}
            .hljs-comment,.hljs-quote{color:{{comment}}}
            .hljs-title,.hljs-selector-id,.hljs-selector-class{color:{{title}}}
            .hljs-type,.hljs-built_in,.hljs-attr,.hljs-variable,.hljs-template-variable{color:{{type}}}
            """;
    }

    public static string Render(string source, string? directory = null, bool dark = false, bool includeLines = false,
        PrintLayout? print = null, IReadOnlyDictionary<string, DiagramImage>? diagrams = null)
    {
        var document = Markdig.Markdown.Parse(source, Pipeline);
        TableLineBreak.Apply(document);
        if (includeLines) AddLines(document, source);
        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<LinkInlineRenderer>(new SafeLinkRenderer(directory));
        renderer.ObjectRenderers.Add(new TableLineBreak.Renderer());
        if (diagrams is not null) renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new DiagramBlockRenderer(diagrams));
        renderer.Render(document);
        var colors = dark ? "background:#1e282c;color:#f5f5f5;--accent:#56decf" :
            "background:white;color:#172f36;--accent:#005d54";
        return $$"""
            <!doctype html><html lang="ja"><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <style>
            :root{color-scheme:{{(dark ? "dark" : "light")}}}
            body{ {{colors}};font:16px/1.9 "Yu Gothic UI",sans-serif;margin:0;padding:24px clamp(32px,5vw,96px) 45vh;overflow-wrap:anywhere}
            h1,h2,h3,h4,h5,h6{line-height:1.4;margin:1.5em 0 .65em}
            h1:first-child{margin-top:0;border-bottom:1px solid #839b994a;padding-bottom:12px}
            pre,code,th,blockquote{background:#80ada51c}pre{overflow:auto;padding:16px;border-radius:6px}pre code{background:none}
            blockquote{border-left:4px solid var(--accent);margin:1em 0;padding:1px 16px}
            table{border-collapse:collapse;display:block;overflow:auto}td,th{border:1px solid #80999788;padding:6px 14px}
            ::highlight(kinoko-match){background:#ffe27a;color:#172f36}::highlight(kinoko-current){background:#ff9f45;color:#172f36}
            img{max-width:100%}a,.link{color:var(--accent);text-decoration:underline}
            .diagram{margin:1em 0;text-align:center}.diagram img{height:auto}.problem{border-left:4px solid #c2571a;padding:1px 16px}
            {{GetCodeColors(dark)}}
            {{(print is null ? "" : GetPrintStyle(print))}}
            </style></head><body>{{writer}}</body></html>
            """;
    }

    private static string GetPrintStyle(PrintLayout layout) => $$"""
        @page{size:A4 {{(layout.Landscape ? "landscape" : "portrait")}};margin:16mm;{{(layout.PageNumbers ? "@bottom-center{content:counter(page);font:12px sans-serif;color:#172f36}" : "")}}}
        body{max-width:none;padding:0;font-size:14px;line-height:1.7}
        pre{overflow:visible;white-space:pre-wrap;box-decoration-break:clone}
        table{display:table}
        h1,h2,h3,h4,h5,h6{break-after:avoid}tr,img{break-inside:avoid}img{max-height:240mm}
        """;

    // モード切替時の位置合わせに使う。脚注は末尾へ移動して表示されるため除く。
    private static void AddLines(MarkdownDocument document, string source)
    {
        foreach (var block in document)
        {
            if (block is FootnoteGroup || block.Span.IsEmpty) continue;
            int end = Math.Min(block.Span.End + 1, source.Length);
            int lines = source.AsSpan(block.Span.Start, end - block.Span.Start).TrimEnd("\r\n").Count('\n') + 1;
            var attributes = block.GetAttributes();
            int line = MarkdownOutline.GetLine(block, source);
            attributes.AddProperty("data-line", line.ToString(CultureInfo.InvariantCulture));
            attributes.AddProperty("data-end", (line + lines).ToString(CultureInfo.InvariantCulture));
        }
    }

    private sealed class SafeLinkRenderer(string? directory) : LinkInlineRenderer
    {
        protected override void Write(HtmlRenderer renderer, LinkInline link)
        {
            if (!link.IsImage)
            {
                renderer.Write("<span class=\"link\">");
                renderer.WriteChildren(link);
                renderer.Write("</span>");
                return;
            }

            var image = ReadImage(directory, link.Url);
            renderer.Write(image is null ? "<span>［画像：" : $"<img src=\"{image}\" alt=\"");
            renderer.WriteEscape(string.Concat(link.OfType<LiteralInline>().Select(part => part.Content.ToString())));
            renderer.Write(image is null ? "］</span>" : "\" />");
        }
    }

    public static string? ReadImage(string? directory, string? url)
    {
        if (directory is null || string.IsNullOrWhiteSpace(url) || !OperatingSystem.IsWindows()) return null;
        try
        {
            var path = Uri.UnescapeDataString(url).Replace('/', '\\');
            if (Path.IsPathRooted(path) || path.Contains(':')) return null;
            var root = new DirectoryInfo(directory);
            if (root.Root.FullName.StartsWith(@"\\") || new DriveInfo(root.Root.FullName).DriveType != DriveType.Fixed)
                return null;

            var current = root.Root.FullName;
            foreach (var part in Path.GetRelativePath(current, root.FullName).Split('\\').Concat(path.Split('\\')))
            {
                if (part == ".") continue;
                if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')) return null;
                current = Path.Combine(current, part);
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return null;
            }

            var format = Path.GetExtension(current).ToLowerInvariant() switch
            {
                ".png" => "png",
                ".jpg" or ".jpeg" => "jpeg",
                ".gif" => "gif",
                ".webp" => "webp",
                _ => null
            };
            if (format is null || new FileInfo(current).Length > MaxImageBytes) return null;
            return $"data:image/{format};base64,{Convert.ToBase64String(File.ReadAllBytes(current))}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
