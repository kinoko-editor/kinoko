using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Kinoko.App;

/// <summary>理由と次の操作を示す確認画面。先頭以外を初期選択にする場合はdefaultIndexで指定する。</summary>
internal sealed class ChoiceDialog : Window
{
    private int _choice = -1;

    private ChoiceDialog(Window owner, string title, string heading, string body, string[] choices, int defaultIndex)
    {
        ApplyOwner(this, owner, title);
        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };
        content.Children.Add(new TextBlock { Text = heading, FontSize = 17, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = body, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 20) });
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        for (int i = 0; i < choices.Length; i++)
        {
            int index = i;
            // 最後の選択肢は取り消しとし、Escや閉じるボタンと同じ扱いにする。
            var button = CreateButton(choices[i], i == defaultIndex, i == choices.Length - 1);
            button.Click += (_, _) =>
            {
                _choice = index;
                Close();
            };
            buttons.Children.Add(button);
            if (i == defaultIndex) Loaded += (_, _) => button.Focus();
        }
        content.Children.Add(buttons);
        Content = content;
    }

    /// <returns>選択した位置。閉じた場合は最後の選択肢を返す。</returns>
    public static int Show(Window owner, string title, string heading, string body, string[] choices, int defaultIndex = 0)
    {
        var dialog = new ChoiceDialog(owner, title, heading, body, choices, defaultIndex);
        dialog.ShowDialog();
        return dialog._choice < 0 ? choices.Length - 1 : dialog._choice;
    }

    public static void ApplyOwner(Window dialog, Window owner, string title)
    {
        dialog.Owner = owner;
        dialog.Title = title;
        dialog.Width = 500;
        dialog.SizeToContent = SizeToContent.Height;
        dialog.ResizeMode = ResizeMode.NoResize;
        dialog.ShowInTaskbar = false;
        dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        dialog.FontFamily = owner.FontFamily;
        dialog.FontSize = owner.FontSize;
        foreach (var key in owner.Resources.Keys) dialog.Resources[key] = owner.Resources[key];
        dialog.SetResourceReference(BackgroundProperty, "Paper");
        dialog.SetResourceReference(ForegroundProperty, "Ink");
        AutomationProperties.SetName(dialog, title);
    }

    public static Button CreateButton(string text, bool isDefault, bool isCancel)
    {
        var button = new Button
        {
            Content = text,
            IsDefault = isDefault,
            IsCancel = isCancel,
            Padding = new Thickness(14, 4, 14, 4),
            FontWeight = isDefault ? FontWeights.SemiBold : FontWeights.Normal
        };
        button.SetResourceReference(BackgroundProperty, "Panel");
        return button;
    }
}
