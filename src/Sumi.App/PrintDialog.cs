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
using Sumi.Core;
using Sumi.Markdown;

namespace Sumi.App;

/// <summary>整形結果を実際のPDFで確かめてから、印刷またはPDF保存を行う画面。</summary>
internal sealed partial class PrintDialog : Window
{
    private const string Page = "https://print.invalid/";
    private const string PdfChoice = "PDF";
    private const double Margin16 = 16 / 25.4;
    private readonly string _name;
    private readonly string? _directory;
    private readonly Func<PrintLayout, string> _render;
    // 変換用の画面は文書のスクリプトと外部取得を禁じた閲覧画面と同じものを使う。
    private readonly MarkdownViewer _document = new() { Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly WebView2 _preview = new()
    {
        CreationProperties = new CoreWebView2CreationProperties
        {
            UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SumiEditor", "Preview")
        }
    };
    private readonly ComboBox _target = new() { IsEnabled = false, Margin = new Thickness(0, 4, 0, 16) };
    private readonly ComboBox _paper = new() { ItemsSource = new[] { "A4 縦", "A4 横" }, SelectedIndex = 0, Margin = new Thickness(0, 4, 0, 16) };
    private readonly CheckBox _numbers = new() { Content = "ページ番号を表示", IsChecked = true };
    private readonly TextBlock _pages = new() { VerticalAlignment = VerticalAlignment.Center, MinWidth = 72, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 16, 0, 0) };
    private readonly Button _back = ChoiceDialog.CreateButton("‹", false, false);
    private readonly Button _next = ChoiceDialog.CreateButton("›", false, false);
    private readonly Button _output = ChoiceDialog.CreateButton("印刷", true, false);
    private readonly DispatcherTimer _resize = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private byte[] _pdf = [];
    private int _page = 1;
    private int _count;
    private int _request;
    private bool _stale;
    private bool _working;
    private bool _closed;

    /// <summary>PDFの保存先を選ぶ処理。</summary>
    internal Func<string?> ChoosePath { get; set; }

    internal PrintDialog(Window owner, string name, string? directory, Func<PrintLayout, string> render)
    {
        (_name, _directory, _render) = (Path.GetFileNameWithoutExtension(name), directory, render);
        ChoosePath = ChoosePdfPath;
        ChoiceDialog.ApplyOwner(this, owner, "印刷プレビュー");
        SizeToContent = SizeToContent.Manual;
        ResizeMode = ResizeMode.CanResize;
        (Width, Height, MinWidth, MinHeight) = (960, 720, 640, 480);

        AutomationProperties.SetName(_target, "出力先");
        AutomationProperties.SetName(_paper, "用紙");
        AutomationProperties.SetName(_back, "前のページ");
        AutomationProperties.SetName(_next, "次のページ");
        AutomationProperties.SetName(_preview, "印刷結果のプレビュー");
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        _numbers.SetResourceReference(ForegroundProperty, "Ink");

        var side = new StackPanel { Width = 220, Margin = new Thickness(20, 16, 20, 16) };
        side.Children.Add(new TextBlock { Text = "出力先" });
        side.Children.Add(_target);
        side.Children.Add(new TextBlock { Text = "用紙" });
        side.Children.Add(_paper);
        side.Children.Add(_numbers);
        side.Children.Add(_status);
        var pager = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
        pager.Children.Add(_back);
        pager.Children.Add(_pages);
        pager.Children.Add(_next);
        var cancel = ChoiceDialog.CreateButton("キャンセル", false, true);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 8, 16, 12) };
        buttons.Children.Add(_output);
        buttons.Children.Add(cancel);
        var view = new Grid();
        view.Children.Add(_document);
        view.Children.Add(_preview);
        var layout = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(side, Dock.Right);
        DockPanel.SetDock(pager, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(side);
        layout.Children.Add(pager);
        layout.Children.Add(view);
        Content = layout;

        _back.Click += (_, _) => ShowPage(_page - 1);
        _next.Click += (_, _) => ShowPage(_page + 1);
        _output.Click += async (_, _) => await OutputAsync();
        _target.SelectionChanged += (_, _) => _output.Content = IsPdf ? "PDFを保存" : "印刷";
        Loaded += async (_, _) =>
        {
            cancel.Focus();
            await Task.WhenAll(LoadPrintersAsync(), RefreshAsync());
        };
        _paper.SelectionChanged += async (_, _) => await RefreshAsync();
        _numbers.Click += async (_, _) => await RefreshAsync();
        Closed += (_, _) =>
        {
            _closed = true;
            _resize.Stop();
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

    private bool IsPdf => _target.SelectedItem as string is null or PdfChoice;

    private PrintLayout Layout => new(_paper.SelectedIndex == 1, _numbers.IsChecked == true);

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
        string? problem = null;
        try
        {
            while (_stale && !_closed)
            {
                _stale = false;
                var layout = Layout;
                var html = await Task.Run(() => _render(layout));
                if (_closed) return;
                await _document.DisplayAsync(html);
                using var stream = await _document.CoreWebView2.PrintToPdfStreamAsync(CreateSettings(layout));
                using var buffer = new MemoryStream();
                await stream.CopyToAsync(buffer);
                _pdf = buffer.ToArray();
                _count = CountPages(_pdf);
            }
            if (_closed) return;
            await InitializePreviewAsync();
            ShowPage(_page);
        }
        catch (Exception ex) when (IsOutputError(ex))
        {
            (_pdf, _count) = ([], 0);
            problem = "プレビューを作成できませんでした。" + ex.Message;
        }
        finally
        {
            _working = false;
            if (!_closed) UpdateState(problem);
        }
    }

    private CoreWebView2PrintSettings CreateSettings(PrintLayout layout)
    {
        var settings = _document.CoreWebView2.Environment.CreatePrintSettings();
        settings.Orientation = layout.Landscape ? CoreWebView2PrintOrientation.Landscape : CoreWebView2PrintOrientation.Portrait;
        (settings.PageWidth, settings.PageHeight) = (210 / 25.4, 297 / 25.4);
        settings.MarginTop = settings.MarginBottom = settings.MarginLeft = settings.MarginRight = Margin16;
        settings.ShouldPrintBackgrounds = true;
        settings.ShouldPrintHeaderAndFooter = false;
        return settings;
    }

    private async Task InitializePreviewAsync()
    {
        if (_preview.CoreWebView2 != null) return;
        await _preview.EnsureCoreWebView2Async();
        var core = _preview.CoreWebView2!;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.AreHostObjectsAllowed = false;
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
        double height = (_paper.SelectedIndex == 1 ? 210 : 297) / 25.4 * 96, width = (_paper.SelectedIndex == 1 ? 297 : 210) / 25.4 * 96;
        int zoom = Math.Max(10, (int)(100 * Math.Min((_preview.ActualHeight - 20) / height, (_preview.ActualWidth - 30) / width)));
        _preview.CoreWebView2.Navigate($"{Page}{++_request}.pdf#page={_page}&toolbar=0&navpanes=0&zoom={zoom}");
        UpdateState();
    }

    private void UpdateState(string? status = null)
    {
        _pages.Text = _count == 0 ? "" : $"{_page} / {_count}";
        _back.IsEnabled = !_working && _page > 1;
        _next.IsEnabled = !_working && _page < _count;
        _output.IsEnabled = !_working && _count > 0 && _target.IsEnabled;
        _status.Text = status ?? "";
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
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".sumi-{Guid.NewGuid():N}.tmp");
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
