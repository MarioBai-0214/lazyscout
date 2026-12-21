using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace LazyScout.Core;

public sealed class RgbaImage
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }

    public RgbaImage(int width, int height, byte[] pixels)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (pixels == null) throw new ArgumentNullException(nameof(pixels));
        long expected = (long)width * height * 4;
        if (expected > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width));
        if (pixels.Length != (int)expected) throw new ArgumentException("Pixels length must equal width * height * 4.", nameof(pixels));
        Width = width;
        Height = height;
        Pixels = pixels;
    }
}

public sealed record MimicSampleResult(double R, double G, double B, string BgHex, string LineHex, bool IsDarkBg);

public sealed record MimicFieldResult(string PngDataUrl, RgbColor MeanLineRgb, string SummaryHex, int Width, int Height);

public static class MimicColor
{
    public const int FieldWidth = 160;
    public const int FieldHeight = 100;

    private const uint AdlerMod = 65521;
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static MimicSampleResult ComputeMimicLineRgb(byte r, byte g, byte b)
    {
        double br = r / 255.0;
        double bg = g / 255.0;
        double bb = b / 255.0;
        var line = MimicLineColorSrgb(br, bg, bb);
        return new MimicSampleResult(
            line.R,
            line.G,
            line.B,
            ToHex(br, bg, bb),
            ToHex(line.R, line.G, line.B),
            line.IsDarkBg);
    }

    public static (double R, double G, double B, bool IsDarkBg) MimicLineColorSrgb(double r, double g, double b)
    {
        double br = Clamp01(r);
        double bg = Clamp01(g);
        double bb = Clamp01(b);
        double lum = 0.2126 * br + 0.7152 * bg + 0.0722 * bb;
        double maxC = Math.Max(br, Math.Max(bg, bb));
        double minC = Math.Min(br, Math.Min(bg, bb));
        double delta = maxC - minC;
        double sat = maxC > 0.00001 ? delta / maxC : 0.0;
        double hue = 0.0;
        if (delta > 0.00001)
        {
            if (maxC == br)
            {
                hue = (bg - bb) / delta;
                if (hue < 0) hue += 6.0;
            }
            else if (maxC == bg)
            {
                hue = (bb - br) / delta + 2.0;
            }
            else
            {
                hue = (br - bg) / delta + 4.0;
            }
            hue /= 6.0;
            if (hue < 0) hue += 1.0;
            if (hue >= 1) hue -= 1.0;
        }

        double outS;
        double outB;
        if (lum >= 0.50)
        {
            // Light background: keep hue, compress into a soft dark camouflage line.
            if (sat < 0.08)
            {
                outS = 0.04;
                outB = 0.16;
            }
            else
            {
                outS = Math.Min(Math.Max(sat * 1.15, 0.18), 0.48);
                outB = Math.Max(0.14, Math.Min(0.28, 0.26 - (lum - 0.5) * 0.16));
            }
        }
        else
        {
            // Dark background: keep hue, lift into a soft bright camouflage line.
            if (sat < 0.08)
            {
                outS = 0.05;
                outB = 0.76;
            }
            else
            {
                outS = Math.Min(Math.Max(sat * 1.10, 0.16), 0.44);
                outB = Math.Min(0.84, Math.Max(0.68, 0.72 + (0.5 - lum) * 0.20));
            }
        }

        // HSV -> RGB.
        double c = outB * outS;
        double h6 = hue * 6.0;
        double hMod = h6 % 2.0;
        double x = c * (1.0 - Math.Abs(hMod - 1.0));
        double rr = 0.0, gg = 0.0, bv = 0.0;
        switch ((int)h6)
        {
            case 0: rr = c; gg = x; bv = 0.0; break;
            case 1: rr = x; gg = c; bv = 0.0; break;
            case 2: rr = 0.0; gg = c; bv = x; break;
            case 3: rr = 0.0; gg = x; bv = c; break;
            case 4: rr = x; gg = 0.0; bv = c; break;
            default: rr = c; gg = 0.0; bv = x; break;
        }
        double m = outB - c;
        return (
            Clamp01(rr + m),
            Clamp01(gg + m),
            Clamp01(bv + m),
            lum < 0.50);
    }

