using Kinoko.Core;
using Xunit;

namespace Kinoko.Core.Tests;

public class StartupTabTests
{
    [Fact]
    public void OnlyAutomaticBlankCanBeReplaced()
    {
        var model = new MainWindowViewModel();
        var blank = Assert.IsType<DocumentTab>(model.CreatePlaceholder());
        model.Tabs.Add(blank);
        Assert.Equal("リッチ編集", blank.Mode);
        Assert.Equal(new[] { "リッチ編集", "ソース編集" }, model.Modes);
        blank.Mode = "閲覧";
        Assert.Equal("リッチ編集", blank.Mode);
        Assert.False(blank.IsDirty);
        Assert.Same(blank, model.PlaceholderToReplace());
        Assert.Null(model.CreatePlaceholder());
        blank.Document.Update("設計");
        Assert.Null(model.PlaceholderToReplace());
        blank.Document.Update("");
        Assert.Null(model.PlaceholderToReplace());
    }

    [Fact]
    public void ExplicitAndSavedDocumentsStayOpen()
    {
        var model = new MainWindowViewModel();
        model.Tabs.Add(model.CreateTab());
        Assert.Null(model.PlaceholderToReplace());
        model.Tabs.Clear();
        var blank = model.CreatePlaceholder()!;
        model.Tabs.Add(blank);
        blank.Document.MarkSaved("saved.md", "", DocumentEncoding.Utf8, "test");
        Assert.Null(model.PlaceholderToReplace());
        Assert.Null(model.CreatePlaceholder());
    }
}
