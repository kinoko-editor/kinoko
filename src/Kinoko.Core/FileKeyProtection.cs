using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace Kinoko.Core;

/// <summary>
/// 復元データをAES-GCMで暗号化する。鍵は利用者本人だけが読めるファイルに置き、アプリの版が替わっても同じものを使う。
/// Windows版は、OSが利用者ごとに鍵を管理するDPAPIを使う。
/// </summary>
[UnsupportedOSPlatform("windows")]
public sealed class FileKeyProtection
{
    private const int KeySize = 32, NonceSize = 12, TagSize = 16;
    private const UnixFileMode Owner = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private readonly byte[] _key;

    public FileKeyProtection(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // 壊れた鍵では前回のデータを読めないため、作り直して今回の作業の保護を始める。
        if (!File.Exists(path) || new FileInfo(path).Length != KeySize) CreateKey(path);
        if (File.GetUnixFileMode(path) != Owner) File.SetUnixFileMode(path, Owner);
        _key = File.ReadAllBytes(path);
    }

    private static void CreateKey(string path)
    {
        // 途中まで書いた鍵を使わないよう、書き終えてから置く。
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        using (var stream = new FileStream(temporary, new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, UnixCreateMode = Owner }))
        {
            stream.Write(RandomNumberGenerator.GetBytes(KeySize));
            stream.Flush(true);
        }
        File.Move(temporary, path, true);
    }

    public byte[] Protect(byte[] data)
    {
        var result = new byte[NonceSize + TagSize + data.Length];
        var nonce = result.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, data, result.AsSpan(NonceSize + TagSize), result.AsSpan(NonceSize, TagSize));
        return result;
    }

    public byte[] Unprotect(byte[] data)
    {
        if (data.Length < NonceSize + TagSize) throw new CryptographicException("復元データが途中で切れています。");
        var result = new byte[data.Length - NonceSize - TagSize];
        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), result);
        return result;
    }
}
