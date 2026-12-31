using System.Text;
using Xunit;

namespace Kinoko.Core.Tests;

public class DocumentWorkflowTests
{
    // 指定した順に回答し、表示された画面を記録する。
    private sealed class Prompts(params object?[] answers) : IDocumentPrompts
    {
        private readonly Queue<object?> _answers = new(answers);
        public List<string> Shown { get; } = [];
        public Action<string>? Before { get; init; }

        private T Next<T>(string name)
        {
            Shown.Add(name);
            Before?.Invoke(name);
            Assert.True(_answers.Count > 0, "想定外の確認: " + string.Join(", ", Shown));
            return (T)_answers.Dequeue()!;
        }

        public string? ChooseSavePath(Document d, DocumentEncoding e, string? x) => Next<string?>("path:" + e);
        public DocumentEncoding? ChooseEncoding(string p, byte[] b) => Next<DocumentEncoding?>("encoding");
        public UnsavedChoice ConfirmUnsaved(Document d, int n, int total) => Next<UnsavedChoice>($"unsaved:{d.Name}:{n}/{total}");
        public ConflictChoice ResolveConflict(Document d) => Next<ConflictChoice>("conflict");
        public bool ConfirmReload(Document d) => Next<bool>("reload");
        public SaveFailureChoice ReportSaveFailure(Document d, string m, bool retry) => Next<SaveFailureChoice>("failure:" + retry);
        public UnencodableChoice ReportUnencodable(Document d, UnencodableTextException e) => Next<UnencodableChoice>("unencodable");
        public void Locate(Document d, int line, int column) => Shown.Add($"locate:{line}:{column}");
        public void ReportReloadFailure(Document d, string m) => Shown.Add("reload-failure");
    }

    private static Document Open(string path, DocumentEncoding encoding = DocumentEncoding.Utf8)
    {
        var document = new Document("");
        document.Load(path, DocumentFile.Decode(File.ReadAllBytes(path), encoding)!);
        return document;
    }

    private static Document New(string name, string text)
    {
        var document = new Document(name);
        document.Update(text);
        return document;
    }

    [Fact]
    public async Task NewDocumentIsSavedAsUtf8WithoutBom()
    {
        using var folder = new TemporaryFolder();
        var document = New("無題 1", "一\r\n二");
        var prompts = new Prompts(folder["新規.md"]);
        Assert.True(await new DocumentWorkflow(prompts).SaveAsync(document));
        Assert.Equal("一\r\n二"u8.ToArray(), File.ReadAllBytes(folder["新規.md"]));
        Assert.False(document.IsDirty);
        Assert.Equal("新規.md", document.Name);
    }

