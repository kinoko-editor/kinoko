using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Kinoko.Core;

/// <summary>
/// macOSでファイルを置き換えるための処理。macOSの置き換えはフォルダーの権限だけで成功し、
/// 元の付加情報も残らないため、Windowsと同じ保護をここで補う。
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacFile
{
    private const int DeleteAllowed = 1 << 12; // _DELETE_OK
    private const uint AclStatAndAttributes = 1 | 2 | 4; // COPYFILE_ACL | COPYFILE_STAT | COPYFILE_XATTR

    /// <summary>読み取り専用、ロック中、使用中のファイルなら例外を発生させる。内容は変えない。</summary>
    public static void EnsureReplaceable(string path)
    {
        using (new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None)) { }
        // 削除を禁じたファイルは置き換えられない。付加情報を写した一時ファイルも消せなくなるため、先に止める。
        if (access(path, DeleteAllowed) != 0)
            throw new UnauthorizedAccessException(Marshal.GetLastPInvokeErrorMessage());
    }

    /// <summary>権限、タグなどの付加情報、作成日時を写す。更新日時は現在の時刻にする。</summary>
    public static void CopyMetadata(string source, string target)
    {
        var created = File.GetCreationTimeUtc(source);
        if (copyfile(source, target, 0, AclStatAndAttributes) != 0)
            throw new IOException("ファイルの権限やタグを引き継げません。" + Marshal.GetLastPInvokeErrorMessage());
        File.SetCreationTimeUtc(target, created);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);
    }

    [DllImport("libSystem.dylib", SetLastError = true)]
    private static extern int access([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int mode);

    [DllImport("libSystem.dylib", SetLastError = true)]
    private static extern int copyfile([MarshalAs(UnmanagedType.LPUTF8Str)] string from,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string to, nint state, uint flags);
}
