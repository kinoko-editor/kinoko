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
        // リッチ編集と同じく、段落内の単独の改行も改行として表示する。
        .UseSoftlineBreakAsHardlineBreak()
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
        PrintLayout? print = null, IReadOnlyDictionary<string, DiagramImage>? diagrams = null, DocumentSpacing? spacing = null)
    {
        var document = Markdig.Markdown.Parse(source, Pipeline);
        TableLineBreak.Apply(document);
        if (includeLines) AddLines(document, source);
        AddBlankLines(document, source, includeLines);
        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        Pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<LinkInlineRenderer>(new SafeLinkRenderer(directory));
        renderer.ObjectRenderers.Add(new TableLineBreak.Renderer());
        if (diagrams is not null) renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new DiagramBlockRenderer(diagrams));
        renderer.Render(document);
        return $$"""
            <!doctype html><html lang="ja"><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; style-src 'unsafe-inline'; base-uri 'none'; form-action 'none'">
            <style>
            :root{color-scheme:{{(dark ? "dark" : "light")}};{{(spacing ?? DocumentSpacing.Default).Css}}}
            body{ {{(dark ? DocumentStyle.DarkColors : DocumentStyle.LightColors)}} }
            {{DocumentStyle.Get("body")}}
            ::highlight(kinoko-match){background:#ffe27a;color:#172f36}::highlight(kinoko-current){background:#ff9f45;color:#172f36}
            .diagram{margin:1em 0;text-align:center}.diagram img{height:auto}.problem{border-left:4px solid #c2571a;padding:1px 16px}
            {{GetCodeColors(dark)}}
            {{(print is null ? "" : GetPrintStyle(print))}}
            </style></head><body>{{writer}}</body></html>
            """;
    }

    private static string GetPrintStyle(PrintLayout layout) => $$"""
        @page{size:A4 {{(layout.Landscape ? "landscape" : "portrait")}};margin:16mm;{{(layout.PageNumbers ? "@bottom-center{content:counter(page);font:12px sans-serif;color:#172f36}" : "")}}}
        body{max-width:none;padding:0;font-size:14px}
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

    // 続けて空けた空行を、リッチ編集と同じ数の空の段落として表示する。1行目の空行は段落の区切りなので数えない。
    private static void AddBlankLines(MarkdownDocument document, string source, bool includeLines)
    {
        var lines = source.Split('\n');
        bool IsBlank(int line) => lines[line].AsSpan().Trim(" \t\r").IsEmpty;
        var blocks = document.Where(block => block is not (FootnoteGroup or LinkReferenceDefinitionGroup)).ToList();
        if (blocks.Count == 0) return;
        foreach (var block in blocks) Insert(document.IndexOf(block), MarkdownOutline.GetLine(block, source));
        // 閉じていないコードブロックの後の空行は、コードの一部として表示される。
        if (!IsBlank(lines.Length - 1) || blocks[^1] is FencedCodeBlock { ClosingFencedCharCount: 0 }) return;
        Insert(document.IndexOf(blocks[^1]) + 1, lines.Length - 1);

        void Insert(int index, int end)
        {
            int start = end;
            while (start > 0 && IsBlank(start - 1)) start--;
            if (start > 0) start++;
            for (int line = start; line < end; line++)
            {
                var blank = new ParagraphBlock { Inline = new ContainerInline().AppendChild(new HtmlInline("<br />")) };
                if (includeLines)
                {
                    blank.GetAttributes().AddProperty("data-line", line.ToString(CultureInfo.InvariantCulture));
                    blank.GetAttributes().AddProperty("data-end", (line + 1).ToString(CultureInfo.InvariantCulture));
                }
                document.Insert(index++, blank);
            }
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
        if (directory is null || string.IsNullOrWhiteSpace(url)) return null;
        try
        {
            // Windowsで書いた文書もMacで表示できるよう、区切りはどちらの記号でも受け付ける。
            var path = Uri.UnescapeDataString(url).Replace('\\', '/');
            if (Path.IsPathRooted(path) || path.Contains(':')) return null;
            var root = new DirectoryInfo(directory);
            string current;
            IEnumerable<string> parts = path.Split('/');
            if (OperatingSystem.IsWindows())
            {
                if (root.Root.FullName.StartsWith(@"\\") || new DriveInfo(root.Root.FullName).DriveType != DriveType.Fixed)
                    return null;
                current = root.Root.FullName;
                parts = Path.GetRelativePath(current, root.FullName).Split('\\').Concat(parts);
            }
            else
            {
                // macOSは/tmpなどの標準の場所もリンクのため、文書のフォルダーより下だけを調べる。
                current = root.FullName;
            }
            foreach (var part in parts)
            {
                if (part == ".") continue;
                if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ')) return null;
                current = Path.Combine(current, part);
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint)) return null;
            }

            // macOSでは共有フォルダーも通常のフォルダーに見えるため、画像がある場所の種類を調べる。
            if (!OperatingSystem.IsWindows() && new DriveInfo(current).DriveType != DriveType.Fixed) return null;

            var format = Path.GetExtension(current).ToLowerInvariant() switch
            {
                ".png" => "png",
                ".jpg" or ".jpeg" => "jpeg",
                ".gif" => "gif",
                ".webp" => "webp",
                _ => null
            };
            // 空のファイルのほか、読み取りが終わらないパイプなども長さが0になる。
            if (format is null || new FileInfo(current).Length is 0 or > MaxImageBytes) return null;
            return $"data:image/{format};base64,{Convert.ToBase64String(File.ReadAllBytes(current))}";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
