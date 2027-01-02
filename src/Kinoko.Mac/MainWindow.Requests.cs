using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;

namespace Kinoko.Mac;

// Finder、Dock、ドロップ、起動引数で渡された文書を、このウインドウのタブで開く。
public partial class MainWindow
{
    private readonly List<string> _requested = [];
    private bool _isStarted;

    /// <summary>文書を引き受けて前面に出す。起動の途中、確認画面の表示中、変換中は、終わるのを待ってから開く。</summary>
    public void ReceiveFiles(IEnumerable<string> paths)
    {
        // 起動時は、同じ文書が起動引数とFinderの両方から届くことがある。
        _requested.AddRange(paths.Except(_requested));
        if (_requested.Count == 0) return;
        if (_isStarted && OwnedWindows.Count == 0) Reopen();
        OpenRequestedFiles();
    }

    private void InitializeRequests()
    {
        Opened += async (_, _) =>
        {
            if (_isStarted) return;
            // 前回の未保存分を先に案内し、Finderなどから渡された文書はその後に開く。
            await StartRecoveryAsync(DataFolder.Current);
            _isStarted = true;
            if (_requested.Count == 0 && _model.CreatePlaceholder() is { } blank) AddTab(blank);
            ScheduleRequestedFiles();
        };
        AddHandler(DragDrop.DragOverEvent, (_, e) =>
            e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None);
        AddHandler(DragDrop.DropEvent, (_, e) => ReceiveDrop(GetPaths(e.DataTransfer.TryGetFiles() ?? [])));
        NativeApp.FilesDropped += ReceiveDrop;
    }

    public static IReadOnlyList<string> GetPaths(IEnumerable<IStorageItem> items) =>
        [.. items.Select(item => item.TryGetLocalPath()).OfType<string>()];

    // ドロップ元のアプリを待たせないよう、受け取りを終えてから開く。
    private void ReceiveDrop(IReadOnlyList<string> paths) => Dispatcher.UIThread.Post(() => ReceiveFiles(paths));

    // 先に予約された表示の切り替えなどを済ませてから開く。
    private void ScheduleRequestedFiles()
    {
        if (_requested.Count > 0) Dispatcher.UIThread.Post(OpenRequestedFiles, DispatcherPriority.Background);
    }

    private async void OpenRequestedFiles()
    {
        if (!_isStarted || _requested.Count == 0 || IsBusy || OwnedWindows.Count > 0) return;
        if (Editor.IsComposing)
        {
            ShowCompositionNotice("変換を確定または取り消すと、選んだ文書を開きます。");
            return;
        }
        string[] paths = [.. _requested];
        _requested.Clear();
        // 閉じる確認の間に渡された場合は、ウインドウが隠れている。
        Reopen();
        await OpenFilesAsync(paths);
        if (_requested.Count == 0 && _model.CreatePlaceholder() is { } blank) AddTab(blank);
    }
}
