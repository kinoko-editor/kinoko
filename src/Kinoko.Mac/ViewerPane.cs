using System.Globalization;

namespace Kinoko.Mac;

/// <summary>閲覧画面。文書側の処理はHTMLのCSPで止め、本体に同梱した処理だけを実行する。</summary>
internal sealed class ViewerPane : WebPane
{
    private static readonly string PositionScript = ReadScript("Kinoko.Position.js").Replace("export function", "function") + """
        const anchors = ordered([...document.querySelectorAll("[data-line]")].flatMap(element => {
          const box = element.getBoundingClientRect()
          return [[+element.dataset.line, box.top + scrollY], [+element.dataset.end, box.bottom + scrollY]]
        }));
        """;
    private readonly SemaphoreSlim _displaying = new(1, 1);
    private (double Requested, double Actual) _position;
    private int _request;
    private bool _isEmpty = true;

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
            _position = (line, await RunPositionAsync($"scrollTo(0, topAt(anchors, {line.ToString("R", CultureInfo.InvariantCulture)}))"));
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

    public async Task<double> GetPositionAsync()
    {
        var line = await RunPositionAsync("");
        return Math.Abs(line - _position.Actual) < 0.01 ? _position.Requested : line;
    }
}
