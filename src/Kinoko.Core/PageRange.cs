namespace Kinoko.Core;

/// <summary>「1-3, 5」のような印刷範囲の指定。</summary>
public static class PageRange
{
    /// <returns>全ページ数に収まる正しい指定なら、整えた文字列。そうでなければnull。</returns>
    public static string? Normalize(string text, int total)
    {
        var ranges = new List<string>();
        // 日本語入力のまま指定しても使えるよう、全角の文字も受け付ける。
        foreach (var part in text.Normalize(System.Text.NormalizationForm.FormKC).Replace('、', ',').Split(','))
        {
            var ends = part.Split('-', '~', '〜', 'ー');
            if (ends.Length > 2 || !TryRead(ends[0], out int first) || !TryRead(ends[^1], out int last) || first > last || last > total)
                return null;
            ranges.Add(first == last ? $"{first}" : $"{first}-{last}");
        }
        return string.Join(",", ranges);
    }

    private static bool TryRead(string text, out int page) =>
        int.TryParse(text.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out page) && page > 0;
}
