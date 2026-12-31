using System.Text.RegularExpressions;

namespace Kinoko.Core;

public sealed record SearchQuery(string Text, bool MatchCase, bool UseRegex);

/// <summary>検索対象の文字列。段落などの区切りをまたぐ一致は扱わない。</summary>
public sealed record SearchSegment(string Text, bool IsProtected);

public sealed record SearchMatch(int Segment, bool IsProtected, Match Source)
{
    public int Start => Source.Index;
    public int Length => Source.Length;
}

public sealed class SearchException(string message) : Exception(message);

public static class DocumentSearch
{
    // 画像など、文字ではない要素を表す目印。置換で要素を失わないよう保護する。
    private const char ObjectMarker = '\uFFFC';
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    public static IReadOnlyList<SearchMatch> Find(IReadOnlyList<SearchSegment> segments, SearchQuery query)
    {
        if (query.Text.Length == 0) return [];
        var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;
        if (!query.MatchCase) options |= RegexOptions.IgnoreCase;
        var result = new List<SearchMatch>();
        try
        {
            var regex = new Regex(query.UseRegex ? query.Text : Regex.Escape(query.Text), options, Limit);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < segments.Count; i++)
            {
                for (var match = regex.Match(segments[i].Text); match.Success; match = match.NextMatch())
                {
                    if (match.Length > 0)
                        result.Add(new(i, segments[i].IsProtected || match.ValueSpan.Contains(ObjectMarker), match));
                    if (watch.Elapsed > Limit) throw new RegexMatchTimeoutException();
                }
                if (watch.Elapsed > Limit) throw new RegexMatchTimeoutException();
            }
        }
        catch (RegexMatchTimeoutException)
        {
            throw new SearchException("時間がかかりすぎるため検索を中止しました。条件を変えてください。");
        }
        catch (ArgumentException)
        {
            throw new SearchException("正規表現の書き方が正しくありません。");
        }
        return result;
    }

    /// <summary>置換後の文字列。正規表現の場合だけ、$1などを一致した内容に展開する。</summary>
    public static string Expand(SearchQuery query, SearchMatch match, string replacement) =>
        query.UseRegex ? match.Source.Result(replacement) : replacement;

    /// <summary>指定した位置以降で最初の一致。末尾まで無ければ先頭へ戻る。</summary>
    public static int FindIndex(IReadOnlyList<SearchMatch> matches, int segment, int offset)
    {
        for (int i = 0; i < matches.Count; i++)
        {
            if (matches[i].Segment > segment || matches[i].Segment == segment && matches[i].Start >= offset) return i;
        }
        return matches.Count > 0 ? 0 : -1;
    }

    /// <summary>確認画面に示す、一致箇所の前後を含む文字列。</summary>
    public static (string Before, string After) Describe(IReadOnlyList<SearchSegment> segments, SearchMatch match, string replacement)
    {
        const int context = 14;
        var text = segments[match.Segment].Text;
        int from = Math.Max(text.LastIndexOf('\n', Math.Max(0, match.Start - 1), Math.Max(0, match.Start)) + 1, match.Start - context);
        int end = match.Start + match.Length;
        int lineEnd = text.IndexOf('\n', end);
        int to = Math.Min(lineEnd < 0 ? text.Length : lineEnd, end + context);
        if (from > 0 && from < match.Start && char.IsLowSurrogate(text[from])) from++;
        if (to < text.Length && to > end && char.IsLowSurrogate(text[to])) to--;
        string head = text[from..match.Start], tail = text[end..to];
        return (head + match.Source.Value + tail, head + replacement + tail);
    }
}
