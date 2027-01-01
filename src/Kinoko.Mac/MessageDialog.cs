using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Kinoko.Mac;

/// <summary>理由と次の操作を示す確認画面。先頭以外を初期選択にする場合はdefaultIndexで指定する。</summary>
internal sealed class MessageDialog : Window
{
    private MessageDialog(string title, string heading, string body, string[] choices, int defaultIndex)
    {
        Prepare(this, title);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            // 最後の選択肢は取り消しとし、Escや閉じるボタンと同じ扱いにする。
            var button = CreateButton(choices[i], i == defaultIndex, i == choices.Length - 1);
            button.Click += (_, _) => Close(index);
            buttons.Children.Add(button);
            if (i == defaultIndex) Opened += (_, _) => button.Focus();
        }
        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 16),
            Children =
            {
                new TextBlock { Text = heading, FontSize = 17, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 20) },
                buttons
            }
        };
    }

    /// <returns>選択した位置。閉じた場合は最後の選択肢を返す。</returns>
    public static async Task<int> ShowAsync(Window owner, string title, string heading, string body, string[] choices, int defaultIndex = 0) =>
        await new MessageDialog(title, heading, body, choices, defaultIndex).ShowDialog<int?>(owner) ?? choices.Length - 1;

    public static void Prepare(Window dialog, string title)
    {
        dialog.Title = title;
        dialog.Width = 500;
        dialog.SizeToContent = SizeToContent.Height;
        dialog.CanResize = false;
        dialog.ShowInTaskbar = false;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        AutomationProperties.SetName(dialog, title);
    }

    public static Button CreateButton(string text, bool isDefault, bool isCancel) => new()
    {
        Content = text,
        IsDefault = isDefault,
        IsCancel = isCancel,
        FontWeight = isDefault ? FontWeight.SemiBold : FontWeight.Normal,
        Classes = { "choice" }
    };
}
