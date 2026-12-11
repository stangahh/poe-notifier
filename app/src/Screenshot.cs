using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace PoeNotifier
{
    // Captures the PoE window with PrintWindow, so other windows on top of it never appear in the image.
    public static class Screenshot
    {
        // PoE2 (Steam / standalone), then PoE1.
        static readonly string[] Processes = { "PathOfExileSteam", "PathOfExile", "PathOfExile_x64Steam", "PathOfExile_x64" };

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);

        // Gamma applied when Windows HDR is on: deepens blacks to undo the washed-out look of HDR captures.
        const double HdrGamma = 1.6;

        // JPEG bytes.
        public static byte[] Capture(bool hdr, int maxWidth, int quality)
        {
            var p = Processes.SelectMany(n => Process.GetProcessesByName(n)).FirstOrDefault(x => x.MainWindowHandle != IntPtr.Zero);
            if (p == null) throw new Exception("PoE window not found");

            RECT r;
            GetClientRect(p.MainWindowHandle, out r);
            if (r.R <= 0 || r.B <= 0) throw new Exception("PoE window is minimized");

            using (var bmp = new Bitmap(r.R, r.B))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr dc = g.GetHdc();
                    try { PrintWindow(p.MainWindowHandle, dc, 3); }   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                    finally { g.ReleaseHdc(dc); }
                }

                int w = Math.Min(maxWidth, bmp.Width), h = bmp.Height * w / bmp.Width;
                using (var outBmp = new Bitmap(w, h))
                using (var g2 = Graphics.FromImage(outBmp))
                using (var ia = new ImageAttributes())
                {
                    ia.SetGamma((float)(hdr ? HdrGamma : 1.0));
                    g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g2.DrawImage(bmp, new Rectangle(0, 0, w, h), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);

                    var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                    using (var ep = new EncoderParameters(1))
                    using (var ms = new MemoryStream())
                    {
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                        outBmp.Save(ms, codec, ep);
                        return ms.ToArray();
                    }
                }
            }
        }
    }
}