    [Fact]
    public async Task UneditedSaveDoesNotTouchFile()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", [.. Encoding.ASCII.GetBytes("a"), 0xED, 0x40]);
        var time = File.GetLastWriteTimeUtc(path);
        Assert.True(await new DocumentWorkflow(new Prompts()).SaveAsync(Open(path, DocumentEncoding.Cp932)));
        Assert.Equal(time, File.GetLastWriteTimeUtc(path));
    }

    [Fact]
    public async Task FailedSaveCanContinueUnderAnotherName()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        File.SetAttributes(path, FileAttributes.ReadOnly);
        var document = Open(path);
        document.Update("編集");

        var back = new Prompts(SaveFailureChoice.Retry, SaveFailureChoice.Back);
        Assert.False(await new DocumentWorkflow(back).SaveAsync(document));
        Assert.True(document.IsDirty);
        Assert.Equal(path, document.Path);

        Assert.True(await new DocumentWorkflow(new Prompts(SaveFailureChoice.SaveAs, folder["b.md"])).SaveAsync(document));
        Assert.Equal("元"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal("編集"u8.ToArray(), File.ReadAllBytes(folder["b.md"]));
    }

    [Fact]
    public async Task ConflictCancelKeepsBothVersions()
    {
        using var folder = new TemporaryFolder();
        var document = ChangedExternally(folder, out var path);
        Assert.False(await new DocumentWorkflow(new Prompts(ConflictChoice.Cancel)).SaveAsync(document));
        Assert.Equal("編集", document.Text);
        Assert.Equal("外部", File.ReadAllText(path));
    }

    [Fact]
    public async Task ConflictSaveAsRejectsOriginalPath()
    {
        using var folder = new TemporaryFolder();
        var document = ChangedExternally(folder, out var path);
        var prompts = new Prompts(ConflictChoice.SaveAs, path.ToUpperInvariant(), folder["b.md"]);
        Assert.True(await new DocumentWorkflow(prompts).SaveAsync(document));
        Assert.Equal("外部", File.ReadAllText(path));
        Assert.Equal("編集", File.ReadAllText(folder["b.md"]));
    }

    [Fact]
    public async Task ReloadRequiresConfirmation()
    {
        using var folder = new TemporaryFolder();
        var document = ChangedExternally(folder, out _);
        var prompts = new Prompts(ConflictChoice.Reload, false, ConflictChoice.Reload, true);
        // 再読み込みは保存ではないため、終了処理は続けない。
        Assert.False(await new DocumentWorkflow(prompts).SaveAsync(document));
        Assert.Equal(["conflict", "reload", "conflict", "reload"], prompts.Shown);
        Assert.Equal("外部", document.Text);
        Assert.False(document.IsDirty);
    }

    [Fact]
    public async Task FailedReloadKeepsEdits()
    {
        using var folder = new TemporaryFolder();
        var document = ChangedExternally(folder, out var path);
        var prompts = new Prompts(ConflictChoice.Reload, true) { Before = name => { if (name == "reload") File.Delete(path); } };
        Assert.False(await new DocumentWorkflow(prompts).SaveAsync(document));
        Assert.Contains("reload-failure", prompts.Shown);
        Assert.Equal("編集", document.Text);
        Assert.True(document.IsDirty);
    }

    [Fact]
    public async Task UnencodableTextIsNeverReplaced()
    {
        using var folder = new TemporaryFolder();
        var original = DocumentFile.Encode("会議の記録", DocumentEncoding.Cp932);
        var path = folder.Write("a.md", original);
        var document = Open(path, DocumentEncoding.Cp932);
        document.Update("会議の記録📚");

        var locate = new Prompts(UnencodableChoice.Locate);
        Assert.False(await new DocumentWorkflow(locate).SaveAsync(document));
        Assert.Contains("locate:1:6", locate.Shown);
        Assert.False(await new DocumentWorkflow(new Prompts(UnencodableChoice.Cancel)).SaveAsync(document));
        Assert.True(document.IsDirty);

        var utf8 = new Prompts(UnencodableChoice.SaveAsUtf8, folder["b.md"]);
        Assert.True(await new DocumentWorkflow(utf8).SaveAsync(document));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal("会議の記録📚", File.ReadAllText(folder["b.md"]));
        Assert.Equal(DocumentEncoding.Utf8, document.Encoding);
    }

    [Fact]
    public async Task LossyDocumentIsNotOverwritten()
    {
        using var folder = new TemporaryFolder();
        byte[] original = [.. DocumentFile.Encode("会議の記録", DocumentEncoding.Cp932), 0xED, 0x40];
        var path = folder.Write("a.md", original);
        var document = Open(path, DocumentEncoding.Cp932);
        document.Update(document.Text + "追記");
        Assert.True(await new DocumentWorkflow(new Prompts(SaveFailureChoice.SaveAs, folder["b.md"])).SaveAsync(document));
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.EndsWith("追記", File.ReadAllText(folder["b.md"]));
    }

    [Fact]
    public async Task ClosingStopsWhenSaveIsCancelled()
    {
        var first = New("一", "甲");
        var second = New("二", "乙");
        var prompts = new Prompts(UnsavedChoice.Discard, UnsavedChoice.Save, null);
        Assert.False(await new DocumentWorkflow(prompts).ConfirmCloseAsync([first, second]));
        Assert.Equal(["unsaved:一:1/2", "unsaved:二:2/2", "path:Utf8"], prompts.Shown);
        // 破棄を選んだ文書も、終了が確定するまで残す。
        Assert.Equal("甲", first.Text);
        Assert.True(first.IsDirty);
    }

    [Fact]
    public async Task ClosingAsksAgainAboutLaterEdits()
    {
        var first = New("一", "甲");
        var second = New("二", "乙");
        var prompts = new Prompts(UnsavedChoice.Discard, UnsavedChoice.Discard, UnsavedChoice.Discard)
        {
            Before = name => { if (name.StartsWith("unsaved:二")) first.Update("甲の続き"); }
        };
        Assert.True(await new DocumentWorkflow(prompts).ConfirmCloseAsync([first, second]));
        Assert.Equal("unsaved:一:1/1", prompts.Shown[^1]);
    }

    [Fact]
    public async Task CancellingEncodingSelectionOpensNothing()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", Encoding.Unicode.GetBytes("abc"));
        Assert.Null(await new DocumentWorkflow(new Prompts([null])).ReadAsync(path));
        Assert.Equal(DocumentEncoding.Utf8,
            (await new DocumentWorkflow(new Prompts(DocumentEncoding.Utf8)).ReadAsync(path))!.Encoding);
    }

    private static Document ChangedExternally(TemporaryFolder folder, out string path)
    {
        path = folder.Write("a.md", "元"u8.ToArray());
        var document = Open(path);
        document.Update("編集");
        File.WriteAllText(path, "外部");
        return document;
    }
}
