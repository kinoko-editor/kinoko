using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Kinoko.Core;
using Kinoko.Markdown;

namespace Kinoko.App;

// 検索・置換と目次を扱う。照合はCoreで行い、本文の画面には表示だけを任せる。
public partial class MainWindow
{
    // 一致が非常に多い文書でも画面の応答を保つため、強調は現在位置の前後に限る。
    private const int MaxMarks = 2000;
    private IReadOnlyList<SearchSegment> _segments = [];
    private IReadOnlyList<SearchMatch> _matches = [];
    private SearchQuery _query = new("", false, false);
    private int _matchIndex = -1;
    private int _searchRevision;
    private int _outlineRevision;
    private DispatcherTimer? _textTimer;
    private DispatcherTimer? _headingTimer;

    private ISearchSurface? Surface => SourceHost.IsVisible && _editor?.CoreWebView2 != null ? _editor
        : PreviewHost.IsVisible && _viewer?.CoreWebView2 != null ? _viewer : null;

    private bool CanReplace => Mode.SelectedItem as string != "閲覧";

    private void InitializeSearch()
    {
        _textTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _textTimer.Tick += async (_, _) =>
        {
            _textTimer.Stop();
            await RefreshToolsAsync();
        };
        _headingTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _headingTimer.Tick += async (_, _) => await TrackHeadingAsync();
        Outline.Checked += async (_, _) =>
        {
            _headingTimer.Start();
            await UpdateOutlineAsync();
        };
        Outline.Unchecked += (_, _) => _headingTimer.Stop();
        SearchBox.TextChanged += async (_, _) => await SearchAsync(true);
        MatchCase.Click += async (_, _) => await SearchAsync(true);
        UseRegex.Click += async (_, _) => await SearchAsync(true);
        Closed += (_, _) =>
        {
            _textTimer.Stop();
            _headingTimer.Stop();
        };
    }

    // 入力のたびに全文を調べ直さず、少し止まったときに更新する。
    private void ScheduleTools()
    {
        _textTimer?.Stop();
        _textTimer?.Start();
    }

    private async Task RefreshToolsAsync()
    {
        await UpdateOutlineAsync();
        await SearchAsync(false);
    }

    private void OpenSearch(object sender, RoutedEventArgs e) => ShowSearch(false);
    private void OpenReplace(object sender, RoutedEventArgs e) => ShowSearch(true);

    private async void ShowSearch(bool replace)
    {
        if (!Tabs.HasItems) return;
        SearchPanel.Visibility = Visibility.Visible;
        if (replace) ReplaceToggle.IsChecked = true;
        SearchBox.Focus();
        SearchBox.SelectAll();
        await SearchAsync(true);
    }

    private async void CloseSearch(object sender, RoutedEventArgs e)
    {
        if (SearchPanel.Visibility != Visibility.Visible) return;
        var range = _matchIndex >= 0 ? ToRange(_matches[_matchIndex]) : null;
        HideSearch();
        await UseSurfaceAsync(async surface =>
        {
            await surface.LeaveSearchAsync(range);
            ((UIElement)surface).Focus();
        });
    }

