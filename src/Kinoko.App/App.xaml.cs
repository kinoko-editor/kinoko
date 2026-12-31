using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Kinoko.Core;

namespace Kinoko.App;

public partial class App : Application
{
    // 渡す側は、受け取る側が諦めるまで待つ。両方で同じ文書を開かないため、受け取る側を短くする。
    private static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan AcceptLimit = TimeSpan.FromSeconds(5);
    private OpenRequestServer? _requests;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        string[] files = [.. e.Args.Select(OpenRequest.GetFullPath)];
        // 同じPCを複数の利用者が同時に使う場合に備え、サインインごとに分ける。
        using var process = Process.GetCurrentProcess();
        var name = $"KinokoEditor-{process.SessionId}";
        _requests = OpenRequestServer.TryCreate(name);
        if (_requests is null && files.Length > 0)
        {
            // 起動中の画面が自分で前面に出られるよう、許可を渡す。
            AllowSetForegroundWindow(AnyProcess);
            if (await OpenRequest.SendAsync(name, files, SendLimit))
            {
                Shutdown();
                return;
            }
        }
        var window = new MainWindow();
        window.LoadSettings(DataFolder.Current);
        window.Show();
        window.ReceiveFiles(files);
        _requests?.Listen(paths => AcceptAsync(window, paths));
        await window.StartAsync(DataFolder.Current, DataFolder.Previous);
        window.OpenReceivedFiles();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _requests?.Dispose();
        base.OnExit(e);
    }

    private async Task<bool> AcceptAsync(MainWindow window, IReadOnlyList<string> paths)
    {
        var operation = Dispatcher.InvokeAsync(() => window.ReceiveFiles(paths));
        // 画面が応答しないときは取り消し、渡した側で開いてもらう。
        if (await Task.WhenAny(operation.Task, Task.Delay(AcceptLimit)) != operation.Task && operation.Abort()) return false;
        return await operation.Task;
    }

    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);
}
