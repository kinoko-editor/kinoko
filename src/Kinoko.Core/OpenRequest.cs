using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text.Json;

namespace Kinoko.Core;

/// <summary>
/// 後から起動したアプリが、開く文書のパスを起動中のアプリへ渡すための通信。
/// 同じPCの同じ利用者だけが使える名前付きパイプを使い、ネットワークには接続しない。
/// </summary>
public static class OpenRequest
{
    private const int MaxLength = 1 << 20;

    /// <summary>起動中のアプリとは作業フォルダーが異なるため、渡す前に絶対パスにする。</summary>
    public static string GetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception error) when (DocumentWorkflow.IsFileError(error))
        {
            // 開けない理由は、開くときに利用者へ伝える。
            return path;
        }
    }

    /// <returns>起動中のアプリが引き受けた場合だけtrue。falseの場合は、呼び出し側で開く。</returns>
    public static async Task<bool> SendAsync(string name, IReadOnlyList<string> paths, TimeSpan limit)
    {
        using var stop = new CancellationTokenSource(limit);
        try
        {
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(stop.Token);
            var body = JsonSerializer.SerializeToUtf8Bytes(paths);
            var message = new byte[sizeof(int) + body.Length];
            BinaryPrimitives.WriteInt32LittleEndian(message, body.Length);
            body.CopyTo(message, sizeof(int));
            await pipe.WriteAsync(message, stop.Token);
            var answer = new byte[1];
            await pipe.ReadExactlyAsync(answer, stop.Token);
            return answer[0] == 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceWarning("起動中の画面に渡せません: " + error.GetType().Name);
            return false;
        }
    }

    internal static async Task<IReadOnlyList<string>> ReceiveAsync(Stream stream, CancellationToken stop)
    {
        var header = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(header, stop);
        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxLength) throw new IOException("受け取った内容の長さが正しくありません。");
        var body = new byte[length];
        await stream.ReadExactlyAsync(body, stop);
        return JsonSerializer.Deserialize<string[]>(body) ?? [];
    }
}

/// <summary>最初に起動したアプリが、後から起動したアプリの依頼を受け取る。</summary>
public sealed class OpenRequestServer : IDisposable
{
    private static readonly TimeSpan RequestLimit = TimeSpan.FromSeconds(10);
    private readonly string _name;
    private readonly CancellationTokenSource _stop = new();
    private NamedPipeServerStream _pipe;

    private OpenRequestServer(string name)
    {
        _name = name;
        _pipe = CreatePipe(PipeOptions.FirstPipeInstance);
    }

    // 次の接続口を用意してから前の接続口を閉じるため、2つまで同時に作れるようにする。
    private NamedPipeServerStream CreatePipe(PipeOptions options = PipeOptions.None) =>
        new(_name, PipeDirection.InOut, 2, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly | options);

    /// <returns>同じ名前のアプリがすでに受け取っている場合はnull。</returns>
    public static OpenRequestServer? TryCreate(string name)
    {
        try
        {
            return new(name);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>受け取りを始める。acceptは引き受けた場合にtrueを返し、画面とは別のスレッドで呼ばれる。</summary>
    public void Listen(Func<IReadOnlyList<string>, Task<bool>> accept) => _ = Task.Run(() => ListenAsync(accept));

    private async Task ListenAsync(Func<IReadOnlyList<string>, Task<bool>> accept)
    {
        try
        {
            while (true)
            {
                try
                {
                    // 相手が接続してすぐ終了すると、接続を待つ処理も失敗する。
                    await _pipe.WaitForConnectionAsync(_stop.Token);
                    await AnswerAsync(accept);
                }
                catch (Exception error) when (!_stop.IsCancellationRequested
                    && error is IOException or JsonException or OperationCanceledException)
                {
                    // 1件の依頼に失敗しても、次の依頼は受け取る。
                    System.Diagnostics.Trace.TraceWarning("開く依頼を受け取れません: " + error.GetType().Name);
                }
                var used = _pipe;
                _pipe = CreatePipe();
                await used.DisposeAsync();
            }
        }
        catch (Exception error) when (_stop.IsCancellationRequested
            || error is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // 受け取れなくなった後は、文書ごとに別の画面で開く。
            if (!_stop.IsCancellationRequested)
                System.Diagnostics.Trace.TraceWarning("開く依頼の受け取りを終了しました: " + error.GetType().Name);
            _pipe.Dispose();
        }
    }

    private async Task AnswerAsync(Func<IReadOnlyList<string>, Task<bool>> accept)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(RequestLimit);
        var paths = await OpenRequest.ReceiveAsync(_pipe, limit.Token);
        var answer = new[] { (byte)(await accept(paths) ? 1 : 0) };
        await _pipe.WriteAsync(answer, limit.Token);
        // 先に切断すると返事が届かないことがあるため、相手が閉じるまで待つ。
        await _pipe.ReadAtLeastAsync(answer, 1, false, limit.Token);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _pipe.Dispose();
    }
}
