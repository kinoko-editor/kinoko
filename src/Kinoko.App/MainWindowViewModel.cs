using System.Collections.ObjectModel;
using System.ComponentModel;
using Kinoko.Core;

namespace Kinoko.App;

public sealed class DocumentTab : INotifyPropertyChanged
{
    public DocumentTab(Document document)
    {
        Document = document;
        document.Changed += () =>
        {
            PropertyChanged?.Invoke(this, new(nameof(Name)));
            PropertyChanged?.Invoke(this, new(nameof(Status)));
            PropertyChanged?.Invoke(this, new(nameof(Details)));
        };
    }

    public Document Document { get; }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public bool IsDirty => Document.IsDirty;
    public string Name => IsDirty ? "● " + Document.Name : Document.Name;
    public string Source => Document.Text;
    public string? FilePath => Document.Path;
    public string Status => IsDirty ? "未保存" : FilePath is null ? "新規文書" : "保存済み";
    public string Details => $"{GetEncodingName(Document.Encoding)}　│　{GetLineBreakName(Source)}　│　{Source.Replace("\r", "").Replace("\n", "").Length} 文字　{Source.ReplaceLineEndings("\n").Count(c => c == '\n') + 1} 行";
    public string Mode { get; set; } = "リッチ編集";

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
            (_, false, false) => "CRLF",
            (false, true, false) => "LF",
            (false, false, true) => "CR",
            _ => "混在"
        };
    }
}

public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private int _number;
    private int _zoom = 100;

    public ObservableCollection<DocumentTab> Tabs { get; } = [];
    public string[] Modes { get; } = ["閲覧", "リッチ編集", "ソース編集"];

    public int Zoom
    {
        get => _zoom;
        set
        {
            _zoom = Math.Clamp(value, 80, 150);
            PropertyChanged?.Invoke(this, new(nameof(Zoom)));
            PropertyChanged?.Invoke(this, new(nameof(BodySize)));
        }
    }

    public double BodySize => Zoom * 0.16;
    public event PropertyChangedEventHandler? PropertyChanged;

    public DocumentTab CreateTab()
    {
        if (Tabs.Count == 0) _number = 0;
        string name;
        // 復元した新規文書と同じ名前を付けない。
        do name = $"無題 {++_number}";
        while (Tabs.Any(tab => tab.Document.Name == name));
        return new DocumentTab(new Document(name));
    }
}
