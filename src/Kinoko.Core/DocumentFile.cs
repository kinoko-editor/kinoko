using System.Security.Cryptography;
using System.Text;

namespace Kinoko.Core;

public enum DocumentEncoding
{
    Utf8,
    Utf8Bom,
    Cp932
}

/// <summary>読み込んだ文書。Stampは外部更新の検知に使うファイル内容のハッシュ。</summary>
public sealed record DocumentContent(string Text, DocumentEncoding Encoding, string Stamp, bool IsLossless);

public sealed class DocumentConflictException() : IOException("読み込んだ後に、別のアプリで更新されています。");

/// <summary>指定した文字コードで表せない文字。行と列は1から数える。</summary>
public sealed class UnencodableTextException(string character, int line, int column)
    : Exception($"現在の文字コードでは「{character}」を保存できません。")
{
    public string Character { get; } = character;
    public int Line { get; } = line;
    public int Column { get; } = column;
}

public static class DocumentFile
{
    private static readonly byte[] Bom = [0xEF, 0xBB, 0xBF];
    private static readonly Encoding Utf8 = new UTF8Encoding(false, true);
    private static readonly Encoding Cp932 = CodePagesEncodingProvider.Instance.GetEncoding(932,
        EncoderFallback.ExceptionFallback, new DuplicateCodeFallback())!;

    /// <summary>文字コードを判別する。確信できない場合はnullを返し、利用者の選択に委ねる。</summary>
    public static DocumentEncoding? Detect(byte[] bytes)
    {
        if (bytes.Contains((byte)0)) return null;
        if (TryDecode(bytes, DocumentEncoding.Utf8) is not null)
            return bytes.AsSpan().StartsWith(Bom) ? DocumentEncoding.Utf8Bom : DocumentEncoding.Utf8;
        if (TryDecode(bytes, DocumentEncoding.Cp932) is not { } text) return null;

        // EUC-JPなどを誤ってCP932で読むと、半角カナや外字領域の文字に偏る。
        int wide = text.Count(c => c > 0x7F);
        int suspicious = text.Count(c => c is >= '\uFF61' and <= '\uFF9F' or >= '\uE000' and <= '\uF8FF' or >= '\u0080' and <= '\u009F');
        return suspicious * 2 > wide ? null : DocumentEncoding.Cp932;
    }

    /// <summary>文字を失わずに読める場合だけ本文を返す。UTF-8のBOMは本文に含めない。</summary>
    public static string? TryDecode(byte[] bytes, DocumentEncoding encoding)
    {
        try
        {
            if (encoding == DocumentEncoding.Cp932)
            {
                var text = Cp932.GetString(bytes);
                return text.Contains('\uFFFD') ? null : text;
            }
            return Utf8.GetString(bytes.AsSpan().StartsWith(Bom) ? bytes.AsSpan(Bom.Length) : bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    public static DocumentContent? Decode(byte[] bytes, DocumentEncoding encoding)
    {
        if (TryDecode(bytes, encoding) is not { } text) return null;
        if (encoding != DocumentEncoding.Cp932)
            encoding = bytes.AsSpan().StartsWith(Bom) ? DocumentEncoding.Utf8Bom : DocumentEncoding.Utf8;
        bool lossless;
        try
        {
            lossless = Encode(text, encoding).AsSpan().SequenceEqual(bytes);
        }
        catch (UnencodableTextException)
        {
            lossless = false;
        }
        return new DocumentContent(text, encoding, GetStamp(bytes), lossless);
    }

    public static byte[] Encode(string text, DocumentEncoding encoding)
    {
        try
        {
            if (encoding == DocumentEncoding.Cp932) return Cp932.GetBytes(text);
            var body = Utf8.GetBytes(text);
            return encoding == DocumentEncoding.Utf8Bom ? [.. Bom, .. body] : body;
        }
        catch (EncoderFallbackException error)
        {
            int index = error.Index;
            var before = text.AsSpan(0, index);
            int lineStart = before.LastIndexOfAny('\r', '\n') + 1;
            int line = before.Count('\n') + 1;
            for (int i = 0; i < index; i++)
                if (text[i] == '\r' && (i + 1 == text.Length || text[i + 1] != '\n')) line++;
            int length = char.IsSurrogatePair(text, index) ? 2 : 1;
            throw new UnencodableTextException(text.Substring(index, length), line, index - lineStart + 1);
        }
    }

    public static string GetStamp(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    /// <summary>
    /// 同じフォルダーの一時ファイルへ書き終えてから置き換える。途中で失敗しても元ファイルは変わらない。
    /// expectedStampを指定すると、読込後に更新されたファイルへの上書きを止める。
    /// </summary>
    public static async Task<string> SaveAsync(string path, byte[] bytes, string? expectedStamp)
    {
        // リンク自体を通常ファイルに置き換えないよう、実体へ保存する。
        path = Path.GetFullPath(path);
        if (File.Exists(path)) path = File.ResolveLinkTarget(path, true)?.FullName ?? path;
        var stamp = GetStamp(bytes);
        if (expectedStamp is not null)
        {
            await VerifyAsync(path, expectedStamp);
            if (stamp == expectedStamp) return stamp;
        }
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (OperatingSystem.IsMacOS() && File.Exists(path))
        {
            MacFile.EnsureReplaceable(path);
            // 元の権限を写すまでの間も、ほかの利用者に読まれないようにする。
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var temporary = Path.Combine(Path.GetDirectoryName(path)!, $".{Guid.NewGuid():N}.kinoko-tmp");
        try
        {
            await using (var stream = new FileStream(temporary, options))
            {
                await stream.WriteAsync(bytes);
                stream.Flush(true);
            }
            if (expectedStamp is not null) await VerifyAsync(path, expectedStamp);
            if (File.Exists(path))
            {
                if (OperatingSystem.IsMacOS()) MacFile.CopyMetadata(path, temporary);
                File.Replace(temporary, path, null);
            }
            else File.Move(temporary, path);
            return stamp;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static async Task VerifyAsync(string path, string expectedStamp)
    {
        if (GetStamp(await File.ReadAllBytesAsync(path)) != expectedStamp) throw new DocumentConflictException();
    }

    // .NETはCP932の重複コード（機種依存文字の一部）を不正として扱う。Windowsと同じ文字に読み替え、
    // 本当に対応する文字がない場合だけU+FFFDとする。
    private sealed class DuplicateCodeFallback : DecoderFallback
    {
        private static readonly Encoding Lenient = CodePagesEncodingProvider.Instance.GetEncoding(932)!;

        public override int MaxCharCount => 1;
        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer();

        private sealed class Buffer : DecoderFallbackBuffer
        {
            private char _character;
            private bool _pending;

            public override int Remaining => _pending ? 1 : 0;

            public override bool Fallback(byte[] bytesUnknown, int index)
            {
                var text = bytesUnknown.Length == 2 ? Lenient.GetString(bytesUnknown) : "";
                _character = text.Length == 1 && text[0] is not ('?' or '\u30FB') ? text[0] : '\uFFFD';
                return _pending = true;
            }

            public override char GetNextChar()
            {
                if (!_pending) return '\0';
                _pending = false;
                return _character;
            }

            public override bool MovePrevious() => false;
            public override void Reset() => _pending = false;
        }
    }
}
