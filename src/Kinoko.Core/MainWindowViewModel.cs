using System.Collections.ObjectModel;
using System.ComponentModel;

namespace Kinoko.Core;

/// <summary>メイン画面の状態。Windows版とMac版で共有する。</summary>
public sealed class MainWindowViewModel : INotifyPropertyChanged
{
    private int _number;
    private int _zoom = 100;

    public ObservableCollection<DocumentTab> Tabs { get; } = [];
    public string[] Modes { get; } = ["リッチ編集", "ソース編集"];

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

    public DocumentTab? CreatePlaceholder()
    {
        if (Tabs.Count != 0) return null;
        var tab = CreateTab();
        tab.IsPlaceholder = true;
        return tab;
    }

    public DocumentTab? PlaceholderToReplace() =>
        Tabs.Count == 1 && Tabs[0] is { IsPlaceholder: true, IsDirty: false, FilePath: null, Source.Length: 0 } tab
            ? tab : null;

    public DocumentTab CreateTab(DocumentFormat format = DocumentFormat.Markdown)
    {
        if (Tabs.Count == 0) _number = 0;
        string name;
        // 復元した新規文書と同じ名前を付けない。
        do name = $"無題 {++_number}";
        while (Tabs.Any(tab => tab.Document.Name == name));
        return new DocumentTab(new Document(name, format));
    }
}
