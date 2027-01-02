using Kinoko.Core;

namespace Kinoko.Markdown;

/// <summary>専用の書式を探し、標準Markdownに変換する。</summary>
public sealed class KinokoMarkup : IKinokoMarkup
{
    private const int MaxShown = 6;

    public IReadOnlyList<string> FindSettings(string text)
    {
        var document = MarkdownPreview.Read(text);
        return [.. document.Settings.OrderBy(item => item.Line).Select(item => $"{item.Line + 1}行目：{item.Name}").Concat(document.Problems)];
    }

    public StandardExport Export(string text)
    {
        var document = MarkdownPreview.Read(text);
        string[] problems = [.. document.Problems];
        if (problems.Length > 0) return new(null, "", problems);
        var result = document.RemoveSettings();
        // コメントを外したことで、前後の文字が別の記法として読まれていないことを確かめる。
        if (MarkdownPreview.RenderBody(text, null, false, false, null, DocumentFormat.Kinoko, true)
            != MarkdownPreview.RenderBody(result, null, false, false, null, DocumentFormat.Markdown, true))
            return new(null, "", ["書式を外すと、本文の一部が別の記法として読まれます。文字の書式の前後を確認してください。"]);
        return new(result, Summarize(document), []);
    }

    internal static string Shorten(string text) => text.Length <= 40 ? text : text[..(char.IsHighSurrogate(text[38]) ? 38 : 39)] + "…";

    private static string Summarize(KinokoDocument document)
    {
        var lines = new List<string>();
        int merges = document.Tables.Sum(table => table.Settings.Merges.Count);
        if (merges > 0) lines.Add($"表{document.Tables.Count(table => table.Settings.Merges.Count > 0)}件の結合{merges}か所を解除します。");
        string[] hidden = [.. document.Tables.SelectMany(table => table.Settings.Merges.SelectMany(table.GetHidden)
            .Select(item => $"{(document.Tables.Count > 1 ? $"表「{table.Settings.Id}」の" : "")}{CellRange.GetName(item.Row, item.Column)}の「{Shorten(item.Text)}」"))];
        if (hidden.Length > 0)
            lines.Add($"非表示だった{string.Join("、", hidden.Take(MaxShown))}{(hidden.Length > MaxShown ? $"など{hidden.Length}件" : "")}が表示されます。");
        string[] lost =
        [
            .. document.Tables.Any(table => table.Settings.Widths is not null) ? ["列幅"] : Array.Empty<string>(),
            .. document.Tables.Any(table => table.Settings.Heights.Count > 0) ? ["行高"] : Array.Empty<string>(),
            .. document.Tables.Any(table => table.Settings.Styles.Count > 0 || table.Settings.Header != KinokoStyle.Empty) ? ["セルの書式"] : Array.Empty<string>(),
            .. document.Tables.Any(table => table.Settings.Border is not null) ? ["罫線"] : Array.Empty<string>(),
            .. document.TextCount > 0 ? [$"文字の書式{document.TextCount}か所"] : Array.Empty<string>(),
            .. document.Page is not null ? ["ページ設定"] : Array.Empty<string>()
        ];
        if (lost.Length > 0) lines.Add(string.Join("、", lost) + "は引き継がれません。");
        return lines.Count > 0 ? string.Join("\n", lines) : "専用の書式は使われていません。内容をそのまま書き出します。";
    }
}
