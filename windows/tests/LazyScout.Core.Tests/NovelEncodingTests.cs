using System.Text;
using Xunit;

namespace LazyScout.Core.Tests;

public class NovelEncodingTests
{
    [Fact]
    public void DecodeTextFile_DecodesPlainUtf8()
    {
        string text = "第一章 中文测试\nHello, LazyScout!";
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        Assert.Equal(text, NovelEncoding.DecodeTextFile(bytes));
    }

    [Fact]
    public void DecodeTextFile_StripsUtf8Bom()
    {
        string text = "摸鱼测试";
        byte[] payload = Encoding.UTF8.GetBytes(text);
        byte[] withBom = new byte[payload.Length + 3];
        withBom[0] = 0xEF;
        withBom[1] = 0xBB;
        withBom[2] = 0xBF;
        Buffer.BlockCopy(payload, 0, withBom, 3, payload.Length);

        string decoded = NovelEncoding.DecodeTextFile(withBom);
        Assert.Equal(text, decoded);
        Assert.False(decoded.StartsWith("\uFEFF", StringComparison.Ordinal));
    }

    [Fact]
    public void DecodeTextFile_FallsBackToGb18030()
    {
        // GB18030/GBK bytes for "中文测试".
        byte[] gbBytes = new byte[] { 0xD6, 0xD0, 0xCE, 0xC4, 0xB2, 0xE2, 0xCA, 0xD4 };
        Assert.Equal("中文测试", NovelEncoding.DecodeTextFile(gbBytes));

        // GB18030 bytes for "第一章 摸鱼测试".
        byte[] gbSentence = new byte[]
        {
            0xB5, 0xDA, 0xD2, 0xBB, 0xD5, 0xC2, 0x20, 0xC3, 0xFE, 0xD3, 0xE3, 0xB2, 0xE2, 0xCA, 0xD4,
        };
        Assert.Equal("第一章 摸鱼测试", NovelEncoding.DecodeTextFile(gbSentence));

        // Repeated calls are safe (encoding provider registration is idempotent).
        Assert.Equal("中文测试", NovelEncoding.DecodeTextFile(gbBytes));
    }

    [Fact]
    public void DecodeTextFile_HandlesEmptyAsciiAndUtf16()
    {
        Assert.Equal("", NovelEncoding.DecodeTextFile(Array.Empty<byte>()));
        Assert.Equal("", NovelEncoding.DecodeTextFile(null!));
        Assert.Equal("plain ascii", NovelEncoding.DecodeTextFile(Encoding.ASCII.GetBytes("plain ascii")));

        byte[] utf16Le = new byte[] { 0xFF, 0xFE }.Concat(Encoding.Unicode.GetBytes("中文")).ToArray();
        Assert.Equal("中文", NovelEncoding.DecodeTextFile(utf16Le));

        byte[] utf16Be = new byte[] { 0xFE, 0xFF }.Concat(Encoding.BigEndianUnicode.GetBytes("中文")).ToArray();
        Assert.Equal("中文", NovelEncoding.DecodeTextFile(utf16Be));
    }
}
