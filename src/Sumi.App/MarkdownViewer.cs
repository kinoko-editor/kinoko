using System.IO;
using System.Text;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Sumi.App;

internal sealed class MarkdownViewer : WebView2
{
    private const string Page = "https://preview.invalid/document";
    private byte[] _page = [];
    private Task? _initialization;

    public MarkdownViewer()
    {
        CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SumiEditor", "Preview")
        };
    }

    public async Task DisplayAsync(string html)
    {
        _page = Encoding.UTF8.GetBytes(html);
        await (_initialization ??= InitializeAsync());
        CoreWebView2.Navigate(Page);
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
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) =>
        {
            bool local = e.Request.Uri == Page && e.ResourceContext == CoreWebView2WebResourceContext.Document;
            e.Response = local
                ? core.Environment.CreateWebResourceResponse(new MemoryStream(_page, false), 200, "OK",
                    "Content-Type: text/html; charset=utf-8\r\nCache-Control: no-store")
                : core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        };
    }
}
