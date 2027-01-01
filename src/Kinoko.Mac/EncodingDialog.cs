using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Kinoko.Core;

namespace Kinoko.Mac;

/// <summary>判別できない文書を、表示を確かめながら読み込む文字コードを選ぶ画面。</summary>
internal sealed class EncodingDialog : Window
{
    private const int PreviewLength = 2000;

    private EncodingDialog(string path, byte[] bytes)
    {
        MessageDialog.Prepare(this, "文字コードの選択");
        DocumentEncoding[] encodings = [DocumentEncoding.Utf8, DocumentEncoding.Cp932];
        var encoding = new ComboBox
        {
            ItemsSource = new[] { "UTF-8", "Shift_JIS（CP932）" },
            PlaceholderText = "未選択",
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 4, 0, 12)
        };
        AutomationProperties.SetName(encoding, "文字コード");
        var preview = new TextBox
        {
            IsReadOnly = true,
            Height = 170,
            TextWrapping = TextWrapping.Wrap,
            Text = "文字コードを選ぶと、ここに冒頭を表示します。"
        };
        AutomationProperties.SetName(preview, "プレビュー");
        var open = MessageDialog.CreateButton("この設定で開く", true, false);
        open.IsEnabled = false;
        open.Click += (_, _) => Close(encodings[encoding.SelectedIndex]);
        var cancel = MessageDialog.CreateButton("キャンセル", false, true);
        cancel.Click += (_, _) => Close();
        encoding.SelectionChanged += (_, _) =>
        {
            var text = DocumentFile.TryDecode(bytes, encodings[encoding.SelectedIndex]);
            open.IsEnabled = text is not null;
            preview.Text = text is null
                ? "この文字コードでは正しく読み込めません。別の文字コードを選んでください。"
                : text[..Math.Min(text.Length, PreviewLength)];
        };

        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 16),
            Children =
            {
                new TextBlock { Text = "文字コードを選択してください", FontSize = 17, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = path, Margin = new Thickness(0, 8, 0, 12), TextWrapping = TextWrapping.Wrap },
                new TextBlock { Text = "文字コード" },
                encoding,
                preview,
                new TextBlock { Text = "文字が正しく読めることを確認してから開いてください。", Margin = new Thickness(0, 8, 0, 0) },
                new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0), Children = { open, cancel } }
            }
        };
        Opened += (_, _) => encoding.Focus();
    }

    /// <returns>選んだ文字コード。取り消した場合はnull。</returns>
    public static Task<DocumentEncoding?> ShowAsync(Window owner, string path, byte[] bytes) =>
        new EncodingDialog(path, bytes).ShowDialog<DocumentEncoding?>(owner);
}
