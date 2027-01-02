using System.Globalization;
using System.Text.Json;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

/// <summary>閲覧画面。文書側の処理はHTMLのCSPで止め、本体に同梱した処理だけを実行する。</summary>
internal sealed class ViewerPane : WebPane, ISearchSurface
{
    private static readonly string SearchScript = ReadFunctions("Kinoko.DomSearch.js");
    private static readonly string PositionScript = ReadFunctions("Kinoko.Position.js") + """
        const anchors = ordered([...document.querySelectorAll("[data-line]")].flatMap(element => {
          const box = element.getBoundingClientRect()
          return [[+element.dataset.line, box.top + scrollY], [+element.dataset.end, box.bottom + scrollY]]
        }));
        """;
    private readonly SemaphoreSlim _displaying = new(1, 1);
    private (double Requested, double Actual) _position;
    private int _request;
    private bool _isEmpty = true;

    private static string ReadFunctions(string name) => ReadScript(name).Replace("export function", "function");

    private async Task<double> RunPositionAsync(string command) =>
        (await EvaluateAsync($"(() => {{ {PositionScript} {command}; return lineAt(anchors, scrollY) }})()")).GetDouble();

    public async Task DisplayAsync(string html, double line)
    {
        int request = ++_request;
        await _displaying.WaitAsync();
        try
        {
            // 待つ間に別の文書を求められた場合は、そちらだけを表示する。
            if (request != _request) return;
            _isEmpty = false;
            await LoadAsync(html);
            if (html.Contains("<code class=\"language-", StringComparison.Ordinal))
                await InvokeScript(ReadScript("Kinoko.CodeColors.js") + ";null");
            await MoveToAsync(line);
        }
        finally
        {
            _displaying.Release();
        }
    }

    /// <summary>編集中は文書の表示を手放し、メモリを空ける。次の閲覧では必ずDisplayAsyncで表示し直す。</summary>
    public async Task ReleaseAsync()
    {
        int request = ++_request;
        await _displaying.WaitAsync();
        try
        {
            if (_isEmpty || request != _request) return;
            _isEmpty = true;
            await LoadAsync("<!doctype html><title></title>");
            await CollectAsync();
        }
        finally
        {
            _displaying.Release();
        }
    }

    /// <summary>印刷の直前に、表の行がページの境目で切れないように組み替える。</summary>
    public Task PrepareTablesAsync(double pageHeight) =>
        InvokeScript(FormattableString.Invariant($"window.kinokoPageHeight={pageHeight};{{ {ReadScript("print-tables.js")} }} null"));

    private async Task MoveToAsync(double line) =>
        _position = (line, await RunPositionAsync($"scrollTo(0, topAt(anchors, {line.ToString("R", CultureInfo.InvariantCulture)}))"));

    public Task GoToLineAsync(int line) => MoveToAsync(line);

    /// <summary>見ている行を保ったまま、表示中の文書の行間などを変える。</summary>
    public async Task SetSpacingAsync(DocumentSpacing spacing)
    {
        var line = await GetPositionAsync();
        await InvokeScript($"for (const [name, value] of Object.entries({JsonSerializer.Serialize(spacing.Variables)})) document.documentElement.style.setProperty(name, value); null");
        await MoveToAsync(line);
    }

    private Task<JsonElement> RunSearchAsync(string command) => EvaluateAsync($"(() => {{ {SearchScript} {command} }})()");

    public async Task<SearchContent?> ReadSearchAsync() =>
        (await RunSearchAsync("return readPage()")).Deserialize<SearchContent>(SearchJson.Options);

    public async Task<bool> MarkSearchAsync(IReadOnlyList<SearchRange> ranges, int index, bool scroll) =>
        (await RunSearchAsync($"return markPage({SearchJson.Write(ranges)}, {index}, {SearchJson.Write(scroll)})")).GetBoolean();

    public Task LeaveSearchAsync(SearchRange? range) => RunSearchAsync($"leavePage({SearchJson.Write(range)})");

    public async Task<double> GetPositionAsync()
    {
        var line = await RunPositionAsync("");
        return Math.Abs(line - _position.Actual) < 0.01 ? _position.Requested : line;
    }
}
