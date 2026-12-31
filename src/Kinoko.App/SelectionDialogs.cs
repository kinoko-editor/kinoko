using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Kinoko.Core;

namespace Kinoko.App;

/// <summary>最近開いたファイルから、開く文書や履歴から外す文書を選ぶ画面。</summary>
internal sealed class RecentDialog : Window
{
    private string? _selected;

    private RecentDialog(Window owner, IReadOnlyList<string> paths, Action<string> remove)
    {
        ChoiceDialog.ApplyOwner(this, owner, "最近開いたファイル");
        var list = new ListBox { Height = 260, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        AutomationProperties.SetName(list, "最近開いたファイル");
        foreach (var path in paths)
        {
            var item = new ListBoxItem { Content = SelectionList.Describe(Path.GetFileName(path), Path.GetDirectoryName(path)), Tag = path, ToolTip = path };
            AutomationProperties.SetName(item, path);
            list.Items.Add(item);
        }
        var open = ChoiceDialog.CreateButton("選択した文書を開く", true, false);
        var forget = ChoiceDialog.CreateButton("履歴から外す", false, false);
        var close = ChoiceDialog.CreateButton("閉じる", false, true);
        void Refresh()
        {
            open.IsEnabled = forget.IsEnabled = list.SelectedItem != null;
        }
        void Accept()
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string path }) return;
            _selected = path;
            Close();
        }
        open.ToolTip = forget.ToolTip = null;
        open.Click += (_, _) => Accept();
        list.MouseDoubleClick += (_, _) => Accept();
        list.SelectionChanged += (_, _) => Refresh();
        forget.Click += (_, _) =>
        {
            var item = (ListBoxItem)list.SelectedItem;
            remove((string)item.Tag);
            list.Items.Remove(item);
        };
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        Refresh();
        Content = SelectionList.Layout("最近開いたファイル",
            paths.Count > 0 ? "履歴から外しても、ファイルは削除されません。" : "履歴はまだありません。", list, open, forget, close);
        Loaded += (_, _) => ((UIElement?)list.SelectedItem ?? close).Focus();
    }

    public static string? Show(Window owner, IReadOnlyList<string> paths, Action<string> remove)
    {
        var dialog = new RecentDialog(owner, paths, remove);
        dialog.ShowDialog();
        return dialog._selected;
    }
}

/// <summary>異常終了前の作業から、復元する文書を選ぶ画面。</summary>
internal sealed class RecoveryDialog : Window
{
    private readonly List<RecoveryCandidate> _selected = [];

    private RecoveryDialog(Window owner, IReadOnlyList<(RecoveryCandidate Candidate, string? Error)> candidates)
    {
        ChoiceDialog.ApplyOwner(this, owner, "文書の復元");
        var list = new StackPanel();
        var restore = ChoiceDialog.CreateButton("選択した文書を復元", true, false);
        restore.ToolTip = null;
        var boxes = new List<CheckBox>();
        foreach (var (candidate, error) in candidates)
        {
            var name = candidate.Entry?.Name ?? "読み込めない復元データ";
            var place = candidate.Entry is not { } entry ? null
                : $"{(entry.Path is null ? "新規文書" : Path.GetDirectoryName(entry.Path))}　{entry.SavedAt.LocalDateTime:M/d HH:mm}";
            var content = SelectionList.Describe(name, place);
            if ((error ?? candidate.Error) is { } reason)
                content.Children.Add(new TextBlock { Text = "復元できません：" + reason, TextWrapping = TextWrapping.Wrap });
            var box = new CheckBox { Content = content, Tag = candidate, IsChecked = true, Margin = new Thickness(4, 6, 4, 6) };
            box.SetResourceReference(ForegroundProperty, "Ink");
            AutomationProperties.SetName(box, $"{name} {place}");
            box.Checked += (_, _) => restore.IsEnabled = true;
            box.Unchecked += (_, _) => restore.IsEnabled = boxes.Any(b => b.IsChecked == true);
            boxes.Add(box);
            list.Children.Add(box);
        }
        restore.Click += (_, _) =>
        {
            _selected.AddRange(boxes.Where(b => b.IsChecked == true).Select(b => (RecoveryCandidate)b.Tag));
            Close();
        };
        Content = SelectionList.Layout("前回の作業を復元しますか？",
            "未保存のタブとして開きます。元のファイルは変更しません。「後で」を選ぶと、次回の起動時にもう一度確認します。",
            new ScrollViewer { Content = list, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            restore, ChoiceDialog.CreateButton("後で", false, true));
        Loaded += (_, _) => restore.Focus();
    }

    /// <returns>復元する候補。「後で」を選んだ場合は空。</returns>
    public static IReadOnlyList<RecoveryCandidate> Show(Window owner, IReadOnlyList<(RecoveryCandidate, string?)> candidates)
    {
        var dialog = new RecoveryDialog(owner, candidates);
        dialog.ShowDialog();
        return dialog._selected;
    }
}

internal static class SelectionList
{
    public static StackPanel Describe(string name, string? place)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (place != null) panel.Children.Add(new TextBlock { Text = place, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        return panel;
    }

    public static StackPanel Layout(string heading, string body, UIElement list, params Button[] choices)
    {
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var button in choices) buttons.Children.Add(button);
        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };
        content.Children.Add(new TextBlock { Text = heading, FontSize = 17, FontWeight = FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 10) });
        content.Children.Add(list);
        content.Children.Add(buttons);
        return content;
    }
}
