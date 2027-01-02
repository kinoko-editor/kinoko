namespace Kinoko.Core;

/// <summary>専用の書式の読み取り。Markdownの解析を必要とする処理を、保存の処理から分ける。</summary>
public interface IKinokoMarkup
{
    /// <summary>.knmdにすると有効になる専用の書式を、場所とともに返す。</summary>
    IReadOnlyList<string> FindSettings(string text);

    StandardExport Export(string text);
}

/// <summary>標準Markdownへ書き出す内容。解釈できない設定がある場合はTextがnullになり、Problemsに理由が入る。</summary>
public sealed record StandardExport(string? Text, string Summary, IReadOnlyList<string> Problems);
