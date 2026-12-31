using System.Text;
using Xunit;

namespace Kinoko.Core.Tests;

public class DocumentFileTests
{
    private static readonly Encoding Cp932 = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

    public static TheoryData<DocumentEncoding, string, bool> Formats()
    {
        var data = new TheoryData<DocumentEncoding, string, bool>();
        foreach (var encoding in Enum.GetValues<DocumentEncoding>())
            foreach (var newline in new[] { "\r\n", "\n" })
                foreach (var end in new[] { true, false })
                    data.Add(encoding, newline, end);
        return data;
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task EditingOneCharacterKeepsOtherBytes(DocumentEncoding encoding, string newline, bool end)
    {
        using var folder = new TemporaryFolder();
        var source = $"# 設計書{newline}{newline}甲の説明{newline}終わり{(end ? newline : "")}";
        byte[] Bytes(string text) => encoding switch
        {
            DocumentEncoding.Utf8Bom => [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes(text)],
            DocumentEncoding.Cp932 => Cp932.GetBytes(text),
            _ => Encoding.UTF8.GetBytes(text)
        };
        var path = folder.Write("a.md", Bytes(source));

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(encoding, DocumentFile.Detect(bytes));
        var content = DocumentFile.Decode(bytes, encoding)!;
        Assert.Equal(source, content.Text);
        Assert.True(content.IsLossless);
        var changed = content.Text.Replace("甲", "乙");
        await DocumentFile.SaveAsync(path, DocumentFile.Encode(changed, content.Encoding), content.Stamp);

        Assert.Equal(Bytes(source.Replace("甲", "乙")), File.ReadAllBytes(path));
        Assert.Equal(["a.md"], folder.Files);
    }

    [Fact]
    public void LeavesUncertainEncodingToUser()
    {
        var eucJp = CodePagesEncodingProvider.Instance.GetEncoding(51932)!.GetBytes("設計書の概要を説明する");
        Assert.Null(DocumentFile.Detect(eucJp));
        Assert.Null(DocumentFile.Detect(Encoding.Unicode.GetBytes("abc")));
        Assert.Null(DocumentFile.Detect([0xEF, 0xBB, 0xBF, 0x83, 0x65, 0xFF]));
        Assert.Equal(DocumentEncoding.Utf8, DocumentFile.Detect([]));
    }

    [Fact]
    public void KeepsMixedLineBreaks()
    {
        const string text = "一\r\n二\n三\r\n\n四";
        var bytes = Encoding.UTF8.GetBytes(text);
        Assert.Equal(bytes, DocumentFile.Encode(DocumentFile.Decode(bytes, DocumentEncoding.Utf8)!.Text, DocumentEncoding.Utf8));
    }

    [Theory]
    [InlineData("一行目\r\n二行📚目", 2, 3, "📚")]
    [InlineData("一\n二\n\n©", 4, 1, "©")]
    public void ReportsUnencodablePosition(string text, int line, int column, string character)
    {
        var error = Assert.Throws<UnencodableTextException>(() => DocumentFile.Encode(text, DocumentEncoding.Cp932));
        Assert.Equal((line, column, character), (error.Line, error.Column, error.Character));
    }

    [Fact]
    public void DetectsBytesThatCannotBeRestored()
    {
        // NEC選定IBM拡張文字は、同じ文字でも別のコードで書き戻される。
        byte[] bytes = [.. Cp932.GetBytes("会議の記録と"), 0xED, 0x40];
        var content = DocumentFile.Decode(bytes, DocumentEncoding.Cp932)!;
        Assert.Equal("会議の記録と纊", content.Text);
        Assert.False(content.IsLossless);
        Assert.Null(DocumentFile.TryDecode([0x41, 0x81, 0xAD], DocumentEncoding.Cp932));
        Assert.Null(DocumentFile.TryDecode([0x41, 0x81], DocumentEncoding.Cp932));
    }

    [Fact]
    public async Task StopsWhenFileWasChangedExternally()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        var stamp = DocumentFile.GetStamp("元"u8.ToArray());
        File.WriteAllBytes(path, "外部"u8.ToArray());
        await Assert.ThrowsAsync<DocumentConflictException>(() => DocumentFile.SaveAsync(path, "編集"u8.ToArray(), stamp));
        Assert.Equal("外部"u8.ToArray(), File.ReadAllBytes(path));
        Assert.Equal(["a.md"], folder.Files);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailureKeepsOriginalAndRemovesTemporaryFile(bool locked)
    {
        using var folder = new TemporaryFolder();
        var original = "元の内容"u8.ToArray();
        var path = folder.Write("a.md", original);
        if (!locked) File.SetAttributes(path, FileAttributes.ReadOnly);
        using (locked ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read) : null)
        {
            var error = await Record.ExceptionAsync(() =>
                DocumentFile.SaveAsync(path, "編集"u8.ToArray(), DocumentFile.GetStamp(original)));
            Assert.True(error is not null && DocumentWorkflow.IsFileError(error), error?.ToString());
        }
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(["a.md"], folder.Files);
    }
}
