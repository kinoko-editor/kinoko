using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

// 書式の変更、拡大・縮小、行間と間隔を扱う。
public partial class MainWindow
{
    // この幅より狭いと、操作バーの一部を「その他」にまとめる。
    private const double CompactWidth = 1120;
    private readonly DiagramRenderer _diagrams;
    private DocumentSpacing _spacing = DocumentSpacing.Default;

    /// <summary>検索欄など、Web画面の外の入力欄で文字を編集しているかどうか。</summary>
    public bool IsTextBoxFocused => FocusManager?.GetFocusedElement() is TextBox;

    public void Format(string action)
    {
        if (SelectedTab is { Mode: "リッチ編集" } && !Editor.IsComposing) _ = Editor.FormatAsync(action);
    }

    private void OnFormatClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { Tag: string action }) Format(action);
    }

    public void ZoomIn() => _model.Zoom += 10;
    public void ZoomOut() => _model.Zoom -= 10;
    private void OnZoomInClick(object? sender, RoutedEventArgs e) => ZoomIn();
    private void OnZoomOutClick(object? sender, RoutedEventArgs e) => ZoomOut();
    private void OnOutlineClick(object? sender, RoutedEventArgs e) => ToggleOutline();

    private void UpdateToolbar(DocumentTab? tab)
    {
        bool compact = Bounds.Width < CompactWidth;
        Formatting.IsVisible = tab?.Mode == "リッチ編集";
        FormatButtons.IsVisible = !compact;
        Overflow.IsVisible = compact;
        Outline.IsEnabled = Overflow.IsEnabled = SearchButtons.IsEnabled = tab is not null;
        foreach (var item in new[] { MoreBold, MoreItalic, MoreStrike, MoreBullet, MoreTable, MoreImage }) item.IsEnabled = Formatting.IsVisible;
    }

    public async Task OpenSpacingAsync()
    {
        if (IsBusy || Editor.IsComposing) return;
        await MainMenu.WaitForHighlightAsync();
        Reopen();
        var before = _spacing;
        await new SpacingDialog(_spacing, ApplySpacing).ShowDialog(this);
        if (_spacing != before) SaveSettings(_saved with { Line = _spacing.Line, Gap = _spacing.Gap, Justify = _spacing.Justify });
        ScheduleRequestedFiles();
    }

    // 表示中の画面だけを書き換える。もう一方の画面と印刷には、次に表示するときに反映する。
    private async void ApplySpacing(DocumentSpacing spacing)
    {
        if (spacing == _spacing) return;
        _spacing = spacing;
        if (_shown is null) return;
        try
        {
            await (_shownInViewer ? Viewer.SetSpacingAsync(spacing) : Editor.SetSpacingAsync(spacing));
        }
        catch (InvalidOperationException ex)
        {
            // 表示を反映できなくても、次に表示するときに新しい設定を使う。
            Trace.TraceWarning("行間と間隔を反映できません: " + ex.GetType().Name);
        }
    }

    /// <summary>未保存の変更を含む現在の内容を、配色にかかわらず白背景で出力する。</summary>
    public Task PrintAsync() => RunFileOperationAsync(async () =>
    {
        if (SelectedTab is not { } tab) return;
        string source = tab.Source;
        var directory = Path.GetDirectoryName(tab.FilePath);
        await MainMenu.WaitForHighlightAsync();
        Reopen();
        var format = tab.Document.Format;
        await new PrintDialog(tab.Document.Name, directory, MarkdownPreview.GetPage(source, format),
            layout => RenderAsync(source, directory, false, format, layout)).ShowDialog(this);
    });

    private async Task<string> RenderAsync(string source, string? directory, bool dark, DocumentFormat format, PrintLayout? print = null)
    {
        var spacing = _spacing;
        var codes = await Task.Run(() => MarkdownPreview.GetDiagrams(source));
        var diagrams = await _diagrams.RenderAsync(codes, dark);
        return await Task.Run(() => MacStyle.ApplyTo(MarkdownPreview.Render(source, directory, dark, print is null, print, diagrams, spacing, format)));
    }
}
