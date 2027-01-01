using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;

[assembly: SupportedOSPlatform("macos")]

namespace Kinoko.Mac;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        NativeApp.WaitForDisplay();
        return AppBuilder.Configure<App>()
            .UseAvaloniaNative()
            .UseSkia()
            .UseHarfBuzz()
            // 標準のアプリメニューは英語のため、MainMenuで日本語の項目を作る。
            .With(new MacOSPlatformOptions { DisableDefaultApplicationMenuItems = true })
            // ウインドウを閉じてもアプリは終了しない。
            .StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    }
}
