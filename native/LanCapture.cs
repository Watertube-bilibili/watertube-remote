using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace WaterTubeDesktop
{
    // The capture loop owns this object and the Bitmap it lends to the encoder.
    // Finish reading the bitmap before the next Grab or Dispose.
    internal sealed class LanCapture : IDisposable
    {
        readonly Rectangle bounds;
        readonly IntPtr monitor;
        readonly Surface surface;
        bool stopped;

        public LanCapture(Rectangle bounds, int width, int height)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0 ||
                (long)bounds.X + bounds.Width > int.MaxValue ||
                (long)bounds.Y + bounds.Height > int.MaxValue)
                throw new ArgumentOutOfRangeException("bounds");
            if (width <= 0 || width > bounds.Width) throw new ArgumentOutOfRangeException("width");
            if (height <= 0 || height > bounds.Height) throw new ArgumentOutOfRangeException("height");

            this.bounds = bounds;
            var area = new Rect { Left = bounds.Left, Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom };
            monitor = MonitorFromRect(ref area, 0);
            CheckMonitor();
            surface = new Surface(width, height);
        }

        void CheckMonitor()
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (monitor == IntPtr.Zero || !GetMonitorInfoW(monitor, ref info) ||
                info.Area.Left != bounds.Left || info.Area.Top != bounds.Top ||
                info.Area.Right != bounds.Right || info.Area.Bottom != bounds.Bottom)
            {
                stopped = true;
                throw new InvalidOperationException("所选显示器已断开或显示范围已改变，请重新选择显示器。");
            }
        }

        public Bitmap Grab()
        {
            if (stopped) throw new ObjectDisposedException("LanCapture");
            CheckMonitor();
            // Release the common DC on the thread that acquired it, even on failure.
            IntPtr source = GetDC(IntPtr.Zero);
            if (source == IntPtr.Zero) throw new InvalidOperationException("无法访问当前桌面。");
            try
            {
                surface.Copy(source, bounds);
                var cursor = new CursorInfo { Size = Marshal.SizeOf(typeof(CursorInfo)) };
                if (GetCursorInfo(ref cursor) && (cursor.Flags & 3) == 1)
                    surface.DrawCursor(cursor.Handle, cursor.Position, bounds);
                Bitmap frame = surface.Finish();
                // A display change during the copy must also discard this frame.
                CheckMonitor();
                return frame;
            }
            finally { ReleaseDC(IntPtr.Zero, source); }
        }

        public void Dispose()
        {
            stopped = true;
            surface.Dispose();
        }

        // One top-down DIB backs both the GDI destination and the GDI+ view.
        // Also usable with a memory DC for offscreen tests.
        internal sealed class Surface : IDisposable
        {
            const uint SourceCopy = 0x00CC0020, CaptureBlt = 0x40000000;
            readonly int width, height;
            IntPtr dc, dib, previous;
            Bitmap bitmap;

            internal Surface(int width, int height)
            {
                if (width <= 0 || height <= 0 || (long)width * height > int.MaxValue / 4)
                    throw new ArgumentOutOfRangeException("width");
                this.width = width;
                this.height = height;
                try
                {
                    dc = CreateCompatibleDC(IntPtr.Zero);
                    if (dc == IntPtr.Zero) throw new InvalidOperationException("无法创建画面缓冲区。");
                    var header = new BitmapHeader
                    {
                        Size = Marshal.SizeOf(typeof(BitmapHeader)), Width = width, Height = -height,
                        Planes = 1, Bits = 32
                    };
                    IntPtr pixels;
                    dib = CreateDIBSection(dc, ref header, 0, out pixels, IntPtr.Zero, 0);
                    if (dib == IntPtr.Zero || pixels == IntPtr.Zero)
                        throw new InvalidOperationException("无法分配画面内存。");
                    previous = SelectObject(dc, dib);
                    if (previous == IntPtr.Zero || previous == new IntPtr(-1))
                        throw new InvalidOperationException("无法绑定画面缓冲区。");
                    if (SetStretchBltMode(dc, 3) == 0) // COLORONCOLOR
                        throw new InvalidOperationException("无法设置画面缩放模式。");
                    bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppRgb, pixels);
                }
                catch { Dispose(); throw; }
            }

            internal void Copy(IntPtr source, Rectangle area)
            {
                if (dc == IntPtr.Zero) throw new ObjectDisposedException("Surface");
                bool ok = width == area.Width && height == area.Height
                    ? BitBlt(dc, 0, 0, width, height, source, area.X, area.Y, SourceCopy | CaptureBlt)
                    : StretchBlt(dc, 0, 0, width, height, source, area.X, area.Y,
                        area.Width, area.Height, SourceCopy | CaptureBlt);
                if (!ok) throw new InvalidOperationException("读取共享画面失败。");
            }

            internal void DrawCursor(IntPtr handle, Point position, Rectangle area)
            {
                if (handle == IntPtr.Zero || !area.Contains(position)) return;
                IconInfo icon;
                if (!GetIconInfo(handle, out icon)) return;
                try
                {
                    // Monochrome pointers store the AND and XOR masks stacked vertically.
                    bool monochrome = icon.Color == IntPtr.Zero;
                    BitmapInfo shape;
                    if (GetObjectW(monochrome ? icon.Mask : icon.Color,
                        Marshal.SizeOf(typeof(BitmapInfo)), out shape) == 0) return;
                    double sx = (double)width / area.Width, sy = (double)height / area.Height;
                    int x = (int)Math.Round((position.X - area.Left - icon.HotX) * sx);
                    int y = (int)Math.Round((position.Y - area.Top - icon.HotY) * sy);
                    int w = Math.Max(1, (int)Math.Round(shape.Width * sx));
                    int h = Math.Max(1, (int)Math.Round((monochrome ? shape.Height / 2 : shape.Height) * sy));
                    DrawIconEx(dc, x, y, handle, w, h, 0, IntPtr.Zero, 3);
                }
                finally
                {
                    // The cursor handle is borrowed. Only the two bitmap copies belong to us.
                    if (icon.Color != IntPtr.Zero) DeleteObject(icon.Color);
                    if (icon.Mask != IntPtr.Zero) DeleteObject(icon.Mask);
                }
            }

            internal Bitmap Finish()
            {
                if (bitmap == null) throw new ObjectDisposedException("Surface");
                if (!GdiFlush()) throw new InvalidOperationException("读取共享画面失败。");
                return bitmap;
            }

            void FreeHandles()
            {
                if (dc != IntPtr.Zero)
                {
                    if (previous != IntPtr.Zero && previous != new IntPtr(-1)) SelectObject(dc, previous);
                    DeleteDC(dc);
                    dc = IntPtr.Zero;
                }
                if (dib != IntPtr.Zero)
                {
                    DeleteObject(dib);
                    dib = IntPtr.Zero;
                }
            }

            ~Surface() { FreeHandles(); }

            public void Dispose()
            {
                if (bitmap != null) { bitmap.Dispose(); bitmap = null; }
                FreeHandles();
                GC.SuppressFinalize(this);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)]
        struct MonitorInfo { public int Size; public Rect Area, Work; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)]
        struct CursorInfo { public int Size, Flags; public IntPtr Handle; public Point Position; }
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo { public int IsIcon; public uint HotX, HotY; public IntPtr Mask, Color; }
        [StructLayout(LayoutKind.Sequential)]
        struct BitmapInfo { public int Type, Width, Height, Stride; public ushort Planes, Bits; public IntPtr Data; }
        [StructLayout(LayoutKind.Sequential, Size = 40)]
        struct BitmapHeader { public int Size, Width, Height; public ushort Planes, Bits; }

        [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref Rect rect, uint flags);
        [DllImport("user32.dll")] static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CursorInfo info);
        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr cursor, out IconInfo info);
        [DllImport("user32.dll")] static extern bool DrawIconEx(IntPtr dc, int x, int y, IntPtr icon,
            int width, int height, uint frame, IntPtr brush, uint flags);
        [DllImport("gdi32.dll")] static extern int GetObjectW(IntPtr obj, int size, out BitmapInfo info);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr source);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BitmapHeader header,
            uint usage, out IntPtr pixels, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int mode);
        [DllImport("gdi32.dll")] static extern bool BitBlt(IntPtr dest, int x, int y, int width,
            int height, IntPtr source, int sx, int sy, uint op);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr dest, int x, int y, int width,
            int height, IntPtr source, int sx, int sy, int sw, int sh, uint op);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
    }
}
