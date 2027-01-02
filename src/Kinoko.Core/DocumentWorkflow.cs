using System.Security;

namespace Kinoko.Core;

public enum UnsavedChoice { Cancel, Save, Discard }
public enum ConflictChoice { Cancel, SaveAs, Reload }
public enum SaveFailureChoice { Back, Retry, SaveAs }
public enum UnencodableChoice { Cancel, Locate, SaveAsUtf8 }
public enum KinokoSaveChoice { Cancel, Rename, Export }

/// <summary>
/// 読込・保存・終了の途中で利用者に判断を求める画面。画面ごとの実装は、選択肢の表示、ファイルと文字コードの選択、移動だけとし、
/// 確認の文言はWindows版とMac版で共有する。
/// </summary>
public interface IDocumentPrompts
{
    /// <returns>選択した位置。閉じた場合は、取り消しを表す最後の選択肢を返す。</returns>
    Task<int> ChooseAsync(string title, string heading, string body, string[] choices, int defaultIndex = 0);
    /// <param name="export">文書の保存先ではなく、標準Markdownの書き出し先を選ぶ場合はtrue。</param>
    Task<string?> ChooseSavePathAsync(Document document, DocumentEncoding encoding, string? excludedPath, bool export = false);
    Task<DocumentEncoding?> ChooseEncodingAsync(string path, byte[] bytes);
    void Locate(Document document, int line, int column);

    /// <summary>確認の対象を、背面の画面でも分かるように示す。</summary>
    void Reveal(Document document) { }

    /// <summary>そのファイルを、いずれかのタブで開いているかどうか。</summary>
    bool IsOpened(string path) => false;

    async Task<UnsavedChoice> ConfirmUnsavedAsync(Document document, int number, int total)
    {
        Reveal(document);
        return await ChooseAsync(total > 1 ? $"未保存の変更（{number} / {total}）" : "未保存の変更",
            $"「{document.Name}」の変更を保存しますか？",
            $"{document.Path ?? "まだ保存していない新規文書です。"}\n\n保存しない場合、変更した内容は失われます。",
            ["保存", "破棄", "キャンセル"]) switch
        {
            0 => UnsavedChoice.Save,
            1 => UnsavedChoice.Discard,
            _ => UnsavedChoice.Cancel
        };
    }

    async Task<ConflictChoice> ResolveConflictAsync(Document document) =>
        await ChooseAsync("保存の競合", "別のアプリで更新されています",
            $"{document.Path}\n\n現在の内容とディスク上の内容が異なるため、上書きを停止しました。",
            ["別名保存", "再読み込み", "キャンセル"]) switch
        {
            0 => ConflictChoice.SaveAs,
            1 => ConflictChoice.Reload,
            _ => ConflictChoice.Cancel
        };

    async Task<bool> ConfirmReloadAsync(Document document) =>
        await ChooseAsync("再読み込みの確認", "未保存の変更を破棄しますか？",
            $"{document.Name}\n\n再読み込みすると、現在の編集内容は失われます。",
            ["破棄して再読み込み", "キャンセル"], defaultIndex: 1) == 0;

    async Task<SaveFailureChoice> ReportSaveFailureAsync(Document document, string message, bool canRetry)
    {
        string[] choices = canRetry ? ["別名で保存", "再試行", "編集に戻る"] : ["別名で保存", "編集に戻る"];
        int choice = await ChooseAsync("保存エラー", "文書を保存できませんでした",
            $"{document.Name}\n\n{message}\n\n元のファイルと編集中の内容は残っています。", choices);
        return choice == 0 ? SaveFailureChoice.SaveAs
            : canRetry && choice == 1 ? SaveFailureChoice.Retry : SaveFailureChoice.Back;
    }

    async Task<UnencodableChoice> ReportUnencodableAsync(Document document, UnencodableTextException error) =>
        await ChooseAsync("保存できない文字", "一部の文字を保存できません",
            $"{document.Name}　{error.Line}行 {error.Column}列\n\n{error.Message}",
            ["該当箇所へ", "UTF-8で別名保存", "キャンセル"]) switch
        {
            0 => UnencodableChoice.Locate,
            1 => UnencodableChoice.SaveAsUtf8,
            _ => UnencodableChoice.Cancel
        };

    Task ReportReloadFailureAsync(Document document, string message) =>
        ChooseAsync("読込エラー", "再読み込みできませんでした",
            $"{document.Path}\n\n{message}\n\n編集中の内容は残っています。", ["編集に戻る"]);

    /// <returns>別のファイルを選び直す場合だけtrue。</returns>
    async Task<bool> ReportOpenFailureAsync(string path, string message) =>
        await ChooseAsync("読込エラー", "文書を開けません", $"{path}\n\n{message}", ["別のファイルを選ぶ", "戻る"]) == 0;

