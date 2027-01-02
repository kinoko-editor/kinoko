using System.ComponentModel;

namespace Kinoko.Core;

/// <summary>開いている文書と、その画面での状態。Windows版とMac版で共有する。</summary>
public sealed class DocumentTab : INotifyPropertyChanged
{
    public DocumentTab(Document document)
    {
        Document = document;
        bool isKinoko = IsKinoko;
        document.Changed += () =>
        {
            IsPlaceholder = false;
            PropertyChanged?.Invoke(this, new(nameof(Name)));
            PropertyChanged?.Invoke(this, new(nameof(Status)));
            PropertyChanged?.Invoke(this, new(nameof(Details)));
            if (isKinoko == IsKinoko) return;
            isKinoko = IsKinoko;
            PropertyChanged?.Invoke(this, new(nameof(IsKinoko)));
        };
    }

    // 一度でも入力したタブは、全消去や取り消しで空に戻っても置換しない。
    public bool IsPlaceholder { get; internal set; }

    public Document Document { get; }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public bool IsDirty => Document.IsDirty;
    public bool IsKinoko => Document.Format == DocumentFormat.Kinoko;
    public string Name => IsDirty ? "● " + Document.Name : Document.Name;
    public string Source => Document.Text;
    public string? FilePath => Document.Path;
    public string Status => IsDirty ? "未保存" : FilePath is null ? "新規文書" : "保存済み";
    public string Details => $"{(IsKinoko ? "Kinoko Markdown　│　" : "")}{GetEncodingName(Document.Encoding)}　│　{GetLineBreakName(Source)}　│　{Source.Replace("\r", "").Replace("\n", "").Length} 文字　{Source.ReplaceLineEndings("\n").Count(c => c == '\n') + 1} 行";
    private string _mode = "リッチ編集";
    public string Mode
    {
        get => _mode;
        set => _mode = value == "閲覧" ? "リッチ編集" : value;
    }

    /// <summary>画面上端に表示している原文の行（0始まり、端数は行内の位置）。</summary>
    public double TopLine { get; set; }

    /// <summary>次に表示するときにカーソルを置く行と列（1始まり）。</summary>
    public (int Line, int Column)? Caret { get; set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    public void RenewId() => Id = Guid.NewGuid();

    public static string GetEncodingName(DocumentEncoding encoding) => encoding switch
    {
        DocumentEncoding.Utf8Bom => "UTF-8（BOMあり）",
        DocumentEncoding.Cp932 => "Shift_JIS（CP932）",
        _ => "UTF-8（BOMなし）"
    };

    public static string GetLineBreakName(string text)
    {
        int crlf = text.Split("\r\n").Length - 1;
        int lf = text.Count(c => c == '\n') - crlf;
        int cr = text.Count(c => c == '\r') - crlf;
        return (crlf > 0, lf > 0, cr > 0) switch
        {
            // 改行のない文書は、これから入る改行を示す。Mac版の新規文書はLFとする。
            (false, false, false) when OperatingSystem.IsMacOS() => "LF",
            (_, false, false) => "CRLF",
            (false, true, false) => "LF",
            (false, false, true) => "CR",
            _ => "混在"
        };
    }
}
