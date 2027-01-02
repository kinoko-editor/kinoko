using System.Globalization;
using Kinoko.Core;
using Markdig;
using Markdig.Extensions.Footnotes;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Renderers.Html.Inlines;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Kinoko.Markdown;

/// <summary>印刷とPDF出力の用紙設定。Pageは文書で指定した用紙と余白で、向きは印刷のときに選んだLandscapeを使う。</summary>
public sealed record PrintLayout(bool Landscape, bool PageNumbers, PageSetting? Page = null)
{
    private static readonly int[] DefaultMargin = [16, 16, 16, 16];

    public string Paper => Page?.Paper ?? "A4";

    /// <summary>上、右、下、左の余白（mm）。向きを変えて印刷できる範囲がなくなる場合は、標準の余白を使う。</summary>
    public IReadOnlyList<int> MarginMm =>
        Page is { } page && PageSetting.HasArea(page.Paper, Landscape, page.MarginMm) ? page.MarginMm : DefaultMargin;

    /// <summary>向きに合わせた用紙の幅と高さ（mm）。</summary>
    public (int Width, int Height) PaperMm
    {
        get
        {
            var (width, height) = PageSetting.GetSize(Paper);
            return Landscape ? (height, width) : (width, height);
        }
    }
}

public static class MarkdownPreview
{
    private const int MaxImageBytes = 20 * 1024 * 1024;

    private static readonly MarkdownPipeline Pipeline = CreateBuilder().Build();
    private static readonly MarkdownPipeline KinokoPipeline = CreateBuilder().UseKinoko().Build();

    private static MarkdownPipelineBuilder CreateBuilder() => new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseTaskLists()
        .UseEmphasisExtras()
        .UseFootnotes()
        // リッチ編集と同じく、段落内の単独の改行も改行として表示する。
        .UseSoftlineBreakAsHardlineBreak();

    /// <summary>文書に含まれるMermaidの記述。Renderに渡す図を作るために使う。</summary>
    public static IReadOnlyList<string> GetDiagrams(string source) =>
        source.Contains("mermaid", StringComparison.OrdinalIgnoreCase)
            ? [.. Markdig.Markdown.Parse(source, Pipeline).Descendants<CodeBlock>().Where(MarkdownDiagram.IsDiagram).Select(MarkdownDiagram.GetCode)]
            : [];

    /// <summary>文書で指定した用紙。指定がない場合や、適用できない場合はnull。</summary>
    public static PageSetting? GetPage(string source, DocumentFormat format) => format == DocumentFormat.Kinoko ? Read(source).Page : null;

    internal static KinokoDocument Read(string source) => KinokoDocument.Attach(Markdig.Markdown.Parse(source, KinokoPipeline), source, false);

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

    /// <summary>原文をHTMLにする。formatがKinokoの場合だけ、専用の書式を反映する。</summary>
    public static string Render(string source, string? directory = null, bool dark = false, bool includeLines = false,
        PrintLayout? print = null, IReadOnlyDictionary<string, DiagramImage>? diagrams = null, DocumentSpacing? spacing = null,
        DocumentFormat format = DocumentFormat.Markdown)
    {
        var body = RenderBody(source, directory, includeLines, print is null, diagrams, format);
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
            </style></head><body>{{body}}</body></html>
            """;
    }

    /// <param name="showProblems">書式を適用しない理由と、結合で隠れている値を示す場合はtrue。配布する印刷物には出さない。</param>
    /// <param name="isPlain">専用の書式を外す前後で本文を比べるため、書式と空行の数を含めない内容を返す場合はtrue。</param>
    internal static string RenderBody(string source, string? directory, bool includeLines, bool showProblems,
        IReadOnlyDictionary<string, DiagramImage>? diagrams, DocumentFormat format, bool isPlain = false)
    {
        var pipeline = format == DocumentFormat.Kinoko ? KinokoPipeline : Pipeline;
        var document = Markdig.Markdown.Parse(source, pipeline);
        var kinoko = format == DocumentFormat.Kinoko ? KinokoDocument.Attach(document, source, !isPlain) : null;
        TableLineBreak.Apply(document);
        if (includeLines) AddLines(document, source);
        if (!isPlain) AddBlankLines(document, source, includeLines);
        kinoko?.InsertNotices(document);
        using var writer = new StringWriter();
        var renderer = new HtmlRenderer(writer);
        pipeline.Setup(renderer);
        renderer.ObjectRenderers.Replace<LinkInlineRenderer>(new SafeLinkRenderer(directory));
        renderer.ObjectRenderers.Add(new TableLineBreak.Renderer());
        if (kinoko is not null)
        {
            renderer.ObjectRenderers.Replace<HtmlTableRenderer>(new KinokoTableRenderer(showProblems));
            renderer.ObjectRenderers.Add(new KinokoSyntax.SettingRenderer(showProblems));
            renderer.ObjectRenderers.Add(new KinokoSyntax.NoticeRenderer(showProblems));
            renderer.ObjectRenderers.Add(new KinokoSyntax.MarkerRenderer());
            renderer.ObjectRenderers.Add(new KinokoSyntax.TextRenderer());
        }
        if (diagrams is not null) renderer.ObjectRenderers.Replace<CodeBlockRenderer>(new DiagramBlockRenderer(diagrams));
        renderer.Render(document);
        return writer.ToString();
    }

    private static string GetPrintStyle(PrintLayout layout) => $$"""
        @page{size:{{layout.Paper}} {{(layout.Landscape ? "landscape" : "portrait")}};margin:{{string.Join(' ', layout.MarginMm.Select(side => side + "mm"))}};{{(layout.PageNumbers ? "@bottom-center{content:counter(page);font:12px sans-serif;color:#172f36}" : "")}}}
        body{max-width:none;padding:0;font-size:14px}
        pre{overflow:visible;white-space:pre-wrap;box-decoration-break:clone}
        table{display:table}
        h1,h2,h3,h4,h5,h6{break-after:avoid}tr,img{break-inside:avoid}img{max-height:{{(layout.Page is null ? 240 : layout.PaperMm.Height - layout.MarginMm[0] - layout.MarginMm[2])}}mm}
        td,th,span{print-color-adjust:exact}
        /* 用紙の幅ちょうどでは、右端の罫線が欠ける。 */
        table.sized{width:calc(100% - 1px)!important}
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
