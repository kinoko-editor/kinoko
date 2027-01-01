using System.Security;

namespace Kinoko.Core;

public enum UnsavedChoice { Cancel, Save, Discard }
public enum ConflictChoice { Cancel, SaveAs, Reload }
public enum SaveFailureChoice { Back, Retry, SaveAs }
public enum UnencodableChoice { Cancel, Locate, SaveAsUtf8 }

/// <summary>保存・終了の途中で利用者に判断を求める画面。</summary>
public interface IDocumentPrompts
{
    string? ChooseSavePath(Document document, DocumentEncoding encoding, string? excludedPath);
    DocumentEncoding? ChooseEncoding(string path, byte[] bytes);
    UnsavedChoice ConfirmUnsaved(Document document, int number, int total);
    ConflictChoice ResolveConflict(Document document);
    bool ConfirmReload(Document document);
    SaveFailureChoice ReportSaveFailure(Document document, string message, bool canRetry);
    UnencodableChoice ReportUnencodable(Document document, UnencodableTextException error);
    void Locate(Document document, int line, int column);
    void ReportReloadFailure(Document document, string message);
}

public sealed class DocumentWorkflow(IDocumentPrompts prompts)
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
        string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>文書を読み込む。文字コードの選択を取り消した場合はnullを返す。</summary>
    public async Task<DocumentContent?> ReadAsync(string path)
    {
        var bytes = await File.ReadAllBytesAsync(path);
        var encoding = DocumentFile.Detect(bytes) ?? prompts.ChooseEncoding(path, bytes);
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
                    return prompts.ReportSaveFailure(document,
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
                var choice = prompts.ReportSaveFailure(document, Describe(error), true);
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
            path ??= prompts.ChooseSavePath(document, target, excludedPath);
            if (path is null) return false;
            if (IsSamePath(path, excludedPath))
            {
                path = null;
                continue;
            }
            if (encoding is null && IsSamePath(path, document.Path)) return await SaveAsync(document);

            var text = document.Text;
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
                switch (prompts.ReportSaveFailure(document, Describe(error), true))
                {
                    case SaveFailureChoice.Back: return false;
                    case SaveFailureChoice.SaveAs: path = null; break;
                }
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
                switch (prompts.ConfirmUnsaved(document, i + 1, pending.Count))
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
            switch (prompts.ResolveConflict(document))
            {
                case ConflictChoice.SaveAs:
                    return await SaveAsAsync(document, document.IsLossless ? null : DocumentEncoding.Utf8, path);
                case ConflictChoice.Reload:
                    if (document.IsDirty && !prompts.ConfirmReload(document)) continue;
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
                        prompts.ReportReloadFailure(document, Describe(error));
                    }
                    return false;
                default:
                    return false;
            }
        }
    }

    private async Task<bool> ResolveUnencodableAsync(Document document, UnencodableTextException error)
    {
        switch (prompts.ReportUnencodable(document, error))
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
