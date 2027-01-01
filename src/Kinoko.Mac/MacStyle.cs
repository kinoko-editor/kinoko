using Kinoko.Markdown;

namespace Kinoko.Mac;

/// <summary>共通の書式のうち、書体だけをmacOS標準の日本語書体に替える。閲覧とリッチ編集で同じものを使う。</summary>
internal static class MacStyle
{
    private const string WindowsFont = "\"Yu Gothic UI\"", MacFont = "\"Hiragino Sans\"";

    public static string Get(string scope) => ApplyTo(DocumentStyle.Get(scope));

    public static string ApplyTo(string html) => html.Replace(WindowsFont, MacFont);
}
