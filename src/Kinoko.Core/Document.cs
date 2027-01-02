namespace Kinoko.Core;

/// <summary>編集画面に依存しない文書の状態。原文と最後に保存した内容を管理する。</summary>
public sealed class Document(string name, DocumentFormat format = DocumentFormat.Markdown)
{
    // 復元した文書は保存済みの内容が分からないため、nullとして常に未保存とみなす。
    private string? _saved = "";

    public string Name { get; private set; } = name;
    public DocumentFormat Format { get; private set; } = format;
    public string Text { get; private set; } = "";
    public string? Path { get; private set; }
    public DocumentEncoding Encoding { get; private set; } = DocumentEncoding.Utf8;
    public string? Stamp { get; private set; }

    /// <summary>元のバイト列へ戻せない文字を含む場合はfalse。上書きを止める判断に使う。</summary>
    public bool IsLossless { get; private set; } = true;
    public bool IsDirty => Text != _saved;
    public event Action? Changed;

    /// <summary>ファイルから本文を読み直したことを、編集画面へ知らせる。</summary>
    public event Action? Reloaded;

    public void Update(string text)
    {
        if (Text == text) return;
        Text = text;
        Changed?.Invoke();
    }

    public void Load(string path, DocumentContent content)
    {
        SetFile(path, content.Encoding, content.Stamp, content.IsLossless);
        Text = _saved = content.Text;
        Changed?.Invoke();
        Reloaded?.Invoke();
    }

    public void Restore(RecoveryEntry entry)
    {
        (Name, Path, Encoding, Stamp, IsLossless, Text) =
            (entry.Name, entry.Path, entry.Encoding, entry.Stamp, entry.IsLossless, entry.Text);
        // 形式の記録がない以前の復元データは、元のファイル名から決める。
        Format = entry.Format ?? DocumentFormats.FromPath(entry.Path) ?? DocumentFormat.Markdown;
        _saved = null;
        Changed?.Invoke();
    }

    /// <summary>書き込んだ時点の本文を記録する。保存中の入力は未保存のまま残る。</summary>
    public void MarkSaved(string path, string text, DocumentEncoding encoding, string stamp)
    {
        SetFile(path, encoding, stamp, true);
        _saved = text;
        Changed?.Invoke();
    }

    private void SetFile(string path, DocumentEncoding encoding, string stamp, bool lossless)
    {
        Path = System.IO.Path.GetFullPath(path);
        Name = System.IO.Path.GetFileName(path);
        Format = DocumentFormats.FromPath(path) ?? Format;
        Encoding = encoding;
        Stamp = stamp;
        IsLossless = lossless;
    }
}
