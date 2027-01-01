using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Kinoko.Mac;

public partial class App : Application
{
    private MainWindow? _window;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
        // アプリ名のメニューは起動の最初に読み取られるため、ウインドウより先に用意する。
        MainMenu.AttachTo(this, () => _ = _window?.ShowVersionAsync(),
            () => (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.TryShutdown());
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = _window = new MainWindow();
            desktop.MainWindow = window;
            bool confirmed = false;
            desktop.ShutdownRequested += async (_, e) =>
            {
                if (confirmed) return;
                // 確認の答えを待つ間は終了を止め、承諾された後でもう一度終了する。
                e.Cancel = true;
                if (!await window.CloseAllTabsAsync()) return;
                confirmed = true;
                desktop.Shutdown();
            };
            if (this.TryGetFeature<IActivatableLifetime>() is { } activation)
                activation.Activated += (_, e) =>
                {
                    // ウインドウを閉じた後に、Dockのアイコンを押した場合。
                    if (e.Kind == ActivationKind.Reopen) window.Reopen();
                };
            MainMenu.AttachTo(window);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
