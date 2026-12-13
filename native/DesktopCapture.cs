using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WaterTubeDesktop
{
    static class Win32Native
    {
        public const int INPUT_MOUSE = 0;
        public const int INPUT_KEYBOARD = 1;
        public const uint MOUSEEVENTF_MOVE = 0x0001;
        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;
        public const uint MOUSEEVENTF_WHEEL = 0x0800;
        public const uint MOUSEEVENTF_HWHEEL = 0x01000;
        public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;
        public const int CURSOR_SHOWING = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public int type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int x;
            public int y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct CURSORINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hCursor;
            public POINT ptScreenPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ICONINFO
        {
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();

        [DllImport("user32.dll")]
        public static extern bool GetCursorInfo(ref CURSORINFO pci);

        [DllImport("user32.dll")]
        public static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyHeight, int istepIfAniCur, IntPtr hbrFlickerFreeDraw, int diFlags);

        [DllImport("user32.dll")]
        public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);


    }

    static class JsonHelper
    {
        public static string Serialize(object obj)
        {
            var js = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            return js.Serialize(obj);
        }

        public static Dictionary<string, object> DeserializeDict(string json)
        {
            if (string.IsNullOrEmpty(json)) return new Dictionary<string, object>();
            var js = new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024 };
            var res = js.DeserializeObject(json) as Dictionary<string, object>;
            return res ?? new Dictionary<string, object>();
        }

        public static string Str(Dictionary<string, object> d, string k, string fallback)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fallback;
            return Convert.ToString(d[k]);
        }

        public static int Int(Dictionary<string, object> d, string k, int fallback)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fallback;
            try { return Convert.ToInt32(d[k]); } catch { return fallback; }
        }

        public static double Dbl(Dictionary<string, object> d, string k, double fallback)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fallback;
            try { return Convert.ToDouble(d[k]); } catch { return fallback; }
        }

        public static bool Bool(Dictionary<string, object> d, string k, bool fallback)
        {
            if (d == null || !d.ContainsKey(k) || d[k] == null) return fallback;
            try { return Convert.ToBoolean(d[k]); } catch { return fallback; }
        }
    }

    // Win32 Host Screen Capture & Input Executor Engine
    class NativeHostEngine
    {
        private readonly DesktopConfig _cfg;
        private readonly IncomingFiles _incomingFiles = new IncomingFiles(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "WaterTubeRemote"));
        private readonly HashSet<ushort> _keys = new HashSet<ushort>();
        private readonly HashSet<string> _buttons = new HashSet<string>();

        public volatile string QualityPreset = "native"; // unlimited | native | 1080p | 720p | 540p
        public volatile int TargetFps = 60;
        // Snapshot monitor and revision together before capture. A switch can
        // arrive while GDI is still encoding the previous screen.
        internal sealed class DisplaySelection
        {
            public readonly int Index, Revision;
            public DisplaySelection(int index, int revision) { Index=index; Revision=revision; }
        }
        public volatile DisplaySelection Display=new DisplaySelection(0,0);



        private readonly bool _preview;
#if TEST_CAPTURE
        internal Func<Bitmap> TestFrame;
