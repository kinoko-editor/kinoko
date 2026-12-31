using System.Windows;
using System.Windows.Controls;

namespace Kinoko.App;

/// <summary>置換の対象を、変更前後の内容で確かめる画面。</summary>
internal sealed class ReplaceDialog : Window
{
    private const int MaxShown = 100;
    private bool _accepted;

    private ReplaceDialog(Window owner, string name, IReadOnlyList<(string Before, string After)> changes, int excluded)
    {
        ChoiceDialog.ApplyOwner(this, owner, "置換の確定");
        var list = new StackPanel();
        foreach (var (before, after) in changes.Take(MaxShown))
            list.Children.Add(new TextBlock { Text = $"{before}　→　{after}", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) });
        if (changes.Count > MaxShown)
            list.Children.Add(new TextBlock { Text = $"ほか {changes.Count - MaxShown} 件", Margin = new Thickness(0, 4, 0, 4) });
        var replace = ChoiceDialog.CreateButton($"{changes.Count}件を置換", true, false);
        replace.Click += (_, _) =>
        {
            _accepted = true;
            Close();
        };
        Content = SelectionList.Layout($"{changes.Count}件を置換しますか？",
            name + (excluded > 0 ? $"　保護部分の{excluded}件を除外" : ""),
            new ScrollViewer { Content = list, MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            replace, ChoiceDialog.CreateButton("キャンセル", false, true));
        Loaded += (_, _) => replace.Focus();
    }

    public static bool Show(Window owner, string name, IReadOnlyList<(string, string)> changes, int excluded)
    {
        var dialog = new ReplaceDialog(owner, name, changes, excluded);
        dialog.ShowDialog();
        return dialog._accepted;
    }
}
