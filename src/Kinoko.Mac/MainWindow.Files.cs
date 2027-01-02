using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Kinoko.Core;

namespace Kinoko.Mac;

// ファイルの読込・保存・終了と、その確認画面を扱う。
public partial class MainWindow : IDocumentPrompts
{
    // 種類の名前はほかのアプリの登録で変わることがあるため、拡張子だけで指定する。
    private static readonly FilePickerFileType MarkdownFiles = new("Markdown") { Patterns = ["*.md", "*.markdown"] };
    private static readonly FilePickerFileType KinokoFiles = new("Kinoko Markdown") { Patterns = ["*.knmd"] };
    private static readonly FilePickerFileType AllFiles = new("Markdown") { Patterns = ["*.md", "*.markdown", "*.knmd"] };

    private readonly DocumentWorkflow _workflow;

    /// <summary>ファイルの操作や確認の途中かどうか。答えを待つ間に、別の操作を始めさせない。</summary>
    public bool IsBusy { get; private set; }

    /// <summary>終了の前に、利用者の判断や操作の完了を待つ必要があるかどうか。</summary>
    public bool NeedsConfirmation => IsBusy || Editor.IsComposing || _model.Tabs.Any(tab => tab.IsDirty);

    public Task OpenAsync() => RunFileOperationAsync(async () =>
    {
        while (await PickFileAsync() is { } path && !await OpenPathAsync(path)) { }
    });

    public Task OpenFilesAsync(IEnumerable<string> paths) => RunFileOperationAsync(async () =>
    {
        foreach (var path in paths) await OpenOrChooseAsync(path);
    });

    public Task OpenHelpAsync() => OpenFilesAsync([HelpPath]);

    // アプリの形にまとめた後は、文書をResourcesに置く。
    private static string HelpPath
    {
        get
        {
            var bundled = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../Resources/help/help.md"));
            return File.Exists(bundled) ? bundled : Path.Combine(AppContext.BaseDirectory, "help", "help.md");
        }
    }

    public Task SaveAsync() => SaveSelectedAsync(_workflow.SaveAsync);
    public Task SaveAsAsync() => SaveSelectedAsync(document => _workflow.SaveAsAsync(document));

    public Task ExportAsync() => RunFileOperationAsync(async () =>
    {
        if (SelectedTab is { IsKinoko: true } tab) await _workflow.ExportAsync(tab.Document);
    });

    public async Task CloseTabOrWindowAsync()
    {
        if (SelectedTab is { } tab) await CloseTabsAsync([tab]);
        else Close();
    }

    /// <returns>すべてのタブを閉じた場合だけtrue。取り消した場合は1つも閉じない。</returns>
    public Task<bool> CloseAllTabsAsync() => CloseTabsAsync([.. _model.Tabs], closingWindow: true);

    private async Task<bool> CloseTabsAsync(DocumentTab[] tabs, bool closingWindow = false)
    {
        bool closed = false;
        await RunFileOperationAsync(async () =>
        {
            if (!await _workflow.ConfirmCloseAsync([.. tabs.Select(tab => tab.Document)])) return;
            foreach (var tab in tabs) await RemoveTabAsync(tab);
            if (!closingWindow && _model.CreatePlaceholder() is { } blank) AddTab(blank);
            closed = true;
        });
        return closed;
    }

    private async Task RemoveTabAsync(DocumentTab tab)
    {
        int index = Tabs.SelectedIndex;
        _model.Tabs.Remove(tab);
        if (_shown == tab) _shown = null;
        if (Tabs.SelectedIndex < 0 && _model.Tabs.Count > 0) Tabs.SelectedIndex = Math.Min(index, _model.Tabs.Count - 1);
        await Editor.CloseAsync(tab);
        await ForgetRecoveryAsync(tab.Document);
    }

    private async Task RunFileOperationAsync(Func<Task> operation)
    {
        if (IsBusy) return;
        if (Editor.IsComposing)
        {
            ShowCompositionNotice("変換を確定または取り消してから、もう一度操作してください。");
            return;
        }
        IsBusy = true;
        StateChanged?.Invoke();
        try
        {
            // 編集画面から送信済みの変更を受け取り終えてから、保存や終了の判断をする。
            await TryCaptureAsync();
            await operation();
        }
        finally
        {
            IsBusy = false;
            StateChanged?.Invoke();
            ScheduleRequestedFiles();
        }
    }

    private Task SaveSelectedAsync(Func<Document, Task<bool>> save) => RunFileOperationAsync(async () =>
    {
        if (SelectedTab is not { } tab) return;
        var path = tab.FilePath;
        bool saved = await save(tab.Document);
        if (!tab.IsDirty) await ForgetRecoveryAsync(tab.Document);
        if (!saved || tab.FilePath == path) return;
        UpdateRecent(recent => recent.Add(tab.FilePath!));
        // 保存先が変わると、相対参照の画像を表示できる範囲も変わる。
        if (SelectedTab == tab) _ = RefreshAsync();
    });

