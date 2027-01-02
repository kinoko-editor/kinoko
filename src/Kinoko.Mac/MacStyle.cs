namespace Kinoko.Mac;

/// <summary>共通の書式のうち、書体だけをmacOS標準の日本語書体に替える。閲覧とリッチ編集で同じものを使う。</summary>
internal static class MacStyle
{
    private const string WindowsFont = "\"Yu Gothic UI\"", MacFont = "\"Hiragino Sans\"";

    /// <summary>リンクと画像の入力画面。WebKitは書体の指定がないと明朝体を使い、本文の検索の強調を入力画面にも描く。</summary>
    public const string Dialog = """
        dialog{font-family:"Hiragino Sans",sans-serif}
        dialog ::highlight(kinoko-match),dialog ::highlight(kinoko-current){background:transparent;color:inherit}
        """;

    public static string ApplyTo(string html) => html.Replace(WindowsFont, MacFont);
}
