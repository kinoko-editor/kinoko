using Kinoko.Core;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using System.Security.Cryptography;
using System.Text;

namespace Kinoko.Markdown;

/// <summary>書式を適用する表と、その設定。</summary>
internal sealed record KinokoTable(Table Table, TableSettings Settings)
{
    /// <summary>結合した範囲ごとに、左上のセルの下に隠れる値を返す。空欄は含めない。</summary>
    public IEnumerable<(int Row, int Column, string Text)> GetHidden(CellRange merge)
    {
        for (int row = merge.Top; row <= merge.Bottom; row++)
        {
            for (int column = merge.Left; column <= merge.Right; column++)
            {
                if ((row, column) == (merge.Top, merge.Left)) continue;
                var text = GetText((TableCell)((TableRow)Table[row + 1])[column]);
                if (text.Length > 0) yield return (row, column, text);
            }
        }
    }

    private static string GetText(TableCell cell) =>
        string.Concat(cell.OfType<LeafBlock>().Select(block => MarkdownOutline.GetText(block.Inline))).Trim();
}

/// <summary>.knmdの文書から、専用の書式とその対象を読み取る。原文は変えない。</summary>
internal sealed class KinokoDocument
{
    private static readonly MarkdownPipeline HtmlPipeline = new MarkdownPipelineBuilder().UsePipeTables().Build();
    private readonly string _source;
    private readonly List<(int Line, string Text)> _problems = [];
    private readonly List<(Block After, KinokoNotice Notice)> _notices = [];
    private readonly List<KinokoTable> _tables = [];
    private readonly List<(int Start, int End)> _removals = [];

    private KinokoDocument(string source) => _source = source;

    public PageSetting? Page { get; private set; }
    public IReadOnlyList<KinokoTable> Tables => _tables;
    public int TextCount { get; private set; }
    /// <summary>専用の書式として有効な記述の場所と種類。</summary>
    public List<(int Line, string Name)> Settings { get; } = [];
    public IEnumerable<string> Problems => _problems.OrderBy(p => p.Line).Select(p => $"{p.Line + 1}行目：{p.Text}");

    /// <param name="apply">falseの場合は、設定を検査するだけで表示に反映しない。</param>
    public static KinokoDocument Attach(MarkdownDocument document, string source, bool apply = true)
    {
        var result = new KinokoDocument(source);
        if (!source.Contains("kinoko-", StringComparison.Ordinal)) return result;
        var literal = result.FindOtherHtml();
        result.ReadBlocks(document, literal);
        result.ReadTexts(document, literal, apply);
        if (apply) foreach (var table in result._tables) table.Table.SetData(typeof(KinokoTable), table);
        return result;
    }

    /// <summary>文字の書式を適用しない理由を、該当する段落の後に加える。行の対応を付け終えた後に呼ぶ。</summary>
    public void InsertNotices(MarkdownDocument document)
    {
        foreach (var (after, notice) in _notices.AsEnumerable().Reverse()) document.Insert(document.IndexOf(after) + 1, notice);
    }

    /// <summary>専用の書式のコメントだけを外した原文。</summary>
    public string RemoveSettings()
    {
        var text = new StringBuilder();
        int position = 0;
        foreach (var (start, end) in _removals.Order())
        {
            text.Append(_source, position, start - position);
            position = end;
        }
        return text.Append(_source, position, _source.Length - position).ToString();
    }

    // 一般のコメントや生HTMLの中にある記述は、専用の書式ではなく、その一部として扱う。
    private List<SourceSpan> FindOtherHtml() =>
        [.. Markdig.Markdown.Parse(_source, HtmlPipeline).Descendants<HtmlBlock>()
            .Where(block => !KinokoSyntax.AnyComment.IsMatch(_source.Substring(block.Span.Start, block.Span.Length))).Select(block => block.Span)];

