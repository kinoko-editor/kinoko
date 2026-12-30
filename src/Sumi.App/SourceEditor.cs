using System.IO;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Sumi.App;

internal sealed class SourceEditor : WebView2, ISearchSurface
{
    private const string Page = "https://source.invalid/index.html";
    private const string Script = "https://source.invalid/source.js";
    private const string Html = """
        <!doctype html><html lang="ja"><meta charset="utf-8">
        <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src data:; script-src 'self'; style-src 'unsafe-inline'; base-uri 'none'">
        <style>
        body{margin:0;color:#172f36;background:white;font-size:16px}
        body.dark{color:#f5f5f5;background:#1e282c}
        .cm-editor{height:100vh}.cm-scroller{font-family:Consolas,"Yu Gothic UI",monospace!important;line-height:1.7!important}
        .cm-content{padding:16px 0!important}.cm-line{padding:0 16px!important}
        .cm-editor.cm-focused{outline:none}.cm-gutters{padding-top:0}
        .dark .cm-gutters{background:#243237;color:#bed0d4}
        .dark .cm-cursor{border-left-color:white}
        [hidden]{display:none!important}
        ::highlight(sumi-match){background:#ffe27a;color:#172f36}::highlight(sumi-current){background:#ff9f45;color:#172f36}
        .sumi-match{background:#ffe27a;color:#172f36}.sumi-current{background:#ff9f45;color:#172f36}
        .sumi-match *,.sumi-current *{color:inherit}
        dialog{color:inherit;background:inherit;border:1px solid #839b99;border-radius:9px;padding:22px}
        dialog::backdrop{background:#152f3545}dialog input{display:block;margin:4px 0 16px;width:310px}
        dialog input,dialog button{font:inherit;padding:6px}
        .tiptap{max-width:780px;padding:24px 32px 45vh;margin:auto;min-height:55vh;outline:none;line-height:1.9;overflow-wrap:anywhere}
        .tiptap img{max-width:100%;vertical-align:middle}
        .tiptap .ProseMirror-selectednode{outline:2px solid #148979}
        .tiptap p{margin:.65em 0}.tiptap h1,.tiptap h2{line-height:1.4}
        .tiptap h1{border-bottom:1px solid #89a6a650;padding-bottom:12px}
        .tiptap table{border-collapse:collapse;width:100%}
        .tiptap td,.tiptap th{border:1px solid #8da4a6;padding:5px 12px}
        .tiptap th,.tiptap code,.tiptap pre{background:#86aaa526}
        .tiptap pre{padding:12px;white-space:pre-wrap}
        .tiptap blockquote{margin-left:0;border-left:4px solid #108274;padding-left:16px}
        .tiptap a{color:inherit;text-decoration:underline}
        .tiptap ul[data-type=taskList]{list-style:none;padding-left:8px}
        .tiptap li>div,.tiptap li>div>p{display:inline}
        .protected,[role=status]{background:#859ba322;padding:10px;border-left:3px solid #709189}
        .protected:before{content:"保護中 · ソース編集で変更できます";display:block;font:13px sans-serif;margin-bottom:6px}
        [role=status]{position:sticky;top:0;z-index:2}
        </style><body><script src="/source.js"></script></body></html>
        """;

    private readonly Dictionary<Guid, string?> _loaded = [];
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task? _initialization;

    public event Action<Guid, string>? Edited;
    public event Action<bool>? CompositionChanged;
    public event Action<string>? Shortcut;

