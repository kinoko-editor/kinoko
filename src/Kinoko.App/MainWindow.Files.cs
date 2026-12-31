using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Kinoko.Core;

namespace Kinoko.App;

// ファイルの読込・保存・終了と、その確認画面を扱う。
public partial class MainWindow : IDocumentPrompts
{
    private const string FileFilter = "Markdown|*.md;*.markdown";
    private readonly DocumentWorkflow _workflow;
    private bool _fileOperation;
    private bool _closeConfirmed;

    private async Task RunFileOperationAsync(Func<Task> operation)
    {
        if (_fileOperation) return;
        if (_composing)
        {
            ShowCompositionNotice("変換を確定または取り消してから、もう一度操作してください。");
            return;
        }
        _fileOperation = true;
        try
        {
            await ReceiveEditsAsync();
            await operation();
        }
        finally
        {
            _fileOperation = false;
            ScheduleRequestedFiles();
        }
    }

    // 編集画面から送信済みの変更を受け取り終えてから、保存や終了の判断をする。
    private async Task ReceiveEditsAsync()
    {
        if (_editor?.CoreWebView2 == null) return;
        try
        {
            await _editor.GetPositionAsync().WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or COMException)
        {
            // 編集画面が応答しなくても、受信済みの内容は保存できるようにする。
            System.Diagnostics.Trace.TraceWarning("編集画面から応答がありません: " + ex.GetType().Name);
        }
    }

    private async void OpenDocument(object sender, RoutedEventArgs e) => await RunFileOperationAsync(async () =>
    {
        while (true)
        {
            var dialog = new OpenFileDialog { Filter = FileFilter };
            if (dialog.ShowDialog(this) != true || await OpenPathAsync(dialog.FileName)) return;
        }
    });

    public async Task OpenFilesAsync(IEnumerable<string> paths) => await RunFileOperationAsync(async () =>
    {
        foreach (var path in paths) await OpenOrChooseAsync(path);
    });

    private async Task OpenOrChooseAsync(string path)
    {
        while (!await OpenPathAsync(path))
        {
            var dialog = new OpenFileDialog { Filter = FileFilter };
            if (dialog.ShowDialog(this) != true) return;
            path = dialog.FileName;
        }
    }

