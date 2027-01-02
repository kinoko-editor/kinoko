using System.Net;
using Markdig.Extensions.Tables;
using Markdig.Renderers;
using Markdig.Renderers.Html;
using Markdig.Syntax;

namespace Kinoko.Markdown;

/// <summary>専用の書式がある表を、結合、配色、列幅などを反映して表示する。ほかの表は標準の処理に任せる。</summary>
/// <param name="showHidden">結合で隠れている値を、セルの説明として示す場合はtrue。</param>
internal sealed class KinokoTableRenderer(bool showHidden) : HtmlTableRenderer
{
    protected override void Write(HtmlRenderer renderer, Table table)
    {
        if (table.GetData(typeof(KinokoTable)) is not KinokoTable kinoko)
        {
            base.Write(renderer, table);
            return;
        }
        var settings = kinoko.Settings;
        renderer.EnsureLine();
        if (settings.Widths is not null) table.GetAttributes().AddClass("sized");
        renderer.Write("<table").WriteAttributes(table);
        if (settings.Border is not null) renderer.Write($" style=\"--cell-border:{settings.Border}\"");
        renderer.WriteLine(">");
        if (settings.Widths is { } widths)
        {
            renderer.Write("<colgroup>");
            foreach (int width in widths) renderer.Write($"<col style=\"width:{width}%\">");
            renderer.WriteLine("</colgroup>");
        }
        var merges = new Dictionary<(int, int), CellRange>();
        foreach (var range in settings.Merges)
            for (int row = range.Top; row <= range.Bottom; row++)
                for (int column = range.Left; column <= range.Right; column++) merges[(row, column)] = range;
        renderer.WriteLine("<thead>");
        WriteRow(renderer, kinoko, merges, -1);
        renderer.WriteLine("</thead>");
        if (table.Count > 1)
        {
            renderer.WriteLine("<tbody>");
            for (int row = 0; row < table.Count - 1; row++) WriteRow(renderer, kinoko, merges, row);
            renderer.WriteLine("</tbody>");
        }
        renderer.WriteLine("</table>");
    }

    private void WriteRow(HtmlRenderer renderer, KinokoTable kinoko, Dictionary<(int, int), CellRange> merges, int row)
    {
        var (table, settings) = (kinoko.Table, kinoko.Settings);
        renderer.WriteLine(settings.Heights.TryGetValue(row, out int height) ? $"<tr style=\"height:{height}px\">" : "<tr>");
        var cells = (TableRow)table[row + 1];
        string tag = row < 0 ? "th" : "td";
        for (int column = 0; column < cells.Count; column++)
        {
            CellRange? merge = merges.TryGetValue((row, column), out var range) ? range : null;
            if (merge is { } covering && (row, column) != (covering.Top, covering.Left)) continue;
            renderer.Write("<" + tag);
            if (merge is { } span)
            {
                if (span.Bottom > span.Top) renderer.Write($" rowspan=\"{span.Bottom - span.Top + 1}\"");
                if (span.Right > span.Left) renderer.Write($" colspan=\"{span.Right - span.Left + 1}\"");
                if (showHidden) WriteHidden(renderer, [.. kinoko.GetHidden(span)]);
            }
            var style = row < 0 ? settings.Header : settings.Styles.GetValueOrDefault((row, column), KinokoStyle.Empty);
            if (style.Align is null && column < table.ColumnDefinitions.Count)
                style = style with { Align = table.ColumnDefinitions[column].Alignment?.ToString().ToLowerInvariant() };
            if (style.GetCss() is { Length: > 0 } css) renderer.Write($" style=\"{css}\"");
            renderer.Write(">");
            var cell = (TableCell)cells[column];
            bool isImplicit = renderer.ImplicitParagraph;
            renderer.ImplicitParagraph = cell.Count == 1;
            renderer.Write(cell);
            renderer.ImplicitParagraph = isImplicit;
            renderer.WriteLine($"</{tag}>");
        }
        renderer.WriteLine("</tr>");
    }

    private static void WriteHidden(HtmlRenderer renderer, (int Row, int Column, string Text)[] hidden)
    {
        if (hidden.Length == 0) return;
        var lines = hidden.Take(20).Select(item => $"{CellRange.GetName(item.Row, item.Column)}「{KinokoMarkup.Shorten(item.Text)}」");
        var text = "結合で隠れている値\n" + string.Join("\n", lines) + (hidden.Length > 20 ? $"\nほか {hidden.Length - 20} 件" : "");
        renderer.Write(" title=\"" + WebUtility.HtmlEncode(text).Replace("\n", "&#10;") + "\"");
    }
}