    /// <summary>通常のMarkdownにある専用の書式と同じ記述を、確認なしに有効にしない。</summary>
    async Task<bool> ConfirmSettingsAsync(Document document, IReadOnlyList<string> settings) =>
        await ChooseAsync("Kinoko Markdownとして保存", "専用の書式として扱う記述があります",
            $"{document.Name}\n\n{Summarize(settings)}\n\nKinoko Markdown（.knmd）で保存すると、これらの記述が書式として有効になります。",
            ["有効にして保存", "キャンセル"], defaultIndex: 1) == 0;

    async Task<KinokoSaveChoice> ConfirmFormatAsync(Document document, string path) =>
        await ChooseAsync("名前を付けて保存", "この形式では専用の書式を保存できません",
            $"{Path.GetFileName(path)}\n\n「{document.Name}」はKinoko Markdownの文書です。このまま続けるには、拡張子を「.knmd」にしてください。標準Markdown（.md）にする場合は、専用の書式を外した別のファイルに書き出します。",
            ["別の名前を選ぶ", "標準Markdownに書き出す", "キャンセル"]) switch
        {
            0 => KinokoSaveChoice.Rename,
            1 => KinokoSaveChoice.Export,
            _ => KinokoSaveChoice.Cancel
        };

    async Task<bool> ConfirmExportAsync(Document document, string summary) =>
        await ChooseAsync("標準Markdownに書き出す", "標準Markdownに書き出しますか？",
            $"{summary}\n\n元のファイルは残ります。", ["書き出す", "キャンセル"]) == 0;

    Task ReportExportStoppedAsync(Document document, IReadOnlyList<string> problems) =>
        ChooseAsync("標準Markdownに書き出す", "書き出しを止めました",
            $"{document.Name}\n\n{Summarize(problems)}\n\n解釈できない設定を推測で消さないよう、書き出しを止めました。ソース編集で設定を直すか、リッチ編集で表の書式を再適用するか外してから、もう一度書き出してください。", ["閉じる"]);

    /// <returns>別の書き出し先を選び直す場合だけtrue。</returns>
    async Task<bool> ReportExportFailureAsync(string path, string message) =>
        await ChooseAsync("標準Markdownに書き出す", "書き出せませんでした",
            $"{path}\n\n{message}\n\n編集中の文書は変わっていません。", ["別の書き出し先を選ぶ", "編集に戻る"]) == 0;

    Task ReportExportedAsync(string path) =>
        ChooseAsync("標準Markdownに書き出す", "書き出しました", path, ["閉じる"]);

    // 一覧が画面からはみ出さないよう、先頭だけを示す。
    private static string Summarize(IReadOnlyList<string> items) =>
        string.Join("\n", items.Take(8).Select(item => "・" + item)) + (items.Count > 8 ? $"\nほか {items.Count - 8} 件" : "");
}

public sealed class DocumentWorkflow(IDocumentPrompts prompts, IKinokoMarkup? markup = null)
{
    public static bool IsFileError(Exception error) => error is IOException or UnauthorizedAccessException
        or ArgumentException or NotSupportedException or SecurityException;

    public static string Describe(Exception error) => (error, error.HResult & 0xFFFF) switch
    {
        (FileNotFoundException or DirectoryNotFoundException, _) =>
            "ファイルまたはフォルダーが見つかりません。名前や保存場所が変更された可能性があります。",
        (UnauthorizedAccessException, _) when OperatingSystem.IsMacOS() =>
            "アクセスが許可されていません。読み取り専用やロックの設定、フォルダーの権限を確認してください。",
        (UnauthorizedAccessException, _) => "アクセスが許可されていません。読み取り専用の設定やフォルダーの権限を確認してください。",
        // macOSでは、Windowsと異なる番号で理由が返る。
        (IOException, 35) when OperatingSystem.IsMacOS() => "別のアプリがファイルを使用しています。",
        (IOException, 28 or 69) when OperatingSystem.IsMacOS() => "保存先の空き容量が不足しています。",
        (IOException, 32 or 33) => "別のアプリがファイルを使用しています。",
        (IOException, 39 or 112) => "保存先の空き容量が不足しています。",
        _ => error.Message
    };

    public static bool IsSamePath(string? left, string? right) => left is not null && right is not null &&
        string.Equals(Unify(left), Unify(right), StringComparison.OrdinalIgnoreCase);

    // macOSは、濁点を分けて表した名前と、1文字で表した名前を同じファイルとして扱う。
    private static string Unify(string path) =>
        OperatingSystem.IsMacOS() ? Path.GetFullPath(path).Normalize() : Path.GetFullPath(path);

