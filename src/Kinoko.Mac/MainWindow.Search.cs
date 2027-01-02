using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.Mac;

// 検索・置換と目次を扱う。照合はCoreで行い、本文の画面には表示だけを任せる。
public partial class MainWindow
{
    // 一致が非常に多い文書でも画面の応答を保つため、強調は現在位置の前後に限る。
    private const int MaxMarks = 2000;
    private readonly DispatcherTimer _textTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _headingTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private IReadOnlyList<SearchSegment> _segments = [];
    private IReadOnlyList<SearchMatch> _matches = [];
    private SearchQuery _query = new("", false, false);
    private int _matchIndex = -1;
    private int _searchRevision;
    private int _outlineRevision;

    private ISearchSurface? Surface => _shown is null ? null : _shownInViewer ? Viewer : Editor;
    private bool CanReplace => SelectedTab is { Mode: not "閲覧" };

    private void InitializeSearch()
    {
        _textTimer.Tick += async (_, _) =>
        {
            _textTimer.Stop();
            await RefreshToolsAsync();
        };
        _headingTimer.Tick += async (_, _) => await TrackHeadingAsync();
        Outline.IsCheckedChanged += async (_, _) =>
        {
            bool isOpen = OutlinePane.IsVisible = Outline.IsChecked == true;
            _headingTimer.IsEnabled = isOpen;
            StateChanged?.Invoke();
            if (isOpen) await UpdateOutlineAsync();
        };
        SearchBox.TextChanged += async (_, _) => await SearchAsync(true);
        MatchCase.IsCheckedChanged += async (_, _) => await SearchAsync(true);
        UseRegex.IsCheckedChanged += async (_, _) => await SearchAsync(true);
        // 検索欄にいる間は、「編集」メニューの対象を検索欄に切り替える。
        SearchPanel.GotFocus += (_, _) => StateChanged?.Invoke();
        SearchPanel.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => StateChanged?.Invoke());
    }

    // 入力のたびに全文を調べ直さず、少し止まったときに更新する。
    private void ScheduleTools()
    {
        _textTimer.Stop();
        _textTimer.Start();
    }

    private async Task RefreshToolsAsync()
    {
        await UpdateOutlineAsync();
        await SearchAsync(false);
    }

    public async Task ShowSearchAsync(bool replace)
    {
        if (SelectedTab is null) return;
        SearchPanel.IsVisible = true;
        if (replace) ReplaceToggle.IsChecked = true;
        FocusSearch();
        SearchBox.SelectAll();
        await SearchAsync(true);
    }

    private void FocusSearch()
    {
        if (TryGetPlatformHandle() is IMacOSTopLevelPlatformHandle handle) NativeApp.TakeKeyInput(handle.NSWindow, handle.NSView);
        SearchBox.Focus();
    }

    private async Task CloseSearchAsync()
    {
        if (!SearchPanel.IsVisible) return;
        var range = _matchIndex >= 0 ? ToRange(_matches[_matchIndex]) : null;
        HideSearch();
        await UseSurfaceAsync(async surface =>
        {
            ((Control)surface).Focus();
            await surface.LeaveSearchAsync(range);
        });
    }

    private void HideSearch()
    {
        _searchRevision++;
        SearchPanel.IsVisible = false;
        (_matches, _segments, _matchIndex) = ([], [], -1);
    }

    private async void OnSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            await CloseSearchAsync();
        }
        else if (e.Key == Key.Enter && SearchBox.IsFocused)
        {
            e.Handled = true;
            await MoveMatchAsync(e.KeyModifiers == KeyModifiers.Shift ? -1 : 1);
        }
    }

    private async void OnSearchClick(object? sender, RoutedEventArgs e) => await ShowSearchAsync(false);
    private async void OnReplaceClick(object? sender, RoutedEventArgs e) => await ShowSearchAsync(true);
    private async void OnCloseSearchClick(object? sender, RoutedEventArgs e) => await CloseSearchAsync();
    private async void OnPreviousMatchClick(object? sender, RoutedEventArgs e) => await MoveMatchAsync(-1);
    private async void OnNextMatchClick(object? sender, RoutedEventArgs e) => await MoveMatchAsync(1);

    private async Task MoveMatchAsync(int step)
    {
        if (_matches.Count == 0) return;
        _matchIndex = (_matchIndex + step + _matches.Count) % _matches.Count;
        await ShowMatchesAsync(true);
    }

    private async Task SearchAsync(bool scroll, (int Segment, int Offset)? origin = null)
    {
        int revision = ++_searchRevision;
        if (!SearchPanel.IsVisible || Editor.IsComposing || SelectedTab is not { } tab) return;
        await UseSurfaceAsync(async surface =>
        {
            SearchContent? content = null;
            // 表示を切り替えた直後は、画面側の文書が入れ替わるまで待つ。
            for (int i = 0; i < 20 && content is null; i++)
            {
                content = await surface.ReadSearchAsync();
                if (revision != _searchRevision) return;
                if (content?.Id is { } id && id != tab.Id) content = null;
                if (content is null) await Task.Delay(50);
            }
            if (content is null || revision != _searchRevision) return;

            var query = new SearchQuery(SearchBox.Text ?? "", MatchCase.IsChecked == true, UseRegex.IsChecked == true);
            IReadOnlyList<SearchMatch> matches = [];
            string? problem = null;
            try
            {
                matches = await Task.Run(() => DocumentSearch.Find(content.Segments, query));
            }
            catch (SearchException error)
            {
                problem = error.Message;
            }
            if (revision != _searchRevision) return;
            (_query, _matches, _segments) = (query, matches, content.Segments);
            var (segment, offset) = origin ?? (content.OriginSegment, content.OriginOffset);
            _matchIndex = DocumentSearch.FindIndex(matches, segment, offset);
            await ShowMatchesAsync(scroll, problem);
        });
    }

    private async Task ShowMatchesAsync(bool scroll, string? problem = null)
    {
        int revision = _searchRevision;
        SearchStatus.Text = problem ?? (_query.Text.Length == 0 ? "" : _matches.Count == 0 ? "一致なし" : $"{_matchIndex + 1} / {_matches.Count}");
        int excluded = _matches.Count(match => match.IsProtected);
        ReplaceStatus.Text = !CanReplace ? "閲覧中は置換できません" : excluded > 0 ? $"保護中の{excluded}件を除外" : "";
        ReplaceBox.IsEnabled = CanReplace;
        ReplaceAll.IsEnabled = CanReplace && excluded < _matches.Count;
        ReplaceOne.IsEnabled = CanReplace && _matchIndex >= 0 && !_matches[_matchIndex].IsProtected;

        int first = Math.Max(0, _matchIndex - MaxMarks / 2);
        var ranges = _matches.Skip(first).Take(MaxMarks).Select(ToRange).ToList();
        await UseSurfaceAsync(async surface =>
        {
            // 照合中に本文が変わった場合は、新しい内容で調べ直す。
            if (!await surface.MarkSearchAsync(ranges, _matchIndex - first, scroll) && revision == _searchRevision) ScheduleTools();
        });
    }

    private async void OnReplaceOneClick(object? sender, RoutedEventArgs e)
    {
        if (_matchIndex >= 0) await ReplaceAsync([_matches[_matchIndex]]);
    }

    private async void OnReplaceAllClick(object? sender, RoutedEventArgs e) => await ReplaceAsync([.. _matches.Where(match => !match.IsProtected)]);

    private async Task ReplaceAsync(IReadOnlyList<SearchMatch> targets)
    {
        if (IsBusy || !CanReplace || SelectedTab is not { } tab || targets.Count == 0) return;
        var edits = targets.Select(match => new SearchEdit(match.Segment, match.Start, match.Length, DocumentSearch.Expand(_query, match, ReplaceBox.Text ?? ""))).ToList();
        var changes = targets.Zip(edits, (match, edit) => DocumentSearch.Describe(_segments, match, edit.Text)).ToList();
        int excluded = targets.Count > 1 ? _matches.Count(match => match.IsProtected) : 0;
        if (await ReplaceDialog.ShowAsync(this, tab.Document.Name, changes, excluded))
            await UseSurfaceAsync(async _ =>
            {
                if (!await Editor.ReplaceAsync(edits))
                {
                    ReplaceStatus.Text = "本文が変わったため置換しませんでした。もう一度確認してください";
                    ScheduleTools();
                    return;
                }
                var last = edits[^1];
                await SearchAsync(true, targets.Count == 1 ? (last.Segment, last.Start + last.Text.Length) : null);
            });
        FocusSearch();
        ScheduleRequestedFiles();
    }

    public bool IsOutlineOpen => OutlinePane.IsVisible;

    public void ToggleOutline() => Outline.IsChecked = Outline.IsChecked != true;

    private async Task UpdateOutlineAsync()
    {
        int revision = ++_outlineRevision;
        if (Outline.IsChecked != true || Editor.IsComposing || SelectedTab is not { } tab) return;
        var source = tab.Source;
        var headings = await Task.Run(() => MarkdownOutline.GetHeadings(source));
        if (revision != _outlineRevision) return;
        if (Headings.ItemsSource is not List<HeadingItem> shown || !shown.Select(item => item.Heading).SequenceEqual(headings))
        {
            int top = headings.Count > 0 ? headings.Min(heading => heading.Level) : 1;
            Headings.ItemsSource = headings.Select(heading => new HeadingItem(heading, top)).ToList();
        }
        NoHeadings.IsVisible = headings.Count == 0;
        await TrackHeadingAsync();
    }

    // 現在表示している箇所の見出しを強調する。目次をキーで選んでいる間は動かさない。
    private async Task TrackHeadingAsync()
    {
        if (Headings.IsKeyboardFocusWithin || Headings.ItemsSource is not List<HeadingItem> headings || SelectedTab is not { } tab) return;
        await UseSurfaceAsync(async surface =>
        {
            double? line = surface == Viewer ? await Viewer.GetPositionAsync()
                : await Editor.GetPositionAsync() is { } position && position.Id == tab.Id ? position.Line : null;
            if (line is null || !ReferenceEquals(Headings.ItemsSource, headings) || Headings.IsKeyboardFocusWithin) return;
            var current = headings.LastOrDefault(item => item.Heading.Line <= line + 0.5);
            if (ReferenceEquals(Headings.SelectedItem, current)) return;
            Headings.SelectedItem = current;
            if (current is not null) Headings.ScrollIntoView(current);
        });
    }

    private async void OnHeadingTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is StyledElement { DataContext: HeadingItem item }) await GoToHeadingAsync(item);
    }

    private async void OnHeadingKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Headings.SelectedItem is not HeadingItem item) return;
        e.Handled = true;
        await GoToHeadingAsync(item);
    }

    private async Task GoToHeadingAsync(HeadingItem item)
    {
        if (Editor.IsComposing) return;
        await UseSurfaceAsync(async surface =>
        {
            ((Control)surface).Focus();
            await surface.GoToLineAsync(item.Heading.Line);
        });
        // 狭い画面では本文を広く使えるよう、移動後に閉じる。
        if (Overflow.IsVisible) Outline.IsChecked = false;
    }

    private async Task UseSurfaceAsync(Func<ISearchSurface, Task> action)
    {
        if (Surface is not { } surface) return;
        try
        {
            await action(surface);
        }
        catch (InvalidOperationException ex)
        {
            // 検索や目次が使えなくても、本文の編集と保存は続ける。
            Trace.TraceWarning("本文の画面を操作できません: " + ex.GetType().Name);
        }
    }

    private static SearchRange ToRange(SearchMatch match) => new(match.Segment, match.Start, match.Length);
}

/// <summary>目次の1行。最も大きい見出しを基準に字下げする。</summary>
public sealed record HeadingItem(MarkdownHeading Heading, int TopLevel)
{
    public Thickness Indent => new((Heading.Level - TopLevel) * 12, 0, 0, 0);
    public string Text => Heading.Text.Length > 0 ? Heading.Text : "（無題の見出し）";
}
