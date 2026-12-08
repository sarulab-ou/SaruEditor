using System.Security.Cryptography;
using System.Text;

namespace SaruEditor.Core;

public enum TextEncoding { Utf8, Utf8Bom, Utf16Le, Utf16Be }

public sealed record LoadedDocument(string Path, string Text, TextEncoding Encoding,
    string NewLine, bool MixedNewLines, string Fingerprint);

public sealed class FileChangedException(string message) : IOException(message);

/// <summary>Lossless text loading and atomic replacement; never autosaves over the source.</summary>
public static class DocumentFile
{
    public const int MaxBytes = 32 * 1024 * 1024;

    public static LoadedDocument Load(string path)
    {
        path = System.IO.Path.GetFullPath(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length > MaxBytes) throw new IOException("32 MiB を超えるファイルは開けません。");
        var bytes = new byte[checked((int)stream.Length)];
        stream.ReadExactly(bytes);
        return Decode(path, bytes);
    }

    public static LoadedDocument Save(string path, string text, TextEncoding encoding,
        string? expectedFingerprint = null)
    {
        path = System.IO.Path.GetFullPath(path);
        if (text.Contains('\0')) throw new IOException("NUL 文字を含む文書は保存できません。元のファイルは変更されていません。");
        var codec = Codec(encoding);
        var preamble = codec.GetPreamble();
        var byteCount = codec.GetByteCount(text);
        if ((long)byteCount + preamble.Length > MaxBytes)
            throw new IOException("32 MiB を超えるファイルは保存できません。");
        var bytes = new byte[preamble.Length + byteCount];
        preamble.CopyTo(bytes, 0);
        codec.GetBytes(text, bytes.AsSpan(preamble.Length));

        // Stage in the destination directory, so the final rename stays on one volume.
        var temporary = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(path)!,
            $".{System.IO.Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 65536, FileOptions.WriteThrough))
            {
                output.Write(bytes);
                output.Flush(true);
            }

            if (File.Exists(path))
            {
                // Block in-place writers during validation and replacement. Delete sharing is
                // needed by File.Replace; another rename cannot be made fully transactional here.
                using var original = new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.Read | FileShare.Delete);
                if (expectedFingerprint is not null &&
                    !string.Equals(Convert.ToHexString(SHA256.HashData(original)), expectedFingerprint,
                        StringComparison.OrdinalIgnoreCase))
                    throw new FileChangedException("ファイルが外部で変更されています。再読み込みするか、別名で保存してください。");
                File.Replace(temporary, path, null);
            }
            else
            {
                if (expectedFingerprint is not null)
                    throw new FileChangedException("元のファイルが移動または削除されています。別名で保存してください。");
                File.Move(temporary, path, false);
            }
            return Decode(path, bytes);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static LoadedDocument Decode(string path, byte[] bytes)
    {
        var encoding = TextEncoding.Utf8;
        var skip = 0;
        if (bytes.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) { encoding = TextEncoding.Utf8Bom; skip = 3; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xFF, 0xFE })) { encoding = TextEncoding.Utf16Le; skip = 2; }
        else if (bytes.AsSpan().StartsWith(new byte[] { 0xFE, 0xFF })) { encoding = TextEncoding.Utf16Be; skip = 2; }
        string text;
        try { text = Codec(encoding).GetString(bytes, skip, bytes.Length - skip); }
        catch (DecoderFallbackException error)
        {
            throw new IOException("UTF-8 または BOM 付き UTF-16 として読み込めません。元のファイルは変更されていません。", error);
        }
        if (text.Contains('\0')) throw new IOException("バイナリファイル、または非対応の文字コードです。");
        var crlf = 0;
        var lf = 0;
        var cr = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n') { crlf++; i++; }
                else cr++;
            }
            else if (text[i] == '\n') lf++;
        }
        var newline = crlf > 0 ? "\r\n" : cr > 0 && lf == 0 ? "\r" : "\n";
        return new(path, text, encoding, newline, new[] { crlf, lf, cr }.Count(x => x > 0) > 1,
            Convert.ToHexString(SHA256.HashData(bytes)));
    }

    private static Encoding Codec(TextEncoding encoding) => encoding switch
    {
        TextEncoding.Utf8 => new UTF8Encoding(false, true),
        TextEncoding.Utf8Bom => new UTF8Encoding(true, true),
        TextEncoding.Utf16Le => new UnicodeEncoding(false, true, true),
        TextEncoding.Utf16Be => new UnicodeEncoding(true, true, true),
        _ => throw new ArgumentOutOfRangeException(nameof(encoding))
    };
}
