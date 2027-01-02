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
        var createKinoko = Item("新規作成（Kinoko Markdown）", null, window.CreateKinokoTab);
        var open = Item("開く…", new(Key.O, KeyModifiers.Meta), window.OpenAsync);
        var recent = Item("最近開いたファイル…", null, window.OpenRecentAsync);
        var close = Item("閉じる", new(Key.W, KeyModifiers.Meta), window.CloseTabOrWindowAsync);
        var save = Item("保存", new(Key.S, KeyModifiers.Meta), window.SaveAsync);
        var saveAs = Item("名前を付けて保存…", new(Key.S, KeyModifiers.Meta | KeyModifiers.Shift), window.SaveAsAsync);
        var export = Item("標準Markdownに書き出す…", null, window.ExportAsync);
        var print = Item("印刷…", new(Key.P, KeyModifiers.Meta), window.PrintAsync);
        var undo = Item("元に戻す", new(Key.Z, KeyModifiers.Meta), () => window.Execute("undo"));
        var redo = Item("やり直す", new(Key.Z, KeyModifiers.Meta | KeyModifiers.Shift), () => window.Execute("redo"));
        var cut = Item("切り取り", new(Key.X, KeyModifiers.Meta), () => window.UseClipboard(input => input.Cut(), commands => commands.Cut()));
        var copy = Item("コピー", new(Key.C, KeyModifiers.Meta), () => window.UseClipboard(input => input.Copy(), commands => commands.Copy()));
        var paste = Item("貼り付け", new(Key.V, KeyModifiers.Meta), () => window.UseClipboard(input => input.Paste(), commands => commands.Paste()));
        var selectAll = Item("すべてを選択", new(Key.A, KeyModifiers.Meta), () => window.UseClipboard(input => input.SelectAll(), commands => commands.SelectAll()));
        var bold = Item("太字", new(Key.B, KeyModifiers.Meta), () => window.Format("bold"));
        var italic = Item("斜体", new(Key.I, KeyModifiers.Meta), () => window.Format("italic"));
        var search = Item("検索", new(Key.F, KeyModifiers.Meta), () => window.ShowSearchAsync(false));
        var replace = Item("置換", new(Key.F, KeyModifiers.Meta | KeyModifiers.Alt), () => window.ShowSearchAsync(true));
        NativeMenuItem[] inserts =
        [
            Item("表", null, () => window.Format("table")),
            Item("画像", null, () => window.Format("image")),
            Item("リンク", null, () => window.Format("link")),
            Item("コードブロック", null, () => window.Format("block"))
        ];
        // Kinoko Markdownの文書でだけ使う書式。
        NativeMenuItem[][] styles =
        [
            [
                Item("文字の書式…", null, () => window.Format("textStyle"))
            ],
            [
                Item("セルの書式…", null, () => window.Format("cellStyle")),
                Item("セルを結合…", null, () => window.Format("mergeCells")),
                Item("セルの結合を解除", null, () => window.Format("splitCells")),
                Item("表の列幅・行高・罫線…", null, () => window.Format("tableStyle")),
                Item("表の書式を再適用・解除…", null, () => window.Format("restoreTable"))
            ],
            [
                Item("ページ設定…", null, () => window.Format("pageSetup"))
            ]
        ];
        var outline = Item("目次", null, window.ToggleOutline);
        outline.ToggleType = MenuItemToggleType.CheckBox;
        NativeMenuItem[] modes = [.. window.Modes.Select((mode, index) =>
        {
            var item = Item(mode, new(Key.D1 + index, KeyModifiers.Meta), () => window.RequestMode(mode));
            item.ToggleType = MenuItemToggleType.Radio;
            return item;
        })];
        var zoomIn = Item("拡大", null, window.ZoomIn);
        var zoomOut = Item("縮小", null, window.ZoomOut);
        var nextTab = Item("次のタブ", new(Key.Tab, KeyModifiers.Control), window.SelectNextTab);

        var theme = Item("配色切替", null, window.ToggleTheme);
        var spacing = Item("行間と間隔…", new(Key.OemComma, KeyModifiers.Meta), window.OpenSpacingAsync);

        var help = Item("使い方", null, window.OpenHelpAsync);

        NativeMenu.SetMenu(window,
        [
            Group("ファイル", create, createKinoko, open, recent, new NativeMenuItemSeparator(), close, save, saveAs, export, new NativeMenuItemSeparator(), print),
            Group("編集", undo, redo, new NativeMenuItemSeparator(), cut, copy, paste, selectAll, new NativeMenuItemSeparator(), bold, italic, new NativeMenuItemSeparator(), search, replace),
            Group("挿入", inserts),
            Group("書式", [.. styles.SelectMany((group, i) => i == 0 ? group : group.Prepend<NativeMenuItemBase>(new NativeMenuItemSeparator()))]),
            Group("表示", [outline, .. modes, new NativeMenuItemSeparator(), zoomIn, zoomOut, new NativeMenuItemSeparator(), nextTab]),
            Group("設定", theme, spacing),
            Group("ヘルプ", help)
        ]);

        // 閲覧中は変更につながる操作を選べないようにする。
        void Update()
        {
            var mode = window.SelectedTab?.Mode;
            bool busy = window.IsBusy;
            create.IsEnabled = createKinoko.IsEnabled = open.IsEnabled = recent.IsEnabled = close.IsEnabled = theme.IsEnabled = spacing.IsEnabled = help.IsEnabled = !busy;
            // 閲覧中でも、検索欄の文字は編集できる。
            undo.IsEnabled = redo.IsEnabled = cut.IsEnabled = paste.IsEnabled = !busy && mode is not null && (mode != "閲覧" || window.IsTextBoxFocused);
            save.IsEnabled = saveAs.IsEnabled = print.IsEnabled = copy.IsEnabled = selectAll.IsEnabled = search.IsEnabled = replace.IsEnabled = outline.IsEnabled =
                zoomIn.IsEnabled = zoomOut.IsEnabled = !busy && mode is not null;
            export.IsEnabled = !busy && window.SelectedTab?.IsKinoko == true;
            outline.IsChecked = window.IsOutlineOpen;
            foreach (var item in inserts.Concat([bold, italic])) item.IsEnabled = !busy && mode == "リッチ編集";
            foreach (var item in styles.SelectMany(group => group)) item.IsEnabled = !busy && mode == "リッチ編集" && window.SelectedTab!.IsKinoko;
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
