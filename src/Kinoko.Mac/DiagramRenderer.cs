using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

/// <summary>Mermaidの図を描く。描画用の画面は、図を含む文書を初めて表示するときに、利用者から見えない大きさでhostに置く。</summary>
internal sealed class DiagramRenderer
{
    private static readonly TimeSpan DiagramLimit = TimeSpan.FromSeconds(5);
    private readonly Panel _host;
    private readonly DiagramCache _cache;
    private DiagramPane? _pane;

    public DiagramRenderer(Panel host)
    {
        _host = host;
        _cache = new(DrawAsync);
    }

    public Task<IReadOnlyDictionary<string, DiagramImage>> RenderAsync(IReadOnlyList<string> codes, bool dark) => _cache.RenderAsync(codes, dark);

    private async Task<(DiagramImage Image, bool Keep)> DrawAsync(string code, bool dark)
    {
        try
        {
            if (_pane is null)
            {
                _pane = new DiagramPane { Width = 1, Height = 1 };
                _host.Children.Add(_pane);
                await _pane.StartAsync();
            }
            return (await _pane.DrawAsync(code, dark).WaitAsync(DiagramLimit), true);
        }
        catch (TimeoutException)
        {
            // 終わらない描画が残らないよう、描画用の画面ごと作り直す。
            Stop();
            return (new(null, "描画に時間がかかりすぎるため中止しました。"), true);
        }
        catch (InvalidOperationException)
        {
            Stop();
            return (new(null, "描画機能を開始できませんでした。"), false);
        }
    }

    private void Stop()
    {
        if (_pane is not null) _host.Children.Remove(_pane);
        _pane = null;
    }
}

/// <summary>図の描画だけに使う画面。結果は画像としてだけ文書に渡す。</summary>
internal sealed class DiagramPane : WebPane
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource<DiagramImage>? _result;
    private int _id;

    private sealed record Reply(int Id, string? Svg, string? Error);

    public DiagramPane() => WebMessageReceived += (_, e) =>
    {
        if (JsonSerializer.Deserialize<Reply>(e.Body ?? "{}", SearchJson.Options) is not { } reply) return;
        if (reply.Id == 0) _ready.TrySetResult();
        else if (reply.Id == _id) _result?.TrySetResult(new(reply.Svg, reply.Error));
    };

    public async Task StartAsync()
    {
        var nonce = RandomNumberGenerator.GetHexString(32);
        var script = MacStyle.ApplyTo(ReadScript("Kinoko.Diagram.js")).Replace("</script", "<\\/script");
        await LoadAsync($"""
            <!doctype html><meta charset="utf-8"><meta http-equiv="Content-Security-Policy"
            content="default-src 'none'; script-src 'nonce-{nonce}'; style-src 'unsafe-inline'; img-src data:"><body>
            <script nonce="{nonce}">{ReadScript("webkit-host.js")}</script><script nonce="{nonce}">{script}</script>
            """);
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    public async Task<DiagramImage> DrawAsync(string code, bool dark)
    {
        var result = _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await InvokeScript($"window.kinokoHost({JsonSerializer.Serialize(new { id = ++_id, code, dark })}); null");
        return await result.Task;
    }
}
