using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Kinoko.Mac;

/// <summary>置換の対象を、変更前後の内容で確かめる画面。</summary>
internal sealed class ReplaceDialog : Window
{
    private const int MaxShown = 100;

    private ReplaceDialog(string name, IReadOnlyList<(string Before, string After)> changes, int excluded)
    {
        MessageDialog.Prepare(this, "置換の確定");
        var list = new StackPanel();
        foreach (var (before, after) in changes.Take(MaxShown)) list.Children.Add(CreateLine($"{before}　→　{after}"));
        if (changes.Count > MaxShown) list.Children.Add(CreateLine($"ほか {changes.Count - MaxShown} 件"));
        var replace = MessageDialog.CreateButton($"{changes.Count}件を置換", true, false);
        var cancel = MessageDialog.CreateButton("キャンセル", false, true);
        replace.Click += (_, _) => Close(true);
        cancel.Click += (_, _) => Close(false);
        Opened += (_, _) => replace.Focus();
        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 16),
            Children =
            {
                new TextBlock { Text = $"{changes.Count}件を置換しますか？", FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock
                {
                    Text = name + (excluded > 0 ? $"　保護部分の{excluded}件を除外" : ""),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 8, 0, 10)
                },
                new ScrollViewer { Content = list, MaxHeight = 300 },
                new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), Children = { replace, cancel } }
            }
        };
    }

    private static TextBlock CreateLine(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4) };

    public static Task<bool> ShowAsync(Window owner, string name, IReadOnlyList<(string, string)> changes, int excluded) =>
        new ReplaceDialog(name, changes, excluded).ShowDialog<bool>(owner);
}
