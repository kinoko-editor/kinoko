using Xunit;

namespace Kinoko.Core.Tests;

public class PageRangeTests
{
    [Theory]
    [InlineData("1-3, 5", "1-3,5")]
    [InlineData("２、４－７", "2,4-7")]
    [InlineData("3-3", "3")]
    [InlineData("8", null)]
    [InlineData("0", null)]
    [InlineData("5-2", null)]
    [InlineData("1-2-3", null)]
    [InlineData("", null)]
    [InlineData("1,", null)]
    [InlineData("a", null)]
    public void NormalizesRanges(string text, string? expected) => Assert.Equal(expected, PageRange.Normalize(text, 7));
}