    /// <returns>別のファイルを選び直す場合だけfalse。</returns>
    private async Task<bool> OpenPathAsync(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            if (_model.Tabs.FirstOrDefault(t => DocumentWorkflow.IsSamePath(t.FilePath, path)) is { } opened)
            {
                Tabs.SelectedItem = opened;
                Tabs.ScrollIntoView(opened);
                UpdateRecent(recent => recent.Add(path));
                return true;
            }
            if (Path.GetExtension(path).ToLowerInvariant() is not (".md" or ".markdown"))
                throw new IOException("Markdownファイル（.md）を選んでください。");
            if (await _workflow.ReadAsync(path) is not { } content) return true;
            var document = new Document(Path.GetFileName(path));
            document.Load(path, content);
            var tab = new DocumentTab(document) { Mode = "閲覧" };
            AddTab(tab);
            UpdateRecent(recent => recent.Add(path));
            return true;
        }
        catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
        {
            return ChoiceDialog.Show(this, "読込エラー", "文書を開けません", $"{path}\n\n{DocumentWorkflow.Describe(ex)}",
                ["別のファイルを選ぶ", "戻る"]) != 0;
        }
    }

    private void AddTab(DocumentTab tab)
    {
        tab.Document.Reloaded += () =>
        {
            // 識別子を替え、再読込前の画面から遅れて届く変更と古い履歴を引き継がない。
            _editor?.ReleaseTab(tab);
            tab.RenewId();
            if (Tabs.SelectedItem == tab) RefreshPreview();
        };
        _model.Tabs.Add(tab);
        Tabs.SelectedItem = tab;
        Tabs.ScrollIntoView(tab);
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        e.Handled = true;
        // ドロップ元のアプリを待たせないよう、受け取りを終えてから開く。
        Dispatcher.InvokeAsync(() => OpenFilesAsync(paths));
    }

    private async void SaveDocument(object sender, RoutedEventArgs e) => await SaveSelectedAsync(_workflow.SaveAsync);
    private async void SaveDocumentAs(object sender, RoutedEventArgs e) => await SaveSelectedAsync(d => _workflow.SaveAsAsync(d));

    private async Task SaveSelectedAsync(Func<Document, Task<bool>> save) => await RunFileOperationAsync(async () =>
    {
        if (Tabs.SelectedItem is not DocumentTab tab) return;
        var path = tab.FilePath;
        bool saved = await save(tab.Document);
        if (!tab.IsDirty) await ForgetRecoveryAsync(tab.Document);
        if (!saved || tab.FilePath == path) return;
        UpdateRecent(recent => recent.Add(tab.FilePath!));
        // 保存先が変わると、相対参照の画像を表示できる範囲も変わる。
        if (Tabs.SelectedItem == tab) RefreshPreview();
    });

    private async void CloseTab(object sender, RoutedEventArgs e)
    {
        var tab = (sender as Button)?.DataContext as DocumentTab ?? Tabs.SelectedItem as DocumentTab;
        if (tab is null) return;
        await RunFileOperationAsync(async () =>
        {
            if (!await _workflow.ConfirmCloseAsync([tab.Document])) return;
            RemoveTab(tab);
            await ForgetRecoveryAsync(tab.Document);
        });
    }

    private void RemoveTab(DocumentTab tab)
    {
        _editor?.ReleaseTab(tab);
        int index = Tabs.SelectedIndex;
        _model.Tabs.Remove(tab);
        if (_model.Tabs.Count == 0)
        {
            Outline.IsChecked = false;
            return;
        }
        if (Tabs.SelectedIndex < 0)
            Tabs.SelectedIndex = Math.Min(index, _model.Tabs.Count - 1);
        Tabs.ScrollIntoView(Tabs.SelectedItem);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        // 終了の確認中に渡された文書は引き受けず、渡した側で開いてもらう。
        _closing = true;
        if (_closeConfirmed || _model.Tabs.Count == 0) return;
        e.Cancel = true;
        Dispatcher.InvokeAsync(async () =>
        {
            await RunFileOperationAsync(async () =>
            {
                if (!await _workflow.ConfirmCloseAsync([.. _model.Tabs.Select(t => t.Document)])) return;
                // 破棄を選んだ文書を、次回の起動時に復元候補として出さない。
                _recoveryTimer?.Stop();
                foreach (var tab in _model.Tabs) await ForgetRecoveryAsync(tab.Document);
                _closeConfirmed = true;
            });
            _closing = _closeConfirmed;
            if (_closeConfirmed) Close();
            else ScheduleRequestedFiles();
        });
    }

    private void OnSessionEnding(object sender, SessionEndingCancelEventArgs e) =>
        e.Cancel = _model.Tabs.Any(t => t.IsDirty);

    string? IDocumentPrompts.ChooseSavePath(Document document, DocumentEncoding encoding, string? excludedPath)
    {
        var dialog = new SaveFileDialog
        {
            Title = $"名前を付けて保存（{DocumentTab.GetEncodingName(encoding)}・{DocumentTab.GetLineBreakName(document.Text)}）",
            Filter = FileFilter,
            DefaultExt = ".md",
            FileName = document.Name,
            InitialDirectory = Path.GetDirectoryName(document.Path) ?? ""
        };
        dialog.FileOk += (_, e) =>
        {
            if (!DocumentWorkflow.IsSamePath(dialog.FileName, excludedPath)) return;
            e.Cancel = true;
            MessageBox.Show(this, "元のファイルを残すため、別の名前か場所を指定してください。", "名前を付けて保存");
        };
        return dialog.ShowDialog(this) == true ? dialog.FileName : null;
    }

    DocumentEncoding? IDocumentPrompts.ChooseEncoding(string path, byte[] bytes) => EncodingDialog.Show(this, path, bytes);

    UnsavedChoice IDocumentPrompts.ConfirmUnsaved(Document document, int number, int total) =>
        ChoiceDialog.Show(this, total > 1 ? $"未保存の変更（{number} / {total}）" : "未保存の変更",
            $"「{document.Name}」の変更を保存しますか？",
            $"{document.Path ?? "まだ保存していない新規文書です。"}\n\n保存しない場合、変更した内容は失われます。",
            ["保存", "破棄", "キャンセル"]) switch
        {
            0 => UnsavedChoice.Save,
            1 => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel
        };

    ConflictChoice IDocumentPrompts.ResolveConflict(Document document) =>
        ChoiceDialog.Show(this, "保存の競合", "別のアプリで更新されています",
            $"{document.Path}\n\n現在の内容とディスク上の内容が異なるため、上書きを停止しました。",
            ["別名保存", "再読み込み", "キャンセル"]) switch
        {
            0 => ConflictChoice.SaveAs,
            1 => ConflictChoice.Reload,
            _ => ConflictChoice.Cancel
        };

    bool IDocumentPrompts.ConfirmReload(Document document) =>
        ChoiceDialog.Show(this, "再読み込みの確認", "未保存の変更を破棄しますか？",
            $"{document.Name}\n\n再読み込みすると、現在の編集内容は失われます。",
            ["破棄して再読み込み", "キャンセル"], defaultIndex: 1) == 0;

    SaveFailureChoice IDocumentPrompts.ReportSaveFailure(Document document, string message, bool canRetry)
    {
        string[] choices = canRetry ? ["別名で保存", "再試行", "編集に戻る"] : ["別名で保存", "編集に戻る"];
        int choice = ChoiceDialog.Show(this, "保存エラー", "文書を保存できませんでした",
            $"{document.Name}\n\n{message}\n\n元のファイルと編集中の内容は残っています。", choices);
        return choice == 0 ? SaveFailureChoice.SaveAs
            : canRetry && choice == 1 ? SaveFailureChoice.Retry : SaveFailureChoice.Back;
    }

    UnencodableChoice IDocumentPrompts.ReportUnencodable(Document document, UnencodableTextException error) =>
        ChoiceDialog.Show(this, "保存できない文字", "一部の文字を保存できません",
            $"{document.Name}　{error.Line}行 {error.Column}列\n\n{error.Message}",
            ["該当箇所へ", "UTF-8で別名保存", "キャンセル"]) switch
        {
            0 => UnencodableChoice.Locate,
            1 => UnencodableChoice.SaveAsUtf8,
            _ => UnencodableChoice.Cancel
        };

    void IDocumentPrompts.Locate(Document document, int line, int column)
    {
        var tab = _model.Tabs.First(t => t.Document == document);
        tab.Mode = "ソース編集";
        tab.Caret = (line, column);
        Tabs.SelectedItem = tab;
        Mode.SetCurrentValue(ComboBox.SelectedItemProperty, tab.Mode);
        RefreshPreview();
    }

    void IDocumentPrompts.ReportReloadFailure(Document document, string message) =>
        ChoiceDialog.Show(this, "読込エラー", "再読み込みできませんでした",
            $"{document.Path}\n\n{message}\n\n編集中の内容は残っています。", ["編集に戻る"]);
}
