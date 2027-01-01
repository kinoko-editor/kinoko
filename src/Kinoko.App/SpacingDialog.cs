using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Kinoko.Markdown;

namespace Kinoko.App;

/// <summary>「行間と間隔」の画面。変えた値は、閉じる前から文書に反映する。</summary>
internal sealed class SpacingDialog : Window
{
    private readonly TextBox _line = CreateNumber("行間");
    private readonly TextBox _gap = CreateNumber("段落の間隔");
    private readonly RadioButton _left = new() { Content = "左揃え", GroupName = "配置", Margin = new Thickness(0, 0, 20, 0) };
    private readonly RadioButton _justify = new() { Content = "両端揃え", GroupName = "配置" };
    private readonly TextBlock _problem = new() { TextWrapping = TextWrapping.Wrap, MinHeight = 20, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Action<DocumentSpacing> _apply;
    private bool _showing;

    public SpacingDialog(Window owner, DocumentSpacing spacing, Action<DocumentSpacing> apply)
    {
        _apply = apply;
        ChoiceDialog.ApplyOwner(this, owner, "行間と間隔");
        // 入力欄と選択肢も、本体と同じWindows 11の部品で表示する。
#pragma warning disable WPF0001
        ThemeMode = owner.ThemeMode;
#pragma warning restore WPF0001
        _left.SetResourceReference(ForegroundProperty, "Ink");
        _justify.SetResourceReference(ForegroundProperty, "Ink");
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Polite);

        var align = new StackPanel { Orientation = Orientation.Horizontal };
        align.Children.Add(_left);
        align.Children.Add(_justify);
        var note = new TextBlock { Text = "開いた文書すべてと、印刷・PDFに使われます。文書ファイルの内容は変わりません。", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        note.SetResourceReference(ForegroundProperty, "Muted");

        var reset = ChoiceDialog.CreateButton("初期値に戻す", false, false);
        reset.Click += (_, _) =>
        {
            ShowValues(DocumentSpacing.Default);
            Apply();
        };
        var close = ChoiceDialog.CreateButton("閉じる", true, true);
        close.Click += (_, _) => Close();
        var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 16, 0, 0) };
        DockPanel.SetDock(reset, Dock.Left);
        DockPanel.SetDock(close, Dock.Right);
        buttons.Children.Add(reset);
        buttons.Children.Add(close);

        var content = new StackPanel { Margin = new Thickness(24, 20, 24, 16) };
        content.Children.Add(CreateRow("行間", CreateStepper(_line, 0.1, DocumentSpacing.MinLine, DocumentSpacing.MaxLine, "行間を狭くする", "行間を広くする"), "倍（文字の大きさに対して）"));
        content.Children.Add(CreateRow("段落の間隔", CreateStepper(_gap, 0.25, DocumentSpacing.MinGap, DocumentSpacing.MaxGap, "段落の間隔を狭くする", "段落の間隔を広くする"), "行分（1で空行1行分）"));
        content.Children.Add(CreateRow("配置", align, null));
        content.Children.Add(_problem);
        content.Children.Add(note);
        content.Children.Add(buttons);
        Content = content;

        ShowValues(spacing);
        _line.TextChanged += (_, _) => Apply();
        _gap.TextChanged += (_, _) => Apply();
        _left.Checked += (_, _) => Apply();
        _justify.Checked += (_, _) => Apply();
        Loaded += (_, _) =>
        {
            _line.Focus();
            _line.SelectAll();
        };
    }

    private void ShowValues(DocumentSpacing spacing)
    {
        _showing = true;
        _line.Text = Format(spacing.Line);
        _gap.Text = Format(spacing.Gap);
        (spacing.Justify ? _justify : _left).IsChecked = true;
        _showing = false;
    }

    private void Apply()
    {
        if (_showing) return;
        var line = Read(_line, DocumentSpacing.MinLine, DocumentSpacing.MaxLine);
        var gap = Read(_gap, DocumentSpacing.MinGap, DocumentSpacing.MaxGap);
        // 入力の途中や範囲外の間は、直前の値のままにする。
        _problem.Text = line is null ? $"行間は{DocumentSpacing.MinLine}〜{DocumentSpacing.MaxLine}の数字で入力してください。"
            : gap is null ? $"段落の間隔は{DocumentSpacing.MinGap}〜{DocumentSpacing.MaxGap}の数字で入力してください。" : "";
        if (line is { } height && gap is { } space) _apply(new DocumentSpacing(height, space, _justify.IsChecked == true));
    }

    private static string Format(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static double? Read(TextBox input, double min, double max) =>
        double.TryParse(input.Text.Normalize(NormalizationForm.FormKC), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, CultureInfo.InvariantCulture, out double value)
            && value >= min && value <= max ? value : null;

    private static TextBox CreateNumber(string name)
    {
        var input = new TextBox { Width = 72, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 5, 8, 5) };
        InputMethod.SetIsInputMethodEnabled(input, false);
        AutomationProperties.SetName(input, name);
        return input;
    }

    private static StackPanel CreateStepper(TextBox input, double step, double min, double max, string less, string more)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal };
        void Move(double amount) => input.Text = Format(Math.Clamp(Math.Round((Read(input, min, max) ?? min) + amount, 2), min, max));
        Button Create(string text, string name, double amount)
        {
            var button = ChoiceDialog.CreateButton(text, false, false);
            button.Margin = new Thickness(6, 0, 0, 0);
            button.Click += (_, _) => Move(amount);
            AutomationProperties.SetName(button, name);
            return button;
        }
        input.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Up or Key.Down)) return;
            Move(e.Key == Key.Up ? step : -step);
            e.Handled = true;
        };
        panel.Children.Add(input);
        panel.Children.Add(Create("−", less, -step));
        panel.Children.Add(Create("＋", more, step));
        return panel;
    }

    private static DockPanel CreateRow(string label, UIElement field, string? unit)
    {
        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        row.Children.Add(new TextBlock { Text = label, Width = 96, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(field);
        row.Children.Add(new TextBlock { Text = unit, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        return row;
    }
}
