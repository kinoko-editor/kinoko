using System.IO;
using Kinoko.Core;
using Kinoko.Markdown;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media;

namespace Kinoko.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _model = new();
    private bool _dark;
    private SettingsFile? _settings;
    private AppSettings _saved = new();
    private DocumentSpacing _spacing = DocumentSpacing.Default;

    public MainWindow()
    {
        InitializeComponent();
        _workflow = new DocumentWorkflow(this, new KinokoMarkup());
        DataContext = _model;
        InitializeSearch();
        InitializeRequests();
        Mode.SelectionChanged += OnModeChanged;
        Tabs.SelectionChanged += (_, _) =>
        {
            SetPendingMode(null);
            if (Tabs.SelectedItem is DocumentTab selected)
                Mode.SetCurrentValue(ComboBox.SelectedItemProperty, selected.Mode);
            RefreshPreview();
        };
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Zoom) && _editor?.CoreWebView2 != null)
                _editor.ZoomFactor = _model.Zoom / 100.0;
            if (e.PropertyName == nameof(MainWindowViewModel.Zoom) && _viewer != null)
                _viewer.ZoomFactor = _model.Zoom / 100.0;
        };
        Closing += OnClosing;
        Application.Current.SessionEnding += OnSessionEnding;
        Closed += (_, _) => Application.Current.SessionEnding -= OnSessionEnding;
        Closed += (_, _) =>
        {
            CloseRecovery();
            _editor?.Dispose();
            _viewer?.Dispose();
            _diagrams.Dispose();
        };

        ApplyPalette();
        SystemParameters.StaticPropertyChanged += OnSystemSettingChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= OnSystemSettingChanged;
    }

    /// <summary>前回の設定を使う。配色などが途中で切り替わって見えないよう、画面を表示する前に呼ぶ。</summary>
    public void LoadSettings(string dataFolder)
    {
        _settings = new SettingsFile(Path.Combine(dataFolder, "settings.json"));
        _saved = _settings.Load();
        _dark = _saved.Dark;
        _spacing = DocumentSpacing.Create(_saved.Line, _saved.Gap, _saved.Justify);
        ApplyPalette();
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 1200;
        Tabs.MaxWidth = Math.Max(0, e.NewSize.Width - 142);
        Overflow.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly DiagramRenderer _diagrams = new();
    private SourceEditor? _editor;
    private bool _composing;
    private bool _restoringMode;
    private (DocumentTab Tab, string Mode)? _pendingMode;

    private void OnModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_restoringMode) return;
        if (Tabs.SelectedItem is DocumentTab selected && Mode.SelectedItem is string mode)
            selected.Mode = mode;
        if (_composing && Tabs.SelectedItem is DocumentTab tab && Mode.SelectedItem is string requested
            && e.RemovedItems.Count == 1 && e.RemovedItems[0] is string previous)
        {
            SetPendingMode((tab, requested));
            _restoringMode = true;
            try
            {
                tab.Mode = previous;
                Mode.SetCurrentValue(ComboBox.SelectedItemProperty, previous);
            }
            finally
            {
                _restoringMode = false;
            }
            return;
        }
        RefreshPreview();
    }

    private void SetPendingMode((DocumentTab Tab, string Mode)? pending)
    {
        _pendingMode = pending;
        if (pending is { } value)
            ShowCompositionNotice($"変換を確定または取り消すと、{value.Mode}に切り替わります。");
        else
            CompositionNotice.Visibility = Visibility.Collapsed;
    }

    private void ShowCompositionNotice(string message)
    {
        CompositionNotice.Visibility = Visibility.Visible;
        CancelSwitch.Visibility = _pendingMode is null ? Visibility.Collapsed : Visibility.Visible;
        CompositionMessage.Text = message;
    }

    private void CancelPendingMode(object sender, RoutedEventArgs e) => SetPendingMode(null);

    private DocumentTab? _shown;
    private bool _shownInViewer;

    // 表示を終える画面の位置を、次に開く画面へ引き継ぐ。
    private async Task CapturePositionAsync()
    {
        if (_shown is not { } tab) return;
        if (_shownInViewer)
        {
            if (_viewer?.CoreWebView2 != null) tab.TopLine = await _viewer.GetPositionAsync();
        }
        else if (_editor?.CoreWebView2 != null && await _editor.GetPositionAsync() is { } position && position.Id == tab.Id)
        {
            tab.TopLine = position.Line;
        }
    }

    private SourceEditor CreateEditor()
    {
        var editor = new SourceEditor();
        editor.CompositionChanged += active =>
        {
            _composing = active;
            _beforeComposition = active && Tabs.SelectedItem is DocumentTab composed ? (composed, composed.Source) : null;
            if (active) return;
            ScheduleTools();
            var requested = _pendingMode;
            SetPendingMode(null);
            ScheduleRequestedFiles();
            if (requested is not { } pending) return;
            Dispatcher.InvokeAsync(() =>
            {
                if (!_composing && Tabs.SelectedItem == pending.Tab)
                    Mode.SetCurrentValue(ComboBox.SelectedItemProperty, pending.Mode);
            });
        };
        editor.Edited += (id, source) =>
        {
            var document = _model.Tabs.FirstOrDefault(t => t.Id == id);
            if (document == null) return;
            document.Document.Update(source);
            if (Tabs.SelectedItem == document) ScheduleTools();
            if (Tabs.SelectedItem == document && Mode.SelectedItem as string == "閲覧")
                RefreshPreview();
        };
        editor.Shortcut += key => Dispatcher.InvokeAsync(() =>
        {
            if (!SourceHost.IsVisible) return;
            switch (key)
            {
                case "Digit1": case "Digit2": case "Digit3":
                    Mode.SetCurrentValue(ComboBox.SelectedItemProperty, _model.Modes[key[^1] - '1']);
                    break;
                case "KeyN": NewTab(this, new RoutedEventArgs()); break;
                case "KeyW": CloseTab(this, new RoutedEventArgs()); break;
                case "KeyO": OpenDocument(this, new RoutedEventArgs()); break;
                case "KeyF": ShowSearch(false); break;
                case "KeyH": ShowSearch(true); break;
                case "KeyP": PrintDocument(this, new RoutedEventArgs()); break;
                case "KeyS": SaveDocument(this, new RoutedEventArgs()); break;
                case "Shift+KeyS": SaveDocumentAs(this, new RoutedEventArgs()); break;
                case "Tab": NextTab(this, new RoutedEventArgs()); break;
            }
        });
        return editor;
    }

    private void FormatDocument(object sender, RoutedEventArgs e)
    {
        if (Mode.SelectedItem as string != "リッチ編集" || _editor?.CoreWebView2 == null) return;
        if (sender is FrameworkElement { Tag: string action }) _editor.Execute(action);
    }

    private void SourceCommand(object sender, RoutedEventArgs e)
    {
        if (_editor?.CoreWebView2 == null) return;
        var action = ((MenuItem)sender).InputGestureText switch
        {
            "Ctrl+Z" => "undo",
            "Ctrl+Y" => "redo",
            "Ctrl+C" => "copy",
            "Ctrl+V" => "paste",
            _ => throw new InvalidOperationException()
        };
        try
        {
            if (action == "paste" && !Clipboard.ContainsText()) return;
            if (action != "paste") _editor.Execute(action);
            // 表計算ソフトの書式は、専用の書式を使える文書だけで読み取る。
            else _editor.Execute(action, Clipboard.GetText(),
                Tabs.SelectedItem is DocumentTab { IsKinoko: true } && Clipboard.ContainsText(TextDataFormat.Html) ? Clipboard.GetText(TextDataFormat.Html) : null);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            MessageBox.Show(this, ex.Message, "クリップボードを利用できませんでした");
        }
    }

    private MarkdownViewer? _viewer;
    private int _revision;

    private async void RefreshPreview()
    {
        int revision = ++_revision;
        var position = Tabs.SelectedItem is DocumentTab ? CapturePositionAsync() : Task.CompletedTask;
        PreviewHost.Visibility = Visibility.Collapsed;
        EditingNotice.SetCurrentValue(VisibilityProperty, Tabs.HasItems ? Visibility.Visible : Visibility.Collapsed);
        SourceHost.Visibility = Visibility.Collapsed;
        if (Tabs.SelectedItem is not DocumentTab tab)
        {
            HideSearch();
            return;
        }
        if (Mode.SelectedItem as string is "ソース編集" or "リッチ編集")
        {
            try
            {
                EditingNotice.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
                _editor ??= CreateEditor();
                SourceHost.Content = _editor;
                SourceHost.Visibility = Visibility.Visible;
                await position;
                await _editor.InitializeEditorAsync();
                if (revision != _revision || !IsLoaded) return;
                _editor.ZoomFactor = _model.Zoom / 100.0;

                _editor.ShowTab(tab, _dark, _spacing);
                (_shown, _shownInViewer) = (tab, false);
                _viewer?.Release();
                ReleaseLargeText(tab);
                if (!SearchPanel.IsKeyboardFocusWithin) _editor.Focus();
                await RefreshToolsAsync();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException
                or System.Runtime.InteropServices.COMException or Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
            {
                if (revision != _revision || !IsLoaded) return;
                SourceHost.Visibility = Visibility.Collapsed;
                MessageBox.Show(this, WebData.Describe(ex), "編集画面を開始できませんでした");
            }
            return;
        }
        if (Mode.SelectedItem as string != "閲覧") return;

        EditingNotice.SetCurrentValue(VisibilityProperty, Visibility.Collapsed);
        try
        {
            await position;
            if (revision != _revision || !IsLoaded) return;
            var dark = _dark;
            string source = tab.Source;
            string html = await RenderAsync(source, Path.GetDirectoryName(tab.FilePath), dark, tab.Document.Format);
            if (revision != _revision || !IsLoaded) return;
            _viewer ??= new MarkdownViewer();
            PreviewHost.Content = _viewer;
            PreviewHost.Visibility = Visibility.Visible;
            // 読み込みが終わるまでは位置を取得せず、保持している行を使う。
            _shown = null;
            await _viewer.DisplayAsync(html, tab.TopLine);
            if (revision != _revision) return;
            _viewer.ZoomFactor = _model.Zoom / 100.0;
            (_shown, _shownInViewer) = (tab, true);
            await RefreshToolsAsync();
            ReleaseLargeText(tab);
            if (revision == _revision) await PrepareEditorAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException
            or System.Runtime.InteropServices.COMException or Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            if (revision != _revision || !IsLoaded) return;
            PreviewHost.Content = null;
            _shown = null;
            _viewer?.Dispose();
            _viewer = null;
            MessageBox.Show(this, WebData.Describe(ex), "閲覧画面を表示できませんでした");
        }
    }

    private async Task<string> RenderAsync(string source, string? directory, bool dark, DocumentFormat format, PrintLayout? print = null)
    {
        var spacing = _spacing;
        var codes = await Task.Run(() => MarkdownPreview.GetDiagrams(source));
        var diagrams = await _diagrams.RenderAsync(codes, dark);
        return await Task.Run(() => MarkdownPreview.Render(source, directory, dark, print is null, print, diagrams, spacing, format));
    }

    // 未保存の変更を含む現在の内容を、配色にかかわらず白背景で出力する。
    // 閲覧画面がキーを処理している間に開くと、印刷用の画面が応答を待ったまま止まるため、処理を抜けてから開く。
    private void PrintDocument(object sender, RoutedEventArgs e) => Dispatcher.InvokeAsync(() =>
    {
        if (_composing || Tabs.SelectedItem is not DocumentTab tab || OwnedWindows.OfType<PrintDialog>().Any()) return;
        string source = tab.Source;
        var directory = Path.GetDirectoryName(tab.FilePath);
        var format = tab.Document.Format;
        new PrintDialog(this, tab.Document.Name, directory, MarkdownPreview.GetPage(source, format),
            layout => RenderAsync(source, directory, false, format, layout)).ShowDialog();
    });

    // 大きな文書の受け渡しで使った文字列は、次の回収まで数十MB残り続ける。操作が落ち着いてから返す。
    private void ReleaseLargeText(DocumentTab tab)
    {
        if (tab.Source.Length < 200_000) return;
        Dispatcher.InvokeAsync(() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true), DispatcherPriority.ApplicationIdle);
    }

    // 初めて編集に切り替えるときに待たせないよう、閲覧の表示が済んでから編集画面を用意しておく。
    private async Task PrepareEditorAsync()
    {
        if (_editor != null) return;
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        if (_editor != null || !IsLoaded || SourceHost.Visibility == Visibility.Visible) return;
        try
        {
            _editor = CreateEditor();
            SourceHost.Content = _editor;
            SourceHost.Visibility = Visibility.Hidden;
            await _editor.InitializeEditorAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException
            or System.Runtime.InteropServices.COMException or Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            // 閲覧は続けられるため、案内は実際に編集へ切り替えたときに出す。
            System.Diagnostics.Trace.TraceWarning("編集画面を準備できません: " + ex.GetType().Name);
        }
    }

    private void NewTab(object sender, RoutedEventArgs e)
    {
        AddTab(_model.CreateTab());
    }

    private void NewKinokoTab(object sender, RoutedEventArgs e) => AddTab(_model.CreateTab(DocumentFormat.Kinoko));

    private void NextTab(object sender, RoutedEventArgs e)
    {
        if (_model.Tabs.Count < 2) return;
        Tabs.SelectedIndex = (Tabs.SelectedIndex + 1) % _model.Tabs.Count;
        Tabs.ScrollIntoView(Tabs.SelectedItem);
    }

    private ScrollViewer? _tabViewer;

    private void UpdateArrows(object sender, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer viewer) return;
        _tabViewer = viewer;
        var visibility = viewer.ScrollableWidth > 0 ? Visibility.Visible : Visibility.Collapsed;
        PreviousTabs.Visibility = FollowingTabs.Visibility = visibility;
    }

    private void ScrollTabs(object sender, RoutedEventArgs e)
    {
        if (_tabViewer is not { } viewer) return;
        if (sender == PreviousTabs)
            viewer.PageLeft();
        else
            viewer.PageRight();
    }

    private void ListTabs(object sender, MouseButtonEventArgs e)
    {
        var list = new ContextMenu { PlacementTarget = (Button)sender, FontSize = 12 };
        foreach (var tab in _model.Tabs)
        {
            var option = new MenuItem { Header = tab.Name, IsChecked = tab == Tabs.SelectedItem };
            option.Click += (_, _) =>
            {
                Tabs.SelectedItem = tab;
                Tabs.ScrollIntoView(tab);
            };
            list.Items.Add(option);
        }
        list.IsOpen = true;
        e.Handled = true;
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers == ModifierKeys.Alt && Tabs.SelectedItem != null)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key is >= Key.D1 and <= Key.D3)
            {
                Mode.SetCurrentValue(ComboBox.SelectedItemProperty, _model.Modes[key - Key.D1]);
                e.Handled = true;
            }
            return;
        }
        if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S)
        {
            SaveDocumentAs(sender, e);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        if (SourceHost.IsVisible && Mode.SelectedItem as string == "リッチ編集" &&
            e.Key is Key.Z or Key.Y && Keyboard.FocusedElement is not TextBox)
        {
            _editor?.Execute(e.Key == Key.Z ? "undo" : "redo");
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.O: OpenDocument(sender, e); break;
            case Key.S: SaveDocument(sender, e); break;
            case Key.F: ShowSearch(false); break;
            case Key.H: ShowSearch(true); break;
            case Key.P: PrintDocument(sender, e); break;
            case Key.N: NewTab(sender, e); break;
            case Key.W: CloseTab(sender, e); break;
            case Key.Tab: NextTab(sender, e); break;
            default: return;
        }
        e.Handled = true;
    }

    private void ChangeMode(object sender, RoutedEventArgs e) => Mode.SetCurrentValue(ComboBox.SelectedItemProperty, ((MenuItem)sender).Header);
    private void ToggleOutline(object sender, RoutedEventArgs e) => Outline.IsChecked = !Outline.IsChecked;
    private void ZoomIn(object sender, RoutedEventArgs e) => _model.Zoom += 10;
    private void ZoomOut(object sender, RoutedEventArgs e) => _model.Zoom -= 10;
    private async void OpenHelp(object sender, RoutedEventArgs e) =>
        await OpenFilesAsync([Path.Combine(AppContext.BaseDirectory, "help", "help.md")]);

    private void ShowVersion(object sender, RoutedEventArgs e) =>
        ChoiceDialog.Show(this, "バージョン情報", "Kinoko Editor - キノコエディタ",
            $"バージョン {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}\n\nCopyright (c) 2026 kinoko-editor\nMIT Licenseで公開しています。\n\n使用している部品のライセンスは、アプリと同じ場所にある「licenses」フォルダーで確認できます。",
            ["閉じる"]);

    private void ExitApp(object sender, RoutedEventArgs e) => Close();

    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        if (SystemParameters.HighContrast) return;
        _dark = !_dark;
        RefreshPreview();
        ApplyPalette();
        SaveSettings(_saved with { Dark = _dark });
    }

    private void OpenSpacing(object sender, RoutedEventArgs e)
    {
        if (_composing) return;
        var before = _spacing;
        new SpacingDialog(this, _spacing, ApplySpacing).ShowDialog();
        if (_spacing != before) SaveSettings(_saved with { Line = _spacing.Line, Gap = _spacing.Gap, Justify = _spacing.Justify });
    }

    // 表示中の画面だけを書き換える。もう一方の画面と印刷には、次に表示するときに反映する。
    private async void ApplySpacing(DocumentSpacing spacing)
    {
        if (spacing == _spacing) return;
        _spacing = spacing;
        try
        {
            if (_shown is null) return;
            if (_shownInViewer) await (_viewer?.SetSpacingAsync(spacing) ?? Task.CompletedTask);
            else await (_editor?.SetSpacingAsync(spacing) ?? Task.CompletedTask);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // 表示を反映できなくても、次に表示するときに新しい設定を使う。
            System.Diagnostics.Trace.TraceWarning("行間と間隔を反映できません: " + ex.GetType().Name);
        }
    }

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
            System.Diagnostics.Trace.TraceWarning("設定を保存できません: " + ex.GetType().Name);
        }
    }

    private void OnSystemSettingChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast) || SystemParameters.HighContrast)
            ApplyPalette();
    }

    private void ApplyPalette()
    {
        bool contrast = SystemParameters.HighContrast;
        Resources["DisabledOpacity"] = contrast ? 1.0 : 0.45;
        ThemeMenu.IsEnabled = !contrast;
        ThemeMenu.ToolTip = contrast ? "Windowsのコントラストテーマを使用中" : "配色切替";
        // WPFの実行時テーマ切替は評価用API。利用はこの画面内に限定する。
#pragma warning disable WPF0001
        ThemeMode = contrast ? ThemeMode.None : _dark ? ThemeMode.Dark : ThemeMode.Light;
#pragma warning restore WPF0001
        Resources["Hover"] = contrast ? SystemColors.HighlightBrush :
            new SolidColorBrush(_dark ? Color.FromRgb(40, 103, 99) : Color.FromRgb(165, 218, 207));
        Resources["HoverInk"] = contrast ? SystemColors.HighlightTextBrush :
            (_dark ? Brushes.White : Brushes.Black);
        Resources["MenuSurface"] = contrast ? SystemColors.MenuBrush : Brushes.Transparent;
        if (contrast)
        {
            Resources["Paper"] = SystemColors.WindowBrush;
            Resources["Panel"] = SystemColors.WindowBrush;
            Resources["Ink"] = SystemColors.WindowTextBrush;
            Resources["Accent"] = SystemColors.WindowTextBrush;
            Resources["Muted"] = SystemColors.WindowTextBrush;
            return;
        }
        Resources["Paper"] = new SolidColorBrush(_dark ? Color.FromRgb(30, 40, 44) : Colors.White);
        Resources["Muted"] = new SolidColorBrush(_dark ? Color.FromRgb(190, 208, 212) : Color.FromRgb(66, 87, 94));
        Resources["Panel"] = new SolidColorBrush(_dark ? Color.FromRgb(44, 56, 60) : Color.FromRgb(234, 243, 241));
        Resources["Ink"] = new SolidColorBrush(_dark ? Colors.WhiteSmoke : Color.FromRgb(23, 47, 54));
        Resources["Accent"] = new SolidColorBrush(_dark ? Colors.Turquoise : Color.FromRgb(0, 93, 84));
    }
}
