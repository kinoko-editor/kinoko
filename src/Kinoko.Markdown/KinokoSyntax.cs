using System.Text.RegularExpressions;
using Markdig;
using Markdig.Helpers;
using Markdig.Parsers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Kinoko.Markdown;

/// <summary>文書または表の設定を書いた、独立したコメント。</summary>
internal sealed class KinokoBlock(BlockParser parser) : LeafBlock(parser)
{
    public string Kind { get; set; } = "";
    /// <summary>囲みを除いたJSON。コメントが閉じていない場合はnull。</summary>
    public string? Json { get; set; }
    /// <summary>適用しない理由。正しく適用した場合はnull。</summary>
    public string? Problem { get; set; }
    /// <summary>ほかのHTMLの中にある記述の例として、文字のまま表示する場合はtrue。</summary>
    public bool IsLiteral { get; set; }
    public string Raw { get; set; } = "";
}

/// <summary>文字の書式の開始または終了を表すコメント。</summary>
internal sealed class KinokoMarker(string raw, string kind, bool isEnd, string json) : LeafInline
{
    public string Raw { get; } = raw;
    public string Kind { get; } = kind;
    public bool IsEnd { get; } = isEnd;
    public string Json { get; } = json;
}

/// <summary>書式を付けた文字。</summary>
internal sealed class KinokoText(string css) : ContainerInline
{
    public string Css { get; } = css;
}

/// <summary>文字の書式を適用しない理由。該当する段落の後に表示する。</summary>
internal sealed class KinokoNotice(string message) : LeafBlock(null)
{
    public string Message { get; } = message;
}

internal static partial class KinokoSyntax
{
    [GeneratedRegex(@"\G<!--[ \t]*(?<kind>kinoko-(?!text\b)[a-z]+)\b", RegexOptions.CultureInvariant)]
    private static partial Regex BlockStart { get; }

    [GeneratedRegex(@"\G<!--[ \t]*(?<end>/?)(?<kind>kinoko-[a-z]+)\b(?<json>[^\r\n]*?)-->", RegexOptions.CultureInvariant)]
    private static partial Regex Marker { get; }

    [GeneratedRegex(@"^<!--\s*/?kinoko-", RegexOptions.CultureInvariant)]
    public static partial Regex AnyComment { get; }

    public static MarkdownPipelineBuilder UseKinoko(this MarkdownPipelineBuilder builder)
    {
        builder.BlockParsers.Insert(0, new SettingParser());
        builder.InlineParsers.Insert(0, new MarkerParser());
        return builder;
    }

    private sealed class SettingParser : BlockParser
    {
        public SettingParser() => OpeningCharacters = ['<'];

        public override BlockState TryOpen(BlockProcessor processor)
        {
            if (processor.IsCodeIndent) return BlockState.None;
            var match = BlockStart.Match(processor.Line.Text, processor.Line.Start, processor.Line.Length);
            if (!match.Success) return BlockState.None;
            // 引用の中は記述の例として扱い、設定として読まない。
            for (var parent = processor.CurrentContainer; parent is not null; parent = parent.Parent)
                if (parent is QuoteBlock) return BlockState.None;
            processor.NewBlocks.Push(new KinokoBlock(this)
            {
                Kind = match.Groups["kind"].Value, Line = processor.LineIndex, Column = processor.Column,
                Span = new(processor.Line.Start, processor.Line.End)
            });
            return IsClosed(processor) ? BlockState.Break : BlockState.Continue;
        }

        public override BlockState TryContinue(BlockProcessor processor, Block block)
        {
            block.UpdateSpanEnd(processor.Line.End);
            return IsClosed(processor) ? BlockState.Break : BlockState.Continue;
        }

        private static bool IsClosed(BlockProcessor processor) =>
            processor.Line.Text.AsSpan(processor.Line.Start, processor.Line.Length).Contains("-->", StringComparison.Ordinal);
    }

    private sealed class MarkerParser : InlineParser
    {
        public MarkerParser() => OpeningCharacters = ['<'];

        public override bool Match(InlineProcessor processor, ref StringSlice slice)
        {
            var match = Marker.Match(slice.Text, slice.Start, slice.Length);
            if (!match.Success) return false;
            int start = processor.GetSourcePosition(slice.Start, out int line, out int column);
            processor.Inline = new KinokoMarker(match.Value, match.Groups["kind"].Value, match.Groups["end"].Length > 0, match.Groups["json"].Value)
            {
                Line = line, Column = column, Span = new(start, start + match.Length - 1)
            };
            slice.Start += match.Length;
            return true;
        }
    }

    public sealed class SettingRenderer(bool showProblems) : HtmlObjectRenderer<KinokoBlock>
    {
        protected override void Write(HtmlRenderer renderer, KinokoBlock block)
        {
            if (block.IsLiteral) WriteLines(renderer, block, "p");
            else if (block.Problem is not null && showProblems)
            {
                WriteProblem(renderer, block.Problem);
                // 閉じ忘れたコメントには、続く本文も入っている。
                if (block.Json is null) WriteLines(renderer, block, "pre");
            }
        }

        private static void WriteLines(HtmlRenderer renderer, KinokoBlock block, string tag)
        {
            renderer.Write($"<{tag}").WriteAttributes(block).Write(">");
            var lines = block.Raw.ReplaceLineEndings("\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) renderer.Write(tag == "p" ? "<br />\n" : "\n");
                renderer.WriteEscape(lines[i]);
            }
            renderer.WriteLine($"</{tag}>");
        }
    }

    public sealed class NoticeRenderer(bool showProblems) : HtmlObjectRenderer<KinokoNotice>
    {
        protected override void Write(HtmlRenderer renderer, KinokoNotice notice)
        {
            if (showProblems) WriteProblem(renderer, notice.Message);
        }
    }

    public sealed class MarkerRenderer : HtmlObjectRenderer<KinokoMarker>
    {
        protected override void Write(HtmlRenderer renderer, KinokoMarker marker) { }
    }

    public sealed class TextRenderer : HtmlObjectRenderer<KinokoText>
    {
        protected override void Write(HtmlRenderer renderer, KinokoText text)
        {
            if (text.Css.Length > 0) renderer.Write($"<span style=\"{text.Css}\">");
            renderer.WriteChildren(text);
            if (text.Css.Length > 0) renderer.Write("</span>");
        }
    }

    private static void WriteProblem(HtmlRenderer renderer, string message)
    {
        renderer.Write("<p class=\"problem\">").WriteEscape(message);
        renderer.WriteLine("</p>");
    }
}
