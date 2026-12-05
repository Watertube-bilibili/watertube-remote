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
        public const uint WDA_MONITOR = 0x00000001;
        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_LAYERED = 0x80000;
        public const int WS_EX_TRANSPARENT = 0x20;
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
        public static extern bool SetWindowDisplayAffinity(IntPtr hwnd, uint dwAffinity);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hwnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hwnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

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

        [DllImport("gdi32.dll")]
        public static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorCom { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        public static bool SetSystemMute(bool enable)
        {
            try
            {
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumeratorCom();
                IMMDevice device;
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) == 0 && device != null)
                {
                    Guid iid = typeof(IAudioEndpointVolume).GUID;
                    object obj;
                    if (device.Activate(ref iid, 23, IntPtr.Zero, out obj) == 0 && obj != null)
                    {
                        var vol = (IAudioEndpointVolume)obj;
                        Guid ctx = Guid.Empty;
                        vol.SetMute(enable, ref ctx);
                        bool cur;
                        vol.GetMute(out cur);
                        return cur;
                    }
                }
            }
            catch { }
            return enable;
        }

        public static void ApplySafeDisplayAffinity(IntPtr handle)
        {
            try
            {
                // WDA_EXCLUDEFROMCAPTURE (0x11) requires Win10 2004+; fall back cleanly to WDA_MONITOR (0x01) on Win7/Win8
                if (!SetWindowDisplayAffinity(handle, WDA_EXCLUDEFROMCAPTURE))
                {
                    SetWindowDisplayAffinity(handle, WDA_MONITOR);
                }
            }
            catch { }
        }

        public static void EnableTlsForWin7()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | SecurityProtocolType.Tls;
            }
            catch
            {
                try { ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls; } catch { }
            }
        }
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

    class DesktopConfig
    {
        public string DeviceId = "";
        public string UnattendedPass = "";
        public string Theme = "pearl";
        public string CustomWsUrl = "ws://183.66.27.19:40767/ws";
        public string CustomToken = "";
        public bool AllowControl = true;
        public bool AllowFiles = true;
        public bool AllowTerminal = true;
        public bool AllowRelay = true;
        public bool AutoRestore = true;
        public bool AutoCheckUpdate = true;
        public bool AutoDownloadUpdate = false;
        public List<Dictionary<string, object>> WolDevices = new List<Dictionary<string, object>>();
        public List<Dictionary<string, object>> RecentPeers = new List<Dictionary<string, object>>();

        public static string GetConfigPath(string baseDir)
        {
            string dataDir = Path.Combine(baseDir, "data");
            try
            {
                Directory.CreateDirectory(dataDir);
                return Path.Combine(dataDir, "desktop-config.json");
            }
            catch
            {
                string fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaterTubeRemote");
                Directory.CreateDirectory(fallback);
                return Path.Combine(fallback, "desktop-config.json");
            }
        }

        public static DesktopConfig Load(string baseDir)
        {
            var cfg = new DesktopConfig();
            string path = GetConfigPath(baseDir);
            try
            {
                if (File.Exists(path))
                {
                    var d = JsonHelper.DeserializeDict(File.ReadAllText(path, Encoding.UTF8));
                    cfg.DeviceId = JsonHelper.Str(d, "deviceId", "");
                    cfg.UnattendedPass = JsonHelper.Str(d, "unattended", "");
                    cfg.Theme = JsonHelper.Str(d, "theme", "pearl");
                    cfg.CustomWsUrl = JsonHelper.Str(d, "customWsUrl", cfg.CustomWsUrl);
                    cfg.CustomToken = JsonHelper.Str(d, "customToken", "");
                    cfg.AllowControl = JsonHelper.Bool(d, "allowControl", true);
                    cfg.AllowFiles = JsonHelper.Bool(d, "allowFiles", true);
                    cfg.AllowTerminal = JsonHelper.Bool(d, "allowTerminal", true);
                    cfg.AllowRelay = JsonHelper.Bool(d, "allowRelay", true);
                    cfg.AutoRestore = JsonHelper.Bool(d, "autoRestore", true);
                    cfg.AutoCheckUpdate = JsonHelper.Bool(d, "autoCheckUpdate", true);
                    cfg.AutoDownloadUpdate = JsonHelper.Bool(d, "autoDownloadUpdate", false);

                    if (d.ContainsKey("wolDevices") && d["wolDevices"] is ArrayList)
                    {
                        foreach (object item in (ArrayList)d["wolDevices"])
                        {
                            var wd = item as Dictionary<string, object>;
                            if (wd != null) cfg.WolDevices.Add(wd);
                        }
                    }
                    if (d.ContainsKey("recentPeers") && d["recentPeers"] is ArrayList)
                    {
                        foreach (object item in (ArrayList)d["recentPeers"])
                        {
                            var rp = item as Dictionary<string, object>;
                            if (rp != null) cfg.RecentPeers.Add(rp);
                        }
                    }
                }
            }
            catch { }

            if (string.IsNullOrEmpty(cfg.DeviceId) || cfg.DeviceId.Length != 9)
            {
                var rng = new Random();
                cfg.DeviceId = rng.Next(100000000, 999999999).ToString();
                cfg.Save(baseDir);
            }
            return cfg;
        }

        public void Save(string baseDir)
        {
            try
            {
                var d = new Dictionary<string, object>
                {
                    { "deviceId", DeviceId },
                    { "unattended", UnattendedPass },
                    { "theme", Theme },
                    { "customWsUrl", CustomWsUrl },
                    { "customToken", CustomToken },
                    { "allowControl", AllowControl },
                    { "allowFiles", AllowFiles },
                    { "allowTerminal", AllowTerminal },
                    { "allowRelay", AllowRelay },
                    { "autoRestore", AutoRestore },
                    { "autoCheckUpdate", AutoCheckUpdate },
                    { "autoDownloadUpdate", AutoDownloadUpdate },
                    { "wolDevices", WolDevices },
                    { "recentPeers", RecentPeers }
                };
                File.WriteAllText(GetConfigPath(baseDir), JsonHelper.Serialize(d), Encoding.UTF8);
            }
            catch { }
        }
    }

    // Zero-dependency RFC 6455 WebSocket Client (compatible with Win7 SP1 / Win8 / Win10 / Win11)
    class NativeWsClient
    {
        private TcpClient _tcp;
        private Stream _stream;
        private Thread _readThread;
        private readonly object _sendLock = new object();
        private volatile bool _running = false;
        private readonly RNGCryptoServiceProvider _rng = new RNGCryptoServiceProvider();

        public event Action OnOpen;
        public event Action<string> OnMessage;
        public event Action<string> OnClose;

        public bool IsConnected { get { return _running && _tcp != null && _tcp.Connected; } }

        public void Connect(string url)
        {
            Close();
            Uri uri = new Uri(url);
            bool useTls = string.Equals(uri.Scheme, "wss", StringComparison.OrdinalIgnoreCase);
            int port = uri.Port > 0 ? uri.Port : (useTls ? 443 : 80);

            _tcp = new TcpClient();
            _tcp.NoDelay = true;
            IAsyncResult ar = _tcp.BeginConnect(uri.Host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(5000, false))
            {
                try { _tcp.Close(); } catch { }
                throw new TimeoutException("信令服务器连接超时");
            }
            _tcp.EndConnect(ar);

            Stream baseStream = _tcp.GetStream();
            if (useTls)
            {
                var ssl = new SslStream(baseStream, false);
                ssl.AuthenticateAsClient(uri.Host, null, (SslProtocols)3072 | SslProtocols.Tls, false);
                _stream = ssl;
            }
            else
            {
                _stream = baseStream;
            }

            byte[] keyBytes = new byte[16];
            _rng.GetBytes(keyBytes);
            string secKey = Convert.ToBase64String(keyBytes);
            string pathAndQuery = string.IsNullOrEmpty(uri.PathAndQuery) ? "/" : uri.PathAndQuery;

            string req =
                "GET " + pathAndQuery + " HTTP/1.1\r\n" +
                "Host: " + uri.Authority + "\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Key: " + secKey + "\r\n" +
                "Sec-WebSocket-Version: 13\r\n\r\n";
            byte[] reqBytes = Encoding.ASCII.GetBytes(req);
            _stream.Write(reqBytes, 0, reqBytes.Length);
            _stream.Flush();

            string headers = ReadHttpHeaders(_stream);
            if (!headers.Contains(" 101 "))
            {
                throw new InvalidOperationException("WebSocket 握手失败：" + headers.Split('\r')[0]);
            }

            _running = true;
            if (OnOpen != null) OnOpen();

            _readThread = new Thread(ReadLoop);
            _readThread.IsBackground = true;
            _readThread.Start();
        }

        private static string ReadHttpHeaders(Stream s)
        {
            var sb = new StringBuilder();
            byte[] b = new byte[1];
            while (sb.Length < 16384)
            {
                int n = s.Read(b, 0, 1);
                if (n <= 0) break;
                sb.Append((char)b[0]);
                if (sb.Length >= 4 && sb.ToString(sb.Length - 4, 4) == "\r\n\r\n") break;
            }
            return sb.ToString();
        }

        public void SendText(string text)
        {
            SendFrame(0x1, Encoding.UTF8.GetBytes(text ?? ""));
        }

        private void SendFrame(int opcode, byte[] payload)
        {
            lock (_sendLock)
            {
                if (!_running || _stream == null) return;
                try
                {
                    int len = payload.Length;
                    int hdrLen = 2 + (len < 126 ? 0 : (len <= 65535 ? 2 : 8)) + 4;
                    byte[] frame = new byte[hdrLen + len];
                    frame[0] = (byte)(0x80 | (opcode & 0x0F));
                    int idx = 2;
                    if (len < 126)
                    {
                        frame[1] = (byte)(0x80 | len);
                    }
                    else if (len <= 65535)
                    {
                        frame[1] = 0x80 | 126;
                        frame[2] = (byte)((len >> 8) & 0xFF);
                        frame[3] = (byte)(len & 0xFF);
                        idx = 4;
                    }
                    else
                    {
                        frame[1] = 0x80 | 127;
                        ulong ulen = (ulong)len;
                        for (int i = 0; i < 8; i++) frame[2 + i] = (byte)((ulen >> ((7 - i) * 8)) & 0xFF);
                        idx = 10;
                    }
                    byte[] mask = new byte[4];
                    _rng.GetBytes(mask);
                    Array.Copy(mask, 0, frame, idx, 4);
                    idx += 4;
                    for (int i = 0; i < len; i++)
                    {
                        frame[idx + i] = (byte)(payload[i] ^ mask[i & 3]);
                    }
                    _stream.Write(frame, 0, frame.Length);
                    _stream.Flush();
                }
                catch
                {
                    CloseInternal("发送断开");
                }
            }
        }

        private static bool ReadExact(Stream s, byte[] buf, int offset, int count)
        {
            int got = 0;
            while (got < count)
            {
                int r = s.Read(buf, offset + got, count - got);
                if (r <= 0) return false;
                got += r;
            }
            return true;
        }

        private void ReadLoop()
        {
            var frag = new MemoryStream();
            int fragOpcode = 0;
            try
            {
                byte[] h = new byte[2];
                while (_running)
                {
                    if (!ReadExact(_stream, h, 0, 2)) break;
                    bool fin = (h[0] & 0x80) != 0;
                    int opcode = h[0] & 0x0F;
                    bool masked = (h[1] & 0x80) != 0;
                    long len = h[1] & 0x7F;
                    if (len == 126)
                    {
                        byte[] b2 = new byte[2];
                        if (!ReadExact(_stream, b2, 0, 2)) break;
                        len = (b2[0] << 8) | b2[1];
                    }
                    else if (len == 127)
                    {
                        byte[] b8 = new byte[8];
                        if (!ReadExact(_stream, b8, 0, 8)) break;
                        ulong ul = 0;
                        for (int i = 0; i < 8; i++) ul = (ul << 8) | b8[i];
                        len = (long)Math.Min(ul, 32UL * 1024UL * 1024UL);
                    }
                    byte[] mask = null;
                    if (masked)
                    {
                        mask = new byte[4];
                        if (!ReadExact(_stream, mask, 0, 4)) break;
                    }
                    byte[] data = new byte[len];
                    if (len > 0 && !ReadExact(_stream, data, 0, (int)len)) break;
                    if (masked && mask != null)
                    {
                        for (int i = 0; i < data.Length; i++) data[i] ^= mask[i & 3];
                    }

                    if (opcode == 0x8) break; // close
                    if (opcode == 0x9) { SendFrame(0xA, data); continue; } // ping -> pong
                    if (opcode == 0xA) continue; // pong

                    if (opcode != 0x0)
                    {
                        frag.SetLength(0);
                        fragOpcode = opcode;
                    }
                    frag.Write(data, 0, data.Length);
                    if (fin && fragOpcode == 0x1)
                    {
                        string msg = Encoding.UTF8.GetString(frag.ToArray());
                        frag.SetLength(0);
                        if (OnMessage != null) OnMessage(msg);
                    }
                }
            }
            catch { }
            CloseInternal("连接已关闭");
        }

        private void CloseInternal(string reason)
        {
            if (!_running) return;
            _running = false;
            try { if (_stream != null) _stream.Close(); } catch { }
            try { if (_tcp != null) _tcp.Close(); } catch { }
            _stream = null;
            _tcp = null;
            if (OnClose != null) OnClose(reason);
        }

        public void Close()
        {
            _running = false;
            try { if (_stream != null) _stream.Close(); } catch { }
            try { if (_tcp != null) _tcp.Close(); } catch { }
            _stream = null;
            _tcp = null;
        }
    }

    // Direct LAN TCP framed socket helper (zero 127.0.0.1, zero internet server needed on LAN)
    static class FramedTcpHelper
    {
        public static void SendJson(NetworkStream ns, string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes(json ?? "");
            byte[] hdr = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(payload.Length));
            ns.Write(hdr, 0, 4);
            ns.Write(payload, 0, payload.Length);
            ns.Flush();
        }

        public static string ReadJson(NetworkStream ns)
        {
            byte[] hdr = new byte[4];
            int got = 0;
            while (got < 4)
            {
                int r = ns.Read(hdr, got, 4 - got);
                if (r <= 0) return null;
                got += r;
            }
            int len = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(hdr, 0));
            if (len <= 0 || len > 32 * 1024 * 1024) return null;
            byte[] payload = new byte[len];
            got = 0;
            while (got < len)
            {
                int r = ns.Read(payload, got, len - got);
                if (r <= 0) return null;
                got += r;
            }
            return Encoding.UTF8.GetString(payload);
        }
    }

    // Native Privacy Curtain & Click-Through Annotation Forms
    class PrivacyCurtainForm : Form
    {
        private readonly Action _onDismiss;

        public PrivacyCurtainForm(Rectangle bounds, Action onDismiss)
        {
            _onDismiss = onDismiss;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(9, 14, 26);
            KeyPreview = true;

            var card = new Panel { Size = new Size(460, 184), BackColor = Color.FromArgb(18, 26, 44) };
            card.Location = new Point((bounds.Width - card.Width) / 2, (bounds.Height - card.Height) / 2);

            var title = new Label
            {
                Text = "WaterTube Remote · 防窥隐私遮罩已开启",
                ForeColor = Color.White,
                Font = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 62
            };
            var hint = new Label
            {
                Text = "仅授权远控可见当前画面。按 Esc 或 Ctrl+Alt+P 随时退出。",
                ForeColor = Color.FromArgb(180, 196, 221),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 42
            };
            var btn = new Button
            {
                Text = "退出隐私屏",
                ForeColor = Color.White,
                BackColor = Color.FromArgb(0, 73, 184),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold),
                Size = new Size(156, 36),
                Location = new Point((card.Width - 156) / 2, 122),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (s, e) => _onDismiss();
            card.Controls.Add(btn);
            card.Controls.Add(hint);
            card.Controls.Add(title);
            Controls.Add(card);
            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) _onDismiss(); };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Win32Native.ApplySafeDisplayAffinity(Handle);
            try { Win32Native.RegisterHotKey(Handle, 9001, 0x0002 | 0x0001, (uint)Keys.P); } catch { }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            try { Win32Native.UnregisterHotKey(Handle, 9001); } catch { }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 9001) _onDismiss();
            base.WndProc(ref m);
        }
    }

    class AnnotationStroke
    {
        public List<PointF> Points = new List<PointF>();
        public Color StrokeColor = Color.FromArgb(0, 122, 255);
        public float Width = 4f;
        public bool Laser = false;
        public DateTime CreatedAt = DateTime.UtcNow;
    }

    class AnnotationOverlayForm : Form
    {
        private readonly List<AnnotationStroke> _strokes = new List<AnnotationStroke>();
        private readonly System.Windows.Forms.Timer _timer;

        public AnnotationOverlayForm(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(1, 2, 3);
            TransparencyKey = BackColor;
            DoubleBuffered = true;
            _timer = new System.Windows.Forms.Timer { Interval = 160 };
            _timer.Tick += (s, e) =>
            {
                bool removed = false;
                DateTime now = DateTime.UtcNow;
                for (int i = _strokes.Count - 1; i >= 0; i--)
                {
                    if (_strokes[i].Laser && (now - _strokes[i].CreatedAt).TotalMilliseconds > 1600)
                    {
                        _strokes.RemoveAt(i);
                        removed = true;
                    }
                }
                if (removed) Invalidate();
            };
            _timer.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int ex = Win32Native.GetWindowLong(Handle, Win32Native.GWL_EXSTYLE);
            Win32Native.SetWindowLong(Handle, Win32Native.GWL_EXSTYLE, ex | Win32Native.WS_EX_LAYERED | Win32Native.WS_EX_TRANSPARENT);
        }

        public void AddStroke(AnnotationStroke st) { _strokes.Add(st); Invalidate(); }
        public void ClearAll() { _strokes.Clear(); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var st in _strokes)
            {
                if (st.Points.Count < 2) continue;
                using (var pen = new Pen(st.StrokeColor, st.Width))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    var pts = new PointF[st.Points.Count];
                    for (int i = 0; i < st.Points.Count; i++)
                    {
                        pts[i] = new PointF(st.Points[i].X * ClientSize.Width, st.Points[i].Y * ClientSize.Height);
                    }
                    e.Graphics.DrawLines(pen, pts);
                }
            }
        }
    }

    // Win32 Host Screen Capture & Input Executor Engine
    class NativeHostEngine
    {
        private readonly DesktopConfig _cfg;
        private readonly Control _uiDispatcher;
        private PrivacyCurtainForm _privacyForm;
        private AnnotationOverlayForm _annoForm;
        private readonly Dictionary<string, FileStream> _incomingFiles = new Dictionary<string, FileStream>();
        private Process _shellProc;

        public string QualityPreset = "native"; // unlimited | native | 1080p | 720p | 540p
        public int TargetFps = 60;
        public int CaptureMonitor = 0;

        public event Action<string, string> OnShellOutput;

        public NativeHostEngine(DesktopConfig cfg, Control uiDispatcher)
        {
            _cfg = cfg;
            _uiDispatcher = uiDispatcher;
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

        public byte[] CaptureScreenJpegBytes(out int outWidth, out int outHeight)
        {
            var screens = Screen.AllScreens;
            var scr = (CaptureMonitor >= 0 && CaptureMonitor < screens.Length) ? screens[CaptureMonitor] : Screen.PrimaryScreen;
            Rectangle b = scr.Bounds;
            outWidth = b.Width;
            outHeight = b.Height;

            int maxH = 0;
            long jpegQuality = 82L;
            if (QualityPreset == "unlimited") { jpegQuality = 92L; maxH = 0; }
            else if (QualityPreset == "native") { jpegQuality = 84L; maxH = 0; }
            else if (QualityPreset == "1080p") { jpegQuality = 78L; maxH = 1080; }
            else if (QualityPreset == "720p") { jpegQuality = 72L; maxH = 720; }
            else if (QualityPreset == "540p") { jpegQuality = 65L; maxH = 540; }

            if (maxH > 0 && b.Height > maxH)
            {
                double scale = (double)maxH / b.Height;
                outWidth = Math.Max(320, (int)Math.Round(b.Width * scale));
                outHeight = maxH;
            }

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

                    ImageCodecInfo jpgCodec = GetJpegCodec();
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
                QualityPreset = JsonHelper.Str(cmd, "quality", QualityPreset);
                TargetFps = Math.Max(15, Math.Min(144, JsonHelper.Int(cmd, "fps", TargetFps)));
                return;
            }
            if (type == "monitor")
            {
                CaptureMonitor = Math.Max(0, monitor);
                return;
            }
            if (type == "mute")
            {
                Win32Native.SetSystemMute(JsonHelper.Bool(cmd, "enable", false));
                return;
            }
            if (type == "privacy")
            {
                bool enable = JsonHelper.Bool(cmd, "enable", false);
                RunOnUi(() => SetPrivacy(enable, monitor));
                return;
            }
            if (type == "annotate")
            {
                if (!_cfg.AllowControl) return;
                HandleAnnotate(cmd, monitor);
                return;
            }
            if (!_cfg.AllowControl) return;

            if (type == "move")
            {
                MoveToNormalized(JsonHelper.Dbl(cmd, "x", 0.5), JsonHelper.Dbl(cmd, "y", 0.5), monitor);
            }
            else if (type == "mouse")
            {
                double nx = JsonHelper.Dbl(cmd, "x", -1);
                double ny = JsonHelper.Dbl(cmd, "y", -1);
                if (nx >= 0 && ny >= 0) MoveToNormalized(nx, ny, monitor);
                DoMouseButton(JsonHelper.Str(cmd, "button", "left"), JsonHelper.Str(cmd, "action", "click"));
            }
            else if (type == "wheel")
            {
                DoWheel(JsonHelper.Int(cmd, "dx", 0), JsonHelper.Int(cmd, "dy", 0));
            }
            else if (type == "key")
            {
                ushort vk = (ushort)JsonHelper.Int(cmd, "vk", 0);
                bool up = JsonHelper.Str(cmd, "action", "down") == "up";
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
            else if (type == "clipboard-push")
            {
                string txt = JsonHelper.Str(cmd, "text", "");
                RunOnUi(() => { try { Clipboard.SetText(txt); } catch { } });
            }
        }

        public void RestoreOnDisconnect()
        {
            if (!_cfg.AutoRestore) return;
            ReleaseAllModifiers();
            Win32Native.SetSystemMute(false);
            RunOnUi(() =>
            {
                SetPrivacy(false, 0);
                if (_annoForm != null) { try { _annoForm.Close(); } catch { } _annoForm = null; }
            });
        }

        private void RunOnUi(Action act)
        {
            if (_uiDispatcher == null || _uiDispatcher.IsDisposed) return;
            try
            {
                if (_uiDispatcher.InvokeRequired) _uiDispatcher.BeginInvoke(act);
                else act();
            }
            catch { }
        }

        public void SetPrivacy(bool enable, int monitorIdx)
        {
            if (!enable)
            {
                if (_privacyForm != null) { try { _privacyForm.Close(); } catch { } _privacyForm = null; }
                return;
            }
            if (_privacyForm != null) return;
            var screens = Screen.AllScreens;
            var scr = (monitorIdx >= 0 && monitorIdx < screens.Length) ? screens[monitorIdx] : Screen.PrimaryScreen;
            _privacyForm = new PrivacyCurtainForm(scr.Bounds, () => SetPrivacy(false, 0));
            _privacyForm.Show();
        }

        private void HandleAnnotate(Dictionary<string, object> cmd, int monitor)
        {
            string action = JsonHelper.Str(cmd, "action", "stroke");
            RunOnUi(() =>
            {
                var screens = Screen.AllScreens;
                var scr = (monitor >= 0 && monitor < screens.Length) ? screens[monitor] : Screen.PrimaryScreen;
                if (action == "clear")
                {
                    if (_annoForm != null) _annoForm.ClearAll();
                    return;
                }
                if (_annoForm == null)
                {
                    _annoForm = new AnnotationOverlayForm(scr.Bounds);
                    _annoForm.Show();
                }
                var stroke = new AnnotationStroke
                {
                    Laser = JsonHelper.Bool(cmd, "laser", false),
                    Width = (float)JsonHelper.Dbl(cmd, "width", 4.0)
                };
                try { stroke.StrokeColor = ColorTranslator.FromHtml(JsonHelper.Str(cmd, "color", "#0051D5")); } catch { }
                var rawPts = cmd.ContainsKey("points") ? (cmd["points"] as ArrayList) : null;
                if (rawPts != null)
                {
                    foreach (object item in rawPts)
                    {
                        var pd = item as Dictionary<string, object>;
                        if (pd != null)
                        {
                            stroke.Points.Add(new PointF((float)JsonHelper.Dbl(pd, "x", 0), (float)JsonHelper.Dbl(pd, "y", 0)));
                        }
                    }
                }
                _annoForm.AddStroke(stroke);
            });
        }

        public Dictionary<string, object> HandleFileMessage(Dictionary<string, object> msg)
        {
            if (!_cfg.AllowFiles)
            {
                return new Dictionary<string, object> { { "type", "file-error" }, { "error", "被控端未授权文件传输" } };
            }
            string type = JsonHelper.Str(msg, "type", "");
            string dlDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "WaterTubeRemote");
            Directory.CreateDirectory(dlDir);

            if (type == "file-chunk")
            {
                string tid = JsonHelper.Str(msg, "transferId", "default");
                string safeName = Path.GetFileName(JsonHelper.Str(msg, "fileName", "upload.bin"));
                if (string.IsNullOrEmpty(safeName)) safeName = "upload.bin";
                string targetPath = Path.Combine(dlDir, safeName);
                bool done = JsonHelper.Bool(msg, "done", false);
                byte[] bytes = Convert.FromBase64String(JsonHelper.Str(msg, "dataBase64", ""));

                FileStream fs;
                if (!_incomingFiles.TryGetValue(tid, out fs))
                {
                    fs = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    _incomingFiles[tid] = fs;
                }
                if (bytes.Length > 0) fs.Write(bytes, 0, bytes.Length);
                if (done)
                {
                    fs.Flush();
                    fs.Close();
                    _incomingFiles.Remove(tid);
                    return new Dictionary<string, object> { { "type", "file-saved" }, { "transferId", tid }, { "name", safeName } };
                }
                return null;
            }
            if (type == "fs-list")
            {
                string dir = JsonHelper.Str(msg, "dir", "");
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) dir = dlDir;
                var items = new List<Dictionary<string, object>>();
                foreach (var d in Directory.GetDirectories(dir))
                {
                    items.Add(new Dictionary<string, object>
                    {
                        { "name", Path.GetFileName(d) },
                        { "path", d },
                        { "isDir", true },
                        { "size", 0 }
                    });
                }
                foreach (var f in Directory.GetFiles(dir))
                {
                    var fi = new FileInfo(f);
                    items.Add(new Dictionary<string, object>
                    {
                        { "name", fi.Name },
                        { "path", fi.FullName },
                        { "isDir", false },
                        { "size", fi.Length }
                    });
                }
                var parent = Directory.GetParent(dir);
                return new Dictionary<string, object>
                {
                    { "type", "fs-list-res" },
                    { "cwd", dir },
                    { "parent", parent != null ? parent.FullName : "" },
                    { "items", items }
                };
            }
            if (type == "shell-open" && _cfg.AllowTerminal)
            {
                string sid = JsonHelper.Str(msg, "sessionId", "ps-main");
                OpenShell(sid);
            }
            else if (type == "shell-write" && _cfg.AllowTerminal)
            {
                if (_shellProc != null && !_shellProc.HasExited)
                {
                    _shellProc.StandardInput.Write(JsonHelper.Str(msg, "data", ""));
                    _shellProc.StandardInput.Flush();
                }
            }
            else if (type == "shell-close")
            {
                CloseShell();
            }
            return null;
        }

        private void OpenShell(string sessionId)
        {
            CloseShell();
            string exe = File.Exists(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe") ? "powershell.exe" : "cmd.exe";
            var psi = new ProcessStartInfo
            {
                FileName = exe,
                Arguments = exe == "powershell.exe" ? "-NoLogo -NoProfile -Command -" : "",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            _shellProc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _shellProc.OutputDataReceived += (s, e) => { if (e.Data != null && OnShellOutput != null) OnShellOutput(sessionId, e.Data + "\r\n"); };
            _shellProc.ErrorDataReceived += (s, e) => { if (e.Data != null && OnShellOutput != null) OnShellOutput(sessionId, e.Data + "\r\n"); };
            _shellProc.Start();
            _shellProc.BeginOutputReadLine();
            _shellProc.BeginErrorReadLine();
            if (OnShellOutput != null) OnShellOutput(sessionId, "[已连接到原生 Windows 终端]\r\n");
        }

        public void CloseShell()
        {
            if (_shellProc != null && !_shellProc.HasExited)
            {
                try { _shellProc.Kill(); } catch { }
            }
            _shellProc = null;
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

        static void ReleaseAllModifiers()
        {
            ushort[] mods = { 0x10, 0xA0, 0xA1, 0x11, 0xA2, 0xA3, 0x12, 0xA4, 0xA5, 0x5B, 0x5C };
            foreach (var vk in mods) DoKey(vk, true);
        }
    }

    // Wake-on-LAN & SHA-256 utilities
    static class NetTools
    {
        public static void SendWol(string macAddress, string broadcastIp)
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

            using (var udp = new UdpClient { EnableBroadcast = true })
            {
                IPAddress ip = IPAddress.Broadcast;
                IPAddress.TryParse(string.IsNullOrEmpty(broadcastIp) ? "255.255.255.255" : broadcastIp, out ip);
                udp.Send(pkt, pkt.Length, new IPEndPoint(ip, 9));
            }
        }

        public static string GetPrimaryMac()
        {
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.NetworkInterfaceType != NetworkInterfaceType.Loopback && ni.OperationalStatus == OperationalStatus.Up)
                    {
                        var bytes = ni.GetPhysicalAddress().GetAddressBytes();
                        if (bytes.Length == 6) return BitConverter.ToString(bytes).Replace("-", ":");
                    }
                }
            }
            catch { }
            return "00:00:00:00:00:00";
        }

        public static string ComputeSha256Hex(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(fs);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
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

    // Native Apple-Styled Draggable Rounded Floating HUD Pill over RemoteViewerForm
    class FloatingHudForm : Form
    {
        private readonly RemoteViewerForm _viewer;
        private readonly Label _telemetryLbl;
        private readonly Label _relayBadgeLbl;
        private readonly Button _qualityBtn;
        private readonly ToolTip _tip;
        private string[] _qualities = new[] { "unlimited", "native", "1080p", "720p", "540p" };
        private int _qIdx = 1;
        private bool _dragging = false;
        private Point _dragStart;
        private Point _origLoc;

        public FloatingHudForm(RemoteViewerForm viewer)
        {
            _viewer = viewer;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(760, 46);
            Opacity = 0.92;
            BackColor = Color.FromArgb(245, 249, 255);

            _tip = new ToolTip { InitialDelay = 120, AutoPopDelay = 5000 };

            var dragHandle = new Label
            {
                Text = "  ≡  P2P",
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 61, 163),
                AutoSize = false,
                Size = new Size(80, 46),
                Location = new Point(4, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.SizeAll
            };
            dragHandle.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _dragging = true; _dragStart = Cursor.Position; _origLoc = Location; } };
            dragHandle.MouseMove += (s, e) => { if (_dragging) Location = new Point(_origLoc.X + (Cursor.Position.X - _dragStart.X), _origLoc.Y + (Cursor.Position.Y - _dragStart.Y)); };
            dragHandle.MouseUp += (s, e) => { _dragging = false; };
            _tip.SetToolTip(dragHandle, "按住拖动悬浮球");

            _relayBadgeLbl = new Label
            {
                Text = "第 1 棒",
                Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(0, 61, 163),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(54, 24),
                Location = new Point(84, 11),
                Visible = false
            };

            _telemetryLbl = new Label
            {
                Text = "--ms · 60 FPS · -- Mbps",
                Font = new Font("Consolas", 8.5f),
                ForeColor = Color.FromArgb(30, 41, 59),
                Size = new Size(185, 46),
                Location = new Point(142, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };

            int x = 330;
            _qualityBtn = MakePillBtn("画质:原画", x, 86, Color.FromArgb(228, 236, 248), Color.FromArgb(11, 19, 36));
            _qualityBtn.Click += (s, e) =>
            {
                _qIdx = (_qIdx + 1) % _qualities.Length;
                string q = _qualities[_qIdx];
                string label = q == "unlimited" ? "不限制" : (q == "native" ? "原画" : q.ToUpperInvariant());
                _qualityBtn.Text = "画质:" + label;
                if (q == "unlimited") _tip.SetToolTip(_qualityBtn, "让画质自己飞，不限制");
                else _tip.SetToolTip(_qualityBtn, "点击切换画质（包含：不限制）");
                _viewer.SendStreamConfig(q, q == "unlimited" ? 144 : 60);
            };
            _tip.SetToolTip(_qualityBtn, "让画质自己飞，不限制");
            x += 92;

            var relayBtn = MakePillBtn("接力", x, 58, Color.FromArgb(228, 236, 248), Color.FromArgb(0, 61, 163));
            relayBtn.Click += (s, e) => _viewer.OpenRelayDialog();
            x += 64;

            var ctrlBtn = MakePillBtn("调控", x, 58, Color.FromArgb(228, 236, 248), Color.FromArgb(11, 19, 36));
            ctrlBtn.Click += (s, e) => _viewer.OpenControlMenu(ctrlBtn);
            x += 64;

            var filesBtn = MakePillBtn("文件/终端", x, 76, Color.FromArgb(228, 236, 248), Color.FromArgb(11, 19, 36));
            filesBtn.Click += (s, e) => _viewer.OpenToolsWindow();
            x += 82;

            var discBtn = MakePillBtn("断开", x, 58, Color.FromArgb(254, 226, 232), Color.FromArgb(136, 19, 55));
            discBtn.Click += (s, e) => _viewer.Close();

            Controls.AddRange(new Control[] { dragHandle, _relayBadgeLbl, _telemetryLbl, _qualityBtn, relayBtn, ctrlBtn, filesBtn, discBtn });
            Region = Region.FromHrgn(Win32Native.CreateRoundRectRgn(0, 0, Width, Height, 44, 44));
        }

        private static Button MakePillBtn(string text, int x, int w, Color bg, Color fg)
        {
            var b = new Button
            {
                Text = text,
                Location = new Point(x, 8),
                Size = new Size(w, 30),
                BackColor = bg,
                ForeColor = fg,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            b.FlatAppearance.BorderSize = 0;
            return b;
        }

        public void UpdateStats(string statsText, int hopCount)
        {
            if (IsDisposed) return;
            _telemetryLbl.Text = statsText;
            if (hopCount > 0)
            {
                _relayBadgeLbl.Visible = true;
                _relayBadgeLbl.Text = "第 " + hopCount + " 棒";
            }
            else
            {
                _relayBadgeLbl.Visible = false;
            }
        }
    }

    // Full Native Double-Buffered Remote Desktop Viewer Form
    class RemoteViewerForm : Form
    {
        private readonly WaterTubeMainForm _main;
        private readonly string _sessionId;
        private readonly bool _isDemo;
        private readonly List<Dictionary<string, object>> _monitors;
        private readonly List<Dictionary<string, object>> _relayChain;
        private readonly FloatingHudForm _hud;
        private Bitmap _currentFrame;
        private readonly object _frameLock = new object();
        private bool _viewOnly = false;
        private bool _privacy = false;
        private bool _muted = false;
        private int _monitorIdx = 0;
        private float _zoom = 1.0f;
        private DateTime _lastMoveSent = DateTime.MinValue;
        private long _bytesThisSec = 0;
        private int _framesThisSec = 0;
        private readonly System.Windows.Forms.Timer _statsTimer;
        private readonly System.Windows.Forms.Timer _demoTimer;
        private int _demoTick = 0;
        private string _lastBatonCode = "";

        public RemoteViewerForm(WaterTubeMainForm main, string sessionId, string hostTitle, List<Dictionary<string, object>> monitors, List<Dictionary<string, object>> relayChain, bool isDemo)
        {
            _main = main;
            _sessionId = sessionId;
            _isDemo = isDemo;
            _monitors = monitors ?? new List<Dictionary<string, object>>();
            _relayChain = relayChain ?? new List<Dictionary<string, object>>();

            Text = "WaterTube Remote — " + hostTitle + (_isDemo ? " (悬浮球与接力演练)" : "");
            Size = new Size(1220, 740);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(6, 10, 20);
            DoubleBuffered = true;
            AllowDrop = true;
            KeyPreview = true;

            _hud = new FloatingHudForm(this);
            _statsTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _statsTimer.Tick += (s, e) =>
            {
                double mbps = (_bytesThisSec * 8.0) / 1000000.0;
                _bytesThisSec = 0;
                int fps = _isDemo ? 144 : _framesThisSec;
                _framesThisSec = 0;
                string modeTag = _isDemo ? "4ms" : (_main.LastRttMs >= 0 ? (_main.LastRttMs + "ms") : "--ms");
                _hud.UpdateStats(string.Format("{0} · {1} FPS · {2:F1} Mbps", modeTag, fps, _isDemo ? 28.4 : mbps), _relayChain.Count);
            };
            _statsTimer.Start();

            if (_isDemo)
            {
                _demoTimer = new System.Windows.Forms.Timer { Interval = 60 };
                _demoTimer.Tick += (s, e) => { _demoTick++; RenderDemoFrame(); };
                _demoTimer.Start();
                RenderDemoFrame();
            }

            Shown += (s, e) =>
            {
                _hud.Show(this);
                PositionHud();
            };
            LocationChanged += (s, e) => PositionHud();
            Resize += (s, e) => PositionHud();
            FormClosed += (s, e) =>
            {
                _statsTimer.Stop();
                if (_demoTimer != null) _demoTimer.Stop();
                if (!_hud.IsDisposed) _hud.Close();
                if (!_isDemo) _main.NotifyViewerClosed(_sessionId);
            };

            MouseMove += (s, e) =>
            {
                if (_viewOnly || _isDemo) return;
                if ((DateTime.UtcNow - _lastMoveSent).TotalMilliseconds < 15) return;
                _lastMoveSent = DateTime.UtcNow;
                PointF pt = ToNormalized(e.Location);
                _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "move" }, { "x", pt.X }, { "y", pt.Y }, { "monitor", _monitorIdx } });
            };
            MouseDown += (s, e) =>
            {
                if (_viewOnly || _isDemo) return;
                PointF pt = ToNormalized(e.Location);
                string btn = e.Button == MouseButtons.Right ? "right" : (e.Button == MouseButtons.Middle ? "middle" : "left");
                _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "mouse" }, { "button", btn }, { "action", "down" }, { "x", pt.X }, { "y", pt.Y }, { "monitor", _monitorIdx } });
            };
            MouseUp += (s, e) =>
            {
                if (_viewOnly || _isDemo) return;
                PointF pt = ToNormalized(e.Location);
                string btn = e.Button == MouseButtons.Right ? "right" : (e.Button == MouseButtons.Middle ? "middle" : "left");
                _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "mouse" }, { "button", btn }, { "action", "up" }, { "x", pt.X }, { "y", pt.Y }, { "monitor", _monitorIdx } });
            };
            MouseWheel += (s, e) =>
            {
                if ((ModifierKeys & Keys.Control) != 0)
                {
                    _zoom = Math.Max(1.0f, Math.Min(3.0f, _zoom + (e.Delta > 0 ? 0.15f : -0.15f)));
                    Invalidate();
                    return;
                }
                if (!_viewOnly && !_isDemo)
                {
                    _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "wheel" }, { "dx", 0 }, { "dy", e.Delta } });
                }
            };
            KeyDown += (s, e) =>
            {
                if (e.Control && e.Shift)
                {
                    if (e.KeyCode == Keys.V) { _viewOnly = !_viewOnly; e.Handled = true; return; }
                    if (e.KeyCode == Keys.F) { WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; e.Handled = true; return; }
                }
                if (!_viewOnly && !_isDemo)
                {
                    _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "key" }, { "vk", (int)e.KeyCode }, { "action", "down" } });
                    e.Handled = true;
                }
            };
            KeyUp += (s, e) =>
            {
                if (!_viewOnly && !_isDemo)
                {
                    _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "key" }, { "vk", (int)e.KeyCode }, { "action", "up" } });
                    e.Handled = true;
                }
            };
            DragEnter += (s, e) => { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += (s, e) =>
            {
                var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0 && !_isDemo) _main.SendFileOverSession(_sessionId, files[0]);
            };
        }

        private void PositionHud()
        {
            if (_hud != null && !_hud.IsDisposed)
            {
                _hud.Location = new Point(Location.X + (Width - _hud.Width) / 2, Location.Y + 38);
            }
        }

        public void PushFrame(byte[] jpegBytes)
        {
            if (IsDisposed || jpegBytes == null || jpegBytes.Length == 0) return;
            _bytesThisSec += jpegBytes.Length;
            _framesThisSec++;
            using (var ms = new MemoryStream(jpegBytes))
            {
                var bmp = new Bitmap(ms);
                lock (_frameLock)
                {
                    if (_currentFrame != null) _currentFrame.Dispose();
                    _currentFrame = bmp;
                }
            }
            BeginInvoke((Action)(() => { if (!IsDisposed) Invalidate(); }));
        }

        private void RenderDemoFrame()
        {
            var bmp = new Bitmap(1280, 720);
            using (var g = Graphics.FromImage(bmp))
            {
                using (var br = new LinearGradientBrush(new Rectangle(0, 0, 1280, 720), Color.FromArgb(12, 27, 58), Color.FromArgb(25, 69, 143), 35f))
                {
                    g.FillRectangle(br, 0, 0, 1280, 720);
                }
                using (var pen = new Pen(Color.FromArgb(28, 255, 255, 255), 1f))
                {
                    for (int x = 80; x < 1280; x += 80) g.DrawLine(pen, x, 0, x, 720);
                    for (int y = 72; y < 720; y += 72) g.DrawLine(pen, 0, y, 1280, y);
                }
                using (var cardBr = new SolidBrush(Color.FromArgb(228, 12, 18, 34))) g.FillRectangle(cardBr, 180, 110, 920, 480);
                using (var hdrBr = new SolidBrush(Color.FromArgb(24, 255, 255, 255))) g.FillRectangle(hdrBr, 180, 110, 920, 42);
                g.DrawString("DESKTOP-MAIN — 纯原生桌面端演示 (零 WebView · 零 127.0.0.1 · Win7/10/11)", new Font("Microsoft YaHei UI", 11f, FontStyle.Bold), Brushes.White, 200, 120);
                g.DrawString("PS C:\\WaterTubeRemote> watertube-remote --native-p2p", new Font("Consolas", 11f), Brushes.LightSkyBlue, 205, 185);
                g.DrawString("Transport: Direct Native Socket + GDI+ Zero-WebView · Tick #" + _demoTick, new Font("Consolas", 11f), Brushes.Gainsboro, 205, 220);
                g.DrawString("Quality: 不限制 (让画质自己飞，不限制) · Relay Ready", new Font("Microsoft YaHei UI", 11f), Brushes.LightSteelBlue, 205, 255);
            }
            lock (_frameLock)
            {
                if (_currentFrame != null) _currentFrame.Dispose();
                _currentFrame = bmp;
            }
            Invalidate();
        }

        private Rectangle GetDrawRect(int imgW, int imgH)
        {
            float scale = Math.Min((float)ClientSize.Width / Math.Max(1, imgW), (float)ClientSize.Height / Math.Max(1, imgH)) * _zoom;
            int w = (int)(imgW * scale), h = (int)(imgH * scale);
            return new Rectangle((ClientSize.Width - w) / 2, (ClientSize.Height - h) / 2, w, h);
        }

        private PointF ToNormalized(Point p)
        {
            lock (_frameLock)
            {
                if (_currentFrame == null) return new PointF(0.5f, 0.5f);
                Rectangle r = GetDrawRect(_currentFrame.Width, _currentFrame.Height);
                float nx = Math.Max(0f, Math.Min(1f, (p.X - r.X) / (float)Math.Max(1, r.Width)));
                float ny = Math.Max(0f, Math.Min(1f, (p.Y - r.Y) / (float)Math.Max(1, r.Height)));
                return new PointF(nx, ny);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            lock (_frameLock)
            {
                if (_currentFrame == null)
                {
                    e.Graphics.DrawString("正在等待被控端桌面首帧画面…", new Font("Microsoft YaHei UI", 12f), Brushes.LightSteelBlue, 40, 100);
                    return;
                }
                e.Graphics.InterpolationMode = InterpolationMode.Bilinear;
                e.Graphics.DrawImage(_currentFrame, GetDrawRect(_currentFrame.Width, _currentFrame.Height));
            }
        }

        public void SendStreamConfig(string quality, int fps)
        {
            if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "stream-config" }, { "quality", quality }, { "fps", fps } });
        }

        public void OpenControlMenu(Control anchor)
        {
            var menu = new ContextMenuStrip();
            var viewItem = new ToolStripMenuItem("仅看模式（防误触）") { Checked = _viewOnly };
            viewItem.Click += (s, e) => _viewOnly = !_viewOnly;
            var privItem = new ToolStripMenuItem("防窥隐私屏") { Checked = _privacy };
            privItem.Click += (s, e) => { _privacy = !_privacy; if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "privacy" }, { "enable", _privacy }, { "monitor", _monitorIdx } }); };
            var muteItem = new ToolStripMenuItem("被控端静音") { Checked = _muted };
            muteItem.Click += (s, e) => { _muted = !_muted; if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "mute" }, { "enable", _muted } }); };
            menu.Items.AddRange(new ToolStripItem[] { viewItem, privItem, muteItem, new ToolStripSeparator() });

            for (int i = 0; i < Math.Max(1, _monitors.Count); i++)
            {
                int idx = i;
                var mItem = new ToolStripMenuItem("切换屏幕 " + (i + 1)) { Checked = _monitorIdx == i };
                mItem.Click += (s, e) => { _monitorIdx = idx; if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "monitor" }, { "monitor", idx } }); };
                menu.Items.Add(mItem);
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Win + D 桌面", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "showDesktop" } }); });
            menu.Items.Add("Alt + Tab 切换", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "altTab" } }); });
            menu.Items.Add("任务管理器", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "taskMgr" } }); });
            menu.Items.Add("锁屏 (Win + L)", null, (s, e) => { if (!_isDemo) _main.SendSessionInput(_sessionId, new Dictionary<string, object> { { "type", "combo" }, { "name", "lock" } }); });
            menu.Show(anchor, new Point(0, anchor.Height));
        }

        public void OpenToolsWindow()
        {
            using (var dlg = new Form { Text = "P2P 文件发送 & 远程终端", Size = new Size(460, 320), StartPosition = FormStartPosition.CenterParent })
            {
                var sendFileBtn = new Button { Text = "选择本机文件发送给被控端", Location = new Point(18, 16), Size = new Size(210, 34) };
                sendFileBtn.Click += (s, e) =>
                {
                    using (var ofd = new OpenFileDialog())
                    {
                        if (ofd.ShowDialog(dlg) == DialogResult.OK && !_isDemo)
                        {
                            _main.SendFileOverSession(_sessionId, ofd.FileName);
                            MessageBox.Show("已开始发送：" + Path.GetFileName(ofd.FileName), "文件发送");
                        }
                    }
                };
                var cmdBox = new TextBox { Location = new Point(18, 66), Width = 320, Text = "whoami" };
                var runBtn = new Button { Text = "远端执行", Location = new Point(346, 64), Width = 86 };
                var outBox = new TextBox { Location = new Point(18, 102), Size = new Size(414, 160), Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Font = new Font("Consolas", 9f) };
                Action<string> onOut = (txt) => { if (!dlg.IsDisposed) dlg.BeginInvoke((Action)(() => outBox.AppendText(txt))); };
                _main.ShellOutputHook = onOut;
                if (!_isDemo) _main.SendSessionBulk(_sessionId, new Dictionary<string, object> { { "type", "shell-open" }, { "sessionId", "ps-main" } });
                runBtn.Click += (s, e) =>
                {
                    if (!_isDemo && !string.IsNullOrEmpty(cmdBox.Text))
                    {
                        _main.SendSessionBulk(_sessionId, new Dictionary<string, object> { { "type", "shell-write" }, { "sessionId", "ps-main" }, { "data", cmdBox.Text + "\r\n" } });
                        cmdBox.Clear();
                    }
                };
                dlg.Controls.AddRange(new Control[] { sendFileBtn, cmdBox, runBtn, outBox });
                dlg.ShowDialog(this);
                _main.ShellOutputHook = null;
            }
        }

        public void OpenRelayDialog()
        {
            using (var dlg = new Form { Text = "接力远控 · 轨迹链与传棒", Size = new Size(470, 360), StartPosition = FormStartPosition.CenterParent })
            {
                var sb = new StringBuilder();
                for (int i = 0; i < _relayChain.Count; i++)
                {
                    if (i > 0) sb.Append("  →  ");
                    sb.Append("第 " + (i + 1) + " 棒 " + JsonHelper.Str(_relayChain[i], "hostname", "控制端"));
                }
                if (sb.Length == 0) sb.Append("第 1 棒 · 当前控制端");

                var chainLbl = new Label { Text = sb.ToString(), Location = new Point(18, 16), Size = new Size(420, 42), Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
                var targetBox = new TextBox { Location = new Point(18, 72), Width = 240, Text = "" };
                var sendPeerBtn = new Button { Text = "递给指定设备码", Location = new Point(268, 70), Size = new Size(168, 28) };
                sendPeerBtn.Click += (s, e) =>
                {
                    string tid = targetBox.Text.Replace(" ", "").Trim();
                    if (string.IsNullOrEmpty(tid)) return;
                    if (_isDemo)
                    {
                        _relayChain.Add(new Dictionary<string, object> { { "deviceId", tid }, { "hostname", "伙伴 " + tid }, { "hop", _relayChain.Count + 1 } });
                        chainLbl.Text = chainLbl.Text + "  →  第 " + _relayChain.Count + " 棒 伙伴 " + tid;
                    }
                    else
                    {
                        _main.SendWsJson(new Dictionary<string, object> { { "type", "relay-handoff" }, { "sessionId", _sessionId }, { "targetDeviceId", tid } });
                        MessageBox.Show("已递出接力棒，等待对方接住。", "接力远控");
                    }
                };

                var genBatonBtn = new Button { Text = "生成一次性 6 位接力棒码", Location = new Point(18, 118), Size = new Size(200, 32) };
                var batonLbl = new Label { Text = string.IsNullOrEmpty(_lastBatonCode) ? "尚未生成" : _lastBatonCode, Location = new Point(230, 122), Size = new Size(200, 26), Font = new Font("Consolas", 12f, FontStyle.Bold), ForeColor = Color.FromArgb(0, 61, 163) };
                _main.RelayBatonHook = (code) => { _lastBatonCode = code; if (!dlg.IsDisposed) dlg.BeginInvoke((Action)(() => { batonLbl.Text = code; try { Clipboard.SetText(code); } catch { } })); };
                genBatonBtn.Click += (s, e) =>
                {
                    if (_isDemo)
                    {
                        _lastBatonCode = "WT" + new Random().Next(1000, 9999);
                        batonLbl.Text = _lastBatonCode + " (演练)";
                    }
                    else
                    {
                        _main.SendWsJson(new Dictionary<string, object> { { "type", "relay-create-baton" }, { "sessionId", _sessionId } });
                    }
                };

                var hint = new Label
                {
                    Text = "提示：接棒瞬间被控端画面不断流，控制权即刻无缝移交下一台设备（支持电脑↔网页端混接）。",
                    Location = new Point(18, 174),
                    Size = new Size(416, 48),
                    ForeColor = Color.DimGray
                };
                dlg.Controls.AddRange(new Control[] { chainLbl, targetBox, sendPeerBtn, genBatonBtn, batonLbl, hint });
                dlg.ShowDialog(this);
                _main.RelayBatonHook = null;
            }
        }
    }

    // Main Pure Native Windows Desktop Form (No WebView, No 127.0.0.1, No Node.js)
    class WaterTubeMainForm : Form
    {
        public const string AppVersion = "1.2.0";
        private readonly string _baseDir;
        private readonly DesktopConfig _cfg;
        private readonly NativeHostEngine _host;
        private readonly NativeWsClient _ws = new NativeWsClient();
        private readonly NotifyIcon _tray;

        private string _passcode;
        private bool _hostSharing = false;
        private string _activeHostSessionId = "";
        private int _captureInFlight = 0;
        private Thread _captureThread;
        private volatile bool _captureRunning = false;

        private TcpListener _lanTcpListener;
        private NetworkStream _lanHostStream;
        private UdpClient _udpBcast;
        private Thread _udpRecvThread;
        private readonly Dictionary<string, Dictionary<string, object>> _lanPeers = new Dictionary<string, Dictionary<string, object>>();
        private readonly Dictionary<string, RemoteViewerForm> _viewers = new Dictionary<string, RemoteViewerForm>();

        private TabControl _tabs;
        private Label _wsStatusLbl;
        private Label _devIdLbl;
        private Label _passLbl;
        private TextBox _unattendedBox;
        private Button _shareBtn;
        private TextBox _targetIdBox;
        private TextBox _targetPassBox;
        private TextBox _batonInputBox;
        private ListBox _onlinePeersBox;
        private ListBox _lanPeersBox;
        private ListBox _wolBox;
        private TextBox _wsUrlBox;
        private TextBox _wsTokenBox;
        private Label _updateBadgeLbl;
        private ProgressBar _updateBar;
        private Button _checkUpdBtn;
        private Button _dlUpdBtn;
        private Button _applyUpdBtn;
        private string _latestAssetUrl = "";
        private string _latestAssetName = "";
        private string _downloadedInstaller = "";
        private string _currentPeerId = "";

        public int LastRttMs = -1;
        public Action<string> ShellOutputHook;
        public Action<string> RelayBatonHook;

        public WaterTubeMainForm(string baseDir)
        {
            _baseDir = baseDir;
            _cfg = DesktopConfig.Load(baseDir);
            _passcode = new Random().Next(100000, 999999).ToString();
            _host = new NativeHostEngine(_cfg, this);
            _host.OnShellOutput += (sid, txt) =>
            {
                if (!string.IsNullOrEmpty(_activeHostSessionId))
                {
                    SendSessionBulk(_activeHostSessionId, new Dictionary<string, object> { { "type", "shell-data" }, { "sessionId", sid }, { "data", txt } });
                }
            };

            Text = "WaterTube Remote v" + AppVersion + " — 纯原生零依赖 P2P 远程控制";
            Size = new Size(1020, 680);
            MinimumSize = new Size(880, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.5f);

            string icoPath = Path.Combine(baseDir, "assets", "icon.ico");
            Icon appIcon = File.Exists(icoPath) ? new Icon(icoPath) : SystemIcons.Application;
            Icon = appIcon;

            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("打开主界面", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add("检查更新", null, (s, e) => { RestoreFromTray(); _tabs.SelectedIndex = 3; CheckUpdateAsync(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出 WaterTube Remote", null, (s, e) => ShutdownCleanly());
            _tray = new NotifyIcon { Icon = appIcon, Text = "WaterTube Remote v" + AppVersion, ContextMenuStrip = trayMenu, Visible = true };
            _tray.DoubleClick += (s, e) => RestoreFromTray();

            BuildUi();
            ApplyTheme();

            Shown += (s, e) =>
            {
                StartLanDiscoveryAndDirectTcp();
                ConnectSignalingAsync();
                if (_cfg.AutoCheckUpdate) CheckUpdateAsync();
            };

            FormClosing += (s, e) =>
            {
                if (e.CloseReason == CloseReason.UserClosing)
                {
                    e.Cancel = true;
                    Hide();
                    _tray.ShowBalloonTip(1800, "WaterTube Remote", "已最小化到系统托盘继续在线待命", ToolTipIcon.Info);
                }
            };
        }

        private void RestoreFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
        }

        private void ShutdownCleanly()
        {
            StopHostCaptureLoop();
            _host.RestoreOnDisconnect();
            _host.CloseShell();
            _ws.Close();
            try { if (_lanTcpListener != null) _lanTcpListener.Stop(); } catch { }
            try { if (_udpBcast != null) _udpBcast.Close(); } catch { }
            _tray.Visible = false;
            _tray.Dispose();
            Environment.Exit(0);
        }

        private void BuildUi()
        {
            var topBar = new Panel { Dock = DockStyle.Top, Height = 56, Padding = new Padding(18, 10, 18, 10) };
            var titleLbl = new Label { Text = "WaterTube Remote v" + AppVersion + "（纯原生免依赖）", Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold), AutoSize = true, Location = new Point(18, 14) };
            _wsStatusLbl = new Label { Text = "信令未连接", AutoSize = true, Location = new Point(460, 17), Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold) };
            var themeBtn = new Button { Text = "切换 明亮/暗夜", Size = new Size(124, 32), Location = new Point(850, 11), Anchor = AnchorStyles.Top | AnchorStyles.Right, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
            themeBtn.Click += (s, e) => { _cfg.Theme = _cfg.Theme == "twilight" ? "pearl" : "twilight"; _cfg.Save(_baseDir); ApplyTheme(); };
            topBar.Controls.AddRange(new Control[] { titleLbl, _wsStatusLbl, themeBtn });

            _tabs = new TabControl { Dock = DockStyle.Fill };
            var tConnect = new TabPage("远程连接");
            var tLan = new TabPage("局域网 · Ultra File");
            var tServer = new TabPage("自建服务器");
            var tSec = new TabPage("安全与更新");
            _tabs.TabPages.AddRange(new[] { tConnect, tLan, tServer, tSec });

            // TAB 1: Connect & Share
            var gHost = new GroupBox { Text = "允许被远控（本机）", Location = new Point(18, 16), Size = new Size(460, 500) };
            gHost.Controls.Add(new Label { Text = "本机 9 位设备码：", Location = new Point(20, 38), AutoSize = true });
            _devIdLbl = new Label { Text = FormatId(_cfg.DeviceId), Location = new Point(20, 62), Size = new Size(270, 42), Font = new Font("Consolas", 22f, FontStyle.Bold) };
            var copyIdBtn = new Button { Text = "复制设备码", Location = new Point(310, 66), Size = new Size(120, 32) };
            copyIdBtn.Click += (s, e) => { try { Clipboard.SetText(_cfg.DeviceId); } catch { } };

            gHost.Controls.Add(new Label { Text = "动态连接密码：", Location = new Point(20, 120), AutoSize = true });
            _passLbl = new Label { Text = _passcode, Location = new Point(20, 144), Size = new Size(200, 34), Font = new Font("Consolas", 18f, FontStyle.Bold) };
            var refPassBtn = new Button { Text = "换一个", Location = new Point(310, 144), Size = new Size(120, 32) };
            refPassBtn.Click += (s, e) => { _passcode = new Random().Next(100000, 999999).ToString(); _passLbl.Text = _passcode; SendWsJson(new Dictionary<string, object> { { "type", "update-host" }, { "passcode", _passcode } }); };

            gHost.Controls.Add(new Label { Text = "固定无人值守密码（可选）：", Location = new Point(20, 200), AutoSize = true });
            _unattendedBox = new TextBox { Text = _cfg.UnattendedPass, UseSystemPasswordChar = true, Location = new Point(20, 224), Size = new Size(270, 28) };
            var saveUnBtn = new Button { Text = "保存", Location = new Point(310, 222), Size = new Size(120, 30) };
            saveUnBtn.Click += (s, e) => { _cfg.UnattendedPass = _unattendedBox.Text.Trim(); _cfg.Save(_baseDir); SendWsJson(new Dictionary<string, object> { { "type", "update-host" }, { "unattended", _cfg.UnattendedPass } }); MessageBox.Show("已保存无人值守密码。", "提示"); };

            _shareBtn = new Button { Text = "开启本机被控等待连接（已自动就绪）", Location = new Point(20, 284), Size = new Size(410, 40), BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
            _shareBtn.Click += (s, e) => { _hostSharing = !_hostSharing; _shareBtn.Text = _hostSharing ? "桌面共享捕获已强制开启" : "开启本机被控等待连接（自动就绪）"; };
            var bridgeLbl = new Label { Text = "Win32 原生引擎就绪（零 127.0.0.1 · 零 WebView · 支持 Win7/10/11）", Location = new Point(20, 340), Size = new Size(416, 42), ForeColor = Color.DimGray };
            gHost.Controls.AddRange(new Control[] { _devIdLbl, copyIdBtn, _passLbl, refPassBtn, _unattendedBox, saveUnBtn, _shareBtn, bridgeLbl });

            var gCtrl = new GroupBox { Text = "控制远程电脑 & 接力接棒", Location = new Point(496, 16), Size = new Size(480, 500) };
            var demoBtn = new Button { Text = "预览悬浮球", Location = new Point(260, 24), Size = new Size(98, 28) };
            demoBtn.Click += (s, e) => { new RemoteViewerForm(this, "demo", "演示视口", NativeHostEngine.GetMonitorsList(), new List<Dictionary<string, object>> { new Dictionary<string, object> { { "deviceId", _cfg.DeviceId }, { "hostname", Environment.MachineName }, { "hop", 1 } } }, true).Show(); };
            var loopBtn = new Button { Text = "本机演练", Location = new Point(366, 24), Size = new Size(96, 28) };
            loopBtn.Click += (s, e) => { _targetIdBox.Text = _cfg.DeviceId; _targetPassBox.Text = _passcode; DialRemote(); };

            gCtrl.Controls.Add(new Label { Text = "目标设备码：", Location = new Point(20, 62), AutoSize = true });
            _targetIdBox = new TextBox { Location = new Point(20, 86), Size = new Size(250, 28), Font = new Font("Consolas", 11f) };
            gCtrl.Controls.Add(new Label { Text = "连接密码：", Location = new Point(286, 62), AutoSize = true });
            _targetPassBox = new TextBox { Location = new Point(286, 86), Size = new Size(176, 28), UseSystemPasswordChar = true };
            var dialBtn = new Button { Text = "建立直连远控", Location = new Point(20, 126), Size = new Size(442, 38), BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
            dialBtn.Click += (s, e) => DialRemote();

            gCtrl.Controls.Add(new Label { Text = "接力远控 · 接棒（输入 6 位接力棒码）：", Location = new Point(20, 182), AutoSize = true });
            _batonInputBox = new TextBox { Location = new Point(20, 206), Size = new Size(280, 28), Font = new Font("Consolas", 11f) };
            var claimBtn = new Button { Text = "接住控制权", Location = new Point(312, 204), Size = new Size(150, 32) };
            claimBtn.Click += (s, e) =>
            {
                string c = _batonInputBox.Text.Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(c)) SendWsJson(new Dictionary<string, object> { { "type", "relay-accept" }, { "batonCode", c }, { "deviceId", _cfg.DeviceId }, { "hostname", Environment.MachineName } });
            };

            gCtrl.Controls.Add(new Label { Text = "在线设备列表（双击填入设备码）：", Location = new Point(20, 256), AutoSize = true });
            _onlinePeersBox = new ListBox { Location = new Point(20, 280), Size = new Size(442, 196) };
            _onlinePeersBox.DoubleClick += (s, e) =>
            {
                string sel = Convert.ToString(_onlinePeersBox.SelectedItem);
                if (!string.IsNullOrEmpty(sel) && sel.Contains("|")) _targetIdBox.Text = sel.Split('|')[0].Trim();
            };
            gCtrl.Controls.AddRange(new Control[] { demoBtn, loopBtn, _targetIdBox, _targetPassBox, dialBtn, _batonInputBox, claimBtn, _onlinePeersBox });
            tConnect.Controls.AddRange(new Control[] { gHost, gCtrl });

            // TAB 2: LAN Direct TCP (no internet, no 127.0.0.1) + WOL + Ultra File
            var gLan = new GroupBox { Text = "局域网免服务器直连 (UDP 8788 -> TCP 8789)", Location = new Point(18, 16), Size = new Size(460, 280) };
            _lanPeersBox = new ListBox { Location = new Point(16, 28), Size = new Size(428, 196) };
            var lanConnBtn = new Button { Text = "选定局域网设备直接 TCP 远控", Location = new Point(16, 232), Size = new Size(428, 34), BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            lanConnBtn.Click += (s, e) => ConnectLanDirectSelected();
            gLan.Controls.AddRange(new Control[] { _lanPeersBox, lanConnBtn });

            var gWol = new GroupBox { Text = "Wake-on-LAN 远程唤醒 (102B 幻数包)", Location = new Point(496, 16), Size = new Size(480, 280) };
            var wolName = new TextBox { Location = new Point(16, 30), Size = new Size(120, 26), Text = "主力电脑" };
            var wolMac = new TextBox { Location = new Point(144, 30), Size = new Size(180, 26), Text = "AA:BB:CC:11:22:33" };
            var wolAddBtn = new Button { Text = "保存并唤醒", Location = new Point(332, 28), Size = new Size(132, 30) };
            _wolBox = new ListBox { Location = new Point(16, 68), Size = new Size(448, 196) };
            wolAddBtn.Click += (s, e) =>
            {
                try
                {
                    NetTools.SendWol(wolMac.Text.Trim(), "255.255.255.255");
                    _cfg.WolDevices.Add(new Dictionary<string, object> { { "name", wolName.Text.Trim() }, { "mac", wolMac.Text.Trim() } });
                    _cfg.Save(_baseDir);
                    RefreshWolList();
                    MessageBox.Show("已发送 WOL 唤醒包！", "WOL");
                }
                catch (Exception ex) { MessageBox.Show("唤醒失败：" + ex.Message); }
            };
            gWol.Controls.AddRange(new Control[] { wolName, wolMac, wolAddBtn, _wolBox });

            var gUf = new GroupBox { Text = "Ultra File（超级文件）远控传输集成", Location = new Point(18, 310), Size = new Size(958, 210) };
            var ufInfo = new Label
            {
                Text = "桌面远控窗口支持直接拖入文件以 P2P 保存到 Downloads\\WaterTubeRemote 并校验 SHA-256。\r\n跨公网与手机互传可直接打开 Ultra File（已更名 ultra-file）网页端生成 12 位配对码直传：",
                Location = new Point(20, 32),
                Size = new Size(910, 48)
            };
            var ufWebBtn = new Button { Text = "打开 Ultra File（超级文件）网页直传", Location = new Point(20, 92), Size = new Size(280, 38), BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat, Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold) };
            ufWebBtn.Click += (s, e) => Process.Start("https://watertube-bilibili.github.io/ultra-file/");
            var ufOpenDlBtn = new Button { Text = "打开本机收件目录", Location = new Point(316, 92), Size = new Size(180, 38) };
            ufOpenDlBtn.Click += (s, e) =>
            {
                string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "WaterTubeRemote");
                Directory.CreateDirectory(dl);
                Process.Start("explorer.exe", dl);
            };
            gUf.Controls.AddRange(new Control[] { ufInfo, ufWebBtn, ufOpenDlBtn });
            tLan.Controls.AddRange(new Control[] { gLan, gWol, gUf });

            // TAB 3: Custom Server
            var gSrv = new GroupBox { Text = "公网自建信令服务器（支持 ws:// 与 wss://）", Location = new Point(18, 16), Size = new Size(958, 260) };
            gSrv.Controls.Add(new Label { Text = "信令 WebSocket 地址：", Location = new Point(20, 38), AutoSize = true });
            _wsUrlBox = new TextBox { Text = _cfg.CustomWsUrl, Location = new Point(20, 62), Size = new Size(640, 28), Font = new Font("Consolas", 10f) };
            gSrv.Controls.Add(new Label { Text = "访问 Token（可选）：", Location = new Point(20, 106), AutoSize = true });
            _wsTokenBox = new TextBox { Text = _cfg.CustomToken, UseSystemPasswordChar = true, Location = new Point(20, 130), Size = new Size(420, 28) };
            var connWsBtn = new Button { Text = "保存并重连信令", Location = new Point(20, 180), Size = new Size(180, 36), BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            connWsBtn.Click += (s, e) => { _cfg.CustomWsUrl = _wsUrlBox.Text.Trim(); _cfg.CustomToken = _wsTokenBox.Text.Trim(); _cfg.Save(_baseDir); ConnectSignalingAsync(); };
            var pingBtn = new Button { Text = "测试信令 RTT 延迟", Location = new Point(216, 180), Size = new Size(170, 36) };
            pingBtn.Click += (s, e) => { SendWsJson(new Dictionary<string, object> { { "type", "ping" }, { "ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } }); };
            gSrv.Controls.AddRange(new Control[] { _wsUrlBox, _wsTokenBox, connWsBtn, pingBtn });
            tServer.Controls.Add(gSrv);

            // TAB 4: Security & Silent Auto-Update
            var gPerm = new GroupBox { Text = "被控端安全授权策略", Location = new Point(18, 16), Size = new Size(460, 480) };
            var cbCtrl = new CheckBox { Text = "允许远程鼠标与键盘控制", Checked = _cfg.AllowControl, Location = new Point(20, 40), AutoSize = true };
            var cbFile = new CheckBox { Text = "允许 P2P 双向文件传输", Checked = _cfg.AllowFiles, Location = new Point(20, 80), AutoSize = true };
            var cbTerm = new CheckBox { Text = "允许远程终端 (PowerShell/CMD)", Checked = _cfg.AllowTerminal, Location = new Point(20, 120), AutoSize = true };
            var cbRelay = new CheckBox { Text = "允许控制端发起接力远控交接 (A → B → C)", Checked = _cfg.AllowRelay, Location = new Point(20, 160), AutoSize = true };
            var cbRest = new CheckBox { Text = "断开后自动恢复隐私屏与系统音量", Checked = _cfg.AutoRestore, Location = new Point(20, 200), AutoSize = true };
            var cbAutoStart = new CheckBox { Text = "Windows 开机自启动", Checked = IsAutoStartEnabled(), Location = new Point(20, 240), AutoSize = true };
            cbCtrl.CheckedChanged += (s, e) => { _cfg.AllowControl = cbCtrl.Checked; _cfg.Save(_baseDir); };
            cbFile.CheckedChanged += (s, e) => { _cfg.AllowFiles = cbFile.Checked; _cfg.Save(_baseDir); };
            cbTerm.CheckedChanged += (s, e) => { _cfg.AllowTerminal = cbTerm.Checked; _cfg.Save(_baseDir); };
            cbRelay.CheckedChanged += (s, e) => { _cfg.AllowRelay = cbRelay.Checked; _cfg.Save(_baseDir); SendWsJson(new Dictionary<string, object> { { "type", "update-host" }, { "allowRelay", _cfg.AllowRelay } }); };
            cbRest.CheckedChanged += (s, e) => { _cfg.AutoRestore = cbRest.Checked; _cfg.Save(_baseDir); };
            cbAutoStart.CheckedChanged += (s, e) => SetAutoStart(cbAutoStart.Checked);
            gPerm.Controls.AddRange(new Control[] { cbCtrl, cbFile, cbTerm, cbRelay, cbRest, cbAutoStart });

            var gUpd = new GroupBox { Text = "静默自动更新（绝不打断远控会话）", Location = new Point(496, 16), Size = new Size(480, 480) };
            _updateBadgeLbl = new Label { Text = "当前版本 v" + AppVersion + " · 待检查", Location = new Point(20, 40), Size = new Size(430, 50) };
            _updateBar = new ProgressBar { Location = new Point(20, 100), Size = new Size(436, 18), Visible = false };
            _checkUpdBtn = new Button { Text = "检查更新", Location = new Point(20, 134), Size = new Size(130, 34) };
            _checkUpdBtn.Click += (s, e) => CheckUpdateAsync();
            _dlUpdBtn = new Button { Text = "后台下载新版", Location = new Point(164, 134), Size = new Size(130, 34), Visible = false, BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _dlUpdBtn.Click += (s, e) => DownloadUpdateAsync();
            _applyUpdBtn = new Button { Text = "静默覆盖并重启", Location = new Point(308, 134), Size = new Size(148, 34), Visible = false, BackColor = Color.FromArgb(0, 73, 184), ForeColor = Color.White, FlatStyle = FlatStyle.Flat };
            _applyUpdBtn.Click += (s, e) => ApplyUpdate();
            var cbAutoChk = new CheckBox { Text = "启动时静默检查更新", Checked = _cfg.AutoCheckUpdate, Location = new Point(20, 200), AutoSize = true };
            var cbAutoDl = new CheckBox { Text = "发现新版后后台自动下载（下载完需手动确认重启）", Checked = _cfg.AutoDownloadUpdate, Location = new Point(20, 240), AutoSize = true };
            cbAutoChk.CheckedChanged += (s, e) => { _cfg.AutoCheckUpdate = cbAutoChk.Checked; _cfg.Save(_baseDir); };
            cbAutoDl.CheckedChanged += (s, e) => { _cfg.AutoDownloadUpdate = cbAutoDl.Checked; _cfg.Save(_baseDir); };
            gUpd.Controls.AddRange(new Control[] { _updateBadgeLbl, _updateBar, _checkUpdBtn, _dlUpdBtn, _applyUpdBtn, cbAutoChk, cbAutoDl });
            tSec.Controls.AddRange(new Control[] { gPerm, gUpd });

            Controls.Add(_tabs);
            Controls.Add(topBar);
            RefreshWolList();
        }

        private void ApplyTheme()
        {
            bool dark = _cfg.Theme == "twilight";
            BackColor = dark ? Color.FromArgb(9, 14, 26) : Color.FromArgb(242, 245, 250);
            ForeColor = dark ? Color.FromArgb(248, 250, 252) : Color.FromArgb(11, 19, 36);
            foreach (TabPage tp in _tabs.TabPages)
            {
                tp.BackColor = BackColor;
                tp.ForeColor = ForeColor;
                foreach (Control c in tp.Controls)
                {
                    if (c is GroupBox)
                    {
                        c.BackColor = dark ? Color.FromArgb(18, 26, 43) : Color.White;
                        c.ForeColor = ForeColor;
                    }
                }
            }
        }

        private void RefreshWolList()
        {
            _wolBox.Items.Clear();
            foreach (var w in _cfg.WolDevices)
            {
                _wolBox.Items.Add(JsonHelper.Str(w, "name", "") + "  |  " + JsonHelper.Str(w, "mac", ""));
            }
        }

        private static string FormatId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length != 9) return id;
            return id.Substring(0, 3) + " " + id.Substring(3, 3) + " " + id.Substring(6, 3);
        }

        private void ConnectSignalingAsync()
        {
            string url = (_cfg.CustomWsUrl ?? "").Trim();
            if (string.IsNullOrEmpty(url)) { _wsStatusLbl.Text = "仅局域网直连模式"; return; }
            if (!string.IsNullOrEmpty(_cfg.CustomToken))
            {
                url += (url.Contains("?") ? "&" : "?") + "token=" + Uri.EscapeDataString(_cfg.CustomToken);
            }
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    _ws.OnOpen -= HandleWsOpen; _ws.OnOpen += HandleWsOpen;
                    _ws.OnMessage -= HandleWsMessage; _ws.OnMessage += HandleWsMessage;
                    _ws.OnClose -= HandleWsClose; _ws.OnClose += HandleWsClose;
                    _ws.Connect(url);
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() => _wsStatusLbl.Text = "公网信令未连 (" + ex.Message + ") · 局域网可用"));
                }
            });
        }

        private void HandleWsOpen()
        {
            BeginInvoke((Action)(() => _wsStatusLbl.Text = "信令在线：" + _cfg.CustomWsUrl));
        }

        private void HandleWsClose(string reason)
        {
            BeginInvoke((Action)(() => _wsStatusLbl.Text = "信令已断开 · 局域网直连可用"));
        }

        public void SendWsJson(Dictionary<string, object> obj)
        {
            if (_ws.IsConnected) _ws.SendText(JsonHelper.Serialize(obj));
        }

        private void HandleWsMessage(string raw)
        {
            var msg = JsonHelper.DeserializeDict(raw);
            string type = JsonHelper.Str(msg, "type", "");
            if (type == "welcome")
            {
                _currentPeerId = JsonHelper.Str(msg, "peerId", "");
                if (JsonHelper.Bool(msg, "authenticated", true))
                {
                    SendWsJson(new Dictionary<string, object>
                    {
                        { "type", "register-host" },
                        { "deviceId", _cfg.DeviceId },
                        { "passcode", _passcode },
                        { "unattended", _cfg.UnattendedPass },
                        { "hostname", Environment.MachineName },
                        { "monitors", NativeHostEngine.GetMonitorsList() },
                        { "mac", NetTools.GetPrimaryMac() },
                        { "clientType", "native-win32" },
                        { "allowRelay", _cfg.AllowRelay }
                    });
                    SendWsJson(new Dictionary<string, object> { { "type", "list-peers" } });
                }
            }
            else if (type == "pong")
            {
                long ts = (long)JsonHelper.Dbl(msg, "ts", 0);
                LastRttMs = (int)Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ts);
                BeginInvoke((Action)(() => MessageBox.Show("公网信令 RTT 延迟：" + LastRttMs + " ms", "延迟检测")));
            }
            else if (type == "peers-list")
            {
                var arr = msg.ContainsKey("peers") ? (msg["peers"] as ArrayList) : null;
                BeginInvoke((Action)(() =>
                {
                    _onlinePeersBox.Items.Clear();
                    if (arr == null) return;
                    foreach (object item in arr)
                    {
                        var pd = item as Dictionary<string, object>;
                        if (pd == null) continue;
                        string id = JsonHelper.Str(pd, "deviceId", "");
                        if (id == _cfg.DeviceId) continue;
                        _onlinePeersBox.Items.Add(id + " | " + JsonHelper.Str(pd, "hostname", "PC") + " (" + JsonHelper.Str(pd, "clientType", "web") + ")");
                    }
                }));
            }
            else if (type == "connect-rejected")
            {
                BeginInvoke((Action)(() => MessageBox.Show(JsonHelper.Str(msg, "reason", "连接被拒绝"), "连接失败")));
            }
            else if (type == "connect-accepted")
            {
                string sid = JsonHelper.Str(msg, "sessionId", "");
                string hostName = JsonHelper.Str(msg, "hostname", "远程主机");
                var chain = ToDictList(msg.ContainsKey("relayChain") ? (msg["relayChain"] as ArrayList) : null);
                var mons = ToDictList(msg.ContainsKey("monitors") ? (msg["monitors"] as ArrayList) : null);
                BeginInvoke((Action)(() =>
                {
                    var viewer = new RemoteViewerForm(this, sid, hostName, mons, chain, false);
                    _viewers[sid] = viewer;
                    viewer.Show();
                    if (JsonHelper.Bool(msg, "isRelayHandoff", false))
                    {
                        _tray.ShowBalloonTip(2000, "接力远控", "已接住第 " + Math.Max(2, chain.Count) + " 棒控制权！", ToolTipIcon.Info);
                    }
                }));
            }
            else if (type == "incoming-session")
            {
                string sid = JsonHelper.Str(msg, "sessionId", "");
                _activeHostSessionId = sid;
                StartHostCaptureLoop(sid, false);
            }
            else if (type == "native-frame")
            {
                string sid = JsonHelper.Str(msg, "sessionId", "");
                var payload = msg.ContainsKey("payload") ? (msg["payload"] as Dictionary<string, object>) : null;
                RemoteViewerForm viewer;
                if (payload != null && _viewers.TryGetValue(sid, out viewer))
                {
                    string b64 = JsonHelper.Str(payload, "jpegBase64", "");
                    if (!string.IsNullOrEmpty(b64)) viewer.PushFrame(Convert.FromBase64String(b64));
                }
            }
            else if (type == "native-input")
            {
                var payload = msg.ContainsKey("payload") ? (msg["payload"] as Dictionary<string, object>) : null;
                if (payload != null) _host.ExecuteInputCommand(payload);
            }
            else if (type == "native-bulk")
            {
                string sid = JsonHelper.Str(msg, "sessionId", "");
                var payload = msg.ContainsKey("payload") ? (msg["payload"] as Dictionary<string, object>) : null;
                if (payload == null) return;
                string pType = JsonHelper.Str(payload, "type", "");
                if (pType == "shell-data" && ShellOutputHook != null)
                {
                    ShellOutputHook(JsonHelper.Str(payload, "data", ""));
                    return;
                }
                if (pType == "file-saved")
                {
                    BeginInvoke((Action)(() => _tray.ShowBalloonTip(1500, "文件传输完成", "远端已接收：" + JsonHelper.Str(payload, "name", ""), ToolTipIcon.Info)));
                    return;
                }
                var reply = _host.HandleFileMessage(payload);
                if (reply != null) SendSessionBulk(sid, reply);
            }
            else if (type == "relay-baton-created")
            {
                string code = JsonHelper.Str(msg, "batonCode", "");
                if (RelayBatonHook != null) RelayBatonHook(code);
            }
            else if (type == "relay-offer")
            {
                string code = JsonHelper.Str(msg, "batonCode", "");
                string fromHost = JsonHelper.Str(msg, "fromHostname", "伙伴电脑");
                string targetHost = JsonHelper.Str(msg, "hostHostname", "远程主机");
                BeginInvoke((Action)(() =>
                {
                    if (MessageBox.Show(fromHost + " 正在把 [" + targetHost + "] 的控制权接力给你，是否接住？", "接力远控邀请", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        SendWsJson(new Dictionary<string, object> { { "type", "relay-accept" }, { "batonCode", code }, { "deviceId", _cfg.DeviceId }, { "hostname", Environment.MachineName } });
                    }
                    else
                    {
                        SendWsJson(new Dictionary<string, object> { { "type", "relay-decline" }, { "batonCode", code } });
                    }
                }));
            }
            else if (type == "relay-handed-off")
            {
                string sid = JsonHelper.Str(msg, "sessionId", "");
                RemoteViewerForm v;
                if (_viewers.TryGetValue(sid, out v))
                {
                    _viewers.Remove(sid);
                    BeginInvoke((Action)(() => { if (!v.IsDisposed) v.Close(); MessageBox.Show("控制权已无缝接力给：" + JsonHelper.Str(msg, "nextHostname", ""), "接力完成"); }));
                }
            }
            else if (type == "session-ended")
            {
                string sid = JsonHelper.Str(msg, "sessionId", "");
                if (sid == _activeHostSessionId)
                {
                    _activeHostSessionId = "";
                    StopHostCaptureLoop();
                    _host.RestoreOnDisconnect();
                }
                RemoteViewerForm v;
                if (_viewers.TryGetValue(sid, out v))
                {
                    _viewers.Remove(sid);
                    BeginInvoke((Action)(() => { if (!v.IsDisposed) v.Close(); }));
                }
            }
        }

        private void DialRemote()
        {
            string tid = _targetIdBox.Text.Replace(" ", "").Trim();
            string pwd = _targetPassBox.Text.Trim();
            if (string.IsNullOrEmpty(tid) || string.IsNullOrEmpty(pwd))
            {
                MessageBox.Show("请输入目标设备码和连接密码。", "提示");
                return;
            }
            if (!_ws.IsConnected)
            {
                MessageBox.Show("公网信令未连接，请切到「局域网」或先配置可用信令地址。", "提示");
                return;
            }
            SendWsJson(new Dictionary<string, object>
            {
                { "type", "connect-request" },
                { "targetId", tid },
                { "passcode", pwd },
                { "mode", "desktop" },
                { "ctrlDeviceId", _cfg.DeviceId },
                { "ctrlHostname", Environment.MachineName }
            });
        }

        public void SendSessionInput(string sessionId, Dictionary<string, object> payload)
        {
            if (sessionId.StartsWith("lan-")) SendLanJson(new Dictionary<string, object> { { "type", "native-input" }, { "payload", payload } });
            else SendWsJson(new Dictionary<string, object> { { "type", "native-input" }, { "sessionId", sessionId }, { "payload", payload } });
        }

        public void SendSessionBulk(string sessionId, Dictionary<string, object> payload)
        {
            if (sessionId.StartsWith("lan-")) SendLanJson(new Dictionary<string, object> { { "type", "native-bulk" }, { "payload", payload } });
            else SendWsJson(new Dictionary<string, object> { { "type", "native-bulk" }, { "sessionId", sessionId }, { "payload", payload } });
        }

        public void SendFileOverSession(string sessionId, string filePath)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    byte[] data = File.ReadAllBytes(filePath);
                    string tid = Guid.NewGuid().ToString("N").Substring(0, 8);
                    string name = Path.GetFileName(filePath);
                    int chunk = 32768;
                    for (int off = 0; off < data.Length || data.Length == 0; off += chunk)
                    {
                        int take = Math.Min(chunk, data.Length - off);
                        bool done = (off + take) >= data.Length;
                        byte[] slice = new byte[take];
                        if (take > 0) Buffer.BlockCopy(data, off, slice, 0, take);
                        SendSessionBulk(sessionId, new Dictionary<string, object>
                        {
                            { "type", "file-chunk" },
                            { "transferId", tid },
                            { "fileName", name },
                            { "offset", off },
                            { "dataBase64", Convert.ToBase64String(slice) },
                            { "done", done }
                        });
                        if (done) break;
                    }
                }
                catch { }
            });
        }

        public void NotifyViewerClosed(string sessionId)
        {
            _viewers.Remove(sessionId);
            if (!sessionId.StartsWith("lan-") && sessionId != "demo")
            {
                SendWsJson(new Dictionary<string, object> { { "type", "end-session" }, { "sessionId", sessionId } });
            }
        }

        private void StartHostCaptureLoop(string sessionId, bool isLan)
        {
            StopHostCaptureLoop();
            _captureRunning = true;
            _captureThread = new Thread(() =>
            {
                while (_captureRunning)
                {
                    int intervalMs = Math.Max(7, 1000 / Math.Max(15, _host.TargetFps));
                    if (Interlocked.CompareExchange(ref _captureInFlight, 1, 0) == 0)
                    {
                        try
                        {
                            int w, h;
                            byte[] jpg = _host.CaptureScreenJpegBytes(out w, out h);
                            var pkt = new Dictionary<string, object>
                            {
                                { "type", "native-frame" },
                                { "sessionId", sessionId },
                                { "payload", new Dictionary<string, object> { { "w", w }, { "h", h }, { "jpegBase64", Convert.ToBase64String(jpg) } } }
                            };
                            if (isLan) SendLanJson(pkt);
                            else SendWsJson(pkt);
                        }
                        catch { }
                        finally { Interlocked.Exchange(ref _captureInFlight, 0); }
                    }
                    Thread.Sleep(intervalMs);
                }
            });
            _captureThread.IsBackground = true;
            _captureThread.Start();
        }

        private void StopHostCaptureLoop()
        {
            _captureRunning = false;
        }

        // Direct LAN UDP 8788 discovery + Direct TCP 8789 P2P server (zero 127.0.0.1!)
        private NetworkStream _lanClientStream;
        private void SendLanJson(Dictionary<string, object> d)
        {
            try
            {
                string json = JsonHelper.Serialize(d);
                if (_lanHostStream != null) FramedTcpHelper.SendJson(_lanHostStream, json);
                else if (_lanClientStream != null) FramedTcpHelper.SendJson(_lanClientStream, json);
            }
            catch { }
        }

        private void StartLanDiscoveryAndDirectTcp()
        {
            try
            {
                _lanTcpListener = new TcpListener(IPAddress.Any, 8789);
                _lanTcpListener.Start();
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    while (_lanTcpListener != null)
                    {
                        try
                        {
                            TcpClient c = _lanTcpListener.AcceptTcpClient();
                            c.NoDelay = true;
                            NetworkStream ns = c.GetStream();
                            _lanHostStream = ns;
                            StartHostCaptureLoop("lan-host", true);
                            while (c.Connected)
                            {
                                string raw = FramedTcpHelper.ReadJson(ns);
                                if (raw == null) break;
                                var msg = JsonHelper.DeserializeDict(raw);
                                string t = JsonHelper.Str(msg, "type", "");
                                if (t == "native-input")
                                {
                                    var p = msg.ContainsKey("payload") ? (msg["payload"] as Dictionary<string, object>) : null;
                                    if (p != null) _host.ExecuteInputCommand(p);
                                }
                                else if (t == "native-bulk")
                                {
                                    var p = msg.ContainsKey("payload") ? (msg["payload"] as Dictionary<string, object>) : null;
                                    if (p != null) { var rep = _host.HandleFileMessage(p); if (rep != null) FramedTcpHelper.SendJson(ns, JsonHelper.Serialize(new Dictionary<string, object> { { "type", "native-bulk" }, { "payload", rep } })); }
                                }
                            }
                            _lanHostStream = null;
                            StopHostCaptureLoop();
                            _host.RestoreOnDisconnect();
                        }
                        catch { break; }
                    }
                });
            }
            catch { }

            try
            {
                _udpBcast = new UdpClient(8788) { EnableBroadcast = true };
                _udpRecvThread = new Thread(() =>
                {
                    var remote = new IPEndPoint(IPAddress.Any, 0);
                    while (_udpBcast != null)
                    {
                        try
                        {
                            byte[] data = _udpBcast.Receive(ref remote);
                            var d = JsonHelper.DeserializeDict(Encoding.UTF8.GetString(data));
                            if (JsonHelper.Str(d, "magic", "") != "WATERTUBE_DISCOVER_V1") continue;
                            string id = JsonHelper.Str(d, "deviceId", "");
                            if (id == _cfg.DeviceId || string.IsNullOrEmpty(id)) continue;
                            d["ip"] = remote.Address.ToString();
                            lock (_lanPeers) { _lanPeers[id] = d; }
                            BeginInvoke((Action)(() =>
                            {
                                _lanPeersBox.Items.Clear();
                                lock (_lanPeers)
                                {
                                    foreach (var kv in _lanPeers)
                                    {
                                        _lanPeersBox.Items.Add(kv.Key + " | " + JsonHelper.Str(kv.Value, "hostname", "PC") + " | " + JsonHelper.Str(kv.Value, "ip", ""));
                                    }
                                }
                            }));
                        }
                        catch { }
                    }
                });
                _udpRecvThread.IsBackground = true;
                _udpRecvThread.Start();

                var bcastTimer = new System.Windows.Forms.Timer { Interval = 3500 };
                bcastTimer.Tick += (s, e) =>
                {
                    try
                    {
                        byte[] pkt = Encoding.UTF8.GetBytes(JsonHelper.Serialize(new Dictionary<string, object>
                        {
                            { "magic", "WATERTUBE_DISCOVER_V1" },
                            { "deviceId", _cfg.DeviceId },
                            { "hostname", Environment.MachineName },
                            { "tcpPort", 8789 }
                        }));
                        _udpBcast.Send(pkt, pkt.Length, new IPEndPoint(IPAddress.Broadcast, 8788));
                    }
                    catch { }
                };
                bcastTimer.Start();
            }
            catch { }
        }

        private void ConnectLanDirectSelected()
        {
            string sel = Convert.ToString(_lanPeersBox.SelectedItem);
            if (string.IsNullOrEmpty(sel) || !sel.Contains("|"))
            {
                MessageBox.Show("请先选择列表中的局域网电脑。", "提示");
                return;
            }
            string[] parts = sel.Split('|');
            string ip = parts[parts.Length - 1].Trim();
            string hostName = parts[1].Trim();
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var tcp = new TcpClient();
                    tcp.Connect(ip, 8789);
                    tcp.NoDelay = true;
                    _lanClientStream = tcp.GetStream();
                    RemoteViewerForm viewer = null;
                    BeginInvoke((Action)(() =>
                    {
                        viewer = new RemoteViewerForm(this, "lan-" + ip, hostName + " (局域网直连)", NativeHostEngine.GetMonitorsList(), null, false);
                        viewer.Show();
                    }));
                    while (tcp.Connected)
                    {
                        string raw = FramedTcpHelper.ReadJson(_lanClientStream);
                        if (raw == null) break;
                        var msg = JsonHelper.DeserializeDict(raw);
                        if (JsonHelper.Str(msg, "type", "") == "native-frame" && viewer != null && !viewer.IsDisposed)
                        {
                            var p = msg["payload"] as Dictionary<string, object>;
                            if (p != null) viewer.PushFrame(Convert.FromBase64String(JsonHelper.Str(p, "jpegBase64", "")));
                        }
                    }
                    _lanClientStream = null;
                }
                catch (Exception ex) { BeginInvoke((Action)(() => MessageBox.Show("局域网直连失败：" + ex.Message))); }
            });
        }

        // Pure C# GitHub Release Auto-Updater (Zero Nagging, Win7/Win10+ Asset Selection)
        private void CheckUpdateAsync()
        {
            _updateBadgeLbl.Text = "正在检查 GitHub Release 新版本…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/Watertube-bilibili/watertube-remote/releases/latest");
                    req.UserAgent = "WaterTube-Remote/" + AppVersion;
                    req.Accept = "application/vnd.github+json";
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    {
                        var d = JsonHelper.DeserializeDict(sr.ReadToEnd());
                        string tag = JsonHelper.Str(d, "tag_name", AppVersion).TrimStart('v', 'V');
                        bool isWin7Or8 = Environment.OSVersion.Version.Major < 10;
                        string wantSuffix = isWin7Or8 ? "Win7-Setup.exe" : "Win64-Setup.exe";
                        var assets = d.ContainsKey("assets") ? (d["assets"] as ArrayList) : null;
                        string assetUrl = "", assetName = "";
                        if (assets != null)
                        {
                            foreach (object o in assets)
                            {
                                var ad = o as Dictionary<string, object>;
                                if (ad == null) continue;
                                string nm = JsonHelper.Str(ad, "name", "");
                                if (nm.EndsWith(wantSuffix, StringComparison.OrdinalIgnoreCase) || (string.IsNullOrEmpty(assetUrl) && nm.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                                {
                                    assetName = nm;
                                    assetUrl = JsonHelper.Str(ad, "browser_download_url", "");
                                    if (nm.EndsWith(wantSuffix, StringComparison.OrdinalIgnoreCase)) break;
                                }
                            }
                        }
                        BeginInvoke((Action)(() =>
                        {
                            if (NetTools.CompareSemver(tag, AppVersion) > 0 && !string.IsNullOrEmpty(assetUrl))
                            {
                                _latestAssetUrl = assetUrl;
                                _latestAssetName = assetName;
                                _updateBadgeLbl.Text = "发现新版本 v" + tag + "（" + assetName + "）";
                                _dlUpdBtn.Visible = true;
                                if (_cfg.AutoDownloadUpdate) DownloadUpdateAsync();
                            }
                            else
                            {
                                _updateBadgeLbl.Text = "当前 v" + AppVersion + " 已是最新版本，安静待命中。";
                            }
                        }));
                    }
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() => _updateBadgeLbl.Text = "检查更新失败：" + ex.Message));
                }
            });
        }

        private void DownloadUpdateAsync()
        {
            if (string.IsNullOrEmpty(_latestAssetUrl)) return;
            _dlUpdBtn.Enabled = false;
            _updateBar.Visible = true;
            _updateBar.Value = 15;
            _updateBadgeLbl.Text = "正在后台下载 " + _latestAssetName + "…";
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string updDir = Path.Combine(_baseDir, "data", "updates");
                    Directory.CreateDirectory(updDir);
                    string target = Path.Combine(updDir, _latestAssetName);
                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("User-Agent", "WaterTube-Remote/" + AppVersion);
                        wc.DownloadProgressChanged += (s, e) => BeginInvoke((Action)(() => { if (!IsDisposed) _updateBar.Value = Math.Min(100, e.ProgressPercentage); }));
                        wc.DownloadFileTaskAsync(new Uri(_latestAssetUrl), target).Wait();
                    }
                    string hash = NetTools.ComputeSha256Hex(target);
                    _downloadedInstaller = target;
                    BeginInvoke((Action)(() =>
                    {
                        _updateBar.Value = 100;
                        _updateBadgeLbl.Text = "下载完成（SHA-256 " + hash.Substring(0, 12) + "…），可随时静默更新。";
                        _dlUpdBtn.Visible = false;
                        _applyUpdBtn.Visible = true;
                    }));
                }
                catch (Exception ex)
                {
                    BeginInvoke((Action)(() => { _dlUpdBtn.Enabled = true; _updateBadgeLbl.Text = "下载失败：" + ex.Message; }));
                }
            });
        }

        private void ApplyUpdate()
        {
            if (_viewers.Count > 0 || !string.IsNullOrEmpty(_activeHostSessionId))
            {
                MessageBox.Show("当前有远控会话进行中，请先断开后再应用更新，绝不强行打断。", "安全护栏");
                return;
            }
            if (string.IsNullOrEmpty(_downloadedInstaller) || !File.Exists(_downloadedInstaller)) return;
            string launcher = Path.Combine(_baseDir, "WaterTubeRemote.exe");
            string cmd = "ping -n 2 127.0.0.1 >nul & \"" + _downloadedInstaller + "\" --silent --shortcuts --dir=\"" + _baseDir + "\" & start \"\" \"" + launcher + "\"";
            Process.Start(new ProcessStartInfo { FileName = "cmd.exe", Arguments = "/c " + cmd, WindowStyle = ProcessWindowStyle.Hidden, CreateNoWindow = true });
            ShutdownCleanly();
        }

        private static List<Dictionary<string, object>> ToDictList(ArrayList arr)
        {
            var res = new List<Dictionary<string, object>>();
            if (arr != null)
            {
                foreach (object item in arr)
                {
                    var d = item as Dictionary<string, object>;
                    if (d != null) res.Add(d);
                }
            }
            return res;
        }

        private bool IsAutoStartEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    return key != null && key.GetValue("WaterTubeRemote") != null;
                }
            }
            catch { return false; }
        }

        private void SetAutoStart(bool on)
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (on) key.SetValue("WaterTubeRemote", "\"" + Application.ExecutablePath + "\"");
                    else key.DeleteValue("WaterTubeRemote", false);
                }
            }
            catch { }
        }
    }

    static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        static int Main(string[] args)
        {
            Win32Native.EnableTlsForWin7();
            try { Win32Native.SetProcessDPIAware(); } catch { }

            foreach (var a in args)
            {
                if (a == "--self-test")
                {
                    var mons = NativeHostEngine.GetMonitorsList();
                    int sem = NetTools.CompareSemver("1.2.0", "1.1.0");
                    Console.WriteLine("NATIVE_SELF_TEST_OK monitors=" + mons.Count + " semver=" + sem + " os=" + Environment.OSVersion.Version);
                    return (mons.Count >= 1 && sem > 0) ? 0 : 1;
                }
            }

            bool createdNew;
            _mutex = new Mutex(true, "WaterTubeRemote_PureNative_v12", out createdNew);
            if (!createdNew)
            {
                MessageBox.Show("WaterTube Remote 已在运行中，请在右下角系统托盘双击图标打开。", "WaterTube Remote", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return 0;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            Application.Run(new WaterTubeMainForm(baseDir));
            GC.KeepAlive(_mutex);
            return 0;
        }
    }
}
