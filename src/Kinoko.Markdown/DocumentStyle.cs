namespace Kinoko.Markdown;

/// <summary>閲覧とリッチ編集で共用する、文書の書式。モードを切り替えても見た目と位置が変わらないようにする。</summary>
public static class DocumentStyle
{
    public const string LightColors = "background:white;color:#172f36;--accent:#005d54";
    public const string DarkColors = "background:#1e282c;color:#f5f5f5;--accent:#56decf";

    /// <summary>scopeは文書全体を囲む要素。印刷や編集画面だけの指定で上書きできるよう、scopeの分は優先度に加えない。</summary>
    public static string Get(string scope)
    {
        var root = $":where({scope})";
        // リッチ編集では、リストの項目とセルの中身が必ず段落になる。閲覧と高さをそろえるため、先頭の段落に余白を付けない。
        return $$"""
            {{root}}{font:16px/1.9 "Yu Gothic UI",sans-serif;margin:0;padding:24px clamp(32px,5vw,96px) 45vh;overflow-wrap:anywhere}
            {{root}} :is(h1,h2,h3,h4,h5,h6){line-height:1.4;margin:1.5em 0 .65em}
            {{root}} h1:first-child{margin-top:0;border-bottom:1px solid #839b994a;padding-bottom:12px}
            {{root}} :is(pre,code,th,blockquote){background:#80ada51c}
            {{root}} pre{overflow:auto;padding:16px;border-radius:6px}
            {{root}} pre code{background:none}
            {{root}} blockquote{border-left:4px solid var(--accent);margin:1em 0;padding:1px 16px}
            {{root}} table{border-collapse:collapse;display:block;overflow:auto}
            {{root}} :is(td,th){border:1px solid #80999788;padding:6px 14px}
            {{root}} :is(li,li>div,td,th)>p:first-child{margin-top:0}
            {{root}} :is(li,li>div,td,th)>p{margin-bottom:0}
            {{root}} :is(.task-list-item,li[data-checked]){list-style:none}
            {{root}} li input[type=checkbox]{float:left;width:13px;height:13px;font:inherit;margin:.54em calc(1.6em - 13px) 0 -1.6em}
            {{root}} img{max-width:100%}
            {{root}} :is(a,.link){color:var(--accent);text-decoration:underline}
            """;
    }
}
