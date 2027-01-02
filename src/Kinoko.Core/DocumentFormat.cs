namespace Kinoko.Core;

/// <summary>文書の形式。復元データに番号で記録するため、並びを変えない。</summary>
public enum DocumentFormat
{
    Markdown,
    /// <summary>表の結合や配色などの専用の書式を使える形式（.knmd）。</summary>
    Kinoko
}

/// <summary>ファイル名と文書の形式の対応。本文の内容からは形式を決めない。</summary>
public static class DocumentFormats
{
    public const string KinokoExtension = ".knmd";
    public static readonly string[] MarkdownExtensions = [".md", ".markdown"];

    /// <returns>対応していない種類のファイルはnull。</returns>
    public static DocumentFormat? FromPath(string? path) => Path.GetExtension(path)?.ToLowerInvariant() switch
    {
        ".md" or ".markdown" => DocumentFormat.Markdown,
        KinokoExtension => DocumentFormat.Kinoko,
        _ => null
    };

    public static string GetExtension(DocumentFormat format) => format == DocumentFormat.Kinoko ? KinokoExtension : ".md";
    public static string GetName(DocumentFormat format) => format == DocumentFormat.Kinoko ? "Kinoko Markdown" : "Markdown";

    /// <summary>開けない種類のファイルを選んだときに、読込の失敗として伝える。</summary>
    public static void EnsureSupported(string path)
    {
        if (FromPath(path) is null) throw new IOException("Markdownファイル（.md、.knmd）を選んでください。");
    }

    /// <summary>保存先を選ぶ画面に最初に入れる名前。形式に合う拡張子を付ける。</summary>
    public static string SuggestName(Document document, DocumentFormat format) =>
        FromPath(document.Name) == format ? document.Name
            : (FromPath(document.Name) is null ? document.Name : Path.GetFileNameWithoutExtension(document.Name)) + GetExtension(format);
}
