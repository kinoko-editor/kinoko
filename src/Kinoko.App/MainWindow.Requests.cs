using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Kinoko.App;

// エクスプローラーなどから渡された文書を、この画面のタブで開く。
public partial class MainWindow
{
    private readonly List<string> _requested = [];
    private bool _started;
    private bool _closing;

    /// <summary>
    /// 文書を引き受けて画面を前面に出す。起動の途中、確認画面の表示中、変換中は、終わるのを待ってから開く。
    /// </summary>
    /// <returns>終了処理中で引き受けられない場合はfalse。</returns>
    public bool ReceiveFiles(IReadOnlyList<string> paths)
    {
        if (_closing) return false;
        if (paths.Count == 0) return true;
        _requested.AddRange(paths);
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        Activate();
        OpenRequestedFiles();
        return true;
    }

    /// <summary>起動の準備が済んだ後に呼び、それまでに引き受けた文書を順に開く。</summary>
    public void OpenReceivedFiles()
    {
        _started = true;
        if (_requested.Count == 0 && _model.CreatePlaceholder() is { } blank) AddTab(blank);
        ScheduleRequestedFiles();
    }

    private void InitializeRequests()
    {
        ComponentDispatcher.LeaveThreadModal += OnLeaveModal;
        Closed += (_, _) => ComponentDispatcher.LeaveThreadModal -= OnLeaveModal;
    }

    private void OnLeaveModal(object? sender, EventArgs e) => ScheduleRequestedFiles();

    // 先に予約されたモードの切り替えなどを済ませてから開く。
    private void ScheduleRequestedFiles()
    {
        if (_requested.Count > 0) Dispatcher.InvokeAsync(OpenRequestedFiles, DispatcherPriority.Background);
    }

    private async void OpenRequestedFiles()
    {
        if (!_started || _requested.Count == 0 || _closing || _fileOperation || ComponentDispatcher.IsThreadModal) return;
        if (_composing)
        {
            ShowCompositionNotice("変換を確定または取り消すと、選んだ文書を開きます。");
            return;
        }
        string[] paths = [.. _requested];
        _requested.Clear();
        await OpenFilesAsync(paths);
        if (_requested.Count == 0 && _model.CreatePlaceholder() is { } blank) AddTab(blank);
    }
}
