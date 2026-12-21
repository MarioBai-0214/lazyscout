using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using LazyScout.Core;

namespace LazyScout.Win;

internal static class ScreenCaptureHelper
{
    /// <summary>
    /// Captures one frame of the screen region behind the overlay window.
    /// Because LazyScout marks its windows with WDA_EXCLUDEFROMCAPTURE, CopyFromScreen
    /// naturally excludes LazyScout's own windows from the captured pixels.
    /// Returns RGBA8 pixels in top-left origin layout, or null on failure.
    /// </summary>
    public static RgbaImage? CaptureBehindRect(Rectangle screenBounds)
    {
        int width = screenBounds.Width;
        int height = screenBounds.Height;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        try
        {
            using var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.CopyFromScreen(
                    screenBounds.Left,
                    screenBounds.Top,
                    0,
                    0,
                    new Size(width, height),
                    CopyPixelOperation.SourceCopy);
            }

            byte[] pixels = new byte[width * height * 4];
            int rowBytes = width * 4;
            var rect = new Rectangle(0, 0, width, height);
            BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var row = new byte[rowBytes];
                IntPtr scan0 = data.Scan0;
                int stride = data.Stride;
                for (int y = 0; y < height; y++)
                {
                    IntPtr rowPtr = IntPtr.Add(scan0, y * stride);
                    Marshal.Copy(rowPtr, row, 0, rowBytes);
                    int destRow = y * rowBytes;
                    for (int x = 0; x < rowBytes; x += 4)
                    {
                        // GDI+ Format32bppArgb memory order is B, G, R, A.
                        // A screen capture is always opaque, so force alpha to 255
                        // (BitBlt does not reliably populate the alpha byte).
                        byte b = row[x];
                        byte g = row[x + 1];
                        byte r = row[x + 2];
                        int dest = destRow + x;
                        pixels[dest] = r;
                        pixels[dest + 1] = g;
                        pixels[dest + 2] = b;
                        pixels[dest + 3] = 255;
                    }
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return new RgbaImage(width, height, pixels);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Eyedropper fallback: samples the screen pixel currently under the cursor.
    /// Returns null when the cursor position or pixel cannot be read.
    /// </summary>
    public static (byte R, byte G, byte B)? SamplePixelAtCursor()
    {
        try
        {
            if (!NativeMethods.GetCursorPos(out NativeMethods.POINT pt))
            {
                return null;
            }

            IntPtr hdc = NativeMethods.GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                uint color = NativeMethods.GetPixel(hdc, pt.X, pt.Y);
                if (color == NativeMethods.CLR_INVALID)
                {
                    return null;
                }

                // COLORREF is 0x00BBGGRR.
                byte r = (byte)(color & 0xFF);
                byte g = (byte)((color >> 8) & 0xFF);
                byte b = (byte)((color >> 16) & 0xFF);
                return (r, g, b);
            }
            finally
            {
                NativeMethods.ReleaseDC(IntPtr.Zero, hdc);
            }
        }
        catch
        {
            return null;
        }
    }
}
