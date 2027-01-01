using System.Diagnostics;
using System.Runtime.Versioning;
using Xunit;

namespace Kinoko.Core.Tests;

/// <summary>macOSでの保存で、上書きの保護と付加情報が保たれることを確かめる。</summary>
[SupportedOSPlatform("macos")]
public class MacFileTests
{
    public static bool IsMac => OperatingSystem.IsMacOS();

    private static string Run(string command, params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(command, arguments) { RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output;
    }

    private static Task<string> SaveAsync(string path) =>
        DocumentFile.SaveAsync(path, "編集"u8.ToArray(), DocumentFile.GetStamp("元"u8.ToArray()));

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public async Task KeepsPermissionsTagsAndCreationTime()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        var created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetCreationTimeUtc(path, created);
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        Run("/usr/bin/xattr", "-w", "com.apple.metadata:_kMDItemUserTags", "(\"重要\\n6\")", path);
        Run("/bin/chmod", "+a", "everyone deny execute", path);
        var before = DateTime.UtcNow.AddSeconds(-2);

        await SaveAsync(path);

        Assert.Equal("編集", File.ReadAllText(path));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead, File.GetUnixFileMode(path));
        Assert.Contains("重要", Run("/usr/bin/xattr", "-p", "com.apple.metadata:_kMDItemUserTags", path));
        Assert.Contains("everyone deny execute", Run("/bin/ls", "-le", path));
        Assert.Equal(created, File.GetCreationTimeUtc(path));
        Assert.True(File.GetLastWriteTimeUtc(path) >= before);
        Assert.Equal(["a.md"], folder.Files);
    }

    [Theory(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    [InlineData("/usr/bin/chflags", "uchg", "nouchg")]
    [InlineData("/bin/chmod", "a-w", "u+w")]
    public async Task DoesNotReplaceLockedOrReadOnlyFile(string command, string protect, string release)
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        Run(command, protect, path);
        try
        {
            var error = await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SaveAsync(path));
            Assert.Contains("ロック", DocumentWorkflow.Describe(error));
            // 別名で保存するときに、保護されたファイルを選んだ場合も同じ。
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => DocumentFile.SaveAsync(path, "別"u8.ToArray(), null));
            Assert.Equal("元", File.ReadAllText(path));
            Assert.Equal(["a.md"], folder.Files);
        }
        finally
        {
            Run(command, release, path);
        }
    }

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public async Task LeavesNoTemporaryFileWhenDeletionIsDenied()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        Run("/bin/chmod", "+a", "everyone deny delete", path);
        try
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => SaveAsync(path));
            Assert.Equal("元", File.ReadAllText(path));
            Assert.Equal(["a.md"], folder.Files);
        }
        finally
        {
            Run("/bin/chmod", "-N", path);
        }
    }

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public async Task SavesThroughSymbolicLink()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        File.CreateSymbolicLink(folder["link.md"], path);
        await SaveAsync(folder["link.md"]);
        Assert.Equal("編集", File.ReadAllText(path));
        Assert.Equal(path, File.ResolveLinkTarget(folder["link.md"], true)!.FullName);
    }

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public async Task ExplainsThatFileIsInUse()
    {
        using var folder = new TemporaryFolder();
        var path = folder.Write("a.md", "元"u8.ToArray());
        using var other = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var error = await Assert.ThrowsAnyAsync<IOException>(() => SaveAsync(path));
        Assert.Equal("別のアプリがファイルを使用しています。", DocumentWorkflow.Describe(error));
    }
}
