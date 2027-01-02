using System.Diagnostics;

namespace Kinoko.Markdown;

/// <summary>文書の図を1つずつ描かせ、結果を覚えておく。描く方法はWindows版とMac版でそれぞれ渡す。</summary>
/// <param name="draw">図を描く処理。Keepがfalseの結果は覚えず、次の表示でもう一度描く。</param>
public sealed class DiagramCache(Func<string, bool, Task<(DiagramImage Image, bool Keep)>> draw)
{
    private const int MaxCount = 200;
    private static readonly TimeSpan TotalLimit = TimeSpan.FromSeconds(15);
    private readonly Dictionary<(string Code, bool Dark), DiagramImage> _images = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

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
                if (!_images.TryGetValue((code, dark), out var image))
                {
                    if (watch.Elapsed > TotalLimit)
                    {
                        images[code] = new(null, "図の数が多いか複雑なため、描画を中止しました。");
                        continue;
                    }
                    (image, bool keep) = await draw(code, dark);
                    if (keep)
                    {
                        if (_images.Count >= MaxCount) _images.Clear();
                        _images[(code, dark)] = image;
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
}
