using System;
using System.Drawing;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace WaterTubeDesktop
{
    // Shared by the portable app and setup. This code never installs a system font.
    internal static class AppFonts
    {
        internal const string Preferred = "HarmonyOS Sans SC";
        internal const string Regular = "HarmonyOS_Sans_SC_Regular.ttf";
        internal const string Bold = "HarmonyOS_Sans_SC_Bold.ttf";
        internal const string License = "LICENSE.txt";

        static readonly object Sync = new object();
        static FontFamily current;
        static PrivateFaces privateFaces;
        internal static readonly bool SystemInstalled;

        static AppFonts()
        {
            // Snapshot before the first private load, including setup's pre-install UI.
            try
            {
                var family = new FontFamily(Preferred);
                if (family.IsStyleAvailable(FontStyle.Regular) && family.IsStyleAvailable(FontStyle.Bold))
                {
                    current = family;
                    SystemInstalled = true;
                }
                else family.Dispose();
            }
            catch (ArgumentException) { }
        }

        internal static bool HasInstalledFaces() { return SystemInstalled; }

        // The installer also uses these checks before copying into the user's font store.
        internal static byte[] Verify(string file, byte[] bytes)
        {
            string expected;
            switch (file)
            {
                case Regular: expected = "297B088424BE212207DF2CE8B98E335468B782AA6B96832AF0B8B773D711E2B1"; break;
                case Bold: expected = "43A424B85E47FB53A17B3B32026A71801F86F8E022CA6798D186B47D39FA5F01"; break;
                case License: expected = "B2FFEC0E6269EE41C3B5FC0345AB37600B46D66EBEA6C9C58FF37F517BDFA164"; break;
                default: throw new InvalidDataException("无法识别字体文件。");
            }
            using (var sha = SHA256.Create())
            {
                if (BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "") != expected)
                    throw new InvalidDataException("字体文件与原件不符，已保留已有文件。");
            }
            return bytes;
        }

        // GDI+ needs an explicit private family. GDI-based WinForms controls also
        // need an in-memory font resource, which is private to the current process.
        internal sealed class PrivateFaces : IDisposable
        {
            readonly PrivateFontCollection fonts = new PrivateFontCollection();
            readonly GCHandle[] buffers = new GCHandle[2];
            readonly IntPtr[] resources = new IntPtr[2];
            internal readonly FontFamily Family;

            internal PrivateFaces(Func<string, byte[]> read)
            {
                try
                {
                    Add(0, Verify(Regular, read(Regular)));
                    Add(1, Verify(Bold, read(Bold)));
                    Family = fonts.Families[0];
                    if (!Family.IsStyleAvailable(FontStyle.Regular) || !Family.IsStyleAvailable(FontStyle.Bold))
                        throw new InvalidDataException("字体缺少常规或粗体字形。");
                }
                catch { Dispose(); throw; }
            }

            void Add(int index, byte[] bytes)
            {
                buffers[index] = GCHandle.Alloc(bytes, GCHandleType.Pinned);
                IntPtr data = buffers[index].AddrOfPinnedObject();
                uint count;
                resources[index] = AddFontMemResourceEx(data, (uint)bytes.Length, IntPtr.Zero, out count);
                if (resources[index] == IntPtr.Zero || count == 0)
                    throw new InvalidDataException("无法载入内置字体。");
                fonts.AddMemoryFont(data, bytes.Length);
            }

            public void Dispose()
            {
                if (Family != null) Family.Dispose();
                fonts.Dispose();
                for (int i = 0; i < resources.Length; i++)
                {
                    if (resources[i] != IntPtr.Zero) RemoveFontMemResourceEx(resources[i]);
                    resources[i] = IntPtr.Zero;
                    if (buffers[i].IsAllocated) buffers[i].Free();
                }
            }
        }

        internal static void Initialize(Func<string, byte[]> read)
        {
            lock (Sync)
            {
                if (current != null) return;
                try
                {
                    privateFaces = new PrivateFaces(read);
                    current = privateFaces.Family;
                    AppDomain.CurrentDomain.ProcessExit += delegate { privateFaces.Dispose(); };
                }
                catch (Exception)
                {
                    // A missing or damaged portable font must not prevent startup.
                    using (var fallback = new Font("Microsoft YaHei UI", 9f)) current = fallback.FontFamily;
                }
            }
        }

        static FontFamily Current
        {
            get
            {
                if (current == null)
                    Initialize(name => File.ReadAllBytes(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fonts", name)));
                return current;
            }
        }

        internal static string FamilyName { get { return Current.Name; } }

        internal static Font Create(float size, FontStyle style = FontStyle.Regular, GraphicsUnit unit = GraphicsUnit.Point)
        {
            return new Font(Current, size, style, unit);
        }

        [DllImport("gdi32.dll")] static extern IntPtr AddFontMemResourceEx(IntPtr data, uint size,
            IntPtr reserved, out uint count);
        [DllImport("gdi32.dll")] static extern bool RemoveFontMemResourceEx(IntPtr handle);
    }
}
