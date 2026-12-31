using System.IO;
using System.Windows;

namespace Kinoko.App;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var window = new MainWindow();
        window.Show();
        await window.StartAsync(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sumi"));
        if (e.Args.Length > 0) await window.OpenFilesAsync(e.Args);
    }
}
