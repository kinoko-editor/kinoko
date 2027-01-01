using System.IO.Pipes;
using Xunit;

namespace Kinoko.Core.Tests;

public class OpenRequestTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    // macOSでは通信名を含むパスの長さに上限があるため、短くする。
    private readonly string _name = "kinoko-test-" + Guid.NewGuid().ToString("N")[..12];

    private Task<bool> SendAsync(params string[] paths) => OpenRequest.SendAsync(_name, paths, Limit);

    [Fact]
    public async Task RunningAppReceivesEveryRequest()
    {
        var received = new List<string>();
        using var server = OpenRequestServer.TryCreate(_name)!;
        Assert.Null(OpenRequestServer.TryCreate(_name));
        server.Listen(paths =>
        {
            received.AddRange(paths);
            return Task.FromResult(true);
        });
        Assert.True(await SendAsync(@"C:\資料\設計書 1.md", @"C:\a.md"));
        Assert.True(await SendAsync(@"C:\b.md"));
        Assert.Equal([@"C:\資料\設計書 1.md", @"C:\a.md", @"C:\b.md"], received);
    }

    [Fact]
    public async Task RequestsSentTogetherAreAllReceived()
    {
        var received = new List<string>();
        using var server = OpenRequestServer.TryCreate(_name)!;
        server.Listen(paths =>
        {
            received.AddRange(paths);
            return Task.FromResult(true);
        });
        string[] files = [.. Enumerable.Range(0, 10).Select(i => $"{i}.md")];
        Assert.All(await Task.WhenAll(files.Select(file => SendAsync(file))), Assert.True);
        Assert.Equal(files, received.Order());
    }

    [Fact]
    public async Task RefusedRequestIsReturnedToSender()
    {
        bool closing = true;
        using var server = OpenRequestServer.TryCreate(_name)!;
        server.Listen(_ => Task.FromResult(!closing));
        Assert.False(await SendAsync("a.md"));
        closing = false;
        Assert.True(await SendAsync("a.md"));
    }

    [Fact]
    public async Task UnansweredRequestIsReturnedToSenderAndNextIsReceived()
    {
        bool cancel = true;
        using var server = OpenRequestServer.TryCreate(_name)!;
        server.Listen(_ => cancel ? Task.FromCanceled<bool>(new CancellationToken(true)) : Task.FromResult(true));
        Assert.False(await SendAsync("a.md"));
        cancel = false;
        Assert.True(await SendAsync("a.md"));
    }

    [Theory]
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 255, 255, 255, 255 })]
    [InlineData(new byte[] { 255, 255, 255, 127 })]
    [InlineData(new byte[] { 2, 0, 0, 0, 1, 2 })]
    [InlineData(new byte[] { 9, 0, 0, 0, 1 })]
    public async Task BrokenRequestDoesNotStopReceiving(byte[] message)
    {
        using var server = OpenRequestServer.TryCreate(_name)!;
        server.Listen(_ => Task.FromResult(true));
        using (var client = new NamedPipeClientStream(".", _name, PipeDirection.InOut, PipeOptions.CurrentUserOnly))
        {
            client.Connect(10000);
            client.Write(message);
        }
        Assert.True(await SendAsync("a.md"));
    }

    [Fact]
    public async Task WithoutRunningAppSenderOpensByItself()
    {
        Assert.False(await OpenRequest.SendAsync(_name, ["a.md"], TimeSpan.FromMilliseconds(200)));
        OpenRequestServer.TryCreate(_name)!.Dispose();
        using var next = OpenRequestServer.TryCreate(_name);
        Assert.NotNull(next);
    }

    [Fact]
    public void RelativePathBecomesFullPath()
    {
        Assert.Equal(Path.Combine(Environment.CurrentDirectory, "a.md"), OpenRequest.GetFullPath("a.md"));
        Assert.Equal("", OpenRequest.GetFullPath(""));
    }
}