#endif
        public NativeHostEngine(DesktopConfig cfg, bool preview=false)
        {
            _cfg = cfg;
            _preview = preview;
        }

        public static List<Dictionary<string, object>> GetMonitorsList()
        {
            var list = new List<Dictionary<string, object>>();
            var screens = Screen.AllScreens;
            for (int i = 0; i < screens.Length; i++)
            {
                var sc = screens[i];
                list.Add(new Dictionary<string, object>
                {
                    { "index", i },
                    { "primary", sc.Primary },
                    { "x", sc.Bounds.X },
                    { "y", sc.Bounds.Y },
                    { "width", sc.Bounds.Width },
                    { "height", sc.Bounds.Height }
                });
            }
            return list;
        }

        public byte[] CaptureScreenJpegBytes(DisplaySelection display, out int outWidth, out int outHeight)
        {
            if (_preview)
            {
#if TEST_CAPTURE
                if (TestFrame!=null)
                    using(var fixture=TestFrame()) return EncodeFrame(fixture,out outWidth,out outHeight);
#endif
                throw new InvalidOperationException("Preview cannot capture a desktop");
            }
            var screens = Screen.AllScreens;
            int selected=display.Index;
            var scr = (selected >= 0 && selected < screens.Length) ? screens[selected] : Screen.PrimaryScreen;
            Rectangle b = scr.Bounds;
            using (var rawBmp = new Bitmap(b.Width, b.Height, PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(rawBmp))
                {
                    g.CopyFromScreen(b.X, b.Y, 0, 0, b.Size, CopyPixelOperation.SourceCopy);
                    // Composite live hardware mouse cursor onto captured frame
                    var pci = new Win32Native.CURSORINFO { cbSize = Marshal.SizeOf(typeof(Win32Native.CURSORINFO)) };
                    if (Win32Native.GetCursorInfo(ref pci) && (pci.flags & Win32Native.CURSOR_SHOWING) != 0)
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            int cx = pci.ptScreenPos.x - b.X;
                            int cy = pci.ptScreenPos.y - b.Y;
                            Win32Native.ICONINFO ii;
                            if (Win32Native.GetIconInfo(pci.hCursor, out ii))
                            {
                                cx -= ii.xHotspot;
                                cy -= ii.yHotspot;
                                if (ii.hbmMask != IntPtr.Zero) Win32Native.DeleteObject(ii.hbmMask);
                                if (ii.hbmColor != IntPtr.Zero) Win32Native.DeleteObject(ii.hbmColor);
                            }
                            Win32Native.DrawIconEx(hdc, cx, cy, pci.hCursor, 0, 0, 0, IntPtr.Zero, 0x0003);
                        }
                        finally { g.ReleaseHdc(hdc); }
                    }
                }

                return EncodeFrame(rawBmp,out outWidth,out outHeight);
            }
        }

        public static byte[] PausedFrame()
        {
            using (var image=new Bitmap(960,540))
            using (var g=Graphics.FromImage(image))
            using (var title=new Font("Microsoft YaHei UI",24f,FontStyle.Bold))
            using (var detail=new Font("Microsoft YaHei UI",13f))
            using (var centered=new StringFormat {Alignment=StringAlignment.Center})
            using (var output=new MemoryStream())
            {
                g.Clear(Color.FromArgb(21,35,61));
                g.DrawString("对方已暂停共享",title,Brushes.White,480,210,centered);
                g.DrawString("画面和操作已暂停，等待对方恢复",detail,Brushes.LightSteelBlue,480,277,centered);
                image.Save(output,ImageFormat.Jpeg);
                return output.ToArray();
            }
        }

        private static readonly ImageCodecInfo JpegCodec=GetJpegCodec();
        private byte[] EncodeFrame(Bitmap rawBmp,out int outWidth,out int outHeight)
        {
            var b=rawBmp.Size;
            outWidth = b.Width;
            outHeight = b.Height;

            var preset = QualityPreset;
            int maxH = 0;
            long jpegQuality = 82L;
            if (preset == "unlimited") { jpegQuality = 100L; maxH = 0; }
            else if (preset == "native") { jpegQuality = 84L; maxH = 0; }
            else if (preset == "1080p") { jpegQuality = 78L; maxH = 1080; }
            else if (preset == "720p") { jpegQuality = 72L; maxH = 720; }
            else if (preset == "540p") { jpegQuality = 56L; maxH = 540; }

            if (maxH > 0 && b.Height > maxH)
            {
                double scale = (double)maxH / b.Height;
                outWidth = Math.Max(320, (int)Math.Round(b.Width * scale));
                outHeight = maxH;
            }

            Bitmap targetBmp = rawBmp;
            Bitmap resized = null;
            try
            {
                if (outWidth != b.Width || outHeight != b.Height)
                {
                    resized = new Bitmap(outWidth, outHeight, PixelFormat.Format24bppRgb);
                    using (var gr = Graphics.FromImage(resized))
                    {
                        gr.InterpolationMode = InterpolationMode.Bilinear;
                        gr.DrawImage(rawBmp, 0, 0, outWidth, outHeight);
                    }
                    targetBmp = resized;
                }

                ImageCodecInfo jpgCodec = JpegCodec;
                using (var ms = new MemoryStream())
                {
                    if (jpgCodec != null)
                    {
                        using (var ep = new EncoderParameters(1))
                        {
                            ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, jpegQuality);
                            targetBmp.Save(ms, jpgCodec, ep);
                        }
                    }
                    else
                    {
                        targetBmp.Save(ms, ImageFormat.Jpeg);
                    }
                    return ms.ToArray();
                }
            }
            finally
            {
                if (resized != null) resized.Dispose();
            }
        }

        private static ImageCodecInfo GetJpegCodec()
        {
            foreach (var c in ImageCodecInfo.GetImageEncoders())
            {
                if (c.MimeType == "image/jpeg") return c;
            }
            return null;
        }

        public void ExecuteInputCommand(Dictionary<string, object> cmd)
        {
            if (cmd == null) return;
            string type = JsonHelper.Str(cmd, "type", "");
            int monitor = JsonHelper.Int(cmd, "monitor", 0);

            if (type == "stream-config")
            {
                string quality = JsonHelper.Str(cmd, "quality", QualityPreset);
                if (quality=="unlimited" || quality=="native" || quality=="1080p" || quality=="720p" || quality=="540p") QualityPreset=quality;
                TargetFps = Math.Max(15, Math.Min(144, JsonHelper.Int(cmd, "fps", TargetFps)));
                return;
            }
            if (type == "monitor")
            {
                Display=new DisplaySelection(Math.Max(0,monitor),Math.Max(0,JsonHelper.Int(cmd,"revision",0)));
                return;
            }
            if (_preview || !_cfg.AllowControl) return;
            if (type == "text")
            {
                var input=TextInput(JsonHelper.Str(cmd,"text",""));
                if (input.Length==0) return;
                ReleaseAllModifiers();
                Win32Native.SendInput((uint)input.Length,input,Marshal.SizeOf(typeof(Win32Native.INPUT)));
                return;
            }
            if (type == "move")
            {
                MoveToNormalized(JsonHelper.Dbl(cmd, "x", 0.5), JsonHelper.Dbl(cmd, "y", 0.5), monitor);
            }
            else if (type == "mouse")
            {
                double nx = JsonHelper.Dbl(cmd, "x", -1);
                double ny = JsonHelper.Dbl(cmd, "y", -1);
                if (nx >= 0 && ny >= 0) MoveToNormalized(nx, ny, monitor);
                string btn = JsonHelper.Str(cmd, "button", "left"), action = JsonHelper.Str(cmd, "action", "click");
                if (action == "down") _buttons.Add(btn);
                if (action == "up" && !_buttons.Remove(btn)) return;
                DoMouseButton(btn, action);
            }
            else if (type == "wheel")
            {
                DoWheel(JsonHelper.Int(cmd, "dx", 0), JsonHelper.Int(cmd, "dy", 0));
            }
            else if (type == "key")
            {
                ushort vk = (ushort)JsonHelper.Int(cmd, "vk", 0);
                bool up = JsonHelper.Str(cmd, "action", "down") == "up";
                if (!up) _keys.Add(vk);
                else if (!_keys.Remove(vk)) return;
                DoKey(vk, up);
            }
            else if (type == "combo")
            {
                DoCombo(JsonHelper.Str(cmd, "name", ""));
            }
            else if (type == "releaseAll")
            {
                ReleaseAllModifiers();
            }
        }

        public void CancelTransfers() { _incomingFiles.CancelAll(); }
        public List<string> ExpireTransfers(long now) { return _incomingFiles.CancelIdle(now); }

        public void RestoreOnDisconnect()
        {
            ReleaseAllModifiers();
            _incomingFiles.CancelAll();
            Display=new DisplaySelection(0,0);
        }

        public Dictionary<string, object> HandleFileMessage(Dictionary<string, object> msg)
        {
            string id=SessionWire.Field(msg,"transferId");
            if (JsonHelper.Str(msg,"type","")=="file-cancel")
            { _incomingFiles.Cancel(id); return null; }
            if (_preview || !_cfg.AllowFiles)
            {
                _incomingFiles.CancelAll();
                return new Dictionary<string, object> { { "type", "file-error" }, { "transferId", id }, { "error", "被控端未授权文件传输" } };
            }
            return _incomingFiles.Receive(msg);
        }

        static void MoveToNormalized(double nx, double ny, int monitorIndex)
        {
            nx = Math.Max(0.0, Math.Min(1.0, nx));
            ny = Math.Max(0.0, Math.Min(1.0, ny));
            var screens = Screen.AllScreens;
            var scr = (monitorIndex >= 0 && monitorIndex < screens.Length) ? screens[monitorIndex] : Screen.PrimaryScreen;
            double px = scr.Bounds.X + nx * Math.Max(1, scr.Bounds.Width - 1);
            double py = scr.Bounds.Y + ny * Math.Max(1, scr.Bounds.Height - 1);
            int vx = Win32Native.GetSystemMetrics(Win32Native.SM_XVIRTUALSCREEN);
            int vy = Win32Native.GetSystemMetrics(Win32Native.SM_YVIRTUALSCREEN);
            int vw = Math.Max(1, Win32Native.GetSystemMetrics(Win32Native.SM_CXVIRTUALSCREEN));
            int vh = Math.Max(1, Win32Native.GetSystemMetrics(Win32Native.SM_CYVIRTUALSCREEN));
            int absX = (int)Math.Round(((px - vx) * 65535.0) / Math.Max(1, vw - 1));
            int absY = (int)Math.Round(((py - vy) * 65535.0) / Math.Max(1, vh - 1));
            var input = new Win32Native.INPUT[1];
            input[0].type = Win32Native.INPUT_MOUSE;
            input[0].U.mi.dx = absX;
            input[0].U.mi.dy = absY;
            input[0].U.mi.dwFlags = Win32Native.MOUSEEVENTF_MOVE | Win32Native.MOUSEEVENTF_ABSOLUTE | Win32Native.MOUSEEVENTF_VIRTUALDESK;
            Win32Native.SendInput(1, input, Marshal.SizeOf(typeof(Win32Native.INPUT)));
        }

        static void DoMouseButton(string button, string action)
        {
            uint downF = Win32Native.MOUSEEVENTF_LEFTDOWN, upF = Win32Native.MOUSEEVENTF_LEFTUP;
            if (button == "right") { downF = Win32Native.MOUSEEVENTF_RIGHTDOWN; upF = Win32Native.MOUSEEVENTF_RIGHTUP; }
            else if (button == "middle") { downF = Win32Native.MOUSEEVENTF_MIDDLEDOWN; upF = Win32Native.MOUSEEVENTF_MIDDLEUP; }
            var list = new List<Win32Native.INPUT>();
            Action<uint> add = (f) => { var inp = new Win32Native.INPUT { type = Win32Native.INPUT_MOUSE }; inp.U.mi.dwFlags = f; list.Add(inp); };
            if (action == "down") add(downF);
            else if (action == "up") add(upF);
            else { add(downF); add(upF); }
            Win32Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Win32Native.INPUT)));
        }

        static void DoWheel(int dx, int dy)
        {
            var list = new List<Win32Native.INPUT>();
            if (dy != 0)
            {
                var inp = new Win32Native.INPUT { type = Win32Native.INPUT_MOUSE };
                inp.U.mi.dwFlags = Win32Native.MOUSEEVENTF_WHEEL;
                inp.U.mi.mouseData = unchecked((uint)dy);
                list.Add(inp);
            }
            if (dx != 0)
            {
                var inp = new Win32Native.INPUT { type = Win32Native.INPUT_MOUSE };
                inp.U.mi.dwFlags = Win32Native.MOUSEEVENTF_HWHEEL;
                inp.U.mi.mouseData = unchecked((uint)dx);
                list.Add(inp);
            }
            if (list.Count > 0) Win32Native.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(Win32Native.INPUT)));
        }

        // Committed IME text is delivered as UTF-16. The user's clipboard never
        // needs to be read, replaced or synchronized for phone text entry.
        internal static Win32Native.INPUT[] TextInput(string value)
        {
            if (String.IsNullOrEmpty(value) || value.Length>500) return new Win32Native.INPUT[0];
            var events=new Win32Native.INPUT[value.Length*2];
            for (int i=0;i<value.Length;i++)
            {
                char ch=value[i];
                bool enter=ch=='\n', tab=ch=='\t';
                if ((Char.IsControl(ch) && !enter && !tab) ||
                    (Char.IsHighSurrogate(ch) && (i+1>=value.Length || !Char.IsLowSurrogate(value[i+1]))) ||
                    (Char.IsLowSurrogate(ch) && (i==0 || !Char.IsHighSurrogate(value[i-1]))))
                    return new Win32Native.INPUT[0];
                var evt=new Win32Native.INPUT {type=Win32Native.INPUT_KEYBOARD};
                if (enter || tab) evt.U.ki.wVk=(ushort)(enter?13:9);
                else { evt.U.ki.dwFlags=0x0004;evt.U.ki.wScan=ch; }
                events[i*2]=evt;
                evt.U.ki.dwFlags|=Win32Native.KEYEVENTF_KEYUP;
                events[i*2+1]=evt;
            }
            return events;
        }

        static void DoKey(ushort vk, bool up)
        {
            if (vk == 0) return;
            var inp = new Win32Native.INPUT { type = Win32Native.INPUT_KEYBOARD };
            inp.U.ki.wVk = vk;
            uint f = up ? Win32Native.KEYEVENTF_KEYUP : 0;
            if ((vk >= 0x21 && vk <= 0x2E) || vk == 0x5B || vk == 0x5C || vk == 0x6F || vk == 0xA3 || vk == 0xA5) f |= Win32Native.KEYEVENTF_EXTENDEDKEY;
            inp.U.ki.dwFlags = f;
            Win32Native.SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(Win32Native.INPUT)));
        }

        static void DoCombo(string name)
        {
            if (name == "showDesktop") { DoKey(0x5B, false); DoKey(0x44, false); DoKey(0x44, true); DoKey(0x5B, true); }
            else if (name == "altTab") { DoKey(0x12, false); DoKey(0x09, false); DoKey(0x09, true); DoKey(0x12, true); }
            else if (name == "taskMgr") { DoKey(0x11, false); DoKey(0x10, false); DoKey(0x1B, false); DoKey(0x1B, true); DoKey(0x10, true); DoKey(0x11, true); }
            else if (name == "lock") { Win32Native.LockWorkStation(); }
        }

        public void ReleaseAllModifiers()
        {
            foreach (ushort key in _keys) DoKey(key, true);
            foreach (string button in _buttons) DoMouseButton(button, "up");
            _keys.Clear();
            _buttons.Clear();
        }
    }

    // Wake-on-LAN and update checks
    static class NetTools
    {
        public static byte[] WolPacket(string macAddress)
        {
            var sb = new StringBuilder();
            foreach (char ch in (macAddress ?? ""))
            {
                if (Uri.IsHexDigit(ch)) sb.Append(ch);
            }
            string hex = sb.ToString();
            if (hex.Length != 12) throw new ArgumentException("MAC 地址必须包含 12 位十六进制字符");
            byte[] mac = new byte[6];
            for (int i = 0; i < 6; i++) mac[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16);
            byte[] pkt = new byte[102];
            for (int i = 0; i < 6; i++) pkt[i] = 0xFF;
            for (int i = 0; i < 16; i++) Buffer.BlockCopy(mac, 0, pkt, 6 + i * 6, 6);

            return pkt;
        }

        public static void SendWol(string macAddress, string broadcastIp)
        {
            byte[] pkt=WolPacket(macAddress);
            using (var udp = new UdpClient { EnableBroadcast = true })
            {
                IPAddress ip = IPAddress.Broadcast;
                IPAddress.TryParse(string.IsNullOrEmpty(broadcastIp) ? "255.255.255.255" : broadcastIp, out ip);
                udp.Send(pkt, pkt.Length, new IPEndPoint(ip, 9));
            }
        }

        public static int CompareSemver(string a, string b)
        {
            int[] pa = ParseVer(a), pb = ParseVer(b);
            for (int i = 0; i < 3; i++)
            {
                if (pa[i] != pb[i]) return pa[i].CompareTo(pb[i]);
            }
            return 0;
        }

        private static int[] ParseVer(string s)
        {
            var outArr = new[] { 0, 0, 0 };
            if (string.IsNullOrEmpty(s)) return outArr;
            s = s.Trim().TrimStart('v', 'V');
            string[] parts = s.Split('.');
            for (int i = 0; i < Math.Min(3, parts.Length); i++)
            {
                int val;
                if (int.TryParse(parts[i].Split('-')[0], out val)) outArr[i] = val;
            }
            return outArr;
        }
    }


}
