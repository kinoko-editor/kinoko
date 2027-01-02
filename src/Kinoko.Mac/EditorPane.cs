using System.Security.Cryptography;
using System.Text.Json;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

/// <summary>リッチ編集とソース編集。文書ごとの取り消しの履歴は、タブを閉じるまで保つ。</summary>
internal sealed class EditorPane : WebPane, ISearchSurface
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Dictionary<Guid, string?> _opened = [];
    private Task? _start;

    public event Action<Guid, string>? Edited;
    public event Action<bool>? CompositionChanged;

    /// <summary>日本語入力の変換中かどうか。</summary>
    public bool IsComposing { get; private set; }

    public EditorPane() => WebMessageReceived += async (sender, e) =>
    {
        using var message = JsonDocument.Parse(e.Body ?? "{}");
        var data = message.RootElement;
        if (data.TryGetProperty("ready", out _)) _ready.TrySetResult();
        else if (data.TryGetProperty("composing", out var composing))
        {
            IsComposing = composing.GetBoolean();
            CompositionChanged?.Invoke(IsComposing);
        }
        else if (data.TryGetProperty("id", out var id) && _opened.TryGetValue(id.GetGuid(), out var directory))
        {
            if (data.TryGetProperty("image", out var image))
            {
                var path = image.GetString();
                int request = data.GetProperty("request").GetInt32();
                var url = await Task.Run(() => MarkdownPreview.ReadImage(directory, path));
                await SendAsync(new { action = "imageResult", request, url });
            }
            else
            {
                Edited?.Invoke(id.GetGuid(), data.GetProperty("source").GetString()!);
            }
        }
    };

    public Task StartAsync() => _start ??= InitializeAsync();

    private async Task InitializeAsync()
    {
        // 同梱した処理だけを実行できるよう、起動ごとに変わる値で印を付ける。
        await LoadAsync(ReadScript("editor.html")
            .Replace("{{NONCE}}", RandomNumberGenerator.GetHexString(32))
            .Replace("{{STYLE}}", MacStyle.ApplyTo(DocumentStyle.GetEditor("Menlo,\"Hiragino Sans\"") + MacStyle.Dialog))
            .Replace("{{HOST}}", ReadScript("webkit-host.js"))
            .Replace("{{INPUT}}", ReadScript("caret.js") + ReadScript("webkit-input.js"))
            .Replace("{{SOURCE}}", ReadScript("Kinoko.Source.js").Replace("</script", "<\\/script")));
        await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15));
    }

    public Task SendAsync(object message) => InvokeScript($"window.kinokoHost({JsonSerializer.Serialize(message)}); null");

    public Task ShowAsync(DocumentTab tab, bool dark, DocumentSpacing spacing)
    {
        var text = _opened.ContainsKey(tab.Id) ? null : tab.Source;
        _opened[tab.Id] = Path.GetDirectoryName(tab.FilePath);
        var caret = tab.Caret is { } target ? new { line = target.Line, column = target.Column } : null;
        tab.Caret = null;
        return SendAsync(new
        {
            action = "show", id = tab.Id, text, dark, spacing = spacing.Variables,
            rich = tab.Mode == "リッチ編集", line = tab.TopLine, caret
        });
    }

    /// <summary>リッチ編集の書式を変える。操作バーから選んだ場合は、本文に戻ってから変える。</summary>
    public async Task FormatAsync(string action)
    {
        await InvokeScript("window.kinokoHold(); null");
        Focus();
        await InvokeScript($"window.kinokoFormat({JsonSerializer.Serialize(new { action })}); null");
    }

    public Task SetSpacingAsync(DocumentSpacing spacing) =>
        InvokeScript($"window.kinokoSpacing({JsonSerializer.Serialize(spacing.Variables)}); null");

    public async Task<SearchContent?> ReadSearchAsync() =>
        (await EvaluateAsync("window.kinokoSearch.read()")).Deserialize<SearchContent>(SearchJson.Options);

    public async Task<bool> MarkSearchAsync(IReadOnlyList<SearchRange> ranges, int index, bool scroll) =>
        (await EvaluateAsync($"window.kinokoSearch.mark({SearchJson.Write(ranges)}, {index}, {SearchJson.Write(scroll)})")).GetBoolean();

    /// <returns>検索した後に本文が変わっていた場合はfalse。</returns>
    public async Task<bool> ReplaceAsync(IReadOnlyList<SearchEdit> edits) =>
        (await EvaluateAsync($"window.kinokoSearch.replace({SearchJson.Write(edits)})")).GetBoolean();

    public Task LeaveSearchAsync(SearchRange? range) => InvokeScript($"window.kinokoSearch.leave({SearchJson.Write(range)}); window.kinokoMoved(); null");

    public Task GoToLineAsync(int line) => InvokeScript($"window.kinokoGo({line}); window.kinokoMoved(); null");

    /// <summary>リッチ編集を表示していない間は、組み立てた本文を手放す。原文と取り消しの履歴は残る。</summary>
    public Task ReleaseRichAsync() => _opened.Count > 0 ? SendAsync(new { action = "release" }) : Task.CompletedTask;

    public Task CloseAsync(DocumentTab tab) => _opened.Remove(tab.Id) ? SendAsync(new { action = "close", id = tab.Id }) : Task.CompletedTask;

    /// <summary>画面上端の行を返す。送信済みの変更は、この結果より先に届く。</summary>
    public async Task<(Guid Id, double Line)?> GetPositionAsync()
    {
        if (_start is not { IsCompletedSuccessfully: true }) return null;
        var data = await EvaluateAsync("window.kinokoPosition()");
        return data.ValueKind == JsonValueKind.Object ? (data.GetProperty("id").GetGuid(), data.GetProperty("line").GetDouble()) : null;
    }
}
