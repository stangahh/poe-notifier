using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading;

namespace PoeNotifier
{
    // Grabs the game window with Windows Graphics Capture, which reads the window's own surface: it works while other
    // windows cover the game and never includes them. With Windows HDR on the frame arrives as linear scRGB (FP16,
    // 1.0 = 80 nits); it is rescaled so the user's SDR white level becomes 1.0, highlights are rolled off, and the
    // result is sRGB-encoded. With HDR off the 8-bit frame is used as is. Needs Windows 10 1903+; minimized windows
    // cannot be captured.
    public static class HdrCapture
    {
        // Highlights above this (relative to SDR white) are compressed towards 1.0 instead of clipping.
        public const double DefaultKnee = 0.8;

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential)]
        struct TEX_DESC
        {
            public uint Width, Height, Mips, Array, Format, SampleCount, SampleQuality, Usage, Bind, CpuAccess, Misc;
        }
        [StructLayout(LayoutKind.Sequential)] struct MAPPED { public IntPtr Data; public uint RowPitch, DepthPitch; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct MONITORINFOEX
        {
            public int Size; public RECT Monitor, Work; public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
        }

        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFOEX info);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int attr, out RECT r, int size);
        [DllImport("d3d11.dll")]
        static extern int D3D11CreateDevice(IntPtr adapter, int driverType, IntPtr software, uint flags, IntPtr levels,
            uint levelCount, uint sdk, out IntPtr device, out int level, out IntPtr context);
        [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr device);
        [DllImport("combase.dll")] static extern int RoInitialize(int type);
        [DllImport("combase.dll", CharSet = CharSet.Unicode)] static extern int WindowsCreateString(string s, int len, out IntPtr h);
        [DllImport("combase.dll")] static extern int WindowsDeleteString(IntPtr h);
        [DllImport("combase.dll")] static extern int RoGetActivationFactory(IntPtr classId, ref Guid iid, out IntPtr factory);
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
        [DllImport("user32.dll")]
        static extern int QueryDisplayConfig(uint flags, ref uint paths, IntPtr pathBuf, ref uint modes, IntPtr modeBuf, IntPtr topology);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(IntPtr header);

        // COM / WinRT calls go through the vtable by index, so no interface declarations are needed.
        // (IUnknown is 0-2; WinRT IInspectable adds 3 more, so WinRT methods start at 6.)
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int QueryInterfaceFn(IntPtr self, ref Guid iid, out IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateForWindowFn(IntPtr self, IntPtr hwnd, ref Guid iid, out IntPtr item);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetSizeFn(IntPtr self, out SIZE size);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreatePoolFn(IntPtr self, IntPtr device, int format, int buffers, SIZE size, out IntPtr pool);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateSessionFn(IntPtr self, IntPtr item, out IntPtr session);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int VoidFn(IntPtr self);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int OutPtrFn(IntPtr self, out IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int PutBoolFn(IntPtr self, [MarshalAs(UnmanagedType.U1)] bool value);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int GetInterfaceFn(IntPtr self, ref Guid iid, out IntPtr obj);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void TexGetDescFn(IntPtr self, out TEX_DESC d);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateTex2DFn(IntPtr self, ref TEX_DESC d, IntPtr init, out IntPtr tex);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void CopyResourceFn(IntPtr self, IntPtr dst, IntPtr src);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int MapFn(IntPtr self, IntPtr res, uint sub, uint type, uint flags, out MAPPED m);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void UnmapFn(IntPtr self, IntPtr res, uint sub);

        static T Call<T>(IntPtr obj, int index) where T : class
        {
            IntPtr fn = Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), index * IntPtr.Size);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(fn, typeof(T));
        }

        static void Check(int hr, string what)
        {
            if (hr < 0) throw new Exception(what + " failed (0x" + hr.ToString("X8") + ")");
        }

        const int FormatFloat16 = 10, FormatBgra8 = 87;
        static Guid IidDxgiDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
        static Guid IidTexture2D = new Guid("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
        static Guid IidItemInterop = new Guid("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
        static Guid IidItem = new Guid("79c3f95b-31f7-4ec2-a464-632ef5d30760");
        static Guid IidPoolStatics2 = new Guid("589b103f-6bbc-5df5-a991-02e28b3b66d5");
        static Guid IidPool = new Guid("24eb6d22-1975-422e-82e7-780dbd8ddf24");
        static Guid IidSession = new Guid("814e42a9-f70f-4edf-a4b0-d9d0a1a64a6d");
        static Guid IidSession2 = new Guid("2c39ae40-7d2e-5044-804e-8b6799d4cf9e");
        static Guid IidSession3 = new Guid("f2cdd966-22ae-5ea1-9596-3a289344c3be");
        static Guid IidFrame = new Guid("fa50c623-38da-4b32-acf3-fa9734ad800e");
        static Guid IidDxgiAccess = new Guid("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
        static Guid IidClosable = new Guid("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

        static IntPtr Factory(string className, Guid iid)
        {
            IntPtr hs, f;
            Check(WindowsCreateString(className, className.Length, out hs), "WindowsCreateString");
            try { Check(RoGetActivationFactory(hs, ref iid, out f), className + " (needs Windows 10 1903+)"); }
            finally { WindowsDeleteString(hs); }
            return f;
        }

        // Returns the game's client area, or throws when it can't be grabbed (minimized, capture unsupported).
        // info describes what was captured (format, SDR white level) for the log.
        public static Bitmap Grab(IntPtr hwnd, double knee, out string info)
        {
            RECT cr;
            if (!GetClientRect(hwnd, out cr) || cr.R <= 0 || cr.B <= 0) throw new Exception("PoE window is minimized");

            RoInitialize(1);   // multithreaded; an already-initialised thread just reports a different mode, which is fine
            var com = new List<IntPtr>();
            var closables = new List<IntPtr>();
            try
            {
                bool hdr; double white;
                DisplayInfo(MonitorFromWindow(hwnd, 2), out hdr, out white);

                IntPtr device, context; int level;
                Check(D3D11CreateDevice(IntPtr.Zero, 1, IntPtr.Zero, 0x20, IntPtr.Zero, 0, 7, out device, out level, out context), "D3D11CreateDevice");
                com.Add(device); com.Add(context);
                IntPtr dxgi, winrtDevice;
                Check(Call<QueryInterfaceFn>(device, 0)(device, ref IidDxgiDevice, out dxgi), "IDXGIDevice");
                com.Add(dxgi);
                Check(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out winrtDevice), "CreateDirect3D11DeviceFromDXGIDevice");
                com.Add(winrtDevice);

                IntPtr interop = Factory("Windows.Graphics.Capture.GraphicsCaptureItem", IidItemInterop);
                com.Add(interop);
                IntPtr item;
                Check(Call<CreateForWindowFn>(interop, 3)(interop, hwnd, ref IidItem, out item), "CreateForWindow");
                com.Add(item);
                SIZE size;
                Check(Call<GetSizeFn>(item, 7)(item, out size), "item size");   // IGraphicsCaptureItem::get_Size
                if (size.W <= 0 || size.H <= 0) throw new Exception("PoE window is minimized");

                IntPtr poolFactory = Factory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", IidPoolStatics2);
                com.Add(poolFactory);
                IntPtr pool;
                Check(Call<CreatePoolFn>(poolFactory, 6)(poolFactory, winrtDevice, hdr ? FormatFloat16 : FormatBgra8, 2, size, out pool), "CreateFreeThreaded");
                com.Add(pool); closables.Add(pool);
                IntPtr session;
                Check(Call<CreateSessionFn>(pool, 10)(pool, item, out session), "CreateCaptureSession");
                com.Add(session); closables.Add(session);

                // Best effort: no cursor, no yellow capture border (the border option needs Windows 11).
                TryPut(session, IidSession2, 7, false);
                TryPut(session, IidSession3, 7, false);
                Check(Call<VoidFn>(session, 6)(session), "StartCapture");

                IntPtr frame = IntPtr.Zero;
                for (int i = 0; i < 100 && frame == IntPtr.Zero; i++)
                {
                    Check(Call<OutPtrFn>(pool, 7)(pool, out frame), "TryGetNextFrame");   // null until the first frame arrives
                    if (frame == IntPtr.Zero) Thread.Sleep(30);
                }
                if (frame == IntPtr.Zero) throw new Exception("no frame arrived from the PoE window");
                com.Add(frame); closables.Add(frame);

                IntPtr surface, access, tex;
                Check(Call<OutPtrFn>(frame, 6)(frame, out surface), "frame surface");   // IDirect3D11CaptureFrame::get_Surface
                com.Add(surface);
                Check(Call<QueryInterfaceFn>(surface, 0)(surface, ref IidDxgiAccess, out access), "surface access");
                com.Add(access);
                Check(Call<GetInterfaceFn>(access, 3)(access, ref IidTexture2D, out tex), "surface texture");
                com.Add(tex);

                TEX_DESC td;
                Call<TexGetDescFn>(tex, 10)(tex, out td);                        // ID3D11Texture2D::GetDesc
                td.Usage = 3; td.Bind = 0; td.CpuAccess = 0x20000; td.Misc = 0;  // staging texture the CPU can read
                IntPtr staging;
                Check(Call<CreateTex2DFn>(device, 5)(device, ref td, IntPtr.Zero, out staging), "CreateTexture2D");
                com.Add(staging);
                Call<CopyResourceFn>(context, 47)(context, staging, tex);        // ID3D11DeviceContext::CopyResource

                // The capture covers the whole window; keep just the client area.
                var origin = new POINT();
                ClientToScreen(hwnd, ref origin);
                RECT frameBounds;
                if (DwmGetWindowAttribute(hwnd, 9, out frameBounds, Marshal.SizeOf(typeof(RECT))) != 0) frameBounds = new RECT();
                int x0 = Math.Max(0, origin.X - frameBounds.L), y0 = Math.Max(0, origin.Y - frameBounds.T);
                int w = Math.Min(cr.R, (int)td.Width - x0), h = Math.Min(cr.B, (int)td.Height - y0);
                if (w <= 0 || h <= 0) throw new Exception("capture did not cover the PoE client area");

                MAPPED m;
                Check(Call<MapFn>(context, 14)(context, staging, 0, 1, 0, out m), "Map");
                try
                {
                    info = (hdr ? "HDR (scRGB FP16), SDR white " + white.ToString("0") + " nits" : "SDR (8-bit)") + ", " + w + "x" + h;
                    return Convert(m, x0, y0, w, h, hdr, 80.0 / white, knee);
                }
                finally { Call<UnmapFn>(context, 15)(context, staging, 0); }
            }
            finally
            {
                foreach (IntPtr c in closables)   // IClosable::Close stops the capture and releases the window
                {
                    IntPtr closable;
                    if (Call<QueryInterfaceFn>(c, 0)(c, ref IidClosable, out closable) >= 0) { Call<VoidFn>(closable, 6)(closable); Marshal.Release(closable); }
                }
                for (int i = com.Count - 1; i >= 0; i--) Marshal.Release(com[i]);
            }
        }

        static void TryPut(IntPtr obj, Guid iid, int index, bool value)
        {
            IntPtr q;
            if (Call<QueryInterfaceFn>(obj, 0)(obj, ref iid, out q) < 0) return;
            try { Call<PutBoolFn>(q, index)(q, value); } finally { Marshal.Release(q); }
        }

        // HDR state and "SDR content brightness" (in nits; 80 = slider at 0%) of the monitor the game is on.
        static void DisplayInfo(IntPtr monitor, out bool hdr, out double white)
        {
            const double Fallback = 200;
            hdr = false; white = 80;
            var mi = new MONITORINFOEX { Size = Marshal.SizeOf(typeof(MONITORINFOEX)) };
            if (!GetMonitorInfo(monitor, ref mi)) return;
            uint np, nm;
            if (GetDisplayConfigBufferSizes(2, out np, out nm) != 0) return;   // QDC_ONLY_ACTIVE_PATHS
            IntPtr paths = Marshal.AllocHGlobal((int)np * 72), modes = Marshal.AllocHGlobal((int)nm * 64);
            IntPtr req = Marshal.AllocHGlobal(96);
            try
            {
                if (QueryDisplayConfig(2, ref np, paths, ref nm, modes, IntPtr.Zero) != 0) return;
                for (int i = 0; i < np; i++)
                {
                    int p = i * 72;
                    // DISPLAYCONFIG_SOURCE_DEVICE_NAME: header (type 1, size 84, source adapter LUID + id) + 32 wchars
                    Marshal.WriteInt32(req, 0, 1); Marshal.WriteInt32(req, 4, 84);
                    Marshal.WriteInt64(req, 8, Marshal.ReadInt64(paths, p)); Marshal.WriteInt32(req, 16, Marshal.ReadInt32(paths, p + 8));
                    if (DisplayConfigGetDeviceInfo(req) != 0) continue;
                    if (Marshal.PtrToStringUni(new IntPtr(req.ToInt64() + 20)) != mi.Device) continue;
                    // DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO: header (type 9, size 32, target adapter LUID + id) + flags; bit 1 = enabled
                    Marshal.WriteInt32(req, 0, 9); Marshal.WriteInt32(req, 4, 32);
                    Marshal.WriteInt64(req, 8, Marshal.ReadInt64(paths, p + 20)); Marshal.WriteInt32(req, 16, Marshal.ReadInt32(paths, p + 28));
                    if (DisplayConfigGetDeviceInfo(req) != 0 || (Marshal.ReadInt32(req, 20) & 2) == 0) return;
                    hdr = true;
                    // DISPLAYCONFIG_SDR_WHITE_LEVEL: header (type 11, size 24) + level (1000 = 80 nits)
                    Marshal.WriteInt32(req, 0, 11); Marshal.WriteInt32(req, 4, 24);
                    Marshal.WriteInt64(req, 8, Marshal.ReadInt64(paths, p + 20)); Marshal.WriteInt32(req, 16, Marshal.ReadInt32(paths, p + 28));
                    uint level = DisplayConfigGetDeviceInfo(req) == 0 ? (uint)Marshal.ReadInt32(req, 20) : 0;
                    white = level == 0 ? Fallback : level / 1000.0 * 80.0;
                    return;
                }
            }
            finally { Marshal.FreeHGlobal(paths); Marshal.FreeHGlobal(modes); Marshal.FreeHGlobal(req); }
        }

        static Bitmap Convert(MAPPED m, int x0, int y0, int w, int h, bool hdr, double scale, double knee)
        {
            var bmp = new Bitmap(w, h, PixelFormat.Format24bppRgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
            try
            {
                int bpp = hdr ? 8 : 4;
                var src = new byte[w * bpp];
                var dst = new byte[Math.Abs(data.Stride)];
                float[] half = hdr ? HalfTable() : null;
                byte[] srgb = hdr ? SrgbTable() : null;
                for (int y = 0; y < h; y++)
                {
                    Marshal.Copy(new IntPtr(m.Data.ToInt64() + (long)(y0 + y) * m.RowPitch + (long)x0 * bpp), src, 0, src.Length);
                    for (int x = 0; x < w; x++)
                    {
                        int s = x * bpp, d = x * 3;
                        if (!hdr) { dst[d] = src[s]; dst[d + 1] = src[s + 1]; dst[d + 2] = src[s + 2]; continue; }   // BGRA -> BGR
                        float r = half[src[s] | src[s + 1] << 8], g = half[src[s + 2] | src[s + 3] << 8], b = half[src[s + 4] | src[s + 5] << 8];
                        ToneMap(ref r, ref g, ref b, (float)scale, (float)knee);
                        dst[d] = srgb[Index(b)]; dst[d + 1] = srgb[Index(g)]; dst[d + 2] = srgb[Index(r)];
                    }
                    Marshal.Copy(dst, 0, new IntPtr(data.Scan0.ToInt64() + (long)y * data.Stride), dst.Length);
                }
            }
            finally { bmp.UnlockBits(data); }
            return bmp;
        }

        // Linear scRGB in, linear 0..1 out: SDR white -> 1.0, luminance above the knee rolled off smoothly, hue kept.
        public static void ToneMap(ref float r, ref float g, ref float b, float scale, float knee)
        {
            r *= scale; g *= scale; b *= scale;
            float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            if (y > knee)
            {
                float f = (knee + (1 - knee) * (1 - (float)Math.Exp(-(y - knee) / (1 - knee)))) / y;
                r *= f; g *= f; b *= f;
            }
            r = Clamp01(r); g = Clamp01(g); b = Clamp01(b);   // negatives are colours outside sRGB
        }

        static float Clamp01(float v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        const int TableSize = 4096;
        static int Index(float linear) { return (int)(linear * (TableSize - 1) + 0.5f); }

        static byte[] SrgbTable()
        {
            var t = new byte[TableSize];
            for (int i = 0; i < TableSize; i++)
            {
                double l = i / (double)(TableSize - 1);
                double v = l <= 0.0031308 ? 12.92 * l : 1.055 * Math.Pow(l, 1 / 2.4) - 0.055;
                t[i] = (byte)Math.Round(v * 255);
            }
            return t;
        }

        static float[] HalfTable()
        {
            var t = new float[65536];
            for (int i = 0; i < 65536; i++)
            {
                int sign = (i >> 15) & 1, exp = (i >> 10) & 31, man = i & 1023;
                double v = exp == 0 ? man / 1024.0 * Math.Pow(2, -14)
                         : exp == 31 ? (man == 0 ? 65504 : 0)   // inf clamps to max, NaN to black
                         : (1 + man / 1024.0) * Math.Pow(2, exp - 15);
                t[i] = (float)(sign == 1 ? -v : v);
            }
            return t;
        }
    }
}
