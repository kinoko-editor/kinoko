using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Kinoko.Mac;

/// <summary>最近開いたファイルから、開く文書や履歴から外す文書を選ぶ画面。</summary>
internal sealed class RecentDialog : Window
{
    private RecentDialog(IReadOnlyList<string> paths, Action<string> remove)
    {
        MessageDialog.Prepare(this, "最近開いたファイル");
        var list = new ListBox { Height = 260, Classes = { "choices" } };
        AutomationProperties.SetName(list, "最近開いたファイル");
        foreach (var path in paths)
        {
            var item = new ListBoxItem
            {
                Tag = path,
                Content = new StackPanel
                {
                    Children =
                    {
                        new TextBlock { Text = Path.GetFileName(path), FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                        new TextBlock { Text = Path.GetDirectoryName(path), FontSize = 12, TextWrapping = TextWrapping.Wrap }
                    }
                }
            };
            ToolTip.SetTip(item, path);
            AutomationProperties.SetName(item, path);
            list.Items.Add(item);
        }
        var open = MessageDialog.CreateButton("選択した文書を開く", true, false);
        var forget = MessageDialog.CreateButton("履歴から外す", false, false);
        var close = MessageDialog.CreateButton("閉じる", false, true);
        void Refresh() => open.IsEnabled = forget.IsEnabled = list.SelectedItem is not null;
        void Accept()
        {
            if (list.SelectedItem is ListBoxItem { Tag: string path }) Close(path);
        }
        open.Click += (_, _) => Accept();
        close.Click += (_, _) => Close();
        list.DoubleTapped += (_, _) => Accept();
        list.SelectionChanged += (_, _) => Refresh();
        forget.Click += (_, _) =>
        {
            if (list.SelectedItem is not ListBoxItem { Tag: string path } item) return;
            remove(path);
            list.Items.Remove(item);
        };
        if (paths.Count > 0) list.SelectedIndex = 0;
        Refresh();

        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 16),
            Children =
            {
                new TextBlock { Text = "最近開いたファイル", FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = paths.Count > 0 ? "履歴から外しても、ファイルは削除されません。" : "履歴はまだありません。",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 10)
                },
                list,
                new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { open, forget, close } }
            }
        };
        Opened += (_, _) => ((InputElement?)list.SelectedItem ?? close).Focus();
    }

    /// <returns>開く文書のパス。閉じた場合はnull。</returns>
    public static Task<string?> ShowAsync(Window owner, IReadOnlyList<string> paths, Action<string> remove) =>
        new RecentDialog(paths, remove).ShowDialog<string?>(owner);
}
