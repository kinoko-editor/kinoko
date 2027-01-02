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

        private Task<T> Next<T>(string name)
        {
            Shown.Add(name);
            Before?.Invoke(name);
            Assert.True(_answers.Count > 0, "想定外の確認: " + string.Join(", ", Shown));
            return Task.FromResult((T)_answers.Dequeue()!);
        }

        public Task<int> ChooseAsync(string t, string h, string b, string[] c, int i) => Next<int>("choose:" + h);
        public Task<string?> ChooseSavePathAsync(Document d, DocumentEncoding e, string? x, bool export) => Next<string?>((export ? "export:" : "path:") + e);
        public Task<bool> ConfirmSettingsAsync(Document d, IReadOnlyList<string> s) => Next<bool>("settings:" + string.Join(",", s));
        public Task<KinokoSaveChoice> ConfirmFormatAsync(Document d, string p) => Next<KinokoSaveChoice>("format");
        public Task<bool> ConfirmExportAsync(Document d, string s) => Next<bool>("confirm:" + s);
        public Task<bool> ReportExportFailureAsync(string p, string m) => Next<bool>("export-failure:" + m);
        public bool IsOpened(string path) => path == Opened;
        public string? Opened { get; init; }
        public Task ReportExportStoppedAsync(Document d, IReadOnlyList<string> p)
        {
            Shown.Add("stopped:" + string.Join(",", p));
            return Task.CompletedTask;
        }
        public Task ReportExportedAsync(string p)
        {
            Shown.Add("exported");
            return Task.CompletedTask;
        }
        public Task<DocumentEncoding?> ChooseEncodingAsync(string p, byte[] b) => Next<DocumentEncoding?>("encoding");
        public Task<UnsavedChoice> ConfirmUnsavedAsync(Document d, int n, int total) => Next<UnsavedChoice>($"unsaved:{d.Name}:{n}/{total}");
        public Task<ConflictChoice> ResolveConflictAsync(Document d) => Next<ConflictChoice>("conflict");
        public Task<bool> ConfirmReloadAsync(Document d) => Next<bool>("reload");
        public Task<SaveFailureChoice> ReportSaveFailureAsync(Document d, string m, bool retry) => Next<SaveFailureChoice>("failure:" + retry);
        public Task<UnencodableChoice> ReportUnencodableAsync(Document d, UnencodableTextException e) => Next<UnencodableChoice>("unencodable");
        public void Locate(Document d, int line, int column) => Shown.Add($"locate:{line}:{column}");
        public Task ReportReloadFailureAsync(Document d, string m)
        {
            Shown.Add("reload-failure");
            return Task.CompletedTask;
        }
    }

    // 文言と選択肢の並びは共通の処理に任せ、選んだ位置だけを返す画面。
    private sealed class Choices(int answer) : IDocumentPrompts
    {
        public (string Title, string Heading, string Body, string[] Choices, int Default) Shown { get; private set; }

        public Task<int> ChooseAsync(string title, string heading, string body, string[] choices, int defaultIndex)
        {
            Shown = (title, heading, body, choices, defaultIndex);
            // 閉じた場合と同じく、範囲外は最後の選択肢とする。
            return Task.FromResult(answer < 0 ? choices.Length - 1 : answer);
        }

        public Task<string?> ChooseSavePathAsync(Document d, DocumentEncoding e, string? x, bool export) => throw new NotSupportedException();
        public Task<DocumentEncoding?> ChooseEncodingAsync(string p, byte[] b) => throw new NotSupportedException();
        public void Locate(Document d, int line, int column) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData(0, UnsavedChoice.Save, ConflictChoice.SaveAs, SaveFailureChoice.SaveAs, SaveFailureChoice.SaveAs, UnencodableChoice.Locate, true)]
    [InlineData(1, UnsavedChoice.Discard, ConflictChoice.Reload, SaveFailureChoice.Retry, SaveFailureChoice.Back, UnencodableChoice.SaveAsUtf8, false)]
    [InlineData(-1, UnsavedChoice.Cancel, ConflictChoice.Cancel, SaveFailureChoice.Back, SaveFailureChoice.Back, UnencodableChoice.Cancel, false)]
    public async Task ChosenPositionMapsToTheShownOperation(int answer, UnsavedChoice unsaved, ConflictChoice conflict,
        SaveFailureChoice retryable, SaveFailureChoice final, UnencodableChoice unencodable, bool first)
    {
        var screen = new Choices(answer);
        IDocumentPrompts prompts = screen;
        var document = New("一", "甲");

        Assert.Equal(unsaved, await prompts.ConfirmUnsavedAsync(document, 2, 3));
        Assert.Contains("2 / 3", screen.Shown.Title);
        Assert.Equal(conflict, await prompts.ResolveConflictAsync(document));
        Assert.Equal(retryable, await prompts.ReportSaveFailureAsync(document, "理由", true));
        Assert.Contains("理由", screen.Shown.Body);
        Assert.Equal(final, await prompts.ReportSaveFailureAsync(document, "理由", false));
        Assert.Equal(unencodable, await prompts.ReportUnencodableAsync(document, new UnencodableTextException("📚", 12, 8)));
        Assert.Contains("12行 8列", screen.Shown.Body);
        Assert.Equal(first, await prompts.ReportOpenFailureAsync("/一.md", "理由"));

        Assert.Equal(first, await prompts.ConfirmReloadAsync(document));
        // 破棄につながる確認では、取り消しを初期選択にする。
        Assert.Equal("キャンセル", screen.Shown.Choices[screen.Shown.Default]);
    }

    // 「*」を専用の書式、「!」を解釈できない設定とみなす。
    private sealed class Markup : IKinokoMarkup
    {
        public IReadOnlyList<string> FindSettings(string text) => text.Contains('*') ? ["1行目"] : [];
        public StandardExport Export(string text) => text.Contains('!') ? new(null, "", ["不正"]) : new(text.Replace("*", ""), "要約", []);
    }

    private static DocumentWorkflow WithMarkup(Prompts prompts) => new(prompts, new Markup());

    [Fact]
    public async Task ExportLeavesDocumentUnchanged()
    {
        using var folder = new TemporaryFolder();
        var document = Open(folder.Write("a.knmd", "*一\r\n"u8.ToArray()));
        document.Update("*二\r\n");
        int changes = 0;
        document.Changed += () => changes++;
        var prompts = new Prompts(true, folder["b.md"]);
        Assert.True(await WithMarkup(prompts).ExportAsync(document));
        Assert.Equal(["confirm:要約", "export:Utf8", "exported"], prompts.Shown);
        Assert.Equal("二\r\n"u8.ToArray(), File.ReadAllBytes(folder["b.md"]));
        Assert.Equal("*一\r\n"u8.ToArray(), File.ReadAllBytes(folder["a.knmd"]));
        Assert.Equal((folder["a.knmd"], "a.knmd", DocumentFormat.Kinoko, true, 0), (document.Path, document.Name, document.Format, document.IsDirty, changes));
    }

    [Fact]
    public async Task ExportRejectsOriginalOpenedAndOtherTypes()
    {
        using var folder = new TemporaryFolder();
        var document = Open(folder.Write("a.knmd", "*一"u8.ToArray()));
        folder.Write("c.md", "他"u8.ToArray());
        var prompts = new Prompts(true, folder["a.knmd"], true, folder["b.txt"], true, folder["c.md"], false) { Opened = folder["c.md"] };
        Assert.False(await WithMarkup(prompts).ExportAsync(document));
        Assert.Equal(3, prompts.Shown.Count(name => name.StartsWith("export-failure")));
        Assert.Equal("他"u8.ToArray(), File.ReadAllBytes(folder["c.md"]));
        Assert.False(File.Exists(folder["b.txt"]));
    }

    [Fact]
    public async Task ExportStopsWithoutWriting()
    {
        var prompts = new Prompts();
        Assert.False(await WithMarkup(prompts).ExportAsync(New("無題", "*!")));
        Assert.Equal(["stopped:不正"], prompts.Shown);
        Assert.False(await WithMarkup(new Prompts(false)).ExportAsync(New("無題", "*")));
    }

    [Fact]
    public async Task ExportAsksAgainWhenTextChangedWhileConfirming()
    {
        using var folder = new TemporaryFolder();
        var document = New("無題", "*一");
        bool changed = false;
        var prompts = new Prompts(true, true, folder["b.md"])
        {
            Before = name =>
            {
                if (!changed && name.StartsWith("confirm")) document.Update("*二");
                changed = true;
            }
        };
        Assert.True(await WithMarkup(prompts).ExportAsync(document));
        Assert.Equal("二", File.ReadAllText(folder["b.md"]));
    }

    [Fact]
    public async Task SavingAsKinokoNeedsConfirmationOnlyWithSettings()
    {
        using var folder = new TemporaryFolder();
        var document = New("無題", "*一");
        Assert.False(await WithMarkup(new Prompts(folder["a.knmd"], false)).SaveAsAsync(document));
        Assert.False(File.Exists(folder["a.knmd"]));
        Assert.Equal(DocumentFormat.Markdown, document.Format);
        Assert.True(await WithMarkup(new Prompts(folder["a.knmd"], true)).SaveAsAsync(document));
        Assert.Equal(DocumentFormat.Kinoko, document.Format);
        Assert.Equal("*一", File.ReadAllText(folder["a.knmd"]));

        var plain = New("無題", "一");
        Assert.True(await WithMarkup(new Prompts(folder["b.knmd"])).SaveAsAsync(plain));
        Assert.Equal(DocumentFormat.Kinoko, plain.Format);
    }

    [Fact]
    public async Task KinokoDocumentIsNotSavedUnderAnotherType()
    {
        using var folder = new TemporaryFolder();
        var document = new Document("無題", DocumentFormat.Kinoko);
        document.Update("*一");
        var prompts = new Prompts(folder["a.md"], KinokoSaveChoice.Rename, folder["a.txt"], KinokoSaveChoice.Rename, folder["a.knmd"]);
        Assert.True(await WithMarkup(prompts).SaveAsync(document));
        Assert.False(File.Exists(folder["a.md"]));
        Assert.Equal("*一", File.ReadAllText(folder["a.knmd"]));

        // 書き出しは保存ではないため、終了処理は続けない。
        document.Update("*二");
        Assert.False(await WithMarkup(new Prompts(folder["b.md"], KinokoSaveChoice.Export, true)).SaveAsAsync(document));
        Assert.Equal("二", File.ReadAllText(folder["b.md"]));
        Assert.True(document.IsDirty);
        Assert.Equal(folder["a.knmd"], document.Path);
    }

    [Theory]
    [InlineData("a.md", DocumentFormat.Markdown)]
    [InlineData("a.MARKDOWN", DocumentFormat.Markdown)]
    [InlineData("a.Knmd", DocumentFormat.Kinoko)]
    [InlineData("a.txt", null)]
    [InlineData(null, null)]
    public void FormatComesFromExtension(string? path, DocumentFormat? format) => Assert.Equal(format, DocumentFormats.FromPath(path));

    [Theory]
    [InlineData("無題 1", DocumentFormat.Kinoko, "無題 1.knmd")]
    [InlineData("a.knmd", DocumentFormat.Markdown, "a.md")]
    [InlineData("a.markdown", DocumentFormat.Markdown, "a.markdown")]
    [InlineData("第1.2版", DocumentFormat.Markdown, "第1.2版.md")]
    public void SuggestsNameWithMatchingExtension(string name, DocumentFormat format, string expected) =>
        Assert.Equal(expected, DocumentFormats.SuggestName(new(name), format));

    [Fact]
    public void DecomposedNameIsTheSameFileOnlyOnMac() =>
        Assert.Equal(OperatingSystem.IsMacOS(), DocumentWorkflow.IsSamePath("/メモ/がぞう.md", "/メモ/か\u3099ぞう.md"));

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
