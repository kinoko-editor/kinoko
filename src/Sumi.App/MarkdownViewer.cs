using System.Globalization;
using System.IO;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Sumi.App;

internal sealed class MarkdownViewer : WebView2
{
    private const string Page = "https://preview.invalid/document";
    private static readonly string PositionScript = ReadPositionScript();
    private byte[] _page = [];
    private string _address = Page;
    private int _request;
    private ulong _navigation;
    private TaskCompletionSource _loaded = new();
    private (double Requested, double Actual) _position;
    private Task? _initialization;

    public MarkdownViewer()
    {
        CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SumiEditor", "Preview")
        };
    }

    private static string ReadPositionScript()
    {
        using var stream = typeof(DocumentTab).Assembly.GetManifestResourceStream("Sumi.Position.js")
            ?? throw new InvalidOperationException("表示位置の処理が見つかりません。");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("export function", "function") + """
            const anchors = ordered([...document.querySelectorAll("[data-line]")].flatMap(element => {
              const box = element.getBoundingClientRect()
              return [[+element.dataset.line, box.top + scrollY], [+element.dataset.end, box.bottom + scrollY]]
            }));
            """;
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

    public async Task DisplayAsync(string html, double line = 0)
    {
        _page = Encoding.UTF8.GetBytes(html);
        await (_initialization ??= InitializeAsync());
        _loaded.TrySetResult();
        var loaded = _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _address = $"{Page}?{++_request}";
        CoreWebView2.Navigate(_address);
        await loaded.Task;
        if (loaded != _loaded) return;
        var actual = await RunPositionAsync($"scrollTo(0, topAt(anchors, {line.ToString("R", CultureInfo.InvariantCulture)}))");
        if (loaded == _loaded) _position = (line, actual);
    }

    private async Task InitializeAsync()
    {
        await EnsureCoreWebView2Async();
        var core = CoreWebView2;
        core.Settings.IsScriptEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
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