    public SourceEditor()
    {
        CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SumiEditor", "Source")
        };
    }

    private async Task InitializeAsync()
    {
        await EnsureCoreWebView2Async();
        var core = CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        AllowExternalDrop = false;
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page || _ready.Task.IsCompleted;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            var resource = e.Request.Uri switch
            {
                Page => (new MemoryStream(Encoding.UTF8.GetBytes(Html)) as Stream, "text/html"),
                Script => (typeof(SourceEditor).Assembly.GetManifestResourceStream("Sumi.Source.js"), "text/javascript"),
                _ => (null, "")
            };
            e.Response = resource.Item1 is null
                ? core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "")
                : core.Environment.CreateWebResourceResponse(resource.Item1, 200, "OK",
                    $"Content-Type: {resource.Item2}; charset=utf-8\r\nCache-Control: no-store");
        };
        core.WebMessageReceived += async (sender, e) =>
        {
            if (e.Source != Page) return;
            using var message = JsonDocument.Parse(e.WebMessageAsJson);
            var data = message.RootElement;
            if (data.TryGetProperty("ready", out _)) _ready.TrySetResult();
            else if (data.TryGetProperty("composing", out var composing)) CompositionChanged?.Invoke(composing.GetBoolean());
            else if (data.TryGetProperty("key", out var key)) Shortcut?.Invoke(key.GetString()!);
            else if (data.TryGetProperty("id", out var id) && _loaded.ContainsKey(id.GetGuid()))
            {
                var documentId = id.GetGuid();
                if (data.TryGetProperty("image", out var image))
                {
                    var directory = _loaded[documentId];
                    var path = image.GetString();
                    int request = data.GetProperty("request").GetInt32();
                    var url = await Task.Run(() => Sumi.Markdown.MarkdownPreview.ReadImage(directory, path));
                    if (_loaded.ContainsKey(documentId) && CoreWebView2 != null)
                        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "imageResult", request, url }));
                }
                else
                {
                    Edited?.Invoke(documentId, data.GetProperty("source").GetString()!);
                }
            }
        };
        core.Navigate(Page);
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    public async Task InitializeEditorAsync() => await (_initialization ??= InitializeAsync());

    public void ShowTab(DocumentTab tab, bool dark)
    {
        var text = _loaded.ContainsKey(tab.Id) ? null : tab.Source;
        _loaded[tab.Id] = Path.GetDirectoryName(tab.FilePath);
        var caret = tab.Caret is { } target ? new { line = target.Line, column = target.Column } : null;
        tab.Caret = null;
        CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "show", id = tab.Id, text, dark, rich = tab.Mode == "リッチ編集", line = tab.TopLine, caret }));
    }

    public async Task<(Guid Id, double Line)?> GetPositionAsync()
    {
        using var result = JsonDocument.Parse(await CoreWebView2.ExecuteScriptAsync("window.sumiPosition()"));
        var data = result.RootElement;
        return data.ValueKind == JsonValueKind.Object
            ? (data.GetProperty("id").GetGuid(), data.GetProperty("line").GetDouble())
            : null;
    }

    public async Task<SearchContent?> ReadSearchAsync() =>
        SearchJson.Read<SearchContent>(await CoreWebView2.ExecuteScriptAsync("window.sumiSearch.read()"));

    public async Task<bool> MarkSearchAsync(IReadOnlyList<SearchRange> ranges, int index, bool scroll) =>
        await CoreWebView2.ExecuteScriptAsync(
            $"window.sumiSearch.mark({SearchJson.Write(ranges)}, {index}, {SearchJson.Write(scroll)})") == "true";

    public async Task<bool> ReplaceAsync(IReadOnlyList<SearchEdit> edits) =>
        await CoreWebView2.ExecuteScriptAsync($"window.sumiSearch.replace({SearchJson.Write(edits)})") == "true";

    public Task LeaveSearchAsync(SearchRange? range) =>
        CoreWebView2.ExecuteScriptAsync($"window.sumiSearch.leave({SearchJson.Write(range)})");

    public Task GoToLineAsync(int line) => CoreWebView2.ExecuteScriptAsync($"window.sumiGo({line})");

    public void ReleaseTab(DocumentTab tab)
    {
        if (_loaded.Remove(tab.Id))
            CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action = "close", id = tab.Id }));
    }

    public void Execute(string action, string? text = null) =>
        CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { action, text }));
}