    private void ReadBlocks(MarkdownDocument document, List<SourceSpan> literal)
    {
        var found = new List<(KinokoBlock Block, KinokoTable Table)>();
        foreach (var block in document.Descendants<KinokoBlock>().ToList())
        {
            int end = Math.Min(block.Span.End + 1, _source.Length);
            block.Raw = _source[block.Span.Start..end];
            if (Contains(literal, block.Span))
            {
                block.IsLiteral = true;
                continue;
            }
            int line = GetLine(block.Span.Start);
            try
            {
                int close = block.Raw.IndexOf("-->", StringComparison.Ordinal);
                if (close < 0) throw new KinokoSettingException($"{block.Kind}のコメントが閉じていません。");
                int open = block.Raw.IndexOf(block.Kind, StringComparison.Ordinal) + block.Kind.Length;
                block.Json = block.Raw[open..close];
                if (!string.IsNullOrWhiteSpace(block.Raw[(close + 3)..])) throw new KinokoSettingException("コメントの後ろに文字があります。設定のコメントだけの行にしてください。");
                switch (block.Kind)
                {
                    case "kinoko-document":
                        if (block.Parent != document || block.Span.Start != 0) throw new KinokoSettingException("文書の設定は、ファイルの先頭に書いてください。");
                        Page = KinokoSettings.ReadPage(block.Json);
                        Settings.Add((line, "ページ設定"));
                        _removals.Add((0, SkipLine(SkipLine(end, false), true)));
                        break;
                    case "kinoko-table":
                        var table = ReadTable(document, block);
                        found.Add((block, table));
                        Settings.Add((line, $"表の書式（{table.Settings.Id}）"));
                        break;
                    default:
                        throw new KinokoSettingException($"対応していない種類の設定「{block.Kind}」です。");
                }
            }
            catch (Exception error) when (error is KinokoSettingException or InvalidOperationException)
            {
                Report(block, line, error);
            }
        }
        foreach (var group in found.GroupBy(item => item.Table.Settings.Id))
        {
            bool isUnique = group.Count() == 1;
            foreach (var (block, table) in group)
            {
                if (isUnique)
                {
                    _tables.Add(table);
                    _removals.Add(GetRemoval(block, table.Table));
                }
                else Report(block, GetLine(block.Span.Start), new KinokoSettingException($"表の名前「{group.Key}」が重複しています。"));
            }
        }
    }

    private void Report(KinokoBlock block, int line, Exception error)
    {
        // 文字として表せない値は、読み取りの途中でInvalidOperationExceptionになる。
        var reason = error is KinokoSettingException ? error.Message : "設定をJSONとして読み取れません。キーの重複や末尾のカンマも使えません。";
        block.Problem = (block.Kind == "kinoko-table" ? "表の書式を適用していません。" : "設定を適用していません。") + reason;
        _problems.Add((line, reason));
    }

    private KinokoTable ReadTable(MarkdownDocument document, KinokoBlock block)
    {
        int index = block.Parent == document ? document.IndexOf(block) : 0;
        if (index == 0 || document[index - 1] is not Table table || GetTableEnd(table) is not { } end || !IsOneBlankLine(end, block.Span.Start))
            throw new KinokoSettingException("対象の表がありません。表の直後に空行を1行置き、設定を書いてください。");
        int columns = ((TableRow)table[0]).Count;
        int start = _source.LastIndexOf('\n', Math.Max(0, table.Span.Start - 1)) + 1;
        if (table.Span.Start == 0) start = 0;
        var raw = _source[start..end].ReplaceLineEndings("\n");
        var lines = raw.Split('\n');
        // 列の数は、足りないセルを補う前の原文で数える。
        if (table.Any(row => ((TableRow)row).Count != columns) || lines.Any(line => CountCells(line) != columns))
            throw new KinokoSettingException("列の数がそろっていない行があります。");
        var settings = KinokoSettings.ReadTable(block.Json!, columns, table.Count - 1);
        return settings.Hash == GetHash(raw) ? new(table, settings)
            : throw new KinokoSettingException("表の内容が、書式を設定した後に変わっています。");
    }

