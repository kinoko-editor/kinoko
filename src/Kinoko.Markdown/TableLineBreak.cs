using System.Text.RegularExpressions;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace Kinoko.Markdown;

/// <summary>表のセル内の改行。Markdownには表の中で改行する記法がないため、属性のないbrだけを改行として扱う。</summary>
internal sealed partial class TableLineBreak : LeafInline
{
    [GeneratedRegex("<br(?: ?/)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Tag { get; }

    /// <summary>セル内の文字として読まれたbrを改行に置き換える。コードは別の要素になるため対象に入らない。</summary>
    public static void Apply(MarkdownDocument document)
    {
        foreach (var literal in document.Descendants<TableCell>().SelectMany(cell => cell.Descendants<LiteralInline>()).ToList())
        {
            // 代替テキストは文字だけで表示する。
            if (!IsInImage(literal)) Split(literal);
        }
    }

    private static bool IsInImage(Inline inline)
    {
        for (var parent = inline.Parent; parent is not null; parent = parent.Parent)
        {
            if (parent is LinkInline { IsImage: true }) return true;
        }
        return false;
    }

    private static void Split(LiteralInline literal)
    {
        var text = literal.Content.ToString();
        int start = 0;
        foreach (Match tag in Tag.Matches(text))
        {
            // \<br>は、文字として書かれたもの。
            if (tag.Index == 0 && literal.IsFirstCharacterEscaped) continue;
            if (tag.Index > start) literal.InsertBefore(new LiteralInline(text[start..tag.Index]));
            literal.InsertBefore(new TableLineBreak());
            start = tag.Index + tag.Length;
        }
        if (start > 0) literal.Content = new StringSlice(text[start..]);
    }

    /// <summary>標準の改行は強調などの末尾で省かれるため、常に出力する。</summary>
    internal sealed class Renderer : HtmlObjectRenderer<TableLineBreak>
    {
        protected override void Write(HtmlRenderer renderer, TableLineBreak inline) => renderer.WriteLine("<br />");
    }
}
