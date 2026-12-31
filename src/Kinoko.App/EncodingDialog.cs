using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Kinoko.Core;

namespace Kinoko.App;

/// <summary>判別できない文書を、表示を確かめながら読み込む文字コードを選ぶ画面。</summary>
internal sealed class EncodingDialog : Window
{
    private const int PreviewLength = 2000;
    private DocumentEncoding? _selected;
    private bool _accepted;

    private EncodingDialog(Window owner, string name, byte[] bytes)
    {
        ChoiceDialog.ApplyOwner(this, owner, "文字コードの選択");
        var encoding = new ComboBox { Margin = new Thickness(0, 4, 0, 12) };
        encoding.Items.Add(new ComboBoxItem { Content = "UTF-8", Tag = DocumentEncoding.Utf8 });
        encoding.Items.Add(new ComboBoxItem { Content = "Shift_JIS（CP932）", Tag = DocumentEncoding.Cp932 });
        AutomationProperties.SetName(encoding, "文字コード");
        var preview = new TextBox
        {
            IsReadOnly = true,
            Height = 170,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Text = "文字コードを選ぶと、ここに冒頭を表示します。"
        };
        AutomationProperties.SetName(preview, "プレビュー");
        var open = ChoiceDialog.CreateButton("この設定で開く", true, false);
        open.IsEnabled = false;
        open.ToolTip = null;
        encoding.SelectionChanged += (_, _) =>
        {
            _selected = (DocumentEncoding)((ComboBoxItem)encoding.SelectedItem).Tag;
            var text = DocumentFile.TryDecode(bytes, _selected.Value);
            open.IsEnabled = text is not null;
            preview.Text = text is null
                ? "この文字コードでは正しく読み込めません。別の文字コードを選んでください。"
                : text[..Math.Min(text.Length, PreviewLength)];
        };
        open.Click += (_, _) =>
        {
            _accepted = true;
            Close();
        };
        var cancel = ChoiceDialog.CreateButton("キャンセル", false, true);

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(open);
        buttons.Children.Add(cancel);
        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };
        content.Children.Add(new TextBlock { Text = "文字コードを選択してください", FontSize = 17, FontWeight = FontWeights.SemiBold });
        content.Children.Add(new TextBlock { Text = name, Margin = new Thickness(0, 8, 0, 12), TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = "文字コード" });
        content.Children.Add(encoding);
        content.Children.Add(preview);
        content.Children.Add(new TextBlock { Text = "文字が正しく読めることを確認してから開いてください。", Margin = new Thickness(0, 8, 0, 0) });
        content.Children.Add(buttons);
        Content = content;
        Loaded += (_, _) => encoding.Focus();
    }

    public static DocumentEncoding? Show(Window owner, string name, byte[] bytes)
    {
        var dialog = new EncodingDialog(owner, name, bytes);
        dialog.ShowDialog();
        return dialog._accepted ? dialog._selected : null;
    }
}
