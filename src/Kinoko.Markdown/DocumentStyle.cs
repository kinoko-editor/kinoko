namespace Kinoko.Markdown;

/// <summary>閲覧とリッチ編集で共用する、文書の書式。モードを切り替えても見た目と位置が変わらないようにする。</summary>
public static class DocumentStyle
{
    public const string LightColors = "background:white;color:#172f36;--accent:#005d54";
    public const string DarkColors = "background:#1e282c;color:#f5f5f5;--accent:#56decf";

    /// <summary>行間などはDocumentSpacingの変数に従う。scopeは文書全体を囲む要素。印刷や編集画面だけの指定で上書きできるよう、scopeの分は優先度に加えない。</summary>
    public static string Get(string scope)
    {
        var root = $":where({scope})";
        // リッチ編集では、リストの項目とセルの中身が必ず段落になる。閲覧と高さをそろえるため、先頭の段落に余白を付けない。
        // 空の段落にも同じ間隔を付け、Enterを押すたびに同じ幅だけ下がるようにする。表のセルの中の段落は改行だけを表す。
        return $$"""
            {{root}}{font:16px/var(--line) "Yu Gothic UI",sans-serif;margin:0;padding:24px clamp(32px,5vw,96px) 45vh;overflow-wrap:anywhere}
            {{root}} :is(h1,h2,h3,h4,h5,h6){line-height:1.4;margin:1.5em 0 .65em}
            {{root}} h1:first-child{margin-top:0;border-bottom:1px solid #839b994a;padding-bottom:12px}
            {{root}} :is(pre,code,th,blockquote){background:#80ada51c}
            {{root}} pre{overflow:auto;padding:16px;border-radius:6px}
            {{root}} pre code{background:none}
            {{root}} blockquote{border-left:4px solid var(--accent);margin:1em 0;padding:1px 16px}
            {{root}} table{border-collapse:collapse;display:block;overflow:auto}
            {{root}} :is(td,th){border:var(--cell-border,1px solid #80999788);padding:6px 14px}
            {{root}} table.sized{display:table;width:100%;table-layout:fixed}
            {{root}} :is(li,li>div,td,th)>p:first-child{margin-top:0}
            {{root}} :is(li,li>div,td,th)>p{margin-bottom:0}
            {{root}} :is(.task-list-item,li[data-checked]){list-style:none}
            {{root}} li input[type=checkbox]{float:left;width:13px;height:13px;font:inherit;margin:calc((var(--line)*1em - 13px)/2) calc(1.6em - 13px) 0 -1.6em}
            {{root}} p+p{margin-top:calc(var(--line)*var(--gap)*1em)}
            {{root}} p:has(+p){margin-bottom:0}
            {{root}} :is(td,th)>p+p{margin-top:0}
            {{root}} :is(p,li){text-align:var(--align)}
            {{root}} :is(h1,h2,h3,h4,h5,h6,pre,table){text-align:start}
            {{root}} :is(td,th) p{text-align:inherit}
            {{root}} img{max-width:100%}
            {{root}} .problem{background:#c0392b1f;border-left:3px solid #c0392b;padding:10px;font-size:13px}
            {{root}} :is(a,.link){color:var(--accent);text-decoration:underline}
            """;
    }

    /// <summary>リッチ編集とソース編集の画面全体の書式。codeFontsはソース編集に使う書体。</summary>
    public static string GetEditor(string codeFonts) => $$"""
            body{margin:0;font-size:16px;{{LightColors}}}
            html:has(body.dark){color-scheme:dark}body.dark{ {{DarkColors}} }
            .cm-editor{height:100vh}.cm-scroller{font-family:{{codeFonts}},monospace!important;line-height:1.7!important}
            .cm-content{padding:16px 0!important}.cm-line{padding:0 16px!important}
            .cm-editor.cm-focused{outline:none}.cm-gutters{padding-top:0}
            .dark .cm-gutters{background:#243237;color:#bed0d4}
            .dark .cm-cursor{border-left-color:white}
            [hidden]{display:none!important}
            ::highlight(kinoko-match){background:#ffe27a;color:#172f36}::highlight(kinoko-current){background:#ff9f45;color:#172f36}
            .kinoko-match{background:#ffe27a;color:#172f36}.kinoko-current{background:#ff9f45;color:#172f36}
            .kinoko-match *,.kinoko-current *{color:inherit}
            dialog{color:inherit;background:inherit;border:1px solid #839b99;border-radius:9px;padding:22px}
            dialog::backdrop{background:#152f3545}dialog input{display:block;margin:4px 0 16px;width:310px}
            dialog :is(input,select,button){font:inherit;padding:6px}
            dialog .fields{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:0 18px;max-width:600px;margin-top:14px}
            dialog .fields :is(input,select){width:100%;box-sizing:border-box;margin-bottom:12px}dialog select{display:block;margin:4px 0 16px;color:inherit;background:inherit}dialog option{color:#172f36;background:white}
            dialog .messages{max-width:420px;max-height:45vh;overflow:auto;white-space:pre-wrap;overflow-wrap:anywhere}
            dialog .actions{display:flex;gap:8px;justify-content:flex-end;margin-top:16px}dialog .invalid{max-width:420px;color:#c0392b;font-weight:bold}
            dialog .swatches{display:flex;flex-wrap:wrap;gap:3px;margin:-6px 0 12px}
            dialog .swatches button{width:24px;height:24px;padding:0;border:1px solid #839b99;border-radius:4px;font-size:10px}
            {{Get(".tiptap")}}
            .tiptap{min-height:55vh;outline:none}
            .tiptap .ProseMirror-selectednode{outline:2px solid #148979}
            .tiptap.ProseMirror pre{white-space:pre}.tiptap.ProseMirror pre.protected{white-space:pre-wrap;border-radius:0}
            .tiptap col{min-width:0!important}
            .tiptap :is(td,th).selectedCell{background:#14897938;outline:2px solid var(--accent);outline-offset:-2px}
            /* 空行を挟むチェックリストは項目ごとに分かれるため、閲覧と同じく1つのリストに見せる。 */
            .tiptap ul[data-type=taskList]+ul[data-type=taskList]{margin-top:-1em}
            .protected,[role=status]{background:#859ba322;padding:10px;border-left:3px solid #709189}
            .protected:before{content:"保護中 · ソース編集で変更できます";display:block;font:13px sans-serif;margin-bottom:6px}
            .protected[data-reason]:before{content:attr(data-reason) "\A選んでから、メニューの「書式」→「表の書式を再適用・解除」で直せます。";white-space:pre-wrap}
            [role=status]{position:sticky;top:0;z-index:2}
            """;
}
