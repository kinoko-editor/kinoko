using System.IO;
using System.Text;
using Microsoft.Win32;
using Sumi.Markdown;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sumi.App;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _model = new();
    private bool _dark;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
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
        Closing += (_, e) => e.Cancel = _model.Tabs.Any(tab => tab.IsDirty) &&
            MessageBox.Show(this, "保存機能は準備中です。未保存の変更をすべて破棄して終了しますか？",
                "未保存の文書", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes;
        Closed += (_, _) =>
        {
            _editor?.Dispose();
            _viewer?.Dispose();
        };

        ApplyPalette();
        SystemParameters.StaticPropertyChanged += OnSystemSettingChanged;
        Closed += (_, _) => SystemParameters.StaticPropertyChanged -= OnSystemSettingChanged;
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool compact = e.NewSize.Width < 1200;
        Tabs.MaxWidth = Math.Max(0, e.NewSize.Width - 142);
        Overflow.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(OutlinePane, compact ? 2 : 1);
    }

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
        CompositionNotice.Visibility = pending is null ? Visibility.Collapsed : Visibility.Visible;
        CompositionMessage.Text = pending is { } value
            ? $"変換を確定または取り消すと、{value.Mode}に切り替わります。" : "";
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
            if (active || _pendingMode is not { } pending) return;
            SetPendingMode(null);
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
            document.UpdateSource(source);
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
            _editor.Execute(action, action == "paste" ? Clipboard.GetText() : null);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            MessageBox.Show(this, ex.Message, "クリップボードを利用できませんでした");
        }
    }

    private MarkdownViewer? _viewer;
    private int _revision;

    private async void OpenDocument(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Markdown|*.md;*.markdown" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            var source = await File.ReadAllTextAsync(dialog.FileName, new UTF8Encoding(false, true));
            var tab = new DocumentTab(Path.GetFileName(dialog.FileName))
            {
                Source = source,
                FilePath = dialog.FileName,
                Mode = "閲覧"
            };
            _model.Tabs.Add(tab);
            Tabs.SelectedItem = tab;
            Tabs.ScrollIntoView(tab);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            MessageBox.Show(this, ex.Message, "文書を開けませんでした");
        }
    }

    private async void RefreshPreview()
    {
        int revision = ++_revision;
        var position = Tabs.SelectedItem is DocumentTab ? CapturePositionAsync() : Task.CompletedTask;
        PreviewHost.Visibility = Visibility.Collapsed;
        EditingNotice.SetCurrentValue(VisibilityProperty, Tabs.HasItems ? Visibility.Visible : Visibility.Collapsed);
        SourceHost.Visibility = Visibility.Collapsed;
        if (Tabs.SelectedItem is not DocumentTab tab) return;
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

                _editor.ShowTab(tab, _dark);
                (_shown, _shownInViewer) = (tab, false);
                _editor.Focus();
            }
            catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException
                or System.Runtime.InteropServices.COMException or Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
            {
                if (revision != _revision || !IsLoaded) return;
                SourceHost.Visibility = Visibility.Collapsed;
                MessageBox.Show(this, ex.Message, "編集画面を開始できませんでした");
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
            string html = await Task.Run(() => MarkdownPreview.Render(source, Path.GetDirectoryName(tab.FilePath), dark, includeLines: true));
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
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or ArgumentException
            or System.Runtime.InteropServices.COMException or Microsoft.Web.WebView2.Core.WebView2RuntimeNotFoundException)
        {
            if (revision != _revision || !IsLoaded) return;
            PreviewHost.Content = null;
            _shown = null;
            _viewer?.Dispose();
            _viewer = null;
            MessageBox.Show(this, ex.Message, "閲覧画面を表示できませんでした");
        }
    }

    private void NewTab(object sender, RoutedEventArgs e)
    {
        Tabs.SelectedItem = _model.AddTab();
        Tabs.ScrollIntoView(Tabs.SelectedItem);
    }

    private void CloseTab(object sender, RoutedEventArgs e)
    {
        var tab = (sender as Button)?.DataContext as DocumentTab ?? Tabs.SelectedItem as DocumentTab;
        if (tab is null) return;

        if (tab.IsDirty && MessageBox.Show(this, $"{tab.Name} の変更を破棄して閉じますか？ 保存は現在未実装です。",
            "未保存の文書", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return;
        _editor?.ReleaseTab(tab);
        int index = Tabs.SelectedIndex;
        _model.Tabs.Remove(tab);
        if (_model.Tabs.Count == 0)
        {
            Outline.IsChecked = false;
            return;
        }
        if (Tabs.SelectedIndex < 0)
            Tabs.SelectedIndex = Math.Min(index, _model.Tabs.Count - 1);
        Tabs.ScrollIntoView(Tabs.SelectedItem);
    }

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
    private void ExitApp(object sender, RoutedEventArgs e) => Close();

    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        if (SystemParameters.HighContrast) return;
        _dark = !_dark;
        RefreshPreview();
        ApplyPalette();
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