    public static string ToHex(double r, double g, double b)
    {
        int rr = ToChannel(r);
        int gg = ToChannel(g);
        int bb = ToChannel(b);
        return $"#{rr:X2}{gg:X2}{bb:X2}";
    }

    /// <summary>
    /// v0.5.1 spatial mimicry field: 160x100 field + background text avoidance.
    /// Local blurred background color (separable box blur, radius 6) yields a per-pixel line color;
    /// 3x3 gradient magnitude (radius 2 smooth) yields avoidAlpha (blank ~1.0, text/grid ~0.35).
    /// </summary>
    public static MimicFieldResult? BuildMimicField(RgbaImage bgImage)
    {
        if (bgImage == null) return null;
        int sw = bgImage.Width;
        int sh = bgImage.Height;
        byte[] srcPixels = bgImage.Pixels;
        if (sw <= 0 || sh <= 0 || srcPixels == null || srcPixels.Length < sw * sh * 4) return null;

        int W = FieldWidth;
        int H = FieldHeight;
        int count = W * H;

        // 1. Resample the background frame into a 160x100 RGBA buffer (top-left origin).
        byte[] src = new byte[count * 4];
        if (sw == W && sh == H)
        {
            Buffer.BlockCopy(srcPixels, 0, src, 0, count * 4);
        }
        else
        {
            for (int y = 0; y < H; y++)
            {
                double sy = (y + 0.5) * sh / H - 0.5;
                if (sy < 0) sy = 0;
                if (sy > sh - 1) sy = sh - 1;
                int y0 = (int)Math.Floor(sy);
                int y1 = Math.Min(sh - 1, y0 + 1);
                double fy = sy - y0;
                for (int x = 0; x < W; x++)
                {
                    double sx = (x + 0.5) * sw / W - 0.5;
                    if (sx < 0) sx = 0;
                    if (sx > sw - 1) sx = sw - 1;
                    int x0 = (int)Math.Floor(sx);
                    int x1 = Math.Min(sw - 1, x0 + 1);
                    double fx = sx - x0;
                    int i00 = (y0 * sw + x0) * 4;
                    int i10 = (y0 * sw + x1) * 4;
                    int i01 = (y1 * sw + x0) * 4;
                    int i11 = (y1 * sw + x1) * 4;
                    int o = (y * W + x) * 4;
                    for (int ch = 0; ch < 4; ch++)
                    {
                        double top = srcPixels[i00 + ch] * (1.0 - fx) + srcPixels[i10 + ch] * fx;
                        double bot = srcPixels[i01 + ch] * (1.0 - fx) + srcPixels[i11 + ch] * fx;
                        double v = top * (1.0 - fy) + bot * fy;
                        int iv = (int)Math.Round(v, MidpointRounding.AwayFromZero);
                        if (iv < 0) iv = 0;
                        if (iv > 255) iv = 255;
                        src[o + ch] = (byte)iv;
                    }
                }
            }
        }

        // 2. Un-premultiply to 0..1 floats and compute grayscale luminance.
        double[] rD = new double[count];
        double[] gD = new double[count];
        double[] bD = new double[count];
        double[] gray = new double[count];
        for (int i = 0; i < count; i++)
        {
            int o = i * 4;
            double a = src[o + 3] / 255.0;
            double r = src[o] / 255.0;
            double g = src[o + 1] / 255.0;
            double b = src[o + 2] / 255.0;
            if (a > 0.001 && a < 0.999)
            {
                r = Math.Min(1.0, r / a);
                g = Math.Min(1.0, g / a);
                b = Math.Min(1.0, b / a);
            }
            else if (a <= 0.001)
            {
                r = 1.0;
                g = 1.0;
                b = 1.0;
            }
            rD[i] = r;
            gD[i] = g;
            bD[i] = b;
            gray[i] = 0.2126 * r + 0.7152 * g + 0.0722 * b;
        }

        // 3. Separable box blur (radius 6): horizontal then vertical.
        const int radius = 6;
        double[] tmpR = new double[count];
        double[] tmpG = new double[count];
        double[] tmpB = new double[count];
        double[] blurR = new double[count];
        double[] blurG = new double[count];
        double[] blurB = new double[count];
        for (int y = 0; y < H; y++)
        {
            int row = y * W;
            for (int x = 0; x < W; x++)
            {
                int x0 = Math.Max(0, x - radius);
                int x1 = Math.Min(W - 1, x + radius);
                double sR = 0.0, sG = 0.0, sB = 0.0;
                for (int xx = x0; xx <= x1; xx++)
                {
                    int idx = row + xx;
                    sR += rD[idx];
                    sG += gD[idx];
                    sB += bD[idx];
                }
                double inv = 1.0 / (x1 - x0 + 1);
                int o = row + x;
                tmpR[o] = sR * inv;
                tmpG[o] = sG * inv;
                tmpB[o] = sB * inv;
            }
        }
        for (int y = 0; y < H; y++)
        {
            int y0 = Math.Max(0, y - radius);
            int y1 = Math.Min(H - 1, y + radius);
            double inv = 1.0 / (y1 - y0 + 1);
            for (int x = 0; x < W; x++)
            {
                double sR = 0.0, sG = 0.0, sB = 0.0;
                for (int yy = y0; yy <= y1; yy++)
                {
                    int idx = yy * W + x;
                    sR += tmpR[idx];
                    sG += tmpG[idx];
                    sB += tmpB[idx];
                }
                int o = y * W + x;
                blurR[o] = sR * inv;
                blurG[o] = sG * inv;
                blurB[o] = sB * inv;
            }
        }

        // 4. Background text/edge avoidance map: 3x3 gradient magnitude -> radius 2 box average -> normalize.
        double[] mag = new double[count];
        for (int y = 0; y < H; y++)
        {
            int ym = Math.Max(0, y - 1);
            int yp = Math.Min(H - 1, y + 1);
            int row = y * W;
            for (int x = 0; x < W; x++)
            {
                int xm = Math.Max(0, x - 1);
                int xp = Math.Min(W - 1, x + 1);
                double tl = gray[ym * W + xm], tc = gray[ym * W + x], tr = gray[ym * W + xp];
                double ml = gray[row + xm], mr = gray[row + xp];
                double bl = gray[yp * W + xm], bc = gray[yp * W + x], br = gray[yp * W + xp];
                double gx = (tr + 2.0 * mr + br) - (tl + 2.0 * ml + bl);
                double gy = (bl + 2.0 * bc + br) - (tl + 2.0 * tc + tr);
                mag[row + x] = Math.Abs(gx) + Math.Abs(gy);
            }
        }
        double[] smooth = new double[count];
        double maxSmooth = 0.0;
        for (int y = 0; y < H; y++)
        {
            int y0 = Math.Max(0, y - 2);
            int y1 = Math.Min(H - 1, y + 2);
            for (int x = 0; x < W; x++)
            {
                int x0 = Math.Max(0, x - 2);
                int x1 = Math.Min(W - 1, x + 2);
                double sum = 0.0;
                int n = 0;
                for (int yy = y0; yy <= y1; yy++)
                {
                    int row = yy * W;
                    for (int xx = x0; xx <= x1; xx++)
                    {
                        sum += mag[row + xx];
                        n++;
                    }
                }
                double v = n > 0 ? sum / n : 0.0;
                smooth[y * W + x] = v;
                if (v > maxSmooth) maxSmooth = v;
            }
        }
        double denom = Math.Max(0.12, maxSmooth);

        // 5. Per-pixel line color + text-avoidance alpha, written as straight RGBA for PNG.
        byte[] outBytes = new byte[count * 4];
        double sumLineR = 0.0, sumLineG = 0.0, sumLineB = 0.0;
        double sumBgR = 0.0, sumBgG = 0.0, sumBgB = 0.0;
        for (int i = 0; i < count; i++)
        {
            var line = MimicLineColorSrgb(blurR[i], blurG[i], blurB[i]);
            double density = Math.Min(1.0, Math.Max(0.0, smooth[i] / denom));
            double avoidAlpha = Math.Max(0.35, 1.0 - Math.Min(1.0, density * 1.35) * 0.65);
            int o = i * 4;
            outBytes[o] = ToByte(line.R);
            outBytes[o + 1] = ToByte(line.G);
            outBytes[o + 2] = ToByte(line.B);
            outBytes[o + 3] = ToByte(avoidAlpha);
            sumLineR += line.R;
            sumLineG += line.G;
            sumLineB += line.B;
            sumBgR += rD[i];
            sumBgG += gD[i];
            sumBgB += bD[i];
        }

        double invCount = 1.0 / count;
        var meanLine = new RgbColor(sumLineR * invCount, sumLineG * invCount, sumLineB * invCount);
        string summaryHex = ToHex(sumBgR * invCount, sumBgG * invCount, sumBgB * invCount);
        byte[] png = EncodePngRgba(W, H, outBytes);
        string dataUrl = "data:image/png;base64," + Convert.ToBase64String(png);
        return new MimicFieldResult(dataUrl, meanLine, summaryHex, W, H);
    }

