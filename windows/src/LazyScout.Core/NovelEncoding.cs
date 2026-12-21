using System.Text;

namespace LazyScout.Core;

public static class NovelEncoding
{
    private static readonly object RegisterLock = new();
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static bool _providerRegistered;

    public static string DecodeTextFile(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0) return "";

        // UTF-8 BOM.
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3).TrimStart('\uFEFF');
        }

        // UTF-16 BOMs (common in Windows-saved text files).
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2).TrimStart('\uFEFF');
        }
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2).TrimStart('\uFEFF');
        }

        // Strict UTF-8: invalid byte sequences fall through to GB18030.
        try
        {
            return StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            // Not valid UTF-8; try legacy Chinese encodings below.
        }

        try
        {
            EnsureCodePagesRegistered();
            Encoding gb18030 = Encoding.GetEncoding(54936);
            return gb18030.GetString(bytes).TrimStart('\uFEFF');
        }
        catch
        {
            return Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF');
        }
    }

    private static void EnsureCodePagesRegistered()
    {
        if (_providerRegistered) return;
        lock (RegisterLock)
        {
            if (_providerRegistered) return;
            try
            {
                Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            }
            catch
            {
                // Ignore duplicate registration failures; GetEncoding below handles the rest.
            }
            _providerRegistered = true;
        }
    }
}
