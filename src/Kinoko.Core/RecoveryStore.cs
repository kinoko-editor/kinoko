using System.Security.Cryptography;
using System.Text.Json;

namespace Kinoko.Core;

/// <summary>
/// 異常終了時に戻す文書の内容。Stampは元ファイルが後で更新されたかの判断に使う。
/// Formatは、形式を記録していなかった版のデータではnullになる。
/// </summary>
public sealed record RecoveryEntry(string Name, string? Path, DocumentEncoding Encoding, string? Stamp,
    bool IsLossless, string Text, DateTimeOffset SavedAt, DocumentFormat? Format = null);

/// <summary>前回の異常終了で残った復元データ。読めない場合はEntryがnullになる。</summary>
public sealed record RecoveryCandidate(string File, RecoveryEntry? Entry, string? Error);

/// <summary>
/// 起動ごとのフォルダーに復元データを保存する。使用中のフォルダーはロックし、
/// 同時に起動している別の画面の作業を、異常終了したものと取り違えない。
/// 以前の保存先に残るデータも復元候補に含めるが、新しいデータは書き込まない。
/// </summary>
public sealed class RecoveryStore : IDisposable
{
    private const string Extension = ".recovery";
    private const string LockName = "session.lock";
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;
    private readonly string _folder;
    private readonly FileStream _lock;
    private readonly Dictionary<string, FileStream> _abandoned = [];
    private readonly Dictionary<Document, (string File, string? Text)> _saved = [];
    private readonly SemaphoreSlim _gate = new(1, 1);

    public RecoveryStore(string root, Func<byte[], byte[]> protect, Func<byte[], byte[]> unprotect,
        string? previousRoot = null)
    {
        (_protect, _unprotect) = (protect, unprotect);
        Directory.CreateDirectory(root);
        AddAbandoned(root);
        try
        {
            if (Directory.Exists(previousRoot)) AddAbandoned(previousRoot);
        }
        catch (Exception error) when (IsRecoveryError(error))
        {
            // 以前の保存先を読めなくても、今回の作業の保護は始める。
            System.Diagnostics.Trace.TraceWarning("以前の復元データを確認できません: " + error.GetType().Name);
        }
        _folder = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
        _lock = TryLock(_folder) ?? throw new IOException("復元データの保存先を準備できません。");
    }

    private void AddAbandoned(string root)
    {
        foreach (var folder in Directory.GetDirectories(root))
        {
            if (TryLock(folder) is { } handle) _abandoned.Add(folder, handle);
        }
    }

    public IReadOnlyList<RecoveryCandidate> GetCandidates()
    {
        var result = new List<RecoveryCandidate>();
        foreach (var folder in _abandoned.Keys)
            result.AddRange(Directory.GetFiles(folder, "*" + Extension).Select(Read));
        return [.. result.OrderByDescending(c => c.Entry?.SavedAt)];
    }

    public RecoveryCandidate Read(string file)
    {
        try
        {
            var entry = JsonSerializer.Deserialize<RecoveryEntry>(_unprotect(File.ReadAllBytes(file)));
            return new(file, entry, entry is null ? "復元データが空です。" : null);
        }
        catch (Exception error) when (IsRecoveryError(error))
        {
            return new(file, null, error is CryptographicException or JsonException
                ? "復元データが壊れているか、別の利用者が保存したものです。" : DocumentWorkflow.Describe(error));
        }
    }

    /// <summary>復元した内容を今回の保存先へ書いてから、前回のデータを消す。途中で失敗しても前回分は残る。</summary>
    public async Task<Document> RestoreAsync(RecoveryCandidate candidate)
    {
        var entry = candidate.Entry ?? throw new IOException(candidate.Error);
        var document = new Document(entry.Name);
        document.Restore(entry);
        await UpdateAsync([(document, entry.Text)]);
        File.Delete(candidate.File);
        return document;
    }

    /// <summary>未保存の内容を記録し、保存済みになった文書の記録を消す。</summary>
    public async Task UpdateAsync(IReadOnlyList<(Document Document, string Text)> documents)
    {
        await _gate.WaitAsync();
        try
        {
            foreach (var (document, text) in documents)
            {
                if (!document.IsDirty)
                {
                    Delete(document);
                    continue;
                }
                var saved = _saved.GetValueOrDefault(document, (Path.Combine(_folder, Guid.NewGuid().ToString("N") + Extension), null));
                if (saved.Text == text) continue;
                var entry = new RecoveryEntry(document.Name, document.Path, document.Encoding, document.Stamp,
                    document.IsLossless, text, DateTimeOffset.Now, document.Format);
                await Task.Run(() => Write(saved.File, entry));
                _saved[document] = (saved.File, text);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>保存や破棄が確定した文書の記録を消す。書込中の場合は、終わるのを待ってから消す。</summary>
    public async Task ForgetAsync(Document document)
    {
        await _gate.WaitAsync();
        try
        {
            Delete(document);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        foreach (var (folder, handle) in _abandoned.Append(new(_folder, _lock)))
        {
            handle.Dispose();
            if (Directory.GetFiles(folder, "*" + Extension).Length > 0) continue;
            try
            {
                Directory.Delete(folder, true);
            }
            catch (Exception error) when (IsRecoveryError(error))
            {
                // 空のフォルダーが残っても、次回の起動時に改めて片付ける。
                System.Diagnostics.Trace.TraceWarning("復元用フォルダーを削除できません: " + error.GetType().Name);
            }
        }
        _abandoned.Clear();
    }

    public static bool IsRecoveryError(Exception error) =>
        error is CryptographicException or JsonException || DocumentWorkflow.IsFileError(error);

    private void Delete(Document document)
    {
        if (!_saved.TryGetValue(document, out var saved)) return;
        File.Delete(saved.File);
        _saved.Remove(document);
    }

    private void Write(string file, RecoveryEntry entry)
    {
        var temporary = file + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            stream.Write(_protect(JsonSerializer.SerializeToUtf8Bytes(entry)));
            stream.Flush(true);
        }
        File.Move(temporary, file, true);
    }

    private static FileStream? TryLock(string folder)
    {
        try
        {
            return new FileStream(Path.Combine(folder, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
