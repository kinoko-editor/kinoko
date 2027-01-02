using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kinoko.Markdown;

/// <summary>専用の書式を適用できない理由。文言は編集画面のkinoko-settings.jsと同じにする。</summary>
internal sealed class KinokoSettingException(string message) : Exception(message);

/// <summary>セルまたは文字の書式。許可した項目だけを持ち、任意のCSSは受け取らない。</summary>
internal sealed record KinokoStyle(string? Fill, string? Color, bool? Bold, bool? Underline, int? SizePt, string? Align, string? Valign)
{
    public static readonly KinokoStyle Empty = new(null, null, null, null, null, null, null);

    /// <summary>画面と印刷に使う書式。背景色だけを指定した場合は、配色にかかわらず読める文字色を補う。</summary>
    public string GetCss()
    {
        var parts = new List<string>();
        if (Fill is not null) parts.Add("background:" + Fill);
        if ((Color ?? GetInk(Fill)) is { } ink) parts.Add("color:" + ink);
        if (Bold is { } bold) parts.Add("font-weight:" + (bold ? "bold" : "normal"));
        if (Underline is { } underline) parts.Add("text-decoration:" + (underline ? "underline" : "none"));
        if (SizePt is { } size) parts.Add($"font-size:{size}pt");
        if (Align is not null) parts.Add("text-align:" + Align);
        if (Valign is not null) parts.Add("vertical-align:" + Valign);
        return string.Join(";", parts);
    }

    public KinokoStyle With(KinokoStyle other) => new(other.Fill ?? Fill, other.Color ?? Color, other.Bold ?? Bold,
        other.Underline ?? Underline, other.SizePt ?? SizePt, other.Align ?? Align, other.Valign ?? Valign);

