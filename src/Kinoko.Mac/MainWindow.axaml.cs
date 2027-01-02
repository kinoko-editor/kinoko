using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Kinoko.Core;

namespace Kinoko.Mac;

public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _model = new();
    private (DocumentTab Tab, string Mode)? _pendingMode;
    private bool _isUpdating;
    private int _revision;
    private int _collection;

    // 表示中の文書と、それが閲覧画面かどうか。位置を次の画面へ引き継ぐために使う。
    private DocumentTab? _shown;
    private bool _shownInViewer;

    public MainWindow()
    {
        InitializeComponent();
        _workflow = new DocumentWorkflow(this, new Kinoko.Markdown.KinokoMarkup());
        _diagrams = new DiagramRenderer(DiagramHost);
        DataContext = _model;
        Editor.Edited += (id, source) =>
        {
            if (_model.Tabs.FirstOrDefault(tab => tab.Id == id) is not { } tab) return;
            tab.Document.Update(source);
            if (tab == SelectedTab) ScheduleTools();
        };
        _model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.Zoom)) Viewer.Zoom = Editor.Zoom = _model.Zoom / 100.0;
        };
        Editor.CompositionChanged += OnCompositionChanged;
        ActualThemeVariantChanged += (_, _) => _ = RefreshAsync();
        SizeChanged += (_, e) =>
        {
            Tabs.MaxWidth = Math.Max(0, e.NewSize.Width - 142);
            UpdateToolbar(SelectedTab);
        };
        Tabs.AddHandler(ScrollViewer.ScrollChangedEvent, (_, _) => UpdateArrows());
        foreach (var arrow in new[] { PreviousTabs, FollowingTabs })
            arrow.AddHandler(PointerReleasedEvent, ListTabs, RoutingStrategies.Tunnel);
        Closing += OnClosing;
        InitializeSearch();
        InitializeRequests();
        UpdateControls();
    }

    /// <summary>選択中のタブ、表示、タブの数が変わったことを、メニューへ知らせる。</summary>
    public event Action? StateChanged;

    public string[] Modes => _model.Modes;
    public int TabCount => _model.Tabs.Count;
    public DocumentTab? SelectedTab => Tabs.SelectedItem as DocumentTab;

    public void CreateTab() => AddTab(_model.CreateTab());
    public void CreateKinokoTab() => AddTab(_model.CreateTab(DocumentFormat.Kinoko));

    public void AddTab(DocumentTab tab)
    {
        tab.Document.Reloaded += () =>
        {
            // 識別子を替え、再読込前の画面から遅れて届く変更と古い履歴を引き継がない。
            _ = Editor.CloseAsync(tab);
            tab.RenewId();
            if (SelectedTab == tab) _ = RefreshAsync();
        };
        _model.Tabs.Add(tab);
        Tabs.SelectedItem = tab;
        Tabs.ScrollIntoView(tab);
    }

    public void SelectNextTab()
    {
        if (_model.Tabs.Count < 2) return;
        Tabs.SelectedIndex = (Tabs.SelectedIndex + 1) % _model.Tabs.Count;
        Tabs.ScrollIntoView(Tabs.SelectedIndex);
    }

    /// <summary>表示を切り替える。変換中は、確定または取り消しまで保留する。</summary>
    public void RequestMode(string mode)
    {
        if (SelectedTab is not { } tab) return;
        SetPendingMode(Editor.IsComposing && tab.Mode != mode ? (tab, mode) : null);
        if (_pendingMode is null && tab.Mode != mode)
        {
            tab.Mode = mode;
            _ = RefreshAsync();
        }
        UpdateControls();
    }

    public void Execute(string action)
    {
        if (FocusManager?.GetFocusedElement() is TextBox input)
        {
            if (action == "undo") input.Undo();
            else input.Redo();
        }
        else if (SelectedTab is { Mode: not "閲覧" })
        {
            _ = Editor.SendAsync(new { action });
        }
    }

    /// <summary>コピーや貼り付けを、カーソルがある検索欄か、表示中の文書で行う。</summary>
    public void UseClipboard(Action<TextBox> useText, Action<NativeWebViewCommandManager> action)
    {
        if (FocusManager?.GetFocusedElement() is TextBox input)
        {
            useText(input);
            return;
        }
        if (_shown is null) return;
        WebPane pane = _shownInViewer ? Viewer : Editor;
        if (pane.TryGetCommandManager() is { } commands) action(commands);
    }

    /// <summary>ウインドウを閉じた後に、Dockから開き直す。</summary>
    public void Reopen()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    public async Task ShowVersionAsync()
    {
        Reopen();
        await MessageDialog.ShowAsync(this, "バージョン情報", "Kinoko Editor - キノコエディタ",
            $"バージョン {typeof(MainWindow).Assembly.GetName().Version!.ToString(3)}\n\nCopyright (c) 2026 kinoko-editor\nMIT Licenseで公開しています。\n\n使用している部品のライセンスは、アプリの中の「licenses」フォルダーにあります。Finderでアプリを右クリックし、「パッケージの内容を表示」から「Contents」「Resources」の順に開くと確認できます。",
            ["閉じる"]);
        ScheduleRequestedFiles();
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // アプリの終了は、App側で確認を済ませている。
        if (e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
        // macOSの慣習に合わせ、ウインドウだけを隠してアプリは残す。
        e.Cancel = true;
        Dispatcher.UIThread.Post(async () =>
        {
            await MainMenu.WaitForHighlightAsync();
            if (await CloseAllTabsAsync()) Hide();
        });
    }

    private void OnNewClick(object? sender, RoutedEventArgs e) => CreateTab();

    private async void OnCloseTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: DocumentTab tab }) await CloseTabsAsync([tab]);
    }

    private void OnTabChanged(object? sender, SelectionChangedEventArgs e)
    {
        // 見出しなど、内側の部品から届いた通知は対象にしない。
        if (e.Source != Tabs) return;
        SetPendingMode(null);
        UpdateControls();
        _ = RefreshAsync();
    }

    private void OnModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_isUpdating && Mode.SelectedItem is string mode) RequestMode(mode);
    }

    private void UpdateControls()
    {
        var tab = SelectedTab;
        _isUpdating = true;
        try
        {
            Mode.SelectedItem = tab?.Mode;
        }
        finally
        {
            _isUpdating = false;
        }
        ModeName.Text = tab?.Mode;
        StatusBar.DataContext = tab;
        Mode.IsVisible = StatusBar.IsVisible = TabBar.IsVisible = tab is not null;
        EmptyNotice.IsVisible = tab is null;
        UpdateToolbar(tab);
        StateChanged?.Invoke();
    }

    private void OnCompositionChanged(bool isComposing)
    {
        _beforeComposition = isComposing && SelectedTab is { } composed ? (composed, composed.Source) : null;
        if (isComposing) return;
        ScheduleTools();
        ScheduleRequestedFiles();
        var pending = _pendingMode;
        SetPendingMode(null);
        if (pending is not { } request) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (!Editor.IsComposing && SelectedTab == request.Tab) RequestMode(request.Mode);
        });
    }

    private void SetPendingMode((DocumentTab Tab, string Mode)? pending)
    {
        _pendingMode = pending;
        if (pending is { } request) ShowCompositionNotice($"変換を確定または取り消すと、{request.Mode}に切り替わります。");
        else CompositionNotice.IsVisible = false;
    }

    private void ShowCompositionNotice(string message)
    {
        CompositionNotice.IsVisible = true;
        CancelSwitch.IsVisible = _pendingMode is not null;
        CompositionMessage.Text = message;
    }

    private void OnCancelSwitch(object? sender, RoutedEventArgs e) => SetPendingMode(null);

    // 表示を終える画面の位置を、次に開く画面へ引き継ぐ。
    private async Task CapturePositionAsync()
    {
        if (_shown is not { } tab) return;
        if (_shownInViewer) tab.TopLine = await Viewer.GetPositionAsync();
        else if (await Editor.GetPositionAsync() is { } position && position.Id == tab.Id) tab.TopLine = position.Line;
    }

    private async Task TryCaptureAsync()
    {
        try
        {
            await CapturePositionAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException)
        {
            // 画面が応答しなくても、受信済みの内容で続けられるようにする。
            Trace.TraceWarning("表示中の画面から応答がありません: " + ex.GetType().Name);
        }
    }

    private async Task RefreshAsync()
    {
        int revision = ++_revision;
        await TryCaptureAsync();
        if (revision != _revision) return;
        if (SelectedTab is not { } tab)
        {
            Viewer.IsVisible = Editor.IsVisible = false;
            HideSearch();
            Outline.IsChecked = false;
            return;
        }
        bool viewing = tab.Mode == "閲覧";
        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        try
        {
            // 読み込みが終わるまでは位置を取得せず、保持している行を使う。
            _shown = null;
            Viewer.IsVisible = viewing;
            Editor.IsVisible = !viewing;
            if (viewing) await ShowViewerAsync(tab, dark, revision);
            else await ShowEditorAsync(tab, dark, revision);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            if (revision != _revision) return;
            Viewer.IsVisible = Editor.IsVisible = false;
            await MessageDialog.ShowAsync(this, "表示エラー", $"{tab.Mode}の画面を表示できませんでした", ex.Message, ["閉じる"]);
            ScheduleRequestedFiles();
        }
    }

    private async Task ShowViewerAsync(DocumentTab tab, bool dark, int revision)
    {
        string source = tab.Source;
        var directory = Path.GetDirectoryName(tab.FilePath);
        var html = await RenderAsync(source, directory, dark, tab.Document.Format);
        if (revision != _revision) return;
        await Viewer.DisplayAsync(html, tab.TopLine);
        if (revision != _revision) return;
        (_shown, _shownInViewer) = (tab, true);
        await RefreshToolsAsync();
        if (revision != _revision) return;
        await Editor.ReleaseRichAsync();
        _ = CollectEditorAsync();
    }

    private async Task ShowEditorAsync(DocumentTab tab, bool dark, int revision)
    {
        await Editor.StartAsync();
        if (revision != _revision) return;
        await Editor.ShowAsync(tab, dark, _spacing);
        if (revision != _revision) return;
        (_shown, _shownInViewer) = (tab, false);
        if (!SearchPanel.IsKeyboardFocusWithin) Editor.Focus();
        await RefreshToolsAsync();
        if (revision != _revision) return;
        // 入力できるようになった後に、表示していない画面の中身を手放す。
        if (tab.Mode == "ソース編集") await Editor.ReleaseRichAsync();
        if (revision != _revision) return;
        await Viewer.ReleaseAsync();
        _ = CollectEditorAsync();
    }

    /// <summary>表示と入力の準備が終わってから、編集画面が使い終えたデータを回収させる。</summary>
    private async Task CollectEditorAsync()
    {
        int request = ++_collection;
        try
        {
            // 1回では新しいデータだけの回収で終わることがあるため、間隔をあけて繰り返す。
            for (int i = 0; i < 4; i++)
            {
                await Task.Delay(1000);
                if (request != _collection) return;
                if (!Editor.IsComposing) await Editor.CollectAsync();
            }
        }
        catch (InvalidOperationException ex)
        {
            Trace.TraceWarning("編集画面のデータを回収できません: " + ex.GetType().Name);
        }
    }

    private void UpdateArrows()
    {
        if (Tabs.Scroll is { } scroll)
            PreviousTabs.IsVisible = FollowingTabs.IsVisible = scroll.Extent.Width > scroll.Viewport.Width + 1;
    }

    private void OnScrollTabs(object? sender, RoutedEventArgs e)
    {
        if (Tabs.Scroll is not ScrollViewer viewer) return;
        if (sender == PreviousTabs) viewer.PageLeft();
        else viewer.PageRight();
    }

    private void ListTabs(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton != MouseButton.Right) return;
        var menu = new ContextMenu { Placement = PlacementMode.Bottom };
        foreach (var tab in _model.Tabs)
        {
            var item = new MenuItem { Header = new TextBlock { Text = tab.Name }, ToggleType = MenuItemToggleType.Radio, IsChecked = tab == SelectedTab };
            item.Click += (_, _) =>
            {
                Tabs.SelectedItem = tab;
                Tabs.ScrollIntoView(tab);
            };
            menu.Items.Add(item);
        }
        menu.Open((Control)sender!);
        e.Handled = true;
    }
}
