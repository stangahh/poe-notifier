using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace PoeNotifier
{
    // Captures the PoE window; other windows never appear in the image, even when they cover it.
    public static class Screenshot
    {
        // PoE2 (Steam / standalone), then PoE1.
        static readonly string[] Processes = { "PathOfExileSteam", "PathOfExile", "PathOfExile_x64Steam", "PathOfExile_x64" };

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr dc, uint flags);

        // JPEG bytes at the window's actual size (never resized). Prefers HdrCapture (Windows Graphics Capture); if that is
        // unavailable, falls back to PrintWindow, which is not HDR-aware.
        public static IntPtr GameWindow()
        {
            var p = Processes.SelectMany(n => Process.GetProcessesByName(n)).FirstOrDefault(x => x.MainWindowHandle != IntPtr.Zero);
            return p == null ? IntPtr.Zero : p.MainWindowHandle;
        }

        public static byte[] Capture(int quality, Action<string> note)
        {
            var p = Processes.SelectMany(n => Process.GetProcessesByName(n)).FirstOrDefault(x => x.MainWindowHandle != IntPtr.Zero);
            if (p == null) throw new Exception("PoE window not found");

            Bitmap bmp;
            try
            {
                string info;
                bmp = HdrCapture.Grab(p.MainWindowHandle, HdrCapture.DefaultKnee, out info);
            }
            catch (Exception e)
            {
                note("basic screenshot used (" + e.Message + ")");
                bmp = PrintWindowCapture(p.MainWindowHandle);
            }

            using (bmp)
            {
                var codec = ImageCodecInfo.GetImageEncoders().First(c => c.MimeType == "image/jpeg");
                using (var ep = new EncoderParameters(1))
                using (var ms = new MemoryStream())
                {
                    ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, (long)quality);
                    bmp.Save(ms, codec, ep);
                    return ms.ToArray();
                }
            }
        }

        static Bitmap PrintWindowCapture(IntPtr hwnd)
        {
            RECT r;
            GetClientRect(hwnd, out r);
            if (r.R <= 0 || r.B <= 0) throw new Exception("PoE window is minimized");

            var bmp = new Bitmap(r.R, r.B);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr dc = g.GetHdc();
                try { PrintWindow(hwnd, dc, 3); }   // PW_CLIENTONLY | PW_RENDERFULLCONTENT
                finally { g.ReleaseHdc(dc); }
            }
            return bmp;
        }
    }
}
