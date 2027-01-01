using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace Kinoko.Mac;

/// <summary>画面上端のメニューバー。項目は画面設計書の順に並べる。</summary>
internal static class MainMenu
{
    public static void AttachTo(Application application, Func<Task> showVersion, Func<Task> quit) =>
        NativeMenu.SetMenu(application,
        [
            Item("バージョン情報", null, showVersion),
            new NativeMenuItemSeparator(),
            Item("Kinoko Editorを隠す", new(Key.H, KeyModifiers.Meta), NativeApp.Hide),
            Item("ほかを隠す", new(Key.H, KeyModifiers.Meta | KeyModifiers.Alt), NativeApp.HideOthers),
            Item("すべてを表示", null, NativeApp.ShowAll),
            new NativeMenuItemSeparator(),
            Item("Kinoko Editorを終了", new(Key.Q, KeyModifiers.Meta), quit)
        ]);

    public static void AttachTo(MainWindow window)
    {
        var create = Item("新規作成", new(Key.N, KeyModifiers.Meta), window.CreateTab);
        var open = Item("開く…", new(Key.O, KeyModifiers.Meta), window.OpenAsync);
        var recent = Item("最近開いたファイル…", null, window.OpenRecentAsync);
        var close = Item("閉じる", new(Key.W, KeyModifiers.Meta), window.CloseTabOrWindowAsync);
        var save = Item("保存", new(Key.S, KeyModifiers.Meta), window.SaveAsync);
        var saveAs = Item("名前を付けて保存…", new(Key.S, KeyModifiers.Meta | KeyModifiers.Shift), window.SaveAsAsync);
        var undo = Item("元に戻す", new(Key.Z, KeyModifiers.Meta), () => window.Execute("undo"));
        var redo = Item("やり直す", new(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift), () => window.Execute("redo"));
        var copy = Item("コピー", new(Key.C, KeyModifiers.Meta), () => window.UseClipboard(commands => commands.Copy()));
        var cut = Item("切り取り", new(Key.X, KeyModifiers.Meta), () => window.UseClipboard(commands => commands.Cut()));
        var paste = Item("貼り付け", new(Key.V, KeyModifiers.Meta), () => window.UseClipboard(commands => commands.Paste()));
        var selectAll = Item("すべてを選択", new(Key.A, KeyModifiers.Meta), () => window.UseClipboard(commands => commands.SelectAll()));
        NativeMenuItem[] modes = [.. window.Modes.Select((mode, index) =>
        {
            var item = Item(mode, new(Key.D1 + index, KeyModifiers.Meta), () => window.RequestMode(mode));
            item.ToggleType = MenuItemToggleType.Radio;
            return item;
        })];
        var nextTab = Item("次のタブ", new(Key.Tab, KeyModifiers.Control), window.SelectNextTab);

        var theme = Item("配色切替", null, window.ToggleTheme);

        NativeMenu.SetMenu(window,
        [
            Group("ファイル", create, open, recent, new NativeMenuItemSeparator(), close, save, saveAs),
            Group("編集", undo, redo, new NativeMenuItemSeparator(), cut, copy, paste, selectAll),
            Group("表示", [.. modes, new NativeMenuItemSeparator(), nextTab]),
            Group("設定", theme)
        ]);

        // 閲覧中は変更につながる操作を選べないようにする。
        void Update()
        {
            var mode = window.SelectedTab?.Mode;
            bool busy = window.IsBusy;
            create.IsEnabled = open.IsEnabled = recent.IsEnabled = close.IsEnabled = theme.IsEnabled = !busy;
            undo.IsEnabled = redo.IsEnabled = cut.IsEnabled = paste.IsEnabled = !busy && mode is not (null or "閲覧");
            save.IsEnabled = saveAs.IsEnabled = copy.IsEnabled = selectAll.IsEnabled = !busy && mode is not null;
            foreach (var item in modes)
            {
                item.IsEnabled = !busy && mode is not null;
                item.IsChecked = item.Header == mode;
            }
            nextTab.IsEnabled = !busy && window.TabCount > 1;
        }
        window.StateChanged += Update;
        Update();
    }

    /// <summary>
    /// ショートカットで光ったメニューの見出しが、元に戻るまで待つ。画面を出す前や、ウインドウを閉じる前に呼ぶ。
    /// Avaloniaは前面のウインドウに合わせてメニューを入れ替えるため、光っている間に替わると見出しが光ったまま残り、クリックしても開かなくなる。
    /// </summary>
    public static async Task WaitForHighlightAsync()
    {
        // 普段は0.1秒ほどで戻る。利用者がメニューを開いている場合もあるため、長くは待たない。
        for (int i = 0; i < 50 && NativeApp.IsMenuHighlighted; i++) await Task.Delay(10);
    }

    private static NativeMenuItem Group(string header, params NativeMenuItemBase[] items)
    {
        var menu = new NativeMenu();
        foreach (var item in items) menu.Add(item);
        return new NativeMenuItem(header) { Menu = menu };
    }

    private static NativeMenuItem Item(string header, KeyGesture? gesture, Action action)
    {
        var item = new NativeMenuItem(header) { Gesture = gesture };
        item.Click += (_, _) => action();
        return item;
    }

    // 想定していない失敗を見過ごさないよう、処理の終わりまで待つ。
    private static NativeMenuItem Item(string header, KeyGesture? gesture, Func<Task> action)
    {
        var item = new NativeMenuItem(header) { Gesture = gesture };
        item.Click += async (_, _) => await action();
        return item;
    }
}
