using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Kinoko.Core;
using Kinoko.Markdown;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Kinoko.App;

internal sealed class MarkdownViewer : WebView2, ISearchSurface
{
    private const string Page = "https://preview.invalid/document";
    private static readonly string PositionScript = ReadScript("Kinoko.Position.js") + AnchorScript;
    private static readonly string SearchScript = ReadScript("Kinoko.DomSearch.js");
    private static readonly Lazy<string> ColorScript = new(() => ReadScript("Kinoko.CodeColors.js"));
    private byte[] _page = [];
    private string _address = Page;
    private int _request;
    private ulong _navigation;
    private TaskCompletionSource _loaded = new();
    private (double Requested, double Actual) _position;
    private Task? _initialization;

    private const string AnchorScript = """
        const anchors = ordered([...document.querySelectorAll("[data-line]")].flatMap(element => {
          const box = element.getBoundingClientRect()
          return [[+element.dataset.line, box.top + scrollY], [+element.dataset.end, box.bottom + scrollY]]
        }));
        """;

    private static string ReadScript(string name)
    {
        using var stream = typeof(DocumentTab).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("閲覧画面の処理が見つかりません: " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("export function", "function");
    }

    // 文書側のスクリプトは無効のまま、本体に同梱した位置計算だけを実行する。
    private async Task<double> RunPositionAsync(string command) =>
        double.Parse(await CoreWebView2.ExecuteScriptAsync($"(() => {{ {PositionScript} {command}; return lineAt(anchors, scrollY) }})()"),
            CultureInfo.InvariantCulture);

    public async Task<double> GetPositionAsync()
    {
        var line = await RunPositionAsync("");
        return Math.Abs(line - _position.Actual) < 0.01 ? _position.Requested : line;
    }

    private Task<string> RunSearchAsync(string command) =>
        CoreWebView2.ExecuteScriptAsync($"(() => {{ {SearchScript} {command} }})()");

    public async Task<SearchContent?> ReadSearchAsync() => SearchJson.Read<SearchContent>(await RunSearchAsync("""
        const segments = collect()
        const visible = segments.findIndex(segment => rangeIn(segment, 0, segment.text.length).getBoundingClientRect().bottom > 0)
        return { segments: segments.map(({ text }) => ({ text, isProtected: false })), originSegment: Math.max(0, visible), originOffset: 0 }
        """));

    public async Task<bool> MarkSearchAsync(IReadOnlyList<SearchRange> ranges, int index, bool scroll) => await RunSearchAsync($$"""
        const segments = collect()
        const found = {{SearchJson.Write(ranges)}}.map(({ segment, start, length }) =>
          start + length <= segments[segment]?.text.length ? rangeIn(segments[segment], start, length) : null)
        if (found.includes(null)) return false
        paint(found, {{index}})
        if ({{SearchJson.Write(scroll)}} && found[{{index}}]) reveal(found[{{index}}])
        return true
        """) == "true";

    public Task LeaveSearchAsync(SearchRange? range) => RunSearchAsync($$"""
        const range = {{SearchJson.Write(range)}}
        const segment = range && collect()[range.segment]
        paint([], -1)
        if (segment) {
          getSelection().removeAllRanges()
          getSelection().addRange(rangeIn(segment, range.start, range.length))
        }
        """);

    /// <summary>見ている行を保ったまま、表示中の文書の行間などを変える。</summary>
    public async Task SetSpacingAsync(DocumentSpacing spacing)
    {
        var line = await GetPositionAsync();
        await CoreWebView2.ExecuteScriptAsync($$"""
            for (const [name, value] of Object.entries({{JsonSerializer.Serialize(spacing.Variables)}})) document.documentElement.style.setProperty(name, value)
            """);
        _position = (line, await RunPositionAsync($"scrollTo(0, topAt(anchors, {line.ToString("R", CultureInfo.InvariantCulture)}))"));
    }

    public async Task GoToLineAsync(int line) =>
        _position = (line, await RunPositionAsync($"scrollTo(0, topAt(anchors, {line}))"));

    public async Task DisplayAsync(string html, double line = 0)
    {
        _page = Encoding.UTF8.GetBytes(html);
        await (_initialization ??= InitializeAsync());
        _loaded.TrySetResult();
        var loaded = _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _address = $"{Page}?{++_request}";
        CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
        CoreWebView2.Navigate(_address);
        await loaded.Task;
        if (loaded != _loaded) return;
        if (html.Contains("<code class=\"language-", StringComparison.Ordinal))
        {
            await CoreWebView2.ExecuteScriptAsync(ColorScript.Value);
            if (loaded != _loaded) return;
        }
        var actual = await RunPositionAsync($"scrollTo(0, topAt(anchors, {line.ToString("R", CultureInfo.InvariantCulture)}))");
        if (loaded == _loaded) _position = (line, actual);
    }

    /// <summary>編集中は文書の表示を手放し、メモリを空ける。次の閲覧では必ずDisplayAsyncで表示し直す。</summary>
    public void Release()
    {
        if (CoreWebView2 is null || _page.Length == 0) return;
        _loaded.TrySetResult();
        _loaded = new();
        _page = [];
        _address = $"{Page}?{++_request}";
        CoreWebView2.Navigate(_address);
        CoreWebView2.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
    }

    private async Task InitializeAsync()
    {
        await EnsureCoreWebView2Async(await WebData.CreateEnvironmentAsync());
        var core = CoreWebView2;
        core.Settings.IsScriptEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsReputationCheckingRequired = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        AllowExternalDrop = false;
        core.NavigationStarting += (_, e) =>
        {
            e.Cancel = e.Uri != _address;
            if (!e.Cancel) _navigation = e.NavigationId;
        };
        core.NavigationCompleted += (_, e) =>
        {
            if (e.NavigationId == _navigation) _loaded.TrySetResult();
        };
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            bool local = e.Request.Uri == _address && e.ResourceContext == CoreWebView2WebResourceContext.Document;
            e.Response = local
                ? core.Environment.CreateWebResourceResponse(new MemoryStream(_page, false), 200, "OK",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                : core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        };
    }
}
