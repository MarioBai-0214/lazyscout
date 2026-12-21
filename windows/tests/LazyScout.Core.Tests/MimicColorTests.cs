using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Xunit;

namespace LazyScout.Core.Tests;

public class MimicColorTests
{
    private static void AssertClose(double expected, double actual, double tolerance = 1e-6)
    {
        Assert.True(Math.Abs(expected - actual) <= tolerance, $"Expected {expected} +/- {tolerance}, got {actual}");
    }

    private static RgbaImage MakeImage(int width, int height, Func<int, int, (byte R, byte G, byte B)> colorAt)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                var color = colorAt(x, y);
                int o = (y * width + x) * 4;
                pixels[o] = color.R;
                pixels[o + 1] = color.G;
                pixels[o + 2] = color.B;
                pixels[o + 3] = 255;
            }
        }
        return new RgbaImage(width, height, pixels);
    }

    private static (byte R, byte G, byte B, byte A) PixelAt(byte[] pixels, int width, int x, int y)
    {
        int o = (y * width + x) * 4;
        return (pixels[o], pixels[o + 1], pixels[o + 2], pixels[o + 3]);
    }

    private static double Lum(byte r, byte g, byte b)
    {
        return 0.2126 * r / 255.0 + 0.7152 * g / 255.0 + 0.0722 * b / 255.0;
    }

    [Fact]
    public void ComputeMimicLineRgb_LightBackground_ProducesSoftDarkLine()
    {
        var result = MimicColor.ComputeMimicLineRgb(245, 245, 245);
        Assert.False(result.IsDarkBg);
        Assert.Equal("#F5F5F5", result.BgHex);
        Assert.Equal(MimicColor.ToHex(result.R, result.G, result.B), result.LineHex);
        double lum = 0.2126 * result.R + 0.7152 * result.G + 0.0722 * result.B;
        Assert.True(lum < 0.30, $"line luminance should be dark, got {lum}");
        Assert.InRange(result.R, 0.0, 1.0);
        Assert.InRange(result.G, 0.0, 1.0);
        Assert.InRange(result.B, 0.0, 1.0);
        double max = Math.Max(result.R, Math.Max(result.G, result.B));
        AssertClose(0.16, max, 0.005);
    }

    [Fact]
    public void ComputeMimicLineRgb_DarkBackground_ProducesSoftBrightLine()
    {
        var result = MimicColor.ComputeMimicLineRgb(22, 22, 22);
        Assert.True(result.IsDarkBg);
        Assert.Equal("#161616", result.BgHex);
        Assert.Equal(MimicColor.ToHex(result.R, result.G, result.B), result.LineHex);
        double lum = 0.2126 * result.R + 0.7152 * result.G + 0.0722 * result.B;
        Assert.True(lum > 0.65, $"line luminance should be bright, got {lum}");
        double max = Math.Max(result.R, Math.Max(result.G, result.B));
        AssertClose(0.76, max, 0.005);
    }

    [Fact]
    public void ComputeMimicLineRgb_PreservesHueTintOnColoredBackgrounds()
    {
        var lightBlue = MimicColor.ComputeMimicLineRgb(204, 221, 238);
        Assert.False(lightBlue.IsDarkBg);
        Assert.Equal("#CCDDEE", lightBlue.BgHex);
        Assert.True(lightBlue.B > lightBlue.R, "light blue background should keep a cool tint");
        Assert.True(lightBlue.R < 0.3);

        var darkBlue = MimicColor.ComputeMimicLineRgb(20, 40, 80);
        Assert.True(darkBlue.IsDarkBg);
        Assert.Equal("#142850", darkBlue.BgHex);
        Assert.True(darkBlue.B > darkBlue.R, "dark blue background should keep a cool tint");
        Assert.True(darkBlue.B > 0.65);
    }

    [Fact]
    public void MimicLineColorSrgb_MatchesSamplePathAndClampsInputs()
    {
        var direct = MimicColor.MimicLineColorSrgb(245 / 255.0, 245 / 255.0, 245 / 255.0);
        var sample = MimicColor.ComputeMimicLineRgb(245, 245, 245);
        AssertClose(direct.R, sample.R, 1e-9);
        AssertClose(direct.G, sample.G, 1e-9);
        AssertClose(direct.B, sample.B, 1e-9);
        Assert.Equal(direct.IsDarkBg, sample.IsDarkBg);
        Assert.False(direct.IsDarkBg);

        var dark = MimicColor.MimicLineColorSrgb(22 / 255.0, 22 / 255.0, 22 / 255.0);
        var darkSample = MimicColor.ComputeMimicLineRgb(22, 22, 22);
        Assert.True(dark.IsDarkBg);
        AssertClose(dark.R, darkSample.R, 1e-9);
        AssertClose(dark.G, darkSample.G, 1e-9);
        AssertClose(dark.B, darkSample.B, 1e-9);

        var clampedLow = MimicColor.MimicLineColorSrgb(-5.0, -1.0, 0.5);
        var clamped = MimicColor.MimicLineColorSrgb(0.0, 0.0, 0.5);
        AssertClose(clampedLow.R, clamped.R, 1e-12);
        AssertClose(clampedLow.G, clamped.G, 1e-12);
        AssertClose(clampedLow.B, clamped.B, 1e-12);

        var clampedHigh = MimicColor.MimicLineColorSrgb(4.0, 3.0, 0.5);
        var clamped2 = MimicColor.MimicLineColorSrgb(1.0, 1.0, 0.5);
        AssertClose(clampedHigh.R, clamped2.R, 1e-12);
        AssertClose(clampedHigh.G, clamped2.G, 1e-12);
        AssertClose(clampedHigh.B, clamped2.B, 1e-12);
    }

    [Fact]
    public void ToHex_FormatsAndClampsChannels()
    {
        Assert.Equal("#FF0000", MimicColor.ToHex(1.0, 0.0, 0.0));
        Assert.Equal("#00FF00", MimicColor.ToHex(0.0, 1.0, 0.0));
        Assert.Equal("#0000FF", MimicColor.ToHex(0.0, 0.0, 1.0));
        Assert.Equal("#000000", MimicColor.ToHex(0.0, 0.0, 0.0));
        Assert.Equal("#FF00FF", MimicColor.ToHex(2.0, -1.0, 1.5));
        Assert.Equal("#808080", MimicColor.ToHex(0.5, 0.5, 0.5));
        Assert.Equal("#2E2E2E", MimicColor.ToHex(0.18, 0.18, 0.18));
        Assert.Equal("#0A141E", MimicColor.ToHex(10 / 255.0, 20 / 255.0, 30 / 255.0));
    }

    [Fact]
    public void RgbaImage_ValidatesPixelsAndExposesProperties()
    {
        var pixels = new byte[2 * 2 * 4];
        var image = new RgbaImage(2, 2, pixels);
        Assert.Equal(2, image.Width);
        Assert.Equal(2, image.Height);
        Assert.Same(pixels, image.Pixels);
        Assert.Throws<ArgumentException>(() => new RgbaImage(2, 2, new byte[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RgbaImage(0, 2, new byte[0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new RgbaImage(2, -1, new byte[0]));
        Assert.Throws<ArgumentNullException>(() => new RgbaImage(1, 1, null!));
    }

    [Fact]
    public void EncodePngRgba_ProducesValidSignatureIhdrAndCrC()
    {
        byte[] rgba = { 255, 0, 0, 255, 0, 0, 255, 128 };
        byte[] png = MimicColor.EncodePngRgba(2, 1, rgba);
        Assert.True(png.Length > 40);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());
        Assert.Equal(13u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(8, 4)));
        Assert.Equal("IHDR", Encoding.ASCII.GetString(png, 12, 4));
        Assert.Equal(2u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(16, 4)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(20, 4)));
        Assert.Equal(8, png[24]);
        Assert.Equal(6, png[25]);
        Assert.Equal(0, png[26]);
        Assert.Equal(0, png[27]);
        Assert.Equal(0, png[28]);

        var decoded = DecodePng(png);
        Assert.Equal(2, decoded.Width);
        Assert.Equal(1, decoded.Height);
        Assert.Equal(rgba, decoded.Pixels);

        Assert.Throws<ArgumentException>(() => MimicColor.EncodePngRgba(2, 2, new byte[4]));
        Assert.Throws<ArgumentOutOfRangeException>(() => MimicColor.EncodePngRgba(0, 1, Array.Empty<byte>()));
        Assert.Throws<ArgumentNullException>(() => MimicColor.EncodePngRgba(1, 1, null!));
    }

    [Fact]
    public void BuildMimicField_LightTopDarkBottom_SplitsLineColorAndKeepsFullAlpha()
    {
        var image = MakeImage(160, 100, (x, y) => y < 50 ? ((byte)240, (byte)240, (byte)240) : ((byte)20, (byte)20, (byte)20));
        var result = MimicColor.BuildMimicField(image);
        Assert.NotNull(result);
        Assert.Equal(MimicColor.FieldWidth, result!.Width);
        Assert.Equal(MimicColor.FieldHeight, result.Height);
        Assert.Equal(160, result.Width);
        Assert.Equal(100, result.Height);
        Assert.StartsWith("data:image/png;base64,", result.PngDataUrl);
        Assert.Matches("^#[0-9A-F]{6}$", result.SummaryHex);
        Assert.InRange(result.MeanLineRgb.R, 0.0, 1.0);
        Assert.InRange(result.MeanLineRgb.G, 0.0, 1.0);
        Assert.InRange(result.MeanLineRgb.B, 0.0, 1.0);

        byte[] png = Convert.FromBase64String(result.PngDataUrl.Substring("data:image/png;base64,".Length));
        var decoded = DecodePng(png);
        Assert.Equal(160, decoded.Width);
        Assert.Equal(100, decoded.Height);

        var top = PixelAt(decoded.Pixels, decoded.Width, 80, 15);
        var bottom = PixelAt(decoded.Pixels, decoded.Width, 80, 85);
        double topLum = Lum(top.R, top.G, top.B);
        double bottomLum = Lum(bottom.R, bottom.G, bottom.B);
        Assert.True(topLum < 0.35, $"top (light bg) should use a dark line, got {topLum}");
        Assert.True(bottomLum > 0.60, $"bottom (dark bg) should use a bright line, got {bottomLum}");
        Assert.True(bottomLum > topLum + 0.30);
        Assert.Equal(255, top.A);
        Assert.Equal(255, bottom.A);

        double meanLum = 0.2126 * result.MeanLineRgb.R + 0.7152 * result.MeanLineRgb.G + 0.0722 * result.MeanLineRgb.B;
        Assert.InRange(meanLum, 0.30, 0.75);
        Assert.NotEqual("#000000", result.SummaryHex);
        Assert.NotEqual("#FFFFFF", result.SummaryHex);
    }

    [Fact]
    public void BuildMimicField_DenseBackgroundText_LowersAvoidanceAlpha()
    {
        var checker = MakeImage(160, 100, (x, y) =>
        {
            byte v = ((x / 2 + y / 2) % 2 == 0) ? (byte)15 : (byte)245;
            return (v, v, v);
        });
        var result = MimicColor.BuildMimicField(checker);
        Assert.NotNull(result);
        var decoded = DecodePng(Convert.FromBase64String(result!.PngDataUrl.Substring("data:image/png;base64,".Length)));
        int minAlpha = 255;
        for (int y = 5; y < 95; y++)
        {
            for (int x = 5; x < 155; x++)
            {
                byte alpha = PixelAt(decoded.Pixels, decoded.Width, x, y).A;
                if (alpha < minAlpha) minAlpha = alpha;
            }
        }
        // avoidAlpha floor is 0.35 -> 89, and the densest region must hit it.
        Assert.Equal(89, minAlpha);

        var blank = MakeImage(160, 100, (x, y) => ((byte)200, (byte)200, (byte)200));
        var blankResult = MimicColor.BuildMimicField(blank);
        Assert.NotNull(blankResult);
        var blankPng = DecodePng(Convert.FromBase64String(blankResult!.PngDataUrl.Substring("data:image/png;base64,".Length)));
        for (int y = 0; y < blankPng.Height; y += 7)
        {
            for (int x = 0; x < blankPng.Width; x += 7)
            {
                Assert.Equal(255, PixelAt(blankPng.Pixels, blankPng.Width, x, y).A);
            }
        }
    }

    [Fact]
    public void BuildMimicField_ResamplesArbitraryInputSizeAndRejectsNull()
    {
        Assert.Null(MimicColor.BuildMimicField(null!));

        var image = MakeImage(320, 200, (x, y) => y < 100 ? ((byte)245, (byte)245, (byte)245) : ((byte)15, (byte)15, (byte)15));
        var result = MimicColor.BuildMimicField(image);
        Assert.NotNull(result);
        var decoded = DecodePng(Convert.FromBase64String(result!.PngDataUrl.Substring("data:image/png;base64,".Length)));
        Assert.Equal(160, decoded.Width);
        Assert.Equal(100, decoded.Height);
        var top = PixelAt(decoded.Pixels, decoded.Width, 80, 20);
        var bottom = PixelAt(decoded.Pixels, decoded.Width, 80, 80);
        Assert.True(Lum(top.R, top.G, top.B) < Lum(bottom.R, bottom.G, bottom.B));
    }

    private static (int Width, int Height, byte[] Pixels) DecodePng(byte[] png)
    {
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, png.Take(8).ToArray());
        int offset = 8;
        int width = 0;
        int height = 0;
        bool sawIhdr = false;
        bool sawIend = false;
        using var idat = new MemoryStream();
        while (offset + 12 <= png.Length)
        {
            int len = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(offset, 4));
            string type = Encoding.ASCII.GetString(png, offset + 4, 4);
            int dataStart = offset + 8;
            Assert.True(len >= 0 && dataStart + len + 4 <= png.Length, "PNG chunk out of range");
            uint storedCrc = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(dataStart + len, 4));
            uint computedCrc = Crc32(png.AsSpan(offset + 4, 4 + len).ToArray());
            Assert.Equal(computedCrc, storedCrc);
            if (type == "IHDR")
            {
                sawIhdr = true;
                width = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(dataStart, 4));
                height = (int)BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(dataStart + 4, 4));
                Assert.Equal(8, png[dataStart + 8]);
                Assert.Equal(6, png[dataStart + 9]);
                Assert.Equal(0, png[dataStart + 10]);
                Assert.Equal(0, png[dataStart + 11]);
                Assert.Equal(0, png[dataStart + 12]);
            }
            else if (type == "IDAT")
            {
                idat.Write(png, dataStart, len);
            }
            else if (type == "IEND")
            {
                sawIend = true;
                Assert.Equal(0, len);
                offset = dataStart + len + 4;
                break;
            }
            offset = dataStart + len + 4;
        }
        Assert.True(sawIhdr);
        Assert.True(sawIend);
        Assert.Equal(png.Length, offset);

        idat.Position = 0;
        byte[] raw;
        using (var zlib = new ZLibStream(idat, CompressionMode.Decompress))
        using (var inflated = new MemoryStream())
        {
            zlib.CopyTo(inflated);
            raw = inflated.ToArray();
        }
        int stride = width * 4;
        Assert.Equal((stride + 1) * height, raw.Length);
        byte[] pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * (stride + 1);
            Assert.Equal(0, raw[rowOffset]);
            Buffer.BlockCopy(raw, rowOffset + 1, pixels, y * stride, stride);
        }
        return (width, height, pixels);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }
        return crc ^ 0xFFFFFFFFu;
    }
}
