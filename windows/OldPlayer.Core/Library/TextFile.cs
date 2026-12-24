using System.Text;

namespace OldPlayer.Core.Library;

/// <summary>Reads lyric and CUE files, which are often GBK or Shift-JIS with no marker saying so.</summary>
public static class TextFile
{
    static TextFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Read(string path) => Decode(File.ReadAllBytes(path));

    public static string Decode(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..]) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes is [0xFF, 0xFE, ..]) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes is [0xFE, 0xFF, ..]) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try { return new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException) { }

        // Kana almost never shows up when GBK text is misread as Shift-JIS without errors also appearing,
        // so accept Shift-JIS only when it decodes cleanly and actually contains kana.
        var jis = TryDecode(bytes, 932);
        if (jis != null && jis.Count(c => c is >= '\u3041' and <= '\u30FE') * 10 > jis.Count(c => c > 0x7F)) return jis;
        return TryDecode(bytes, 54936) ?? jis ?? TryDecode(bytes, 950) ?? Encoding.Latin1.GetString(bytes);
    }

    private static string? TryDecode(byte[] bytes, int codePage)
    {
        try
        {
            return Encoding.GetEncoding(codePage, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback)
                .GetString(bytes);
        }
        catch (DecoderFallbackException) { return null; }
    }
}
