using System.Security.Cryptography;
using Xunit;

namespace Kinoko.Core.Tests;

public class RecoveryTests
{
    private static readonly Func<byte[], byte[]> Flip = bytes => [.. bytes.Select(b => (byte)~b)];

    private static RecoveryStore Create(TemporaryFolder folder, Func<byte[], byte[]>? protect = null) =>
        new(folder["Recovery"], protect ?? Flip, Flip);

    private static Document Edited(TemporaryFolder folder, string name, string text)
    {
        var bytes = "元"u8.ToArray();
        var path = folder.Write(name, bytes);
        var document = new Document("");
        document.Load(path, DocumentFile.Decode(bytes, DocumentEncoding.Utf8)!);
        document.Update(text);
        return document;
    }

    // ロックだけを解放し、記録を消さずに終わった状態を作る。
    private static async Task CrashAsync(TemporaryFolder folder, params Document[] documents)
    {
        using var store = Create(folder);
        await store.UpdateAsync([.. documents.Select(d => (d, d.Text))]);
    }

    [Fact]
    public async Task RestoresDocumentsWithoutChangingOriginals()
    {
        using var folder = new TemporaryFolder();
        var untitled = new Document("無題 1");
        untitled.Update("新規の内容");
        await CrashAsync(folder, Edited(folder, "a.md", "編集\r\n内容\n"), untitled);

        using var store = Create(folder);
        var candidates = store.GetCandidates();
        Assert.Equal(2, candidates.Count);
        var restored = await store.RestoreAsync(candidates.Single(c => c.Entry!.Name == "a.md"));
        Assert.Equal("編集\r\n内容\n", restored.Text);
        Assert.True(restored.IsDirty);
        Assert.Equal(folder["a.md"], restored.Path);
        Assert.Equal("元"u8.ToArray(), File.ReadAllBytes(folder["a.md"]));
        Assert.Equal("無題 1", Assert.Single(store.GetCandidates()).Entry!.Name);
    }

    [Fact]
    public async Task RestoresFormatWithoutPath()
    {
        using var folder = new TemporaryFolder();
        var untitled = new Document("無題 1", DocumentFormat.Kinoko);
        untitled.Update("新規の内容");
        await CrashAsync(folder, untitled);
        using var store = Create(folder);
        Assert.Equal(DocumentFormat.Kinoko, (await store.RestoreAsync(store.GetCandidates().Single())).Format);
    }

    // 形式を記録していない版が残したデータも、ファイル名から形式を決めて復元できる。
    [Theory]
    [InlineData("\"/文書/a.knmd\"", DocumentFormat.Kinoko)]
    [InlineData("\"/文書/a.md\"", DocumentFormat.Markdown)]
    [InlineData("null", DocumentFormat.Markdown)]
    public void ReadsRecordWithoutFormat(string path, DocumentFormat format)
    {
        var json = $$"""{"Name":"a","Path":{{path}},"Encoding":0,"Stamp":null,"IsLossless":true,"Text":"本文","SavedAt":"2026-12-01T00:00:00+09:00"}""";
        var document = new Document("");
        document.Restore(System.Text.Json.JsonSerializer.Deserialize<RecoveryEntry>(json)!);
        Assert.Equal((format, "本文"), (document.Format, document.Text));
    }

