using Markdig;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Kinoko.Markdown;

/// <summary>目次に表示する見出し。Lineは原文の行（0始まり）。</summary>
public sealed record MarkdownHeading(int Level, string Text, int Line);

public static class MarkdownOutline
{
    // Front Matterの区切り線を見出しと取り違えないよう、目次では専用の構文として読む。
    private static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UseYamlFrontMatter()
        .UsePipeTables()
        .UseEmphasisExtras()
        .UseFootnotes()
        .Build();

    public static IReadOnlyList<MarkdownHeading> GetHeadings(string source) =>
        [.. Markdig.Markdown.Parse(source, Pipeline).Descendants<HeadingBlock>()
            .Select(heading => new MarkdownHeading(heading.Level, GetText(heading.Inline).Trim(), GetLine(heading, source)))];

    /// <summary>原文での開始行。下線形式の見出しは、Markdigが下線の行を返すため位置から求める。</summary>
    internal static int GetLine(Block block, string source) =>
        block is HeadingBlock { IsSetext: true } ? source.AsSpan(0, block.Span.Start).Count('\n') : block.Line;

    internal static string GetText(Inline? inline) => inline switch
    {
        LiteralInline literal => literal.Content.ToString(),
        CodeInline code => code.Content,
        HtmlEntityInline entity => entity.Transcoded.ToString(),
        LineBreakInline or TableLineBreak => " ",
        ContainerInline container => string.Concat(container.Select(GetText)),
        _ => ""
    };
}
