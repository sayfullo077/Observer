using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Observer
{
    public static class ScreenCap
    {
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO pci);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr hdc, int x, int y, IntPtr hIcon, int cx, int cy, int step, IntPtr brush, int flags);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO info);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

        [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public POINT pt; }
        [StructLayout(LayoutKind.Sequential)] struct ICONINFO { public bool fIcon; public int xHotspot, yHotspot; public IntPtr hbmMask, hbmColor; }

        const int SRCCOPY = 0x00CC0020;
        static readonly ImageCodecInfo Jpeg = ImageCodecInfo.GetImageEncoders().First(c => c.FormatID == ImageFormat.Jpeg.Guid);

        public static int ScreenW => GetSystemMetrics(0);
        public static int ScreenH => GetSystemMetrics(1);

        /// Captures the primary screen of the calling thread's desktop (with cursor), scaled to maxW, as JPEG.
        public static byte[] CaptureJpeg(int maxW, int quality, out int w, out int h)
        {
            w = Math.Max(1, ScreenW); h = Math.Max(1, ScreenH);
            using (var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr dst = g.GetHdc();
                    IntPtr src = GetDC(IntPtr.Zero);
                    try
                    {
                        BitBlt(dst, 0, 0, w, h, src, 0, 0, SRCCOPY);
                        var ci = new CURSORINFO { cbSize = Marshal.SizeOf(typeof(CURSORINFO)) };
                        if (GetCursorInfo(ref ci) && ci.flags == 1 && ci.hCursor != IntPtr.Zero)
                        {
                            int hx = 0, hy = 0;
                            if (GetIconInfo(ci.hCursor, out var ii))
                            {
                                hx = ii.xHotspot; hy = ii.yHotspot;
                                if (ii.hbmMask != IntPtr.Zero) DeleteObject(ii.hbmMask);
                                if (ii.hbmColor != IntPtr.Zero) DeleteObject(ii.hbmColor);
                            }
                            DrawIconEx(dst, ci.pt.x - hx, ci.pt.y - hy, ci.hCursor, 0, 0, 0, IntPtr.Zero, 3);
                        }
                    }
                    finally
                    {
                        ReleaseDC(IntPtr.Zero, src);
                        g.ReleaseHdc(dst);
                    }
                }
                return Encode(bmp, maxW, quality);
            }
        }

        public static byte[] Encode(Bitmap bmp, int maxW, int quality)
        {
            Bitmap scaled = null;
            try
            {
                Bitmap use = bmp;
                if (maxW > 0 && bmp.Width > maxW)
                {
                    int nh = Math.Max(1, (int)((long)bmp.Height * maxW / bmp.Width));
                    scaled = new Bitmap(maxW, nh, PixelFormat.Format24bppRgb);
                    using (var g = Graphics.FromImage(scaled))
                    {
                        g.InterpolationMode = maxW < 800 ? InterpolationMode.HighQualityBilinear : InterpolationMode.Bilinear;
                        g.PixelOffsetMode = PixelOffsetMode.HighSpeed;
                        g.DrawImage(bmp, 0, 0, maxW, nh);
                    }
                    use = scaled;
                }
                using (var ms = new MemoryStream())
                using (var ep = new EncoderParameters(1))
                {
                    ep.Param[0] = new EncoderParameter(Encoder.Quality, (long)Math.Max(10, Math.Min(95, quality)));
                    use.Save(ms, Jpeg, ep);
                    return ms.ToArray();
                }
            }
            finally { scaled?.Dispose(); }
        }
    }
}