    private void HideSearch()
    {
        _searchRevision++;
        SearchPanel.Visibility = Visibility.Collapsed;
        (_matches, _segments, _matchIndex) = ([], [], -1);
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseSearch(sender, e);
        else if (e.Key == Key.Enter && e.OriginalSource == SearchBox) MoveMatch(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
        else return;
        e.Handled = true;
    }

    private void PreviousMatch(object sender, RoutedEventArgs e) => MoveMatch(-1);
    private void NextMatch(object sender, RoutedEventArgs e) => MoveMatch(1);

    private async void MoveMatch(int step)
    {
        if (_matches.Count == 0) return;
        _matchIndex = (_matchIndex + step + _matches.Count) % _matches.Count;
        await ShowMatchesAsync(true);
    }

    private async Task SearchAsync(bool scroll, (int Segment, int Offset)? origin = null)
    {
        int revision = ++_searchRevision;
        if (SearchPanel.Visibility != Visibility.Visible || _composing || Tabs.SelectedItem is not DocumentTab tab) return;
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

            var query = new SearchQuery(SearchBox.Text, MatchCase.IsChecked == true, UseRegex.IsChecked == true);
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
        int excluded = _matches.Count(m => m.IsProtected);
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

    private void ReplaceCurrent(object sender, RoutedEventArgs e) => ReplaceMatches([_matches[_matchIndex]]);
    private void ReplaceEvery(object sender, RoutedEventArgs e) => ReplaceMatches([.. _matches.Where(m => !m.IsProtected)]);

    private async void ReplaceMatches(IReadOnlyList<SearchMatch> targets)
    {
        if (!CanReplace || Tabs.SelectedItem is not DocumentTab tab || targets.Count == 0) return;
        var edits = targets.Select(m => new SearchEdit(m.Segment, m.Start, m.Length, DocumentSearch.Expand(_query, m, ReplaceBox.Text))).ToList();
        var changes = targets.Zip(edits, (m, edit) => DocumentSearch.Describe(_segments, m, edit.Text)).ToList();
        int excluded = targets.Count > 1 ? _matches.Count(m => m.IsProtected) : 0;
        if (!ReplaceDialog.Show(this, tab.Document.Name, changes, excluded))
        {
            SearchBox.Focus();
            return;
        }
        await UseSurfaceAsync(async _ =>
        {
            if (!await _editor!.ReplaceAsync(edits))
            {
                ReplaceStatus.Text = "本文が変わったため置換しませんでした。もう一度確認してください";
                ScheduleTools();
                return;
            }
            var last = edits[^1];
            await SearchAsync(true, targets.Count == 1 ? (last.Segment, last.Start + last.Text.Length) : null);
        });
        SearchBox.Focus();
    }

    private async Task UpdateOutlineAsync()
    {
        int revision = ++_outlineRevision;
        if (Outline.IsChecked != true || _composing || Tabs.SelectedItem is not DocumentTab tab) return;
        var source = tab.Source;
        var headings = await Task.Run(() => MarkdownOutline.GetHeadings(source));
        if (revision != _outlineRevision) return;
        if (Headings.ItemsSource is not IEnumerable<HeadingItem> shown || !shown.Select(h => h.Heading).SequenceEqual(headings))
        {
            int top = headings.Count > 0 ? headings.Min(h => h.Level) : 1;
            Headings.ItemsSource = headings.Select(h => new HeadingItem(h, top)).ToList();
        }
        NoHeadings.Visibility = headings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        await TrackHeadingAsync();
    }

    // 現在表示している箇所の見出しを強調する。目次をキーで選んでいる間は動かさない。
    private async Task TrackHeadingAsync()
    {
        if (Headings.IsKeyboardFocusWithin || Headings.ItemsSource is not List<HeadingItem> headings || Tabs.SelectedItem is not DocumentTab tab) return;
        await UseSurfaceAsync(async surface =>
        {
            double? line = surface == _viewer ? await _viewer.GetPositionAsync()
                : await _editor!.GetPositionAsync() is { } position && position.Id == tab.Id ? position.Line : null;
            if (line is null || !ReferenceEquals(Headings.ItemsSource, headings) || Headings.IsKeyboardFocusWithin) return;
            var current = headings.LastOrDefault(h => h.Heading.Line <= line + 0.5);
            if (ReferenceEquals(Headings.SelectedItem, current)) return;
            Headings.SelectedItem = current;
            if (current != null) Headings.ScrollIntoView(current);
        });
    }

    private void OnHeadingClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is ListBoxItem { DataContext: HeadingItem item }) GoToHeading(item);
    }

    private void OnHeadingKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Headings.SelectedItem is not HeadingItem item) return;
        e.Handled = true;
        GoToHeading(item);
    }

    private async void GoToHeading(HeadingItem item)
    {
        if (_composing) return;
        await UseSurfaceAsync(async surface =>
        {
            await surface.GoToLineAsync(item.Heading.Line);
            ((UIElement)surface).Focus();
        });
        // 狭い画面では本文を広く使えるよう、移動後に閉じる。
        if (Overflow.Visibility == Visibility.Visible) Outline.IsChecked = false;
    }

    private async Task UseSurfaceAsync(Func<ISearchSurface, Task> action)
    {
        if (Surface is not { } surface) return;
        try
        {
            await action(surface);
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // 検索や目次が使えなくても、本文の編集と保存は続ける。
            System.Diagnostics.Trace.TraceWarning("本文の画面を操作できません: " + ex.GetType().Name);
        }
    }

    private static SearchRange ToRange(SearchMatch match) => new(match.Segment, match.Start, match.Length);
}

public sealed record HeadingItem(MarkdownHeading Heading, int TopLevel)
{
    public Thickness Indent => new((Heading.Level - TopLevel) * 12, 0, 0, 0);
    public string Text => Heading.Text.Length > 0 ? Heading.Text : "（無題の見出し）";
}
