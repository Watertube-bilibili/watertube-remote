using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using WaterTubeDesktop;

// Synthetic frames and synthetic cursors only. Never acquire a desktop DC or
// query the user's cursor, and never display or save a frame.
internal static class LanCaptureChecks
{
    static void Check(bool ok, string what)
    {
        if (!ok) throw new Exception(what);
    }

    static void ColorAt(Bitmap image, int x, int y, Color expected)
    {
        Color actual = image.GetPixel(x, y);
        Check(actual.ToArgb() == expected.ToArgb(), x + "," + y + " expected " + expected + " got " + actual);
    }

    static void Invalid(Rectangle bounds, int width, int height)
    {
        try { using (new LanCapture(bounds, width, height)) {} }
        catch (ArgumentOutOfRangeException) { return; }
        throw new Exception("Invalid dimensions accepted");
    }

    static void Cursor(LanCapture.Surface target, IntPtr source, bool monochrome)
    {
        // A zero AND mask followed by a zero XOR mask gives an opaque black cursor.
        int rows = monochrome ? 32 : 16;
        IntPtr mask = CreateBitmap(16, rows, 1, 1, new byte[rows * 2]);
        IntPtr color = IntPtr.Zero, cursor = IntPtr.Zero;
        try
        {
            if (!monochrome)
            {
                using (var marker = new Bitmap(16, 16, PixelFormat.Format32bppRgb))
                {
                    using (var g = Graphics.FromImage(marker)) g.Clear(Color.Lime);
                    color = marker.GetHbitmap();
                }
            }
            var info = new IconInfo { HotX = 4, HotY = 6, Mask = mask, Color = color };
            cursor = CreateIconIndirect(ref info);
            Check(cursor != IntPtr.Zero, "CreateIconIndirect failed");
            var monitor = new Rectangle(-64, -32, 64, 64);
            target.Copy(source, new Rectangle(0, 0, 64, 64));
            for (int i = 0; i < 50; ++i)
                target.DrawCursor(cursor, new Point(-52, -18), monitor);
            target.DrawCursor(cursor, new Point(0, 0), monitor);
            Bitmap result = target.Finish();
            Color ink = monochrome ? Color.Black : Color.Lime;
            ColorAt(result, 3, 4, Color.Red);
            ColorAt(result, 4, 4, ink);
            ColorAt(result, 11, 11, ink);
            ColorAt(result, 12, 11, Color.Red);
            ColorAt(result, 11, 12, Color.Red);
            ColorAt(result, 31, 16, Color.Blue);
        }
        finally
        {
            if (cursor != IntPtr.Zero) DestroyIcon(cursor);
            if (mask != IntPtr.Zero) DeleteObject(mask);
            if (color != IntPtr.Zero) DeleteObject(color);
        }
    }

    static void Exercise(IntPtr source)
    {
        var area = new Rectangle(0, 0, 64, 64);
        using (var full = new LanCapture.Surface(64, 64))
        {
            full.Copy(source, area);
            Bitmap first = full.Finish();
            Check(first.PixelFormat == PixelFormat.Format32bppRgb, "Wrong output format");
            ColorAt(first, 0, 0, Color.Red);
            ColorAt(first, 63, 63, Color.Blue);
            full.Copy(source, new Rectangle(0, 32, 64, 64));
            Check(Object.ReferenceEquals(first, full.Finish()), "Bitmap allocated per frame");
            ColorAt(first, 0, 0, Color.Blue);
            ColorAt(first, 63, 63, Color.Yellow);
        }
        using (var small = new LanCapture.Surface(32, 32))
        {
            small.Copy(source, area);
            Bitmap frame = small.Finish();
            ColorAt(frame, 0, 15, Color.Red);
            ColorAt(frame, 31, 16, Color.Blue);
            Cursor(small, source, false);
            Cursor(small, source, true);
            small.Dispose();
            try { small.Finish(); }
            catch (ObjectDisposedException) { return; }
            throw new Exception("Disposed surface was readable");
        }
    }

    public static int Main()
    {
        try { Run(); return 0; }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }

    static void Run()
    {
        Invalid(Rectangle.Empty, 1, 1);
        Invalid(new Rectangle(int.MaxValue, 0, 16, 16), 16, 16);
        Invalid(new Rectangle(0, 0, 64, 64), 65, 64);
        Invalid(new Rectangle(0, 0, 64, 64), 64, 0);
        using (var process = Process.GetCurrentProcess())
        using (var canvas = new Bitmap(64, 96, PixelFormat.Format32bppRgb))
        {
            using (var g = Graphics.FromImage(canvas))
            {
                g.Clear(Color.Red);
                g.FillRectangle(Brushes.Blue, 0, 32, 64, 32);
                g.FillRectangle(Brushes.Yellow, 0, 64, 64, 32);
            }
            IntPtr memory = CreateCompatibleDC(IntPtr.Zero);
            IntPtr source = canvas.GetHbitmap();
            IntPtr old = SelectObject(memory, source);
            try
            {
                // Warm the process-wide GDI+ caches before measuring recurring allocations.
                for (int i = 0; i < 4; ++i) Exercise(memory);
                uint before = GetGuiResources(process.Handle, 0);
                uint userBefore = GetGuiResources(process.Handle, 1);
                for (int i = 0; i < 40; ++i) Exercise(memory);
                uint after = GetGuiResources(process.Handle, 0);
                uint userAfter = GetGuiResources(process.Handle, 1);
                Check(before != 0 && before == after, "GDI count " + before + " -> " + after);
                Check(userBefore == userAfter, "USER count " + userBefore + " -> " + userAfter);
                Console.WriteLine("Synthetic LAN capture checks passed. GDI {0} -> {1}, USER {2} -> {3}",
                    before, after, userBefore, userAfter);
            }
            finally
            {
                SelectObject(memory, old);
                DeleteObject(source);
                DeleteDC(memory);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo { public int IsIcon; public uint HotX, HotY; public IntPtr Mask, Color; }
    [DllImport("user32.dll")] static extern uint GetGuiResources(IntPtr process, uint kind);
    [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref IconInfo icon);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    [DllImport("gdi32.dll")] static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bits, byte[] data);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
}