    [Fact]
    public async Task RestoredDocumentSurvivesAnotherCrashUntilSaved()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        using (var second = Create(folder)) await second.RestoreAsync(second.GetCandidates().Single());
        using (var third = Create(folder))
        {
            var document = await third.RestoreAsync(third.GetCandidates().Single());
            document.MarkSaved(document.Path!, document.Text, document.Encoding, "");
            await third.UpdateAsync([(document, document.Text)]);
        }
        using var last = Create(folder);
        Assert.Empty(last.GetCandidates());
    }

    [Fact]
    public async Task RestoredDocumentStillDetectsExternalChange()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        File.WriteAllText(folder["a.md"], "外部");
        using var store = Create(folder);
        var document = await store.RestoreAsync(store.GetCandidates().Single());
        await Assert.ThrowsAsync<DocumentConflictException>(() =>
            DocumentFile.SaveAsync(document.Path!, DocumentFile.Encode(document.Text, document.Encoding), document.Stamp));
    }

    [Fact]
    public async Task IgnoresSessionsStillRunning()
    {
        using var folder = new TemporaryFolder();
        using var running = Create(folder);
        var document = Edited(folder, "a.md", "編集");
        await running.UpdateAsync([(document, document.Text)]);
        using var other = Create(folder);
        Assert.Empty(other.GetCandidates());
    }

    [Fact]
    public async Task DiscardAndNormalExitLeaveNothing()
    {
        using var folder = new TemporaryFolder();
        using (var store = Create(folder))
        {
            var first = Edited(folder, "a.md", "一");
            var second = Edited(folder, "b.md", "二");
            await store.UpdateAsync([(first, "一"), (second, "二")]);
            await store.ForgetAsync(first);
            await store.ForgetAsync(second);
        }
        Assert.Empty(Directory.GetDirectories(folder["Recovery"]));
    }

    [Fact]
    public async Task FailedUpdateKeepsPreviousData()
    {
        using var folder = new TemporaryFolder();
        bool fail = false;
        using (var store = Create(folder, bytes => fail ? throw new CryptographicException() : Flip(bytes)))
        {
            var document = Edited(folder, "a.md", "一回目");
            await store.UpdateAsync([(document, "一回目")]);
            fail = true;
            await Assert.ThrowsAsync<CryptographicException>(() => store.UpdateAsync([(document, "二回目")]));
        }
        using var next = Create(folder);
        Assert.Equal("一回目", next.GetCandidates().Single().Entry!.Text);
    }

    [Fact]
    public async Task DamagedDataIsReportedAndKept()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        using var store = Create(folder);
        var file = store.GetCandidates().Single().File;
        File.WriteAllBytes(file, [1, 2, 3]);
        var damaged = store.GetCandidates().Single();
        Assert.Null(damaged.Entry);
        await Assert.ThrowsAsync<IOException>(() => store.RestoreAsync(damaged));
        Assert.True(File.Exists(file));
    }

    private static RecoveryStore CreateMoved(TemporaryFolder folder, Func<byte[], byte[]>? protect = null) =>
        new(folder["New"], protect ?? Flip, Flip, folder["Recovery"]);

    [Fact]
    public async Task DataInPreviousFolderMovesToNewFolderWhenRestored()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        using (var store = CreateMoved(folder))
        {
            var candidate = store.GetCandidates().Single();
            Assert.StartsWith(folder["Recovery"], candidate.File);
            Assert.Equal("編集", (await store.RestoreAsync(candidate)).Text);
            Assert.False(File.Exists(candidate.File));
        }
        Assert.Empty(Directory.GetDirectories(folder["Recovery"]));
        using var next = CreateMoved(folder);
        var moved = next.GetCandidates().Single();
        Assert.StartsWith(folder["New"], moved.File);
        Assert.Equal("編集", moved.Entry!.Text);
    }

    [Fact]
    public async Task FailedMoveKeepsDataInPreviousFolder()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        using (var store = CreateMoved(folder, _ => throw new CryptographicException()))
            await Assert.ThrowsAsync<CryptographicException>(() => store.RestoreAsync(store.GetCandidates().Single()));
        using var next = CreateMoved(folder);
        var kept = next.GetCandidates().Single();
        Assert.StartsWith(folder["Recovery"], kept.File);
        Assert.Equal("編集", kept.Entry!.Text);
    }

    [Fact]
    public async Task PostponedDataStaysInPreviousFolder()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        using (var store = CreateMoved(folder)) Assert.Single(store.GetCandidates());
        using var next = CreateMoved(folder);
        Assert.Equal("編集", next.GetCandidates().Single().Entry!.Text);
    }

    [Fact]
    public async Task PreviousVersionStillRunningIsLeftAlone()
    {
        using var folder = new TemporaryFolder();
        using var running = Create(folder);
        var document = Edited(folder, "a.md", "一回目");
        await running.UpdateAsync([(document, document.Text)]);
        using (var store = CreateMoved(folder)) Assert.Empty(store.GetCandidates());
        document.Update("二回目");
        await running.UpdateAsync([(document, document.Text)]);
        Assert.Single(Directory.GetFiles(folder["Recovery"], "*.recovery", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task DamagedDataInPreviousFolderIsReportedAndKept()
    {
        using var folder = new TemporaryFolder();
        await CrashAsync(folder, Edited(folder, "a.md", "編集"));
        var file = Directory.GetFiles(folder["Recovery"], "*.recovery", SearchOption.AllDirectories).Single();
        File.WriteAllBytes(file, [1, 2, 3]);
        using (var store = CreateMoved(folder))
        {
            var damaged = store.GetCandidates().Single();
            Assert.Null(damaged.Entry);
            Assert.NotNull(damaged.Error);
        }
        Assert.True(File.Exists(file));
    }

    [Fact]
    public void MissingPreviousFolderIsNotCreated()
    {
        using var folder = new TemporaryFolder();
        using var store = CreateMoved(folder);
        Assert.Empty(store.GetCandidates());
        Assert.False(Directory.Exists(folder["Recovery"]));
    }

    [Fact]
    public void RecentFilesTakeOverPreviousListWithoutChangingIt()
    {
        using var folder = new TemporaryFolder();
        new RecentFiles(folder["old.json"]).Add(folder["a.md"]);
        var before = File.ReadAllBytes(folder["old.json"]);
        var recent = new RecentFiles(folder["new.json"], folder["old.json"]);
        Assert.Equal([folder["a.md"]], recent.Load());
        recent.Add(folder["b.md"]);
        Assert.Equal([folder["b.md"], folder["a.md"]], recent.Load());
        recent.Remove(folder["b.md"]);
        recent.Remove(folder["a.md"]);
        Assert.Empty(recent.Load());
        Assert.Equal(before, File.ReadAllBytes(folder["old.json"]));
    }

    [Fact]
    public void UnreadablePreviousListDoesNotStopNewList()
    {
        using var folder = new TemporaryFolder();
        File.WriteAllText(folder["old.json"], "{壊れた");
        var recent = new RecentFiles(folder["new.json"], folder["old.json"]);
        Assert.Empty(recent.Load());
        using (File.Open(folder["old.json"], FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Empty(recent.Load());
            recent.Add(folder["a.md"]);
        }
        Assert.Equal([folder["a.md"]], recent.Load());
    }

    [Fact]
    public void RecentFilesAreOrderedWithoutDuplicates()
    {
        using var folder = new TemporaryFolder();
        var recent = new RecentFiles(folder["recent.json"]);
        Assert.Empty(recent.Load());
        for (int i = 0; i < 25; i++) recent.Add(folder[$"{i}.md"]);
        recent.Add(folder["10.MD"]);
        Assert.Equal(20, recent.Load().Count);
        Assert.Equal(folder["10.MD"], recent.Load()[0]);
        Assert.Single(recent.Load(), p => p.EndsWith("10.md", StringComparison.OrdinalIgnoreCase));
        recent.Remove(folder["10.md"]);
        Assert.DoesNotContain(folder["10.MD"], recent.Load());
        File.WriteAllText(folder["recent.json"], "{壊れた");
        Assert.Empty(recent.Load());
    }
}
