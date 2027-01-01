using System.Globalization;

namespace Kinoko.Markdown;

/// <summary>行間、段落の間隔、配置。文書には書き込まず、閲覧・リッチ編集・印刷で共用する。</summary>
/// <param name="Line">行の高さ。文字の大きさに対する倍率。</param>
/// <param name="Gap">段落の間隔。行の高さに対する倍率。</param>
/// <param name="Justify">本文を両端揃えにするか。</param>
public sealed record DocumentSpacing(double Line, double Gap, bool Justify)
{
    public const double MinLine = 1, MaxLine = 2.5, MinGap = 0, MaxGap = 2;

    public static DocumentSpacing Default { get; } = new(1.5, 0.5, true);

    /// <summary>保存した値から作る。ない項目は初期値、範囲外は範囲内の値にする。</summary>
    public static DocumentSpacing Create(double? line, double? gap, bool? justify) => new(
        Math.Clamp(line ?? Default.Line, MinLine, MaxLine),
        Math.Clamp(gap ?? Default.Gap, MinGap, MaxGap),
        justify ?? Default.Justify);

    /// <summary>DocumentStyleの書式が参照するCSSの変数。</summary>
    public IReadOnlyDictionary<string, string> Variables => new Dictionary<string, string>
    {
        ["--line"] = Line.ToString(CultureInfo.InvariantCulture),
        ["--gap"] = Gap.ToString(CultureInfo.InvariantCulture),
        ["--align"] = Justify ? "justify" : "start"
    };

    internal string Css => string.Join(";", Variables.Select(item => $"{item.Key}:{item.Value}"));
}
