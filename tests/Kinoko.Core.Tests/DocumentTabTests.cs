using Xunit;

namespace Kinoko.Core.Tests;

public class DocumentTabTests
{
    [Fact]
    public void ShowsUnsavedChanges()
    {
        var tab = new MainWindowViewModel().CreateTab();
        var changed = new List<string?>();
        tab.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        Assert.Equal(("無題 1", "新規文書", "リッチ編集"), (tab.Name, tab.Status, tab.Mode));
        tab.Document.Update("きのこ\n二行目");

        Assert.Equal(("● 無題 1", "未保存"), (tab.Name, tab.Status));
        Assert.EndsWith("6 文字　2 行", tab.Details);
        Assert.Equal([nameof(tab.Name), nameof(tab.Status), nameof(tab.Details)], changed);
    }

    [Theory]
    [InlineData("a\r\nb", "CRLF")]
    [InlineData("a\nb", "LF")]
    [InlineData("a\rb", "CR")]
    [InlineData("a\r\nb\nc", "混在")]
    public void NamesLineBreaks(string text, string expected) => Assert.Equal(expected, DocumentTab.GetLineBreakName(text));

    [Fact]
    public void NewDocumentUsesLineBreakOfPlatform() =>
        Assert.Equal(OperatingSystem.IsMacOS() ? "LF" : "CRLF", DocumentTab.GetLineBreakName(""));

    [Fact]
    public void NumbersNewDocumentsWithoutDuplicates()
    {
        var model = new MainWindowViewModel();
        // 復元した新規文書と同じ名前は飛ばす。
        model.Tabs.Add(new DocumentTab(new Document("無題 1")));
        model.Tabs.Add(model.CreateTab());
        Assert.Equal("無題 2", model.Tabs[1].Name);

        model.Tabs.RemoveAt(1);
        Assert.Equal("無題 3", model.CreateTab().Name);

        model.Tabs.Clear();
        Assert.Equal("無題 1", model.CreateTab().Name);
    }

    [Theory]
    [InlineData(100, 100, 16)]
    [InlineData(10, 80, 12.8)]
    [InlineData(500, 150, 24)]
    public void KeepsZoomInRange(int value, int expected, double size)
    {
        var model = new MainWindowViewModel { Zoom = value };
        Assert.Equal(expected, model.Zoom);
        Assert.Equal(size, model.BodySize, 3);
    }
}
