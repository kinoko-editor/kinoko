using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Kinoko.Core.Tests;

/// <summary>Mac版の復元データが、版を替えても読め、ほかの人には読めないことを確かめる。</summary>
[SupportedOSPlatform("macos")]
public sealed class FileKeyProtectionTests : IDisposable
{
    private readonly TemporaryFolder _folder = new();
    private string KeyPath => Path.Combine(_folder["data"], "recovery.key");

    public static bool IsMac => OperatingSystem.IsMacOS();

    public void Dispose() => _folder.Dispose();

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public void KeepsTheKeyAcrossRestarts()
    {
        var data = Encoding.UTF8.GetBytes("未保存の本文");

        var stored = new FileKeyProtection(KeyPath).Protect(data);

        Assert.Equal(data, new FileKeyProtection(KeyPath).Unprotect(stored));
        Assert.DoesNotContain("未保存", Encoding.UTF8.GetString(stored));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(KeyPath));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(KeyPath)!));
    }

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public void RestrictsTheKeyToItsOwner()
    {
        _ = new FileKeyProtection(KeyPath);
        File.SetUnixFileMode(KeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.OtherRead);

        _ = new FileKeyProtection(KeyPath);

        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(KeyPath));
    }

    [Fact(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    public void ReplacesBrokenKey()
    {
        var stored = new FileKeyProtection(KeyPath).Protect([1, 2, 3]);
        File.WriteAllBytes(KeyPath, [0]);

        var renewed = new FileKeyProtection(KeyPath);

        Assert.ThrowsAny<CryptographicException>(() => renewed.Unprotect(stored));
        Assert.Equal([4], renewed.Unprotect(renewed.Protect([4])));
    }

    [Theory(Skip = "macOSだけの確認", SkipUnless = nameof(IsMac))]
    [InlineData(5)]
    [InlineData(28)]
    public void RejectsDamagedData(int length)
    {
        var protection = new FileKeyProtection(KeyPath);
        var stored = protection.Protect([1, 2, 3]);

        Assert.ThrowsAny<CryptographicException>(() => protection.Unprotect(stored[..length]));
        stored[^1] ^= 1;
        Assert.ThrowsAny<CryptographicException>(() => protection.Unprotect(stored));
    }
}
