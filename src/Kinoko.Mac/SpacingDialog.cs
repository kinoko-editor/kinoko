using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Kinoko.Markdown;

namespace Kinoko.Mac;

/// <summary>「行間と間隔」の画面。変えた値は、閉じる前から文書に反映する。</summary>
internal sealed class SpacingDialog : Window
{
    private readonly TextBox _line = CreateNumber("行間");
    private readonly TextBox _gap = CreateNumber("段落の間隔");
    private readonly RadioButton _left = new() { Content = "左揃え", GroupName = "配置", Margin = new Thickness(0, 0, 20, 0) };
    private readonly RadioButton _justify = new() { Content = "両端揃え", GroupName = "配置" };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 20, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Action<DocumentSpacing> _apply;
    private bool _isShowing;

    public SpacingDialog(DocumentSpacing spacing, Action<DocumentSpacing> apply)
    {
        _apply = apply;
        MessageDialog.Prepare(this, "行間と間隔");
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Polite);
        var note = new TextBlock { Text = "開いた文書すべてと、印刷・PDFに使われます。文書ファイルの内容は変わりません。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        note.Bind(TextBlock.ForegroundProperty, this.GetResourceObservable("Muted"));

        var reset = MessageDialog.CreateButton("初期値に戻す", false, false);
        reset.HorizontalAlignment = HorizontalAlignment.Left;
        reset.Click += (_, _) =>
        {
            ShowValues(DocumentSpacing.Default);
            Apply();
        };
        var close = MessageDialog.CreateButton("閉じる", true, true);
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.Click += (_, _) => Close();

        Content = new StackPanel
        {
            Margin = new Thickness(24, 20, 24, 16),
            Children =
            {
                CreateRow("行間", CreateStepper(_line, 0.1, DocumentSpacing.MinLine, DocumentSpacing.MaxLine, "行間を狭くする", "行間を広くする"), "倍（文字の大きさに対して）"),
                CreateRow("段落の間隔", CreateStepper(_gap, 0.25, DocumentSpacing.MinGap, DocumentSpacing.MaxGap, "段落の間隔を狭くする", "段落の間隔を広くする"), "行分（1で空行1行分）"),
                CreateRow("配置", new StackPanel { Orientation = Orientation.Horizontal, Children = { _left, _justify } }, null),
                _problem,
                note,
                new Panel { Margin = new Thickness(0, 16, 0, 0), Children = { reset, close } }
            }
        };

        ShowValues(spacing);
        _line.TextChanged += (_, _) => Apply();
        _gap.TextChanged += (_, _) => Apply();
        _left.IsCheckedChanged += (_, _) => Apply();
        Opened += (_, _) =>
        {
            _line.Focus();
            _line.SelectAll();
        };
    }

    private void ShowValues(DocumentSpacing spacing)
    {
        _isShowing = true;
        _line.Text = Format(spacing.Line);
        _gap.Text = Format(spacing.Gap);
        _left.IsChecked = !spacing.Justify;
        _justify.IsChecked = spacing.Justify;
        _isShowing = false;
    }

    private void Apply()
    {
        if (_isShowing) return;
        var line = Read(_line, DocumentSpacing.MinLine, DocumentSpacing.MaxLine);
        var gap = Read(_gap, DocumentSpacing.MinGap, DocumentSpacing.MaxGap);
        // 入力の途中や範囲外の間は、直前の値のままにする。
        _problem.Text = line is null ? $"行間は{DocumentSpacing.MinLine}〜{DocumentSpacing.MaxLine}の数字で入力してください。"
            : gap is null ? $"段落の間隔は{DocumentSpacing.MinGap}〜{DocumentSpacing.MaxGap}の数字で入力してください。" : "";
        if (line is { } height && gap is { } space) _apply(new DocumentSpacing(height, space, _left.IsChecked != true));
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static double? Read(TextBox input, double min, double max) =>
        double.TryParse((input.Text ?? "").Normalize(NormalizationForm.FormKC), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out double value)
            && value >= min && value <= max ? value : null;

    private static TextBox CreateNumber(string name)
    {
        var input = new TextBox { Width = 72, VerticalContentAlignment = VerticalAlignment.Center };
        InputMethod.SetIsInputMethodEnabled(input, false);
        AutomationProperties.SetName(input, name);
        return input;
    }

    private static StackPanel CreateStepper(TextBox input, double step, double min, double max, string less, string more)
    {
        void Move(double amount) => input.Text = Format(Math.Clamp(Math.Round((Read(input, min, max) ?? min) + amount, 2), min, max));
        Button Create(string text, string name, double amount)
        {
            var button = MessageDialog.CreateButton(text, false, false);
            button.Margin = new Thickness(6, 0, 0, 0);
            button.Click += (_, _) => Move(amount);
            AutomationProperties.SetName(button, name);
            return button;
        }
        input.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            Move(e.Key == Key.Up ? step : -step);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { input, Create("−", less, -step), Create("＋", more, step) } };
    }

    private static DockPanel CreateRow(string label, Control field, string? unit) => new()
    {
        Margin = new Thickness(0, 0, 0, 12),
        Children =
        {
            new TextBlock { Text = label, Width = 96, VerticalAlignment = VerticalAlignment.Center },
            field,
            new TextBlock { Text = unit, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }
        }
    };
}
