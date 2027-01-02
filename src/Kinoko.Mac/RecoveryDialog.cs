using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Kinoko.Core;

namespace Kinoko.Mac;

/// <summary>異常終了で残った文書から、復元するものを選ぶ画面。</summary>
internal sealed class RecoveryDialog : Window
{
    private RecoveryDialog(IReadOnlyList<(RecoveryCandidate Candidate, string? Error)> candidates)
    {
        MessageDialog.Prepare(this, "文書の復元");
        var list = new StackPanel();
        var restore = MessageDialog.CreateButton("選択した文書を復元", true, false);
        var later = MessageDialog.CreateButton("後で", false, true);
        var boxes = new List<CheckBox>();
        foreach (var (candidate, error) in candidates)
        {
            var name = candidate.Entry?.Name ?? "読み込めない復元データ";
            var place = candidate.Entry is not { } entry ? null
                : $"{(entry.Path is null ? "新規文書" : Path.GetDirectoryName(entry.Path))}　{entry.SavedAt.LocalDateTime:M/d HH:mm}";
            var content = new StackPanel { Children = { new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis } } };
            if (place is not null) content.Children.Add(new TextBlock { Text = place, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            if ((error ?? candidate.Error) is { } reason)
                content.Children.Add(new TextBlock { Text = "復元できません：" + reason, TextWrapping = TextWrapping.Wrap });
            var box = new CheckBox { Content = content, Tag = candidate, IsChecked = true, Margin = new Thickness(4, 6) };
            AutomationProperties.SetName(box, $"{name} {place}");
            box.IsCheckedChanged += (_, _) => restore.IsEnabled = boxes.Any(b => b.IsChecked == true);
            boxes.Add(box);
            list.Children.Add(box);
        }
        restore.Click += (_, _) => Close(boxes.Where(b => b.IsChecked == true).Select(b => (RecoveryCandidate)b.Tag!).ToList());
        later.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 16),
            Children =
            {
                new TextBlock { Text = "前回の作業を復元しますか？", FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = "未保存のタブとして開きます。元のファイルは変更しません。「後で」を選ぶと、次回の起動時にもう一度確認します。",
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 10)
                },
                new ScrollViewer { Content = list, MaxHeight = 300 },
                new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { restore, later } }
            }
        };
        Opened += (_, _) => restore.Focus();
    }

    /// <returns>復元する候補。「後で」を選んだ場合は空。</returns>
    public static async Task<IReadOnlyList<RecoveryCandidate>> ShowAsync(Window owner, IReadOnlyList<(RecoveryCandidate, string?)> candidates) =>
        await new RecoveryDialog(candidates).ShowDialog<List<RecoveryCandidate>?>(owner) ?? [];
}