    public static byte[] EncodePngRgba(int width, int height, byte[] rgba)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (rgba == null) throw new ArgumentNullException(nameof(rgba));
        long expectedLong = (long)width * height * 4;
        if (expectedLong > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(width));
        if (rgba.Length != (int)expectedLong)
        {
            throw new ArgumentException("RGBA buffer length must equal width * height * 4.", nameof(rgba));
        }

        using var output = new MemoryStream();
        // PNG signature.
        output.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);

        // IHDR: 8-bit RGBA (color type 6), no interlace.
        byte[] ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(output, "IHDR", ihdr);

        // Filtered scanlines (filter type 0 = None per row).
        int stride = width * 4;
        byte[] raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int rowOffset = y * (stride + 1);
            raw[rowOffset] = 0;
            Buffer.BlockCopy(rgba, y * stride, raw, rowOffset + 1, stride);
        }

        // zlib stream: 0x78 0x9C header + raw deflate payload + Adler-32 checksum.
        byte[] compressed;
        using (var deflateBuffer = new MemoryStream())
        {
            using (var deflate = new DeflateStream(deflateBuffer, CompressionLevel.Optimal, leaveOpen: true))
            {
                deflate.Write(raw, 0, raw.Length);
            }
            compressed = deflateBuffer.ToArray();
        }

        byte[] zlib = new byte[2 + compressed.Length + 4];
        zlib[0] = 0x78;
        zlib[1] = 0x9C;
        Buffer.BlockCopy(compressed, 0, zlib, 2, compressed.Length);
        BinaryPrimitives.WriteUInt32BigEndian(zlib.AsSpan(2 + compressed.Length, 4), ComputeAdler32(raw));
        WriteChunk(output, "IDAT", zlib);

        WriteChunk(output, "IEND", Array.Empty<byte>());
        return output.ToArray();
    }

    private static double Clamp01(double value)
    {
        if (double.IsNaN(value)) return 0.0;
        if (value < 0.0) return 0.0;
        if (value > 1.0) return 1.0;
        return value;
    }

    private static int ToChannel(double value)
    {
        if (double.IsNaN(value)) return 0;
        double scaled = Math.Round(value * 255.0, MidpointRounding.AwayFromZero);
        if (scaled <= 0.0) return 0;
        if (scaled >= 255.0) return 255;
        return (int)scaled;
    }

    private static byte ToByte(double value)
    {
        return (byte)ToChannel(value);
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        byte[] lenBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)data.Length);
        stream.Write(lenBytes, 0, 4);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes, 0, typeBytes.Length);
        if (data.Length > 0) stream.Write(data, 0, data.Length);
        byte[] crcBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, ComputeCrc32(typeBytes, data));
        stream.Write(crcBytes, 0, 4);
    }

    private static uint ComputeCrc32(byte[] typeBytes, byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = 0; i < typeBytes.Length; i++)
        {
            crc = CrcTable[(crc ^ typeBytes[i]) & 0xFF] ^ (crc >> 8);
        }
        for (int i = 0; i < data.Length; i++)
        {
            crc = CrcTable[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        uint[] table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }

    private static uint ComputeAdler32(byte[] data)
    {
        uint a = 1;
        uint b = 0;
        for (int i = 0; i < data.Length; i++)
        {
            a += data[i];
            if (a >= AdlerMod) a -= AdlerMod;
            b += a;
            if (b >= AdlerMod) b -= AdlerMod;
        }
        return (b << 16) | a;
    }
}
