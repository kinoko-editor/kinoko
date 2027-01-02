using System.IO;
using System.Printing;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Microsoft.Win32;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.App;

/// <summary>整形結果を実際のPDFで確かめてから、印刷またはPDF保存を行う画面。配置はWindows 11の印刷画面に合わせる。</summary>
internal sealed partial class PrintDialog : Window
{
    private const string Page = "https://print.invalid/";
    private const string PdfChoice = "PDFとして保存";
    private const int MaxCopies = 99;
    private readonly string _name;
    private readonly string? _directory;
    private readonly PageSetting? _setting;
    private readonly Func<PrintLayout, Task<string>> _render;
    // 変換用の画面は文書のスクリプトと外部取得を禁じた閲覧画面と同じものを使う。
    private readonly MarkdownViewer _document = new() { Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly WebView2 _preview = new();
    private readonly ComboBox _target = CreateList();
    private readonly ComboBox _paper = CreateList("縦", "横");
    private readonly TextBox _copies = new() { Text = "1", Width = 120, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 5, 8, 5) };
    private readonly StackPanel _amount = new() { Orientation = Orientation.Horizontal };
    private readonly ComboBox _color = CreateList("カラー", "モノクロ");
    private readonly ComboBox _scope = CreateList("すべてのページ", "ページを指定");
    private readonly TextBox _range = new() { Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 5, 8, 5), ToolTip = "例: 1-3, 5" };
    private readonly TextBlock _rangeHint = new() { Text = "例: 1-3, 5", FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
    private readonly CheckBox _numbers = new() { Content = "ページ番号を表示", IsChecked = true };
    private readonly TextBlock _pages = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 72, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
    private readonly Button _back = ChoiceDialog.CreateButton("◀", false, false);
    private readonly Button _next = ChoiceDialog.CreateButton("▶", false, false);
    private readonly Button _output = ChoiceDialog.CreateButton("印刷", true, false);
    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private byte[] _pdf = [];
    private string? _selection = "";
    private int _page = 1;
    private string? _problem;
    private int _count;
    private int _total;
    private int _request;
    private bool _stale;
    private bool _working;
    private bool _closed;

    /// <summary>PDFの保存先を選ぶ処理。</summary>
    internal Func<string?> ChoosePath { get; set; }

    internal PrintDialog(Window owner, string name, string? directory, PageSetting? setting, Func<PrintLayout, Task<string>> render)
    {
        (_name, _directory, _setting, _render) = (Path.GetFileNameWithoutExtension(name), directory, setting, render);
        if (setting?.Landscape == true) _paper.SelectedIndex = 1;
        ChoosePath = ChoosePdfPath;
        ChoiceDialog.ApplyOwner(this, owner, "印刷プレビュー");
        // 選択欄や入力欄も、本体と同じWindows 11の部品で表示する。
#pragma warning disable WPF0001
        ThemeMode = owner.ThemeMode;
#pragma warning restore WPF0001
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        (Width, Height, MinWidth, MinHeight) = (960, 720, 640, 480);

        Title = $"{name} - 印刷";
        AutomationProperties.SetName(_back, "前のページ");
        AutomationProperties.SetName(_next, "次のページ");
        AutomationProperties.SetName(_preview, "印刷結果のプレビュー");
        AutomationProperties.SetName(_range, "印刷するページ");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _numbers.SetResourceReference(ForegroundProperty, "Ink");
        _rangeHint.SetResourceReference(ForegroundProperty, "Muted");
        _target.IsEnabled = false;

        _amount.Children.Add(_copies);
        _amount.Children.Add(CreateStep("−", "部数を減らす", -1));
        _amount.Children.Add(CreateStep("＋", "部数を増やす", 1));
        var pages = new StackPanel();
        pages.Children.Add(_scope);
        pages.Children.Add(_range);
        pages.Children.Add(_rangeHint);

        var side = new StackPanel { Margin = new Thickness(24, 4, 16, 16) };
        AddField(side, "プリンター", _target, _target);
        AddField(side, setting is null ? "印刷の向き" : $"印刷の向き（{setting.Paper}・文書の設定）", _paper, _paper);
        AddField(side, "印刷部数", _amount, _copies);
        AddField(side, "カラー モード", _color, _color);
        AddField(side, "ページ", pages, _scope);
        side.Children.Add(_numbers);
        side.Children.Add(_status);
        var settings = new ScrollViewer { Content = side, Width = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 8) };
        pager.Children.Add(_back);
        pager.Children.Add(_pages);
        pager.Children.Add(_next);
        var view = new Grid();
        view.Children.Add(_document);
        view.Children.Add(_preview);
        var frame = new Border { Child = view, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 24, 20) };
        frame.SetResourceReference(Border.BorderBrushProperty, "Muted");

        var cancel = ChoiceDialog.CreateButton("キャンセル", false, true);
        _output.Width = cancel.Width = 170;
        cancel.SetResourceReference(BackgroundProperty, "Paper");
        _output.SetResourceReference(BackgroundProperty, "Accent");
        _output.SetResourceReference(ForegroundProperty, "Paper");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(_output);
        buttons.Children.Add(cancel);
        var footer = new Border { Child = buttons, Padding = new Thickness(24, 16, 20, 16) };
        footer.SetResourceReference(Border.BackgroundProperty, "Panel");

        var heading = new TextBlock { Text = Title, FontSize = 17, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(24, 16, 24, 8) };
        var layout = new DockPanel();
        DockPanel.SetDock(footer, Dock.Bottom);
        DockPanel.SetDock(heading, Dock.Top);
        DockPanel.SetDock(settings, Dock.Left);
        DockPanel.SetDock(pager, Dock.Top);
        layout.Children.Add(footer);
        layout.Children.Add(heading);
        layout.Children.Add(settings);
        layout.Children.Add(pager);
        layout.Children.Add(frame);
        Content = layout;

        _back.Click += (_, _) => ShowPage(_page - 1);
        _next.Click += (_, _) => ShowPage(_page + 1);
        _output.Click += async (_, _) => await OutputAsync();
        _target.SelectionChanged += (_, _) => UpdateState();
        _copies.TextChanged += (_, _) => UpdateState();
        Loaded += async (_, _) =>
        {
            cancel.Focus();
            await Task.WhenAll(LoadPrintersAsync(), RefreshAsync());
        };
        _paper.SelectionChanged += async (_, _) => await RefreshAsync();
        _numbers.Click += async (_, _) => await RefreshAsync();
        _scope.SelectionChanged += async (_, _) =>
        {
            if (_scope.SelectedIndex == 1) _range.Focus();
            await RefreshAsync();
        };
        // 入力の途中で何度も作り直さないよう、少し待ってから反映する。
        _typing.Tick += async (_, _) =>
        {
            _typing.Stop();
            await RefreshAsync();
        };
        _range.TextChanged += (_, _) =>
        {
            _typing.Stop();
            _typing.Start();
            UpdateState();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _resize.Stop();
            _typing.Stop();
            _document.Dispose();
            _preview.Dispose();
        };
        _resize.Tick += (_, _) =>
        {
            _resize.Stop();
            if (!_working && !_closed) ShowPage(_page);
        };
        _preview.SizeChanged += (_, _) =>
        {
            _resize.Stop();
            _resize.Start();
        };
        UpdateState();
    }

    private static ComboBox CreateList(params string[] items) =>
        new() { ItemsSource = items, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(10, 6, 8, 6) };

    private static void AddField(Panel panel, string label, UIElement field, DependencyObject input)
    {
        AutomationProperties.SetName(input, label);
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6) });
        panel.Children.Add(new Border { Child = field, Margin = new Thickness(0, 0, 0, 16) });
    }

    private Button CreateStep(string text, string name, int step)
    {
        var button = ChoiceDialog.CreateButton(text, false, false);
        button.Click += (_, _) => _copies.Text = Math.Clamp((Copies ?? 1) + step, 1, MaxCopies).ToString();
        AutomationProperties.SetName(button, name);
        return button;
    }

    private int? Copies => int.TryParse(_copies.Text, out int count) && count is >= 1 and <= MaxCopies ? count : null;

    private bool IsPdf => _target.SelectedItem as string is null or PdfChoice;

    private PrintLayout Layout => new(_paper.SelectedIndex == 1, _numbers.IsChecked == true, _setting);

    private async Task LoadPrintersAsync()
    {
        var (names, selected) = await Task.Run(() =>
        {
            try
            {
                using var server = new LocalPrintServer();
                var queues = server.GetPrintQueues([EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections]);
                string? standard = null;
                try
                {
                    standard = server.DefaultPrintQueue?.FullName;
                }
                catch (PrintSystemException)
                {
                    // 通常使うプリンターが未設定でも、一覧からは選べるようにする。
                }
                return (queues.Select(q => q.FullName).Order().ToList(), standard);
            }
            catch (PrintSystemException)
            {
                return (new List<string>(), null);
            }
        });
        if (_closed) return;
        _target.ItemsSource = names.Append(PdfChoice).ToList();
        _target.SelectedItem = selected is not null && names.Contains(selected) ? selected : names.FirstOrDefault() ?? PdfChoice;
        _target.IsEnabled = true;
        UpdateState();
    }

    // 変換は同時に1件しか行えないため、処理中の変更は終わってからまとめて反映する。
    private async Task RefreshAsync()
    {
        _stale = true;
        if (_working) return;
        _working = true;
        UpdateState("プレビューを作成しています…");
        _problem = null;
        try
        {
            while (_stale && !_closed)
            {
                _stale = false;
                _selection = "";
                var layout = Layout;
                var html = await _render(layout);
                if (_closed) return;
                await _document.DisplayAsync(html);
                var pdf = await CreatePdfAsync(CreateSettings(layout));
                _total = CountPages(pdf);
                _selection = "";
                if (_scope.SelectedIndex == 1)
                {
                    _selection = Kinoko.Core.PageRange.Normalize(_range.Text, _total);
                    if (_selection is null)
                    {
                        (_pdf, _count) = ([], 0);
                        _problem = $"印刷するページを 1〜{_total} の範囲で指定してください。";
                        continue;
                    }
                    pdf = await CreatePdfAsync(CreateSettings(layout));
                }
                _problem = null;
                _pdf = pdf;
                _count = CountPages(pdf);
            }
            if (_closed) return;
            await InitializePreviewAsync();
            ShowPage(_page);
        }
        catch (Exception ex) when (IsOutputError(ex))
        {
            (_pdf, _count) = ([], 0);
            _problem = "プレビューを作成できませんでした。" + ex.Message;
        }
        finally
        {
            _working = false;
            if (!_closed) UpdateState();
        }
    }

    private async Task<byte[]> CreatePdfAsync(CoreWebView2PrintSettings settings)
    {
        using var stream = await _document.CoreWebView2.PrintToPdfStreamAsync(settings);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private CoreWebView2PrintSettings CreateSettings(PrintLayout layout)
    {
        var settings = _document.CoreWebView2.Environment.CreatePrintSettings();
        settings.Orientation = layout.Landscape ? CoreWebView2PrintOrientation.Landscape : CoreWebView2PrintOrientation.Portrait;
        var (width, height) = PageSetting.GetSize(layout.Paper);
        (settings.PageWidth, settings.PageHeight) = (width / 25.4, height / 25.4);
        var margin = layout.MarginMm;
        (settings.MarginTop, settings.MarginRight, settings.MarginBottom, settings.MarginLeft) = (margin[0] / 25.4, margin[1] / 25.4, margin[2] / 25.4, margin[3] / 25.4);
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        settings.PageRanges = _selection ?? "";
        return settings;
    }

    private async Task InitializePreviewAsync()
    {
        if (_preview.CoreWebView2 != null) return;
        await _preview.EnsureCoreWebView2Async(await WebData.CreateEnvironmentAsync());
        var core = _preview.CoreWebView2!;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
        core.Settings.IsReputationCheckingRequired = false;
        core.Settings.IsWebMessageEnabled = false;
        core.Settings.HiddenPdfToolbarItems = Enum.GetValues<CoreWebView2PdfToolbarItems>().Aggregate((all, item) => all | item);
        core.NavigationStarting += (_, e) => e.Cancel = !e.Uri.StartsWith(Page, StringComparison.Ordinal);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
        core.PermissionRequested += (_, e) => e.State = CoreWebView2PermissionState.Deny;
        core.AddWebResourceRequestedFilter("http*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, e) => e.Response = e.Request.Uri.StartsWith(Page, StringComparison.Ordinal)
            ? core.Environment.CreateWebResourceResponse(new MemoryStream(_pdf, false), 200, "OK",
                "Content-Type: application/pdf\r\nCache-Control: no-store")
            : core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
    }

    private void ShowPage(int page)
    {
        if (_count == 0) return;
        _page = Math.Clamp(page, 1, _count);
        // ページ全体が収まる倍率にする。上下の余白として20を除く。
        var paper = Layout.PaperMm;
        double height = paper.Height / 25.4 * 96, width = paper.Width / 25.4 * 96;
        int zoom = Math.Max(10, (int)(100 * Math.Min((_preview.ActualHeight - 20) / height, (_preview.ActualWidth - 30) / width)));
        _preview.CoreWebView2.Navigate($"{Page}{++_request}.pdf#page={_page}&toolbar=0&navpanes=0&zoom={zoom}");
        UpdateState();
    }

    private void UpdateState(string? status = null)
    {
        _pages.Text = _count == 0 ? "" : $"{_page} / {_count}";
        _back.IsEnabled = !_working && _page > 1;
        _next.IsEnabled = !_working && _page < _count;
        // PDFでは使わない項目を無効にして、出力に影響する設定だけを選べるようにする。
        _amount.IsEnabled = _color.IsEnabled = !IsPdf;
        _range.Visibility = _rangeHint.Visibility = _scope.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        _output.Content = IsPdf ? "保存" : "印刷";
        _output.IsEnabled = !_working && !_typing.IsEnabled && _count > 0 && _target.IsEnabled && (IsPdf || Copies is not null);
        if (!IsPdf && Copies is null) status ??= $"印刷部数を 1〜{MaxCopies} で指定してください。";
        _status.Text = status ?? _problem ?? "";
    }

    private async Task OutputAsync()
    {
        if (_working || _pdf.Length == 0) return;
        _working = true;
        UpdateState("出力しています…");
        bool done = false;
        try
        {
            done = IsPdf ? await SavePdfAsync() : await PrintAsync((string)_target.SelectedItem);
        }
        finally
        {
            _working = false;
            if (!_closed) UpdateState();
        }
        if (done && !_closed) Close();
        else if (_stale && !_closed) await RefreshAsync();
    }

    private async Task<bool> SavePdfAsync()
    {
        var path = ChoosePath();
        while (path != null)
        {
            try
            {
                await WritePdfAsync(path);
                return true;
            }
            catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
            {
                int choice = ChoiceDialog.Show(this, "PDFの保存", "PDFを保存できません", $"{Path.GetFileName(path)}\n\n{ex.Message}",
                    ["保存先を変更", "再試行", "プレビューに戻る"]);
                if (choice == 2) return false;
                if (choice == 0) path = ChoosePath();
            }
        }
        return false;
    }

    // 途中で失敗しても、同名の既存PDFを壊さないようにする。
    private async Task WritePdfAsync(string path)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".kinoko-{Guid.NewGuid():N}.tmp");
        try
        {
            await File.WriteAllBytesAsync(temporary, _pdf);
            File.Move(temporary, path, true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string? ChoosePdfPath()
    {
        var dialog = new SaveFileDialog
        {
            Title = "PDFを保存",
            Filter = "PDF (*.pdf)|*.pdf",
            DefaultExt = ".pdf",
            FileName = _name + ".pdf",
            InitialDirectory = _directory ?? ""
        };
        dialog.FileOk += (_, e) =>
        {
            // 誤って元のMarkdownをPDFで上書きしないよう、拡張子を限る。
            if (Path.GetExtension(dialog.FileName).Equals(".pdf", StringComparison.OrdinalIgnoreCase)) return;
            e.Cancel = true;
            MessageBox.Show(this, "ファイル名の末尾を .pdf にしてください。", "PDFを保存");
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    private async Task<bool> PrintAsync(string printer)
    {
        while (true)
        {
            string problem;
            try
            {
                var settings = CreateSettings(Layout);
                settings.PrinterName = printer;
                settings.Copies = Copies ?? 1;
                settings.ColorMode = _color.SelectedIndex == 1 ? CoreWebView2PrintColorMode.Grayscale : CoreWebView2PrintColorMode.Color;
                var status = await _document.CoreWebView2.PrintAsync(settings);
                if (status == CoreWebView2PrintStatus.Succeeded) return true;
                problem = status == CoreWebView2PrintStatus.PrinterUnavailable
                    ? "プリンターを使用できません。電源や接続を確認してください。" : "印刷中に問題が発生しました。";
            }
            catch (Exception ex) when (IsOutputError(ex))
            {
                problem = ex.Message;
            }
            if (_closed || ChoiceDialog.Show(this, "印刷", "印刷できません", $"{printer}\n\n{problem}", ["再試行", "プレビューに戻る"]) == 1) return false;
        }
    }

    private static bool IsOutputError(Exception ex) =>
        ex is InvalidOperationException or IOException or ArgumentException or COMException or WebView2RuntimeNotFoundException;

    private static int CountPages(byte[] pdf) => PageMark().Count(Encoding.Latin1.GetString(pdf));

    [GeneratedRegex(@"/Type\s*/Page\b")]
    private static partial Regex PageMark();
}