    /// <summary>表の見出しの行頭から最後の行末までの照合値。改行の違いは区別しない。</summary>
    public static string GetHash(string table) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(table.Replace("\r\n", "\n").Replace('\r', '\n'))));

    internal static int CountCells(string line)
    {
        line = line.Trim();
        int count = 1;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] == '\\') i++;
            else if (line[i] == '|' && i > 0 && i < line.Length - 1) count++;
        }
        return count;
    }

    // 表の最後の行の終わり。区切りの行を含め、行は必ず続いている。
    private int? GetTableEnd(Table table)
    {
        int position = Math.Max(0, table.Span.Start);
        for (int i = 0; i < table.Count; i++)
        {
            position = _source.IndexOf('\n', position) + 1;
            if (position == 0) return null;
        }
        int end = _source.IndexOf('\n', position);
        if (end < 0) end = _source.Length;
        return end > position && _source[end - 1] == '\r' ? end - 1 : end;
    }

    private bool IsOneBlankLine(int start, int end)
    {
        var between = _source.AsSpan(start, Math.Max(0, end - start));
        return between.Trim(" \t\r\n").IsEmpty && between.Count('\n') == 2;
    }

    private (int, int) GetRemoval(KinokoBlock block, Table table)
    {
        int end = block.Span.End + 1;
        int next = SkipLine(end, false);
        // 次の行が空行でなければ、表の続きと読まれないように、表との間の空行を残す。
        return next < _source.Length && SkipLine(next, true) == next ? (block.Span.Start, next) : (GetTableEnd(table)!.Value, end);
    }

    // 行の残りを読み飛ばし、次の行の先頭を返す。onlyBlankの場合は、空行でなければ動かない。
    private int SkipLine(int position, bool onlyBlank)
    {
        int end = _source.IndexOf('\n', position);
        int next = end < 0 ? _source.Length : end + 1;
        return onlyBlank && !_source.AsSpan(position, next - position).Trim(" \t\r\n").IsEmpty ? position : next;
    }

    private void ReadTexts(MarkdownDocument document, List<SourceSpan> literal, bool apply)
    {
        foreach (var block in document.ToList())
        {
            var markers = block.Descendants<KinokoMarker>().ToList();
            if (block is LeafBlock { Inline: not null } leaf) markers = [.. leaf.Inline.Descendants<KinokoMarker>()];
            foreach (var marker in markers.Where(marker => Contains(literal, marker.Span) || IsInQuote(marker, block)))
                marker.ReplaceBy(new LiteralInline(marker.Raw));
            markers = [.. markers.Where(marker => marker.Parent is not null)];
            if (markers.Count == 0) continue;
            try
            {
                if (block is not ParagraphBlock { Inline: { } inline } || markers.Any(marker => marker.Parent != inline))
                    throw new KinokoSettingException("文字の書式は、見出し、リスト、表、リンク、ほかの書式の中では使えません。");
                ApplyTexts(markers, apply);
            }
            catch (Exception error) when (error is KinokoSettingException or InvalidOperationException)
            {
                var reason = error is KinokoSettingException ? error.Message : "設定をJSONとして読み取れません。キーの重複や末尾のカンマも使えません。";
                _problems.Add((GetLine(markers[0].Span.Start), reason));
                _notices.Add((block, new("文字の書式を適用していません。" + reason) { Span = SourceSpan.Empty }));
            }
        }
    }

    private static bool Contains(List<SourceSpan> spans, SourceSpan inner) => spans.Any(span => span.Start <= inner.Start && inner.End <= span.End);

    private static bool IsInQuote(Inline inline, Block top)
    {
        ContainerInline? root = inline.Parent;
        while (root?.Parent is { } parent) root = parent;
        for (Block? block = root?.ParentBlock; block is not null; block = block == top ? null : block.Parent)
            if (block is QuoteBlock) return true;
        return false;
    }

    // 1つの段落の書式をすべて調べてから、まとめて適用する。
    private void ApplyTexts(List<KinokoMarker> markers, bool apply)
    {
        var pairs = new List<(KinokoMarker Start, KinokoMarker End, KinokoStyle Style)>();
        for (int i = 0; i < markers.Count; i += 2)
        {
            var start = markers[i];
            if (start.Kind != "kinoko-text") throw new KinokoSettingException($"対応していない種類の設定「{start.Kind}」です。");
            if (start.IsEnd) throw new KinokoSettingException("文字の書式の開始がありません。");
            if (i + 1 == markers.Count) throw new KinokoSettingException("文字の書式の終了がありません。");
            var end = markers[i + 1];
            if (end.Kind != "kinoko-text") throw new KinokoSettingException($"対応していない種類の設定「{end.Kind}」です。");
            if (!end.IsEnd) throw new KinokoSettingException("文字の書式の中に、別の書式があります。");
            if (!string.IsNullOrWhiteSpace(end.Json)) throw new KinokoSettingException("文字の書式の終了が正しくありません。");
            var style = KinokoSettings.ReadText(start.Json);
            int length = 0;
            for (var inline = start.NextSibling; inline != end; inline = inline!.NextSibling)
            {
                length += inline switch
                {
                    LiteralInline text => text.Content.Length,
                    HtmlEntityInline entity => entity.Transcoded.Length,
                    LineBreakInline => throw new KinokoSettingException("文字の書式は、1行の中で閉じてください。"),
                    _ => throw new KinokoSettingException("文字の書式の中では、ほかのMarkdownの記法を使えません。")
                };
            }
            if (length == 0) throw new KinokoSettingException("文字の書式の中に文字がありません。");
            pairs.Add((start, end, style));
        }
        foreach (var (start, end, style) in pairs)
        {
            Settings.Add((GetLine(start.Span.Start), "文字の書式"));
            TextCount++;
            _removals.Add((start.Span.Start, start.Span.End + 1));
            _removals.Add((end.Span.Start, end.Span.End + 1));
            if (!apply) continue;
            var text = new KinokoText(style.GetCss());
            start.InsertBefore(text);
            while (start.NextSibling is { } inline && inline != end)
            {
                inline.Remove();
                text.AppendChild(inline);
            }
            start.Remove();
            end.Remove();
        }
    }

    private int GetLine(int position) => _source.AsSpan(0, position).Count('\n');
}