    /// <summary>文書を読み込む。文字コードの選択を取り消した場合はnullを返す。</summary>
    public async Task<DocumentContent?> ReadAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        var encoding = DocumentFile.Detect(bytes) ?? await prompts.ChooseEncodingAsync(path, bytes);
        if (encoding is not { } selected) return null;
        return DocumentFile.Decode(bytes, selected)
            ?? throw new IOException("選択した文字コードでは文書を正しく読み込めません。");
    }

    /// <returns>現在の内容を保存できた場合だけtrue。</returns>
    public async Task<bool> SaveAsync(Document document)
    {
        while (document.Path is { } path)
        {
            var text = document.Text;
            try
            {
                if (!document.IsLossless && document.IsDirty)
                {
                    return await prompts.ReportSaveFailureAsync(document,
                        "元のファイルのまま維持できない文字が含まれるため、上書きを停止しました。別名で保存するとUTF-8になります。", false)
                        == SaveFailureChoice.SaveAs && await SaveAsAsync(document, DocumentEncoding.Utf8, path);
                }
                // 未編集なら元のバイト列に触れず、外部更新の有無だけを調べる。
                if (!document.IsDirty)
                {
                    if (DocumentFile.GetStamp(await File.ReadAllBytesAsync(path)) != document.Stamp)
                        throw new DocumentConflictException();
                    return true;
                }
                var stamp = await DocumentFile.SaveAsync(path, DocumentFile.Encode(text, document.Encoding), document.Stamp);
                document.MarkSaved(path, text, document.Encoding, stamp);
                return true;
            }
            catch (DocumentConflictException)
            {
                return await ResolveConflictAsync(document, path);
            }
            catch (UnencodableTextException error)
            {
                return await ResolveUnencodableAsync(document, error);
            }
            catch (Exception error) when (IsFileError(error))
            {
                var choice = await prompts.ReportSaveFailureAsync(document, Describe(error), true);
                if (choice == SaveFailureChoice.Retry) continue;
                return choice == SaveFailureChoice.SaveAs && await SaveAsAsync(document);
            }
        }
        return await SaveAsAsync(document);
    }

    public async Task<bool> SaveAsAsync(Document document, DocumentEncoding? encoding = null, string? excludedPath = null)
    {
        var target = encoding ?? document.Encoding;
        string? path = null;
        while (true)
        {
            path ??= await prompts.ChooseSavePathAsync(document, target, excludedPath);
            if (path is null) return false;
            if (IsSamePath(path, excludedPath))
            {
                path = null;
                continue;
            }
            if (encoding is null && IsSamePath(path, document.Path)) return await SaveAsync(document);

            var text = document.Text;
            var format = DocumentFormats.FromPath(path);
            if (document.Format == DocumentFormat.Kinoko && format != DocumentFormat.Kinoko)
            {
                switch (await prompts.ConfirmFormatAsync(document, path))
                {
                    case KinokoSaveChoice.Rename: path = null; continue;
                    case KinokoSaveChoice.Export:
                        // 書き出しても元の文書は未保存のままなので、保存できたとは扱わない。
                        await ExportAsync(document, format == DocumentFormat.Markdown ? path : null, target);
                        return false;
                    default: return false;
                }
            }
            if (document.Format != DocumentFormat.Kinoko && format == DocumentFormat.Kinoko
                && markup?.FindSettings(text) is { Count: > 0 } settings && !await prompts.ConfirmSettingsAsync(document, settings)) return false;
            try
            {
                var stamp = await DocumentFile.SaveAsync(path, DocumentFile.Encode(text, target), null);
                document.MarkSaved(path, text, target, stamp);
                return true;
            }
            catch (UnencodableTextException error)
            {
                return await ResolveUnencodableAsync(document, error);
            }
            catch (Exception error) when (IsFileError(error))
            {
                switch (await prompts.ReportSaveFailureAsync(document, Describe(error), true))
                {
                    case SaveFailureChoice.Back: return false;
                    case SaveFailureChoice.SaveAs: path = null; break;
                }
            }
        }
    }

    /// <summary>
    /// 専用の書式を外した標準Markdownを、別のファイルに書き出す。文書のパス、未保存の状態、形式は変えない。
    /// </summary>
    /// <returns>書き出した場合だけtrue。</returns>
    public async Task<bool> ExportAsync(Document document, string? path = null, DocumentEncoding? encoding = null)
    {
        if (markup is null) throw new InvalidOperationException("専用の書式を読み取る処理がありません。");
        var target = encoding ?? document.Encoding;
        string text;
        StandardExport export;
        do
        {
            text = document.Text;
            export = markup.Export(text);
            if (export.Text is null)
            {
                await prompts.ReportExportStoppedAsync(document, export.Problems);
                return false;
            }
            if (!await prompts.ConfirmExportAsync(document, export.Summary)) return false;
        }
        // 示した内容と違うものを書き出さないよう、確認の間に変わった文書はもう一度確認する。
        while (document.Text != text);

        while (true)
        {
            path ??= await prompts.ChooseSavePathAsync(document, target, document.Path, true);
            if (path is null) return false;
            var problem = IsSamePath(path, document.Path) ? "元のファイルを残すため、別の名前か場所を指定してください。"
                : DocumentFormats.FromPath(path) != DocumentFormat.Markdown ? "ファイル名の末尾を .md にしてください。"
                : prompts.IsOpened(path) ? "このファイルは別のタブで開いています。タブを閉じるか、別の名前を指定してください。" : null;
            try
            {
                if (problem is null)
                {
                    // 上書きを確認したファイルが、書き込むまでの間に変わった場合は止める。
                    var stamp = File.Exists(path) ? DocumentFile.GetStamp(await File.ReadAllBytesAsync(path)) : null;
                    await DocumentFile.SaveAsync(path, DocumentFile.Encode(export.Text, target), stamp);
                    await prompts.ReportExportedAsync(path);
                    return true;
                }
            }
            catch (UnencodableTextException)
            {
                return await ResolveExportEncodingAsync(document, target);
            }
            catch (Exception error) when (IsFileError(error))
            {
                problem = Describe(error);
            }
            if (!await prompts.ReportExportFailureAsync(path, problem)) return false;
            path = null;
        }
    }

    // 書き出す内容では行がずれるため、元の文書で保存できない文字の場所を示す。
    private async Task<bool> ResolveExportEncodingAsync(Document document, DocumentEncoding target)
    {
        try
        {
            DocumentFile.Encode(document.Text, target);
            return false;
        }
        catch (UnencodableTextException error)
        {
            switch (await prompts.ReportUnencodableAsync(document, error))
            {
                case UnencodableChoice.Locate:
                    prompts.Locate(document, error.Line, error.Column);
                    return false;
                case UnencodableChoice.SaveAsUtf8:
                    return await ExportAsync(document, null, DocumentEncoding.Utf8);
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// 閉じる文書の扱いを順に確認する。すべての判断と保存が済むまで、破棄を選んだ文書も変更しない。
    /// </summary>
    public async Task<bool> ConfirmCloseAsync(IReadOnlyList<Document> documents)
    {
        var discarded = new Dictionary<Document, string>();
        while (true)
        {
            // 保存中に入力された文書は、改めて確認する。
            var pending = documents.Where(d => d.IsDirty && discarded.GetValueOrDefault(d) != d.Text).ToList();
            if (pending.Count == 0) return true;
            for (int i = 0; i < pending.Count; i++)
            {
                var document = pending[i];
                switch (await prompts.ConfirmUnsavedAsync(document, i + 1, pending.Count))
                {
                    case UnsavedChoice.Discard: discarded[document] = document.Text; break;
                    case UnsavedChoice.Save when await SaveAsync(document): break;
                    default: return false;
                }
            }
        }
    }

    // 再読み込みは編集画面へ戻る操作のため、保存成功とは扱わない。
    private async Task<bool> ResolveConflictAsync(Document document, string path)
    {
        while (true)
        {
            switch (await prompts.ResolveConflictAsync(document))
            {
                case ConflictChoice.SaveAs:
                    return await SaveAsAsync(document, document.IsLossless ? null : DocumentEncoding.Utf8, path);
                case ConflictChoice.Reload:
                    if (document.IsDirty && !await prompts.ConfirmReloadAsync(document)) continue;
                    var confirmed = document.Text;
                    try
                    {
                        if (await ReadAsync(path) is not { } content) return false;
                        // 読込中に入力された内容を、確認なしに破棄しない。
                        if (document.Text != confirmed) continue;
                        document.Load(path, content);
                    }
                    catch (Exception error) when (IsFileError(error))
                    {
                        await prompts.ReportReloadFailureAsync(document, Describe(error));
                    }
                    return false;
                default:
                    return false;
            }
        }
    }

    private async Task<bool> ResolveUnencodableAsync(Document document, UnencodableTextException error)
    {
        switch (await prompts.ReportUnencodableAsync(document, error))
        {
            case UnencodableChoice.Locate:
                prompts.Locate(document, error.Line, error.Column);
                return false;
            case UnencodableChoice.SaveAsUtf8:
                return await SaveAsAsync(document, DocumentEncoding.Utf8, document.Path);
            default:
                return false;
        }
    }
}
