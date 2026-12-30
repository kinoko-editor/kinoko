using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Sumi.Markdown;

namespace Sumi.App;

/// <summary>
/// Mermaidの図を描く、画面に現れない専用のWebView2。図を含む文書を初めて表示するときに起動する。
/// </summary>
internal sealed class DiagramRenderer : IDisposable
{
    private const string Origin = "https://diagram.invalid/";
    private const int MaxCache = 200;
    private static readonly nint MessageWindow = -3;
    private static readonly TimeSpan DiagramLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TotalLimit = TimeSpan.FromSeconds(15);
    private readonly Dictionary<(string Code, bool Dark), DiagramImage> _cache = [];
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CoreWebView2Controller? _controller;
    private TaskCompletionSource<DiagramImage>? _result;
    private int _id;
    private bool _disposed;

    private sealed record Reply(int Id, string? Svg, string? Error);

    /// <summary>図を描く。失敗した図も理由を付けて返し、文書のほかの部分は表示できるようにする。</summary>
    public async Task<IReadOnlyDictionary<string, DiagramImage>> RenderAsync(IReadOnlyList<string> codes, bool dark)
    {
        var images = new Dictionary<string, DiagramImage>();
        if (codes.Count == 0) return images;
        await _gate.WaitAsync();
        try
        {
            var watch = Stopwatch.StartNew();
            foreach (var code in codes.Distinct())
            {
                if (!_cache.TryGetValue((code, dark), out var image))
                {
                    if (watch.Elapsed > TotalLimit)
                    {
                        images[code] = new(null, "図の数が多いか複雑なため、描画を中止しました。");
                        continue;
                    }
                    (image, bool keep) = await DrawAsync(code, dark);
                    if (keep)
                    {
                        if (_cache.Count >= MaxCache) _cache.Clear();
                        _cache[(code, dark)] = image;
                    }
                }
                images[code] = image;
            }
        }
        finally
        {
            _gate.Release();
        }
        return images;
    }

    private async Task<(DiagramImage Image, bool Keep)> DrawAsync(string code, bool dark)
    {
        try
        {
            if (_controller is null) await StartAsync();
            _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _controller!.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(new { id = ++_id, code, dark }));
            return (await _result.Task.WaitAsync(DiagramLimit), true);
        }
        catch (TimeoutException)
        {
            // 終わらない描画が残らないよう、描画用の画面ごと作り直す。
            Stop();
            return (new(null, "描画に時間がかかりすぎるため中止しました。"), true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or COMException or WebView2RuntimeNotFoundException)
        {
            Stop();
            return (new(null, "描画機能を開始できませんでした。"), false);
        }
    }

    private async Task StartAsync()
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SumiEditor", "Diagram"));
        _controller = await environment.CreateCoreWebView2ControllerAsync(MessageWindow);
        ObjectDisposedException.ThrowIf(_disposed, this);
        var core = _controller.CoreWebView2;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultScriptDialogsEnabled = false;
        core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Origin;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Response = e.Request.Uri switch
        {
            Origin => Respond("text/html", new MemoryStream(Encoding.UTF8.GetBytes($"""
                <!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy"
                content="default-src 'none'; script-src {Origin}; style-src 'unsafe-inline'; img-src data:"><body><script src="diagram.js"></script>
                """))),
            Origin + "diagram.js" => Respond("text/javascript", typeof(DiagramRenderer).Assembly.GetManifestResourceStream("Sumi.Diagram.js")),
            _ => environment.CreateWebResourceResponse(null, 403, "Blocked", "")
        };
        core.WebMessageReceived += (_, e) =>
        {
            var reply = JsonSerializer.Deserialize<Reply>(e.WebMessageAsJson, SearchJson.Options);
            if (reply?.Id == _id) _result?.TrySetResult(new(reply.Svg, reply.Error));
        };
        _id = 0;
        _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        core.Navigate(Origin);
        await _result.Task.WaitAsync(DiagramLimit);

        CoreWebView2WebResourceResponse Respond(string type, Stream? content) =>
            environment.CreateWebResourceResponse(content, 200, "OK", $"Content-Type: {type}; charset=utf-8");
    }

    private void Stop()
    {
        _controller?.Close();
        _controller = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
