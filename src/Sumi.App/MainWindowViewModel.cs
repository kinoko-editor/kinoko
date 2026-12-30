using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Sumi.App;

public sealed class DocumentTab(string name) : INotifyPropertyChanged
{
    private string _source = "";
    private string _original = "";
    public Guid Id { get; } = Guid.NewGuid();
    public bool IsDirty => _source != _original;
    public string Name => IsDirty ? "● " + name : name;
    public event PropertyChangedEventHandler? PropertyChanged;

    public void UpdateSource(string value)
    {
        if (_source == value) return;
        _source = value;
        PropertyChanged?.Invoke(this, new(nameof(Name)));
        PropertyChanged?.Invoke(this, new(nameof(Status)));
        PropertyChanged?.Invoke(this, new(nameof(Details)));
    }
    public string Source { get => _source; init => _source = _original = value; }
    public string? FilePath { get; init; }
    public string Status => IsDirty ? "未保存" : FilePath is null ? "新規文書" : "保存済み";
    public string Details => $"UTF-8　│　{(Source.Contains("\r\n") ? "CRLF" : Source.Contains('\n') ? "LF" : "CRLF")}　│　{Source.Replace("\r", "").Replace("\n", "").Length} 文字　{Source.Count(c => c == '\n') + 1} 行";
    public string Mode { get; set; } = "リッチ編集";

    /// <summary>画面上端に表示している原文の行（0始まり、端数は行内の位置）。</summary>
    public double TopLine { get; set; }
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

    public DocumentTab AddTab()
    {
        if (Tabs.Count == 0) _number = 0;
        var tab = new DocumentTab($"無題 {++_number}");
        Tabs.Add(tab);
        return tab;
    }
}
