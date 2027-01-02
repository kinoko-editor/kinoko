namespace Kinoko.Markdown;

/// <summary>表のデータ部分の範囲。行と列は0から数え、見出しの行を含めない。両端を含む。</summary>
internal readonly record struct CellRange(int Top, int Left, int Bottom, int Right)
{
    public bool IsSingle => Top == Bottom && Left == Right;

    /// <summary>A1、A1:B2の形の番地を読む。右下が左上より前にある範囲は受け付けない。</summary>
    public static bool TryParse(string text, out CellRange range)
    {
        range = default;
        var parts = text.Split(':');
        if (parts.Length > 2 || !TryParseCell(parts[0], out int top, out int left)) return false;
        var (bottom, right) = (top, left);
        if (parts.Length == 2 && !TryParseCell(parts[1], out bottom, out right)) return false;
        range = new(top, left, bottom, right);
        return bottom >= top && right >= left;
    }

    public static string GetName(int row, int column)
    {
        var name = "";
        for (int rest = column + 1; rest > 0; rest = (rest - 1) / 26) name = (char)('A' + (rest - 1) % 26) + name;
        return name + (row + 1);
    }

    private static bool TryParseCell(string text, out int row, out int column)
    {
        (row, column) = (0, 0);
        int letters = 0;
        while (letters < Math.Min(text.Length, 3) && char.IsAsciiLetterUpper(text[letters])) column = column * 26 + text[letters++] - 'A' + 1;
        int digits = text.Length - letters;
        if (letters == 0 || digits is 0 or > 7 || text[letters] == '0') return false;
        for (int i = letters; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i])) return false;
            row = row * 10 + text[i] - '0';
        }
        row--;
        column--;
        return true;
    }
}
