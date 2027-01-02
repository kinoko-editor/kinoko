using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Platform;

namespace Kinoko.Mac;

/// <summary>アプリ内のHTMLだけを表示し、外部への移動を止めるWeb画面。</summary>
internal abstract class WebPane : NativeWebView
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private readonly SemaphoreSlim _loading = new(1, 1);
    private TaskCompletionSource _loaded = new();
    private bool _allowed;
    private double _zoom = 1;

    protected WebPane()
    {
        EnvironmentRequested += (_, e) =>
        {
            e.EnableDevTools = false;
            // 閲覧の履歴や一時データをディスクに残さない。
            if (e is AppleWKWebViewEnvironmentRequestedEventArgs apple) apple.NonPersistentDataStore = true;
        };
        NavigationStarted += (_, e) => e.Cancel = !_allowed;
        NavigationCompleted += (_, _) =>
        {
            _allowed = false;
            _loaded.TrySetResult();
        };
        NewWindowRequested += (_, e) => e.Handled = true;
    }

    /// <summary>表示の倍率。1で等倍。</summary>
    public double Zoom
    {
        get => _zoom;
        set
        {
            _zoom = value;
            if (TryGetPlatformHandle() is IAppleWKWebViewPlatformHandle handle) NativeApp.SetPageZoom(handle.WKWebView, value);
        }
    }

    protected async Task LoadAsync(string html)
    {
        // 前の読み込みの完了を、次の読み込みの完了と取り違えない。
        await _loading.WaitAsync();
        try
        {
            _loaded = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _allowed = true;
            NavigateToString(html, new Uri("about:blank"));
            await _loaded.Task.WaitAsync(Limit);
            if (TryGetPlatformHandle() is IAppleWKWebViewPlatformHandle handle)
            {
                NativeApp.DisableNativeUndo(handle.WKWebView);
                NativeApp.PreferMenuShortcuts(handle.WKWebView);
                NativeApp.CountClicks(handle.WKWebView);
                NativeApp.ReceiveFileDrops(handle.WKWebView);
                NativeApp.SetPageZoom(handle.WKWebView, _zoom);
            }
        }
        finally
        {
            _loading.Release();
        }
    }

    protected static string ReadScript(string name)
    {
        using var stream = typeof(WebPane).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException("画面の処理が見つかりません: " + name);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    /// <summary>
    /// WebKitは使い終えたデータの回収を長く先送りする。中身を書かない領域を確保して、回収のきっかけだけを与える。
    /// 書き込まないため、実際のメモリは使わない。
    /// </summary>
    public Task CollectAsync() => InvokeScript("for (let i = 0; i < 16; i++) new ArrayBuffer(64 * 1024 * 1024); null");

    /// <summary>結果を必ずJSON文字列で受け取り、部品ごとの変換の違いを避ける。</summary>
    protected async Task<JsonElement> EvaluateAsync(string expression)
    {
        var text = await InvokeScript($"JSON.stringify([({expression}) ?? null])");
        using var json = JsonDocument.Parse(text ?? "[null]");
        return json.RootElement[0].Clone();
    }
}
