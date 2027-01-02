using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Kinoko.Core;

namespace Kinoko.Mac;

public partial class App : Application
{
    private MainWindow? _window;
    private bool _confirmed;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // アプリ名のメニューは起動の最初に読み取られるため、ウインドウより先に用意する。
        MainMenu.AttachTo(this, () => _window?.ShowVersionAsync() ?? Task.CompletedTask, QuitAsync);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = _window = new MainWindow();
            desktop.MainWindow = window;
            window.LoadData(DataFolder.Current);
            window.ReceiveFiles((desktop.Args ?? []).Select(OpenRequest.GetFullPath));
            // Dockからの終了、ログアウト、再起動。確認が要る場合だけ止め、ほかのアプリの終了を妨げない。
            desktop.ShutdownRequested += async (_, e) =>
            {
                if (_confirmed || !window.NeedsConfirmation) return;
                e.Cancel = true;
                await QuitAsync();
            };
            desktop.Exit += (_, _) => window.CloseRecovery();
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation)
                activation.Activated += (_, e) =>
                {
                    if (e is FileActivatedEventArgs opened) window.ReceiveFiles(MainWindow.GetPaths(opened.Files));
                    // ウインドウを閉じた後に、Dockのアイコンを押した場合。
                    else if (e.Kind == ActivationKind.Reopen) window.Reopen();
                };
            MainMenu.AttachTo(window);
        }
        base.OnFrameworkInitializationCompleted();
    }

    // 未保存の文書をすべて確認し、承諾された場合だけ終了する。
    private async Task QuitAsync()
    {
        if (_window is null || !await _window.CloseAllTabsAsync()) return;
        _confirmed = true;
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    }
}