    private async Task OpenOrChooseAsync(string path)
    {
        string? target = path;
        while (target is not null && !await OpenPathAsync(target)) target = await PickFileAsync();
    }

    /// <returns>別のファイルを選び直す場合だけfalse。</returns>
    private async Task<bool> OpenPathAsync(string path)
    {
        try
        {
            path = Path.GetFullPath(path);
            if (_model.Tabs.FirstOrDefault(tab => DocumentWorkflow.IsSamePath(tab.FilePath, path)) is { } opened)
            {
                Tabs.SelectedItem = opened;
                Tabs.ScrollIntoView(opened);
                Remember(path);
                return true;
            }
            DocumentFormats.EnsureSupported(path);
            if (await _workflow.ReadAsync(path) is not { } content) return true;
            var document = new Document(Path.GetFileName(path));
            document.Load(path, content);
            var blank = _model.PlaceholderToReplace();
            if (blank != null)
            {
                try { await CapturePositionAsync().WaitAsync(TimeSpan.FromSeconds(2)); }
                catch (Exception ex) when (ex is TimeoutException or InvalidOperationException) { blank = null; }
            }
            AddTab(new DocumentTab(document));
            if (blank is { IsPlaceholder: true } && !Editor.IsComposing) await RemoveTabAsync(blank);
            Remember(path);
            return true;
        }
        catch (Exception ex) when (DocumentWorkflow.IsFileError(ex))
        {
            return !await ((IDocumentPrompts)this).ReportOpenFailureAsync(path, DocumentWorkflow.Describe(ex));
        }
    }

    // 使い方はメニューからいつでも開けるため、履歴には残さない。
    private void Remember(string path)
    {
        if (path != HelpPath) UpdateRecent(recent => recent.Add(path));
    }

    private async Task<string?> PickFileAsync()
    {
        await MainMenu.WaitForHighlightAsync();
        var files = await StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [AllFiles] });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    async Task<int> IDocumentPrompts.ChooseAsync(string title, string heading, string body, string[] choices, int defaultIndex)
    {
        await MainMenu.WaitForHighlightAsync();
        Reopen();
        return await MessageDialog.ShowAsync(this, title, heading, body, choices, defaultIndex);
    }

    async Task<string?> IDocumentPrompts.ChooseSavePathAsync(Document document, DocumentEncoding encoding, string? excludedPath, bool export)
    {
        var format = export ? DocumentFormat.Markdown : document.Format;
        var title = export ? "標準Markdownに書き出す" : "名前を付けて保存";
        var folder = Path.GetDirectoryName(document.Path) is { } directory ? await StorageProvider.TryGetFolderFromPathAsync(directory) : null;
        await MainMenu.WaitForHighlightAsync();
        while (true)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new()
            {
                Title = $"{title}（{DocumentTab.GetEncodingName(encoding)}・{DocumentTab.GetLineBreakName(document.Text)}）",
                FileTypeChoices = format == DocumentFormat.Kinoko ? [KinokoFiles] : export ? [MarkdownFiles] : [MarkdownFiles, KinokoFiles],
                DefaultExtension = format == DocumentFormat.Kinoko ? "knmd" : "md",
                SuggestedFileName = DocumentFormats.SuggestName(document, format),
                SuggestedStartLocation = folder
            });
            if (file?.TryGetLocalPath() is not { } path) return null;
            if (!DocumentWorkflow.IsSamePath(path, excludedPath)) return path;
            await ((IDocumentPrompts)this).ChooseAsync(title, "元のファイルは選べません",
                "元のファイルを残すため、別の名前か場所を指定してください。", ["選び直す"]);
        }
    }

    bool IDocumentPrompts.IsOpened(string path) => _model.Tabs.Any(tab => DocumentWorkflow.IsSamePath(tab.FilePath, path));

    async Task<DocumentEncoding?> IDocumentPrompts.ChooseEncodingAsync(string path, byte[] bytes)
    {
        await MainMenu.WaitForHighlightAsync();
        Reopen();
        return await EncodingDialog.ShowAsync(this, path, bytes);
    }

    void IDocumentPrompts.Reveal(Document document) => Tabs.SelectedItem = _model.Tabs.First(tab => tab.Document == document);

    void IDocumentPrompts.Locate(Document document, int line, int column)
    {
        var tab = _model.Tabs.First(tab => tab.Document == document);
        tab.Mode = "ソース編集";
        tab.Caret = (line, column);
        Tabs.SelectedItem = tab;
        UpdateControls();
        _ = RefreshAsync();
    }

    private async void OnOpenClick(object? sender, RoutedEventArgs e) => await OpenAsync();
}
