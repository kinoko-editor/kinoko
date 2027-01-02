using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

/// <summary>
/// 仕上がりを実際のPDFで確かめてから、印刷またはPDF保存を行う画面。
/// プリンター、部数、ページの範囲、カラーは、続けて開くmacOS標準の印刷画面で選ぶ。
/// </summary>
internal sealed class PrintDialog : Window
{
    private static readonly FilePickerFileType PdfFiles = new("PDF") { Patterns = ["*.pdf"] };
    private readonly string _name;
    private readonly string? _directory;
    private readonly PageSetting? _setting;
    private readonly Func<PrintLayout, Task<string>> _render;
    // 変換用の画面は、文書のスクリプトと外部取得を禁じた閲覧画面と同じものを使う。表示しないと準備されないため、見えない位置に置く。
    private readonly ViewerPane _document = new() { Height = 600, HorizontalAlignment = HorizontalAlignment.Left, RenderTransform = new TranslateTransform(-4000, 0) };
    private readonly Image _preview = new() { Stretch = Stretch.Uniform };
    private readonly RadioButton _portrait = new() { Content = "縦", GroupName = "向き", IsChecked = true, Margin = new Thickness(0, 0, 20, 0) };
    private readonly RadioButton _landscape = new() { Content = "横", GroupName = "向き" };
    private readonly CheckBox _numbers = new() { Content = "ページ番号を表示", IsChecked = true };
    private readonly TextBlock _pages = new() { MinWidth = 72, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private readonly Button _back = MessageDialog.CreateButton("◀", false, false);
    private readonly Button _next = MessageDialog.CreateButton("▶", false, false);
    private readonly Button _print = MessageDialog.CreateButton("印刷…", true, false);
    private readonly Button _save = MessageDialog.CreateButton("PDFとして保存…", false, false);
    private readonly Button _cancel = MessageDialog.CreateButton("キャンセル", false, true);
    private readonly string _folder = Directory.CreateTempSubdirectory("kinoko-print-").FullName;
    private int _page = 1;
    private int _count;
    private bool _isStale;
    private bool _isWorking;
    private bool _isClosed;

    public PrintDialog(string name, string? directory, PageSetting? setting, Func<PrintLayout, Task<string>> render)
    {
        (_name, _directory, _setting, _render) = (Path.GetFileNameWithoutExtension(name), directory, setting, render);
        if (setting?.Landscape == true) _landscape.IsChecked = true;
        MessageDialog.Prepare(this, "印刷プレビュー");
        SizeToContent = SizeToContent.Manual;
        (Width, Height, MinWidth, MinHeight, CanResize) = (860, 700, 640, 480, true);
        AutomationProperties.SetName(_back, "前のページ");
        AutomationProperties.SetName(_next, "次のページ");
        AutomationProperties.SetName(_preview, "仕上がりの表示");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);

        var heading = new TextBlock { Text = $"{name} の印刷", FontSize = 17, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(24, 18, 24, 10) };
        var note = new TextBlock { Text = "プリンター、部数、ページの範囲は、「印刷…」を押した後の画面で選びます。", TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new Thickness(0, 20, 0, 0) };
        note.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Muted"));
        var side = new StackPanel
        {
            Width = 220,
            Margin = new Thickness(24, 8, 16, 16),
            Children =
            {
                new TextBlock { Text = setting is null ? "用紙の向き（A4）" : $"用紙の向き（{setting.Paper}・文書の設定）", Margin = new Thickness(0, 0, 0, 6) },
                new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14), Children = { _portrait, _landscape } },
                _numbers,
                note,
                _status
            }
        };
        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8), Children = { _back, _pages, _next } };
        var frame = new Border { Child = _preview, Padding = new Thickness(14), Margin = new Thickness(0, 0, 24, 8) };
        frame.Bind(Border.BackgroundProperty, this.GetResourceObservable("Panel"));
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(24, 8, 24, 16), Children = { _print, _save, _cancel } };
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(side, Dock.Left);
        DockPanel.SetDock(pager, Dock.Top);
        Content = new Panel { Children = { _document, new DockPanel { Children = { heading, buttons, side, pager, frame } } } };

        _back.Click += (_, _) => ShowPage(_page - 1);
        _next.Click += (_, _) => ShowPage(_page + 1);
        _print.Click += async (_, _) => await OutputAsync(PrintAsync);
        _save.Click += async (_, _) => await OutputAsync(SavePdfAsync);
        _cancel.Click += (_, _) => Close();
        _portrait.IsCheckedChanged += async (_, _) => await RefreshAsync();
        _numbers.IsCheckedChanged += async (_, _) => await RefreshAsync();
        Opened += async (_, _) =>
        {
            _cancel.Focus();
            await RefreshAsync();
        };
        // 出力の途中で閉じると、使っているPDFを消してしまう。
        Closing += (_, e) => e.Cancel = !_cancel.IsEnabled;
        Closed += (_, _) =>
        {
            _isClosed = true;
            if (!_isWorking) DeleteFolder();
        };
        UpdateState();
    }

    private PrintLayout Layout => new(_landscape.IsChecked == true, _numbers.IsChecked == true, _setting);
    private string PdfPath => Path.Combine(_folder, "document.pdf");
    private nint NativeWindow => ((IMacOSTopLevelPlatformHandle)TryGetPlatformHandle()!).NSWindow;

    // 変換は同時に1件しか行えないため、処理中の変更は終わってからまとめて反映する。
    private async Task RefreshAsync()
    {
        _isStale = true;
        if (_isWorking) return;
        _isWorking = true;
        string? problem = null;
        UpdateState("プレビューを作成しています…");
        try
        {
            while (_isStale && !_isClosed)
            {
                _isStale = false;
                var layout = Layout;
                _document.Width = PdfPrinter.GetContentWidth(layout);
                var html = await _render(layout);
                if (_isClosed) return;
                await _document.DisplayAsync(html, 0);
                await _document.PrepareTablesAsync(PdfPrinter.GetContentHeight(layout));
                if (_isClosed) return;
                await PdfPrinter.CreateAsync(_document, NativeWindow, layout, PdfPath);
                _count = PdfPrinter.CountPages(PdfPath);
            }
            if (!_isClosed) ShowPage(_page);
        }
        catch (Exception ex) when (IsOutputError(ex))
        {
            (_count, _preview.Source) = (0, null);
            problem = "プレビューを作成できませんでした。" + ex.Message;
        }
        finally
        {
            _isWorking = false;
            if (_isClosed) DeleteFolder();
            else UpdateState(problem);
        }
    }

    private void ShowPage(int page)
    {
        if (_count == 0) return;
        _page = Math.Clamp(page, 1, _count);
        // ウインドウを広げても文字が読めるよう、十分に細かい画像にする。
        var previous = _preview.Source as Bitmap;
        _preview.Source = PdfPrinter.DrawPage(PdfPath, _page, 1400);
        previous?.Dispose();
        UpdateState();
    }

    private void UpdateState(string? status = null)
    {
        _pages.Text = _count == 0 ? "" : $"{_page} / {_count}";
        _back.IsEnabled = !_isWorking && _page > 1;
        _next.IsEnabled = !_isWorking && _page < _count;
        _print.IsEnabled = _save.IsEnabled = !_isWorking && _count > 0;
        _status.Text = status;
    }

    private async Task OutputAsync(Func<Task<bool>> output)
    {
        if (_isWorking || _count == 0) return;
        _isWorking = true;
        _cancel.IsEnabled = _portrait.IsEnabled = _landscape.IsEnabled = _numbers.IsEnabled = false;
        UpdateState();
        bool done = false;
        try
        {
            done = await output();
        }
        catch (Exception ex) when (IsOutputError(ex))
        {
            await MessageDialog.ShowAsync(this, "印刷", "出力できません", ex.Message, ["プレビューに戻る"]);
        }
        finally
        {
            _isWorking = false;
            _cancel.IsEnabled = _portrait.IsEnabled = _landscape.IsEnabled = _numbers.IsEnabled = true;
            UpdateState();
        }
        if (done) Close();
    }

    private Task<bool> PrintAsync() => PdfPrinter.PrintAsync(PdfPath, NativeWindow, Layout, _name);

    private async Task<bool> SavePdfAsync()
    {
        while (await ChoosePathAsync() is { } path)
        {
            while (true)
            {
                try
                {
                    WritePdf(path);
                    return true;
                }
                catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
                {
                    int choice = await MessageDialog.ShowAsync(this, "PDFの保存", "PDFを保存できません", $"{Path.GetFileName(path)}\n\n{DocumentWorkflow.Describe(ex)}",
                        ["保存先を変更", "再試行", "プレビューに戻る"]);
                    if (choice == 2) return false;
                    if (choice == 0) break;
                }
            }
        }
        return false;
    }

    private async Task<string?> ChoosePathAsync()
    {
        var folder = _directory is null ? null : await StorageProvider.TryGetFolderFromPathAsync(_directory);
        while (true)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = "PDFを保存",
                FileTypeChoices = [PdfFiles],
                DefaultExtension = "pdf",
                SuggestedFileName = _name + ".pdf",
                SuggestedStartLocation = folder
            });
            if (file?.TryGetLocalPath() is not { } path) return null;
            // 誤って元のMarkdownをPDFで上書きしないよう、拡張子を限る。
            if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return path;
            await MessageDialog.ShowAsync(this, "PDFを保存", "PDFとして保存できない名前です", "ファイル名の末尾を .pdf にしてください。", ["選び直す"]);
        }
    }

    // 途中で失敗しても、同名の既存PDFを壊さないようにする。
    private void WritePdf(string path)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".kinoko-{Guid.NewGuid():N}.tmp");
        try
        {
            File.Copy(PdfPath, temporary);
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    // 文書の内容を含むため、使い終えたらすぐに消す。
    private void DeleteFolder()
    {
        try
        {
            Directory.Delete(_folder, true);
        }
        catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
        {
            System.Diagnostics.Trace.TraceWarning("印刷用のファイルを削除できません: " + ex.GetType().Name);
        }
    }

    private static bool IsOutputError(Exception ex) => ex is InvalidOperationException or TimeoutException || DocumentWorkflow.IsFileError(ex);
}
