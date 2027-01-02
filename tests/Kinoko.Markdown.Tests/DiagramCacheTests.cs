using Xunit;

namespace Kinoko.Markdown.Tests;

public sealed class DiagramCacheTests
{
    private readonly List<(string Code, bool Dark)> _drawn = [];

    private DiagramCache Create(Func<string, bool> keep) => new((code, dark) =>
    {
        _drawn.Add((code, dark));
        return Task.FromResult((new DiagramImage(code, null), keep(code)));
    });

    [Fact]
    public async Task DrawsEachDiagramOncePerTheme()
    {
        var cache = Create(_ => true);

        var first = await cache.RenderAsync(["a", "b", "a"], false);
        await cache.RenderAsync(["b"], false);
        await cache.RenderAsync(["b"], true);

        Assert.Equal(["a", "b"], first.Keys.Order());
        Assert.Equal([("a", false), ("b", false), ("b", true)], _drawn);
    }

    [Fact]
    public async Task DrawsAgainWhenResultIsNotKept()
    {
        var cache = Create(code => code != "遅い図");

        await cache.RenderAsync(["遅い図", "図"], false);
        var second = await cache.RenderAsync(["遅い図", "図"], false);

        Assert.Equal(2, second.Count);
        Assert.Equal(["遅い図", "図", "遅い図"], _drawn.Select(item => item.Code));
    }

    [Fact]
    public async Task KeepsDrawingBeyondTheLimit()
    {
        var cache = Create(_ => true);
        var codes = Enumerable.Range(0, 201).Select(i => $"図{i}").ToArray();

        var images = await cache.RenderAsync(codes, false);
        await cache.RenderAsync([codes[0], codes[200]], false);

        Assert.Equal(201, images.Count);
        Assert.Equal(202, _drawn.Count);
    }

    [Fact]
    public async Task RecoversAfterFailure()
    {
        bool recovered = false;
        var cache = new DiagramCache((code, _) => recovered
            ? Task.FromResult((new DiagramImage(code, null), true))
            : throw new InvalidOperationException("失敗"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.RenderAsync(["a"], false));
        recovered = true;

        Assert.Single(await cache.RenderAsync(["a"], false));
    }
}