    private static string? GetInk(string? fill)
    {
        if (fill is null) return null;
        double Get(int index)
        {
            double value = int.Parse(fill.AsSpan(index, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Get(1) + 0.7152 * Get(3) + 0.0722 * Get(5) > 0.2325 ? "#172f36" : "#ffffff";
    }
}

/// <summary>文書で指定した用紙。余白は上、右、下、左の順のmm。</summary>
public sealed record PageSetting(string Paper, bool Landscape, IReadOnlyList<int> MarginMm)
{
    /// <summary>縦置きの用紙の幅と高さ（mm）。</summary>
    public static (int Width, int Height) GetSize(string paper) => paper == "A3" ? (297, 420) : (210, 297);

    public static bool HasArea(string paper, bool landscape, IReadOnlyList<int> margin)
    {
        var (width, height) = GetSize(paper);
        if (landscape) (width, height) = (height, width);
        return margin[0] + margin[2] < height && margin[1] + margin[3] < width;
    }
}

internal sealed record TableSettings(string Id, string Hash, IReadOnlyList<int>? Widths, IReadOnlyDictionary<int, int> Heights,
    string? Border, KinokoStyle Header, IReadOnlyDictionary<(int Row, int Column), KinokoStyle> Styles, IReadOnlyList<CellRange> Merges);

/// <summary>コメントの中のJSONを検査する。1つでも受け付けられない値があれば、そのコメント全体を使わない。</summary>
internal static partial class KinokoSettings
{
    // 誤った値で画面や印刷を壊さないための上限。
    private const int MaxHeight = 10000;
    private static readonly JsonDocumentOptions Options = new() { AllowDuplicateProperties = false };

    [GeneratedRegex("^#[0-9A-Fa-f]{6}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex ColorText { get; }

    [GeneratedRegex("^[a-z][a-z0-9]*(?:-[a-z0-9]+)*\\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdText { get; }

    [GeneratedRegex("^[0-9a-f]{64}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex HashText { get; }

    public static TableSettings ReadTable(string json, int columns, int rows)
    {
        using var document = Read(json, "v", "id", "sourceSha256", "widthPct", "minHeightPx", "border", "header", "styles", "merge");
        var root = document.RootElement;
        string id = GetText(root, "id") is { } name && IdText.IsMatch(name) ? name : throw new KinokoSettingException("表の名前（id）が正しくありません。");
        string hash = GetText(root, "sourceSha256") is { } value && HashText.IsMatch(value) ? value : throw new KinokoSettingException("照合値（sourceSha256）が正しくありません。");
        return new(id, hash, ReadWidths(root, columns), ReadHeights(root, rows), ReadBorder(root),
            root.TryGetProperty("header", out var header) ? ReadStyle(header, true) : KinokoStyle.Empty, ReadStyles(root, columns, rows), ReadMerges(root, columns, rows));
    }

    public static KinokoStyle ReadText(string json)
    {
        using var document = Read(json, "v", "color", "fill", "sizePt", "underline", "bold");
        var style = ReadStyle(document.RootElement, false);
        return style == KinokoStyle.Empty ? throw new KinokoSettingException("文字の書式が指定されていません。") : style;
    }

    public static PageSetting? ReadPage(string json)
    {
        using var document = Read(json, "v", "page");
        if (!document.RootElement.TryGetProperty("page", out var page)) return null;
        var problem = new KinokoSettingException("ページ設定（page）が正しくありません。");
        if (page.ValueKind != JsonValueKind.Object || page.EnumerateObject().Any(p => p.Name is not ("paper" or "orientation" or "marginMm"))) throw problem;
        string paper = page.TryGetProperty("paper", out _) ? GetText(page, "paper") ?? "" : "A4";
        string orientation = page.TryGetProperty("orientation", out _) ? GetText(page, "orientation") ?? "" : "portrait";
        int[] margin = [16, 16, 16, 16];
        if (page.TryGetProperty("marginMm", out var sides))
        {
            if (sides.ValueKind != JsonValueKind.Array || sides.GetArrayLength() != 4) throw problem;
            margin = [.. sides.EnumerateArray().Select(side => GetInteger(side, 0, 1000) ?? throw problem)];
        }
        if (paper is not ("A4" or "A3") || orientation is not ("portrait" or "landscape") || !PageSetting.HasArea(paper, orientation == "landscape", margin)) throw problem;
        return new(paper, orientation == "landscape", margin);
    }

    private static JsonDocument Read(string json, params string[] keys)
    {
        if (json.Contains("--", StringComparison.Ordinal)) throw new KinokoSettingException("コメントの中に「--」があります。");
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, Options);
        }
        catch (JsonException)
        {
            throw new KinokoSettingException("設定をJSONとして読み取れません。キーの重複や末尾のカンマも使えません。");
        }
        var problem = document.RootElement.ValueKind != JsonValueKind.Object ? "設定をJSONとして読み取れません。キーの重複や末尾のカンマも使えません。"
            : !document.RootElement.TryGetProperty("v", out var version) || GetInteger(version, 1, 1) is null ? "対応していない版（v）の設定です。"
            : document.RootElement.EnumerateObject().FirstOrDefault(p => !keys.Contains(p.Name)) is { Value.ValueKind: not JsonValueKind.Undefined } unknown
                ? $"対応していない設定「{unknown.Name}」があります。" : null;
        if (problem is null) return document;
        document.Dispose();
        throw new KinokoSettingException(problem);
    }

    private static string? GetText(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? GetInteger(JsonElement value, int minimum, int maximum) =>
        value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && number == Math.Floor(number)
            && number >= minimum && number <= maximum ? (int)number : null;

    private static int[]? ReadWidths(JsonElement root, int columns)
    {
        if (!root.TryGetProperty("widthPct", out var value)) return null;
        var widths = value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(item => GetInteger(item, 1, 100) ?? 0).ToArray() : [];
        return widths.Length == columns && !widths.Contains(0) && widths.Sum() == 100 ? widths
            : throw new KinokoSettingException("列幅（widthPct）は、列と同じ数の正の整数で、合計を100にしてください。");
    }

    private static Dictionary<int, int> ReadHeights(JsonElement root, int rows)
    {
        var heights = new Dictionary<int, int>();
        if (!root.TryGetProperty("minHeightPx", out var value)) return heights;
        var problem = new KinokoSettingException("行の高さ（minHeightPx）が正しくありません。");
        if (value.ValueKind != JsonValueKind.Object) throw problem;
        foreach (var item in value.EnumerateObject())
        {
            if (!CellRange.TryParse("A" + item.Name, out var cell) || !cell.IsSingle || cell.Top >= rows || GetInteger(item.Value, 1, MaxHeight) is not { } height) throw problem;
            heights[cell.Top] = height;
        }
        return heights;
    }

    private static string? ReadBorder(JsonElement root)
    {
        if (!root.TryGetProperty("border", out var value)) return null;
        var problem = new KinokoSettingException("罫線（border）が正しくありません。");
        if (value.ValueKind != JsonValueKind.Object) throw problem;
        var (style, width, color) = ("solid", 1, "#80999788");
        foreach (var item in value.EnumerateObject())
        {
            switch (item.Name)
            {
                case "style" when item.Value.ValueKind == JsonValueKind.String && item.Value.GetString() is "solid" or "dashed" or "dotted" or "none": style = item.Value.GetString()!; break;
                case "widthPx" when GetInteger(item.Value, 1, 8) is { } size: width = size; break;
                case "color" when GetColor(item.Value) is { } ink: color = ink; break;
                default: throw problem;
            }
        }
        return style == "none" ? "none" : $"{width}px {style} {color}";
    }

    private static string? GetColor(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is { } color && ColorText.IsMatch(color) ? color : null;

    private static KinokoStyle ReadStyle(JsonElement value, bool isCell)
    {
        if (value.ValueKind != JsonValueKind.Object) throw new KinokoSettingException("書式の指定が正しくありません。");
        var style = KinokoStyle.Empty;
        foreach (var (name, item) in value.EnumerateObject().Select(p => (p.Name, p.Value)))
        {
            if (!isCell && name == "v") continue;
            bool? flag = item.ValueKind is JsonValueKind.True or JsonValueKind.False ? item.GetBoolean() : null;
            var text = item.ValueKind == JsonValueKind.String ? item.GetString() : null;
            style = name switch
            {
                "fill" when GetColor(item) is { } color => style with { Fill = color },
                "color" when GetColor(item) is { } color => style with { Color = color },
                "bold" when flag is not null => style with { Bold = flag },
                "underline" when flag is not null => style with { Underline = flag },
                "sizePt" when GetInteger(item, 6, 96) is { } size => style with { SizePt = size },
                "align" when isCell && text is "left" or "center" or "right" => style with { Align = text },
                "valign" when isCell && text is "top" or "middle" or "bottom" => style with { Valign = text },
                "fill" or "color" or "bold" or "underline" or "sizePt" or "align" or "valign" => throw new KinokoSettingException($"書式「{name}」の値が正しくありません。"),
                _ => throw new KinokoSettingException($"対応していない設定「{name}」があります。")
            };
        }
        return style;
    }

    private static CellRange ReadRange(string text, int columns, int rows)
    {
        if (!CellRange.TryParse(text, out var range)) throw new KinokoSettingException($"セルの範囲「{text}」が正しくありません。");
        return range.Bottom < rows && range.Right < columns ? range : throw new KinokoSettingException($"セルの範囲「{text}」が表の外にあります。");
    }

    private static Dictionary<(int, int), KinokoStyle> ReadStyles(JsonElement root, int columns, int rows)
    {
        var styles = new Dictionary<(int Row, int Column), KinokoStyle>();
        if (!root.TryGetProperty("styles", out var value)) return styles;
        if (value.ValueKind != JsonValueKind.Object) throw new KinokoSettingException("書式の指定が正しくありません。");
        foreach (var item in value.EnumerateObject())
        {
            var range = ReadRange(item.Name, columns, rows);
            var style = ReadStyle(item.Value, true);
            for (int row = range.Top; row <= range.Bottom; row++)
            {
                for (int column = range.Left; column <= range.Right; column++)
                {
                    var old = styles.GetValueOrDefault((row, column), KinokoStyle.Empty);
                    if (FindConflict(old, style) is { } name)
                        throw new KinokoSettingException($"セル「{CellRange.GetName(row, column)}」に、書式「{name}」が重複しています。");
                    styles[(row, column)] = old.With(style);
                }
            }
        }
        return styles;
    }

    private static string? FindConflict(KinokoStyle a, KinokoStyle b) =>
        a.Fill is not null && b.Fill is not null ? "fill" : a.Color is not null && b.Color is not null ? "color"
        : a.Bold is not null && b.Bold is not null ? "bold" : a.Underline is not null && b.Underline is not null ? "underline"
        : a.SizePt is not null && b.SizePt is not null ? "sizePt" : a.Align is not null && b.Align is not null ? "align"
        : a.Valign is not null && b.Valign is not null ? "valign" : null;

    private static List<CellRange> ReadMerges(JsonElement root, int columns, int rows)
    {
        var merges = new List<CellRange>();
        if (!root.TryGetProperty("merge", out var value)) return merges;
        if (value.ValueKind != JsonValueKind.Array) throw new KinokoSettingException("結合（merge）が正しくありません。");
        var used = new HashSet<(int, int)>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw new KinokoSettingException("結合（merge）が正しくありません。");
            var text = item.GetString()!;
            var range = ReadRange(text, columns, rows);
            if (range.IsSingle) throw new KinokoSettingException($"結合の範囲「{text}」は、2つ以上のセルにしてください。");
            for (int row = range.Top; row <= range.Bottom; row++)
                for (int column = range.Left; column <= range.Right; column++)
                    if (!used.Add((row, column))) throw new KinokoSettingException($"結合の範囲「{text}」が、ほかの結合と重なっています。");
            merges.Add(range);
        }
        return merges;
    }
}
