using System.Diagnostics;
using Avalonia;
using Avalonia.Styling;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

// 次回の起動に引き継ぐ設定と、最近開いたファイルを扱う。
public partial class MainWindow
{
    private SettingsFile? _settings;
    private AppSettings _saved = new();
    private RecentFiles? _recent;

    /// <summary>前回の設定と履歴を使う。配色が途中で切り替わって見えないよう、画面を表示する前に呼ぶ。</summary>
    public void LoadData(string folder)
    {
        _recent = new RecentFiles(Path.Combine(folder, "recent.json"));
        _settings = new SettingsFile(Path.Combine(folder, "settings.json"));
        _saved = _settings.Load();
        _spacing = DocumentSpacing.Create(_saved.Line, _saved.Gap, _saved.Justify);
        ApplyTheme();
    }

    public void ToggleTheme()
    {
        if (Editor.IsComposing)
        {
            ShowCompositionNotice("変換を確定または取り消してから、もう一度操作してください。");
            return;
        }
        SaveSettings(_saved with { Dark = !_saved.Dark });
        ApplyTheme();
    }

    public Task OpenRecentAsync() => RunFileOperationAsync(async () =>
    {
        IReadOnlyList<string> paths = [];
        UpdateRecent(recent => paths = recent.Load());
        if (await RecentDialog.ShowAsync(this, paths, path => UpdateRecent(recent => recent.Remove(path))) is { } selected)
            await OpenOrChooseAsync(selected);
    });

    private void ApplyTheme() =>
        Application.Current!.RequestedThemeVariant = _saved.Dark ? ThemeVariant.Dark : ThemeVariant.Light;

    private void SaveSettings(AppSettings settings)
    {
        _saved = settings;
        try
        {
            _settings?.Save(settings);
        }
        catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
        {
            // 設定を書けなくても、今回の表示はそのまま使える。
            Trace.TraceWarning("設定を保存できません: " + ex.GetType().Name);
        }
    }

    private void UpdateRecent(Action<RecentFiles> update)
    {
        if (_recent is null) return;
        try
        {
            update(_recent);
        }
        catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
        {
            // 履歴を書けなくても、文書の読込と保存は続ける。
            Trace.TraceWarning("履歴を更新できません: " + ex.GetType().Name);
        }
    }
}
