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
            _tcp.ReceiveTimeout = 6000;
            _tcp.SendTimeout = 6000;
            IAsyncResult ar = _tcp.BeginConnect(uri.Host, port, null, null);
            if (!ar.AsyncWaitHandle.WaitOne(5000, false))
            {
                try { _tcp.Close(); } catch { }
                throw new TimeoutException("信令节点连接超时，已启用局域网直连");
            }
            _tcp.EndConnect(ar);

            Stream baseStream = _tcp.GetStream();
            baseStream.ReadTimeout = 6000;
            baseStream.WriteTimeout = 6000;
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
            string originScheme = useTls ? "https" : "http";

            string req =
                "GET " + pathAndQuery + " HTTP/1.1\r\n" +
                "Host: " + uri.Authority + "\r\n" +
                "Origin: " + originScheme + "://" + uri.Authority + "\r\n" +
                "User-Agent: WaterTube-Remote/1.2.0\r\n" +
                "Upgrade: websocket\r\n" +
                "Connection: Upgrade\r\n" +
                "Sec-WebSocket-Key: " + secKey + "\r\n" +
                "Sec-WebSocket-Version: 13\r\n\r\n";
            byte[] reqBytes = Encoding.ASCII.GetBytes(req);
            _stream.Write(reqBytes, 0, reqBytes.Length);
            _stream.Flush();

            string headers = ReadHttpHeaders(_stream);
            string statusLine = string.IsNullOrEmpty(headers) ? "" : headers.Split('\r')[0].Trim();
            if (headers.IndexOf(" 101 ", StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException(string.IsNullOrEmpty(statusLine) ? "信令节点暂未开放直连通道" : ("信令节点暂不可用 (" + statusLine + ")"));
            }

            // Switch to blocking indefinite read loop once upgraded
            try { _stream.ReadTimeout = Timeout.Infinite; } catch { }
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

    // Pure Native Optical Liquid Glass GDI+ Helpers (Win7 SP1 / Win10 / Win11)
    static class GlassGfx
    {
        public static GraphicsPath RoundRectPath(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Max(2f, r * 2f), Math.Min(w, h));
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }

        public static void PaintBackdrop(Graphics g, int w, int h, bool dark)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle rc = new Rectangle(0, 0, Math.Max(1, w), Math.Max(1, h));
            using (var bg = new LinearGradientBrush(rc,
                dark ? Color.FromArgb(9, 14, 28) : Color.FromArgb(241, 246, 255),
                dark ? Color.FromArgb(14, 22, 42) : Color.FromArgb(228, 238, 255), 35f))
            {
                g.FillRectangle(bg, rc);
            }
            // Subtle refractive cobalt / sky ambient orbs
            DrawGlowOrb(g, -w * 0.10f, -h * 0.14f, w * 0.56f, w * 0.56f,
                dark ? Color.FromArgb(44, 22, 93, 255) : Color.FromArgb(46, 56, 189, 248));
            DrawGlowOrb(g, w * 0.62f, h * 0.54f, w * 0.52f, w * 0.52f,
                dark ? Color.FromArgb(40, 14, 165, 233) : Color.FromArgb(38, 22, 93, 255));
            DrawGlowOrb(g, w * 0.72f, -h * 0.18f, w * 0.36f, w * 0.36f,
                dark ? Color.FromArgb(24, 99, 102, 241) : Color.FromArgb(22, 99, 102, 241));
        }

        private static void DrawGlowOrb(Graphics g, float x, float y, float w, float h, Color centerColor)
        {
            using (var p = new GraphicsPath())
            {
                p.AddEllipse(x, y, Math.Max(10f, w), Math.Max(10f, h));
                using (var pgb = new PathGradientBrush(p))
                {
                    pgb.CenterColor = centerColor;
                    pgb.SurroundColors = new[] { Color.FromArgb(0, centerColor) };
                    g.FillPath(pgb, p);
                }
            }
        }

        public static void PaintGlassSurface(Graphics g, RectangleF r, float radius, bool dark, int pointerX, bool hasPointer, int elev = 2)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            // Soft layered ambient shadow
            for (int i = elev; i >= 1; i--)
            {
                float pad = i * 3.5f;
                using (var sp = RoundRectPath(r.X - pad * 0.25f, r.Y + i * 3.2f, r.Width + pad * 0.5f, r.Height + pad * 0.45f, radius + 2f))
                using (var sb = new SolidBrush(Color.FromArgb(dark ? 28 : 11, 8, 16, 36)))
                {
                    g.FillPath(sb, sp);
                }
            }

            using (var path = RoundRectPath(r.X, r.Y, r.Width, r.Height, radius))
            {
                using (var fill = new LinearGradientBrush(r,
                    dark ? Color.FromArgb(215, 20, 30, 52) : Color.FromArgb(236, 255, 255, 255),
                    dark ? Color.FromArgb(196, 14, 22, 40) : Color.FromArgb(212, 242, 247, 255), 90f))
                {
                    g.FillPath(fill, path);
                }

                // Optical cursor-tracking specular sheen
                if (hasPointer)
                {
                    float sx = Math.Max(r.X, Math.Min(r.Right, pointerX)) - 130f;
                    var sr = new RectangleF(sx, r.Y - 30f, 260f, Math.Min(r.Height + 40f, 180f));
                    using (var sp = new GraphicsPath())
                    {
                        sp.AddEllipse(sr);
                        using (var pgb = new PathGradientBrush(sp))
                        {
                            pgb.CenterColor = Color.FromArgb(dark ? 38 : 95, 255, 255, 255);
                            pgb.SurroundColors = new[] { Color.FromArgb(0, 255, 255, 255) };
                            Region oldClip = g.Clip;
                            g.SetClip(path, CombineMode.Intersect);
                            g.FillPath(pgb, sp);
                            g.Clip = oldClip;
                        }
                    }
                }

                // Top specular catchlight + refractive edge rim
                using (var rim = new Pen(dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(225, 255, 255, 255), 1.5f))
                {
                    g.DrawPath(rim, path);
                }
                using (var innerRim = new Pen(dark ? Color.FromArgb(46, 56, 189, 248) : Color.FromArgb(32, 22, 93, 255), 1f))
                {
                    using (var ip = RoundRectPath(r.X + 0.8f, r.Y + 0.8f, Math.Max(4f, r.Width - 1.6f), Math.Max(4f, r.Height - 1.6f), Math.Max(2f, radius - 0.8f)))
                    {
                        g.DrawPath(innerRim, ip);
                    }
                }
            }
        }
    }

    class GlassCard : Panel
    {
        public bool Dark { get; set; }
        public string TitleText { get; set; }
        public string SubtitleText { get; set; }
        private int _mx = -1;
        private float _fontScale = 1.0f;
        private Font _titleFont = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        private Font _subFont = new Font("Microsoft YaHei UI", 8.8f);

        public GlassCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            TitleText = "";
            SubtitleText = "";
            MouseMove += (s, e) => { _mx = e.X; Invalidate(); };
            MouseLeave += (s, e) => { _mx = -1; Invalidate(); };
        }

        public void SetHeaderFontScale(float scale)
        {
            _fontScale = scale;
            _titleFont = new Font("Microsoft YaHei UI", 11.5f * scale, FontStyle.Bold);
            _subFont = new Font("Microsoft YaHei UI", 8.5f * scale);
            Invalidate();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            if (Parent != null)
            {
                g.TranslateTransform(-Left, -Top);
                GlassGfx.PaintBackdrop(g, Parent.ClientSize.Width, Parent.ClientSize.Height, Dark);
                g.ResetTransform();
            }
            var cardRect = new RectangleF(4f, 4f, Math.Max(20f, Width - 8f), Math.Max(20f, Height - 10f));
            GlassGfx.PaintGlassSurface(g, cardRect, 22f, Dark, _mx, _mx >= 0, 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (!string.IsNullOrEmpty(TitleText))
            {
                using (var tb = new SolidBrush(Dark ? Color.FromArgb(245, 249, 255) : Color.FromArgb(15, 23, 42)))
                {
                    g.DrawString(TitleText, _titleFont, tb, 22f, 18f);
                }
            }
            if (!string.IsNullOrEmpty(SubtitleText))
            {
                using (var sb = new SolidBrush(Dark ? Color.FromArgb(148, 163, 184) : Color.FromArgb(71, 85, 105)))
                {
                    g.DrawString(SubtitleText, _subFont, sb, 22f, 18f + 26f * _fontScale);
                }
            }
        }
    }

    class GlassPagePanel : Panel
    {
        public bool Dark { get; set; }
        public GlassPagePanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            GlassGfx.PaintBackdrop(e.Graphics, ClientSize.Width, Math.Max(1, ClientSize.Height), Dark);
        }
    }

    enum GlassBtnKind { Primary, Subtle, Danger }

    class GlassButton : Control
    {
        public GlassBtnKind Kind { get; set; }
        public bool Dark { get; set; }
        private bool _hover = false;
        private bool _down = false;

        public GlassButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Bold);
            MouseEnter += (s, e) => { _hover = true; Invalidate(); };
            MouseLeave += (s, e) => { _hover = false; _down = false; Invalidate(); };
            MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } };
            MouseUp += (s, e) => { _down = false; Invalidate(); };
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float dy = _down ? 1f : (_hover ? -0.5f : 0f);
            var rc = new RectangleF(1f, 1f + dy, Math.Max(8f, Width - 3f), Math.Max(8f, Height - 3f));
            float r = Math.Min(rc.Height / 2f, 18f);
            using (var p = GlassGfx.RoundRectPath(rc.X, rc.Y, rc.Width, rc.Height, r))
            {
                Color c1, c2, fg;
                if (Kind == GlassBtnKind.Primary)
                {
                    c1 = _hover ? Color.FromArgb(37, 110, 255) : Color.FromArgb(22, 93, 255);
                    c2 = _hover ? Color.FromArgb(14, 145, 233) : Color.FromArgb(3, 105, 200);
                    fg = Color.White;
                }
                else if (Kind == GlassBtnKind.Danger)
                {
                    c1 = _hover ? Color.FromArgb(254, 210, 218) : Color.FromArgb(254, 226, 232);
                    c2 = Color.FromArgb(253, 205, 216);
                    fg = Color.FromArgb(159, 18, 57);
                }
                else
                {
                    c1 = Dark ? Color.FromArgb(_hover ? 72 : 48, 255, 255, 255) : Color.FromArgb(_hover ? 255 : 225, 255, 255, 255);
                    c2 = Dark ? Color.FromArgb(_hover ? 52 : 34, 255, 255, 255) : Color.FromArgb(215, 235, 244, 255);
                    fg = Dark ? Color.FromArgb(238, 245, 255) : Color.FromArgb(15, 23, 42);
                }
                using (var br = new LinearGradientBrush(rc, c1, c2, 90f)) g.FillPath(br, p);
                using (var pen = new Pen(Kind == GlassBtnKind.Primary ? Color.FromArgb(80, 255, 255, 255) : (Dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(85, 22, 93, 255)), 1f))
                {
                    g.DrawPath(pen, p);
                }
                var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter };
                using (var tb = new SolidBrush(fg)) g.DrawString(Text, Font, tb, rc, sf);
            }
        }
    }

    // Floating Liquid Glass Pill NavBar with Spring-Sliding Active Capsule & Droplet Sheen
    class GlassNavBar : Control
    {
        private readonly string[] _tabs = new[] { "远程连接", "局域网·文件", "自建服务器", "安全与更新" };
        private int _selected = 0;
        private float _pillX = 0f;
        private float _pillVel = 0f;
        private int _hoverIdx = -1;
        private int _mx = -1;
        private readonly System.Windows.Forms.Timer _anim;

        public bool Dark { get; set; }
        public string StatusText { get; set; }
        public Color StatusDotColor { get; set; }
        public bool IsFullscreen { get; set; }

        public event Action<int> TabSelected;
        public event Action ThemeToggled;
        public event Action FullscreenToggled;

        private RectangleF[] _tabRects = new RectangleF[4];
        private RectangleF _themeRect;
        private RectangleF _fsRect;

        public GlassNavBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            StatusText = "局域网直连就绪";
            StatusDotColor = Color.FromArgb(14, 165, 233);
            Cursor = Cursors.Hand;
            _anim = new System.Windows.Forms.Timer { Interval = 16 };
            _anim.Tick += (s, e) =>
            {
                if (_tabRects[0].Width <= 0) return;
                float target = _tabRects[_selected].X;
                float force = (target - _pillX) * 0.24f;
                _pillVel = (_pillVel + force) * 0.72f;
                _pillX += _pillVel;
                if (Math.Abs(target - _pillX) < 0.4f && Math.Abs(_pillVel) < 0.2f)
                {
                    _pillX = target;
                    _pillVel = 0f;
                    _anim.Stop();
                }
                Invalidate();
            };

            MouseMove += (s, e) =>
            {
                _mx = e.X;
                int nh = -1;
                for (int i = 0; i < 4; i++) if (_tabRects[i].Contains(e.Location)) { nh = i; break; }
                _hoverIdx = nh;
                Invalidate();
            };
            MouseLeave += (s, e) => { _mx = -1; _hoverIdx = -1; Invalidate(); };
            MouseDown += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                for (int i = 0; i < 4; i++)
                {
                    if (_tabRects[i].Contains(e.Location))
                    {
                        SetSelectedIndex(i);
                        if (TabSelected != null) TabSelected(i);
                        return;
                    }
                }
                if (_themeRect.Contains(e.Location) && ThemeToggled != null) ThemeToggled();
                else if (_fsRect.Contains(e.Location) && FullscreenToggled != null) FullscreenToggled();
            };
        }

        public void SetSelectedIndex(int idx)
        {
            if (idx < 0 || idx > 3) return;
            _selected = idx;
            _anim.Start();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ComputeLayout();
            if (_tabRects.Length > _selected)
            {
                _pillX = _tabRects[_selected].X;
                _pillVel = 0f;
                _anim.Stop();
            }
        }

        private void ComputeLayout()
        {
            float capsuleW = Math.Min(Width - 28f, 1340f);
            float capsuleX = (Width - capsuleW) / 2f;
            float leftReserved = 216f;
            float rightReserved = 296f;
            float freeW = Math.Max(340f, capsuleW - leftReserved - rightReserved);
            float tabsTotalW = Math.Min(492f, freeW);
            float tabsX = capsuleX + leftReserved + (freeW - tabsTotalW) * 0.20f;
            float tabW = tabsTotalW / 4f;
            for (int i = 0; i < 4; i++)
            {
                _tabRects[i] = new RectangleF(tabsX + i * tabW + 3f, 15f, tabW - 6f, 34f);
            }
            float rightX = capsuleX + capsuleW - 12f;
            _fsRect = new RectangleF(rightX - 88f, 15f, 84f, 34f);
            _themeRect = new RectangleF(_fsRect.X - 72f, 15f, 64f, 34f);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ComputeLayout();
            var g = e.Graphics;
            GlassGfx.PaintBackdrop(g, Parent != null ? Parent.ClientSize.Width : Width, Parent != null ? Parent.ClientSize.Height : Height, Dark);

            float capsuleW = Math.Min(Width - 28f, 1340f);
            float capsuleX = (Width - capsuleW) / 2f;
            var navRect = new RectangleF(capsuleX, 8f, capsuleW, 48f);
            GlassGfx.PaintGlassSurface(g, navRect, 24f, Dark, _mx, _mx >= 0, 2);

            // Brand Title (left)
            using (var logoBr = new LinearGradientBrush(new RectangleF(capsuleX + 16f, 16f, 32f, 32f), Color.FromArgb(16, 22, 20), Color.FromArgb(24, 36, 30), 45f))
            using (var lp = GlassGfx.RoundRectPath(capsuleX + 16f, 16f, 32f, 32f, 8f))
            {
                g.FillPath(logoBr, lp);
                using (var gp = new Pen(Color.FromArgb(14, 218, 48), 2f)) g.DrawPath(gp, lp);
                using (var gb = new SolidBrush(Color.FromArgb(14, 218, 48))) g.FillRectangle(gb, capsuleX + 24f, 24f, 16f, 11f);
            }
            using (var brandF = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold))
            using (var bb = new SolidBrush(Dark ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42)))
            {
                g.DrawString("WaterTube Remote", brandF, bb, capsuleX + 56f, 21f);
            }

            // Tab well backdrop
            float wellX = _tabRects[0].X - 5f;
            float wellW = (_tabRects[3].Right - _tabRects[0].X) + 10f;
            using (var wp = GlassGfx.RoundRectPath(wellX, 13f, wellW, 38f, 19f))
            using (var wb = new SolidBrush(Dark ? Color.FromArgb(52, 0, 0, 0) : Color.FromArgb(24, 15, 23, 42)))
            {
                g.FillPath(wb, wp);
            }

            // Sliding liquid glass droplet capsule (stretches horizontally with velocity!)
            float stretch = Math.Min(18f, Math.Abs(_pillVel) * 0.45f);
            float curPillW = _tabRects[_selected].Width + stretch;
            float curPillX = _pillX - stretch * 0.5f;
            var activeRc = new RectangleF(curPillX, 15f, curPillW, 34f);
            using (var ap = GlassGfx.RoundRectPath(activeRc.X, activeRc.Y, activeRc.Width, activeRc.Height, 17f))
            using (var ab = new LinearGradientBrush(activeRc,
                Dark ? Color.FromArgb(220, 30, 58, 138) : Color.FromArgb(250, 255, 255, 255),
                Dark ? Color.FromArgb(210, 22, 93, 255) : Color.FromArgb(242, 235, 243, 255), 90f))
            {
                g.FillPath(ab, ap);
                using (var apen = new Pen(Dark ? Color.FromArgb(120, 147, 197, 253) : Color.FromArgb(90, 22, 93, 255), 1.2f)) g.DrawPath(apen, ap);
            }

            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter };
            using (var tf = new Font("Microsoft YaHei UI", 9.2f, FontStyle.Bold))
            {
                for (int i = 0; i < 4; i++)
                {
                    Color tc = (i == _selected)
                        ? (Dark ? Color.White : Color.FromArgb(22, 93, 255))
                        : (Dark ? Color.FromArgb(_hoverIdx == i ? 245 : 185, 250, 255) : Color.FromArgb(_hoverIdx == i ? 15 : 71, _hoverIdx == i ? 23 : 85, _hoverIdx == i ? 42 : 105));
                    using (var tb = new SolidBrush(tc)) g.DrawString(_tabs[i], tf, tb, _tabRects[i], sf);
                }
            }

            // Status Pill (between tabs and theme button)
            float statusX = _tabRects[3].Right + 14f;
            float statusW = Math.Max(0f, _themeRect.X - statusX - 10f);
            if (statusW > 95f)
            {
                var stRc = new RectangleF(statusX, 16f, Math.Min(statusW, 180f), 32f);
                using (var sp = GlassGfx.RoundRectPath(stRc.X, stRc.Y, stRc.Width, stRc.Height, 16f))
                using (var sb = new SolidBrush(Dark ? Color.FromArgb(35, 255, 255, 255) : Color.FromArgb(220, 245, 249, 255)))
                {
                    g.FillPath(sb, sp);
                }
                using (var db = new SolidBrush(StatusDotColor)) g.FillEllipse(db, stRc.X + 10f, stRc.Y + 11f, 10f, 10f);
                using (var stf = new Font("Microsoft YaHei UI", 8.2f, FontStyle.Bold))
                using (var stb = new SolidBrush(Dark ? Color.FromArgb(226, 232, 240) : Color.FromArgb(30, 41, 59)))
                {
                    var txtRc = new RectangleF(stRc.X + 24f, stRc.Y, stRc.Width - 28f, stRc.Height);
                    var lsf = new StringFormat { Alignment = StringAlignment.Near, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
                    g.DrawString(StatusText, stf, stb, txtRc, lsf);
                }
            }

            // Theme & Fullscreen glass pills
            PaintActionPill(g, _themeRect, Dark ? "暗夜" : "明亮", Dark, sf);
            PaintActionPill(g, _fsRect, IsFullscreen ? "退出全屏" : "全屏 F11", Dark, sf);
        }

        private static void PaintActionPill(Graphics g, RectangleF rc, string txt, bool dark, StringFormat sf)
        {
            using (var p = GlassGfx.RoundRectPath(rc.X, rc.Y, rc.Width, rc.Height, 16f))
            using (var br = new SolidBrush(dark ? Color.FromArgb(46, 255, 255, 255) : Color.FromArgb(235, 244, 248, 255)))
            {
                g.FillPath(br, p);
                using (var pen = new Pen(dark ? Color.FromArgb(72, 255, 255, 255) : Color.FromArgb(55, 22, 93, 255), 1f)) g.DrawPath(pen, p);
                using (var f = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold))
                using (var tb = new SolidBrush(dark ? Color.White : Color.FromArgb(15, 23, 42)))
                {
                    g.DrawString(txt, f, tb, rc, sf);
                }
            }
        }
    }

    // Native Liquid Glass Draggable Rounded Floating HUD Pill over RemoteViewerForm
    class FloatingHudForm : Form
    {
        private readonly RemoteViewerForm _viewer;
        private readonly Label _telemetryLbl;
        private readonly Label _relayBadgeLbl;
        private readonly GlassButton _qualityBtn;
        private readonly ToolTip _tip;
        private string[] _qualities = new[] { "unlimited", "native", "1080p", "720p", "540p" };
        private int _qIdx = 1;
        private bool _dragging = false;
        private Point _dragStart;
        private Point _origLoc;
        private int _mx = -1;

        public FloatingHudForm(RemoteViewerForm viewer)
        {
            _viewer = viewer;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Size = new Size(840, 48);
            Opacity = 0.94;
            BackColor = Color.FromArgb(245, 249, 255);

            _tip = new ToolTip { InitialDelay = 120, AutoPopDelay = 5000 };

            var dragHandle = new Label
            {
                Text = "  ≡  P2P",
                Font = new Font("Microsoft YaHei UI", 9f, FontStyle.Bold),
                ForeColor = Color.FromArgb(0, 61, 163),
                BackColor = Color.Transparent,
                AutoSize = false,
                Size = new Size(82, 48),
                Location = new Point(6, 0),
                TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.SizeAll
            };
            dragHandle.MouseDown += (s, e) => { if (e.Button == MouseButtons.Left) { _dragging = true; _dragStart = Cursor.Position; _origLoc = Location; } };
            dragHandle.MouseMove += (s, e) => { if (_dragging) Location = new Point(_origLoc.X + (Cursor.Position.X - _dragStart.X), _origLoc.Y + (Cursor.Position.Y - _dragStart.Y)); };
            dragHandle.MouseUp += (s, e) => { _dragging = false; };
            _tip.SetToolTip(dragHandle, "按住拖动液态玻璃悬浮球");

            _relayBadgeLbl = new Label
            {
                Text = "第 1 棒",
                Font = new Font("Microsoft YaHei UI", 8f, FontStyle.Bold),
                ForeColor = Color.White,
                BackColor = Color.FromArgb(22, 93, 255),
                TextAlign = ContentAlignment.MiddleCenter,
                Size = new Size(54, 24),
                Location = new Point(88, 12),
                Visible = false
            };

            _telemetryLbl = new Label
            {
                Text = "--ms · 60 FPS · -- Mbps",
                Font = new Font("Consolas", 8.5f),
                ForeColor = Color.FromArgb(30, 41, 59),
                BackColor = Color.Transparent,
                Size = new Size(188, 48),
                Location = new Point(146, 0),
                TextAlign = ContentAlignment.MiddleLeft
            };

            int x = 336;
            _qualityBtn = new GlassButton { Text = "画质:原画", Location = new Point(x, 8), Size = new Size(88, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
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
            x += 94;

            var relayBtn = new GlassButton { Text = "接力", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            relayBtn.Click += (s, e) => _viewer.OpenRelayDialog();
            x += 64;

            var ctrlBtn = new GlassButton { Text = "调控", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            ctrlBtn.Click += (s, e) => _viewer.OpenControlMenu(ctrlBtn);
            x += 64;

            var filesBtn = new GlassButton { Text = "文件/终端", Location = new Point(x, 8), Size = new Size(80, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            filesBtn.Click += (s, e) => _viewer.OpenToolsWindow();
            x += 86;

            var fsBtn = new GlassButton { Text = "全屏", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Subtle, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            fsBtn.Click += (s, e) => _viewer.ToggleFullscreen();
            x += 64;

            var discBtn = new GlassButton { Text = "断开", Location = new Point(x, 8), Size = new Size(58, 32), Kind = GlassBtnKind.Danger, Font = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold) };
            discBtn.Click += (s, e) => _viewer.Close();

            MouseMove += (s, e) => { _mx = e.X; Invalidate(); };
            Controls.AddRange(new Control[] { dragHandle, _relayBadgeLbl, _telemetryLbl, _qualityBtn, relayBtn, ctrlBtn, filesBtn, fsBtn, discBtn });
            Region = Region.FromHrgn(Win32Native.CreateRoundRectRgn(0, 0, Width, Height, 46, 46));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            GlassGfx.PaintGlassSurface(e.Graphics, new RectangleF(0f, 0f, Width - 1f, Height - 1f), 23f, false, _mx, _mx >= 0, 1);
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

    // Full Native Double-Buffered Remote Desktop Viewer Form (with F11 Fullscreen & Scaling)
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
        private bool _fullscreen = false;
        private FormWindowState _prevState = FormWindowState.Normal;
        private Rectangle _prevBounds;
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
            Size = new Size(1240, 760);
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
            Resize += (s, e) => { PositionHud(); Invalidate(); };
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
                if (e.KeyCode == Keys.F11 || (e.Control && e.Shift && e.KeyCode == Keys.F))
                {
                    ToggleFullscreen();
                    e.Handled = true;
                    return;
                }
                if (e.Control && e.Shift && e.KeyCode == Keys.V) { _viewOnly = !_viewOnly; e.Handled = true; return; }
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

        public void ToggleFullscreen()
        {
            if (!_fullscreen)
            {
                _prevState = WindowState;
                _prevBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                _fullscreen = true;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = _prevBounds;
                WindowState = _prevState;
                _fullscreen = false;
            }
            PositionHud();
            Invalidate();
        }

        private void PositionHud()
        {
            if (_hud != null && !_hud.IsDisposed)
            {
                int topY = _fullscreen ? (Location.Y + 14) : (Location.Y + 38);
                _hud.Location = new Point(Location.X + Math.Max(10, (Width - _hud.Width) / 2), topY);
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
                GlassGfx.PaintGlassSurface(g, new RectangleF(180, 110, 920, 480), 22f, true, 640, true, 2);
                g.DrawString("DESKTOP-MAIN — 纯原生桌面端演示 (液态玻璃 · 全屏自适配 · Win7/10/11)", new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold), Brushes.White, 210, 134);
                g.DrawString("Transport: Direct Native P2P Socket + GDI+ Zero-WebView · Tick #" + _demoTick, new Font("Consolas", 11f), Brushes.LightSkyBlue, 210, 195);
                g.DrawString("Quality: 不限制 (让画质自己飞，不限制) · F11 Fullscreen Ready", new Font("Microsoft YaHei UI", 11f), Brushes.Gainsboro, 210, 232);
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
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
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

    // Main Pure Native Liquid Glass Desktop Form (Responsive Fullscreen, Zero WebView, Win7 SP1+)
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
        private int _currentTab = 0;
        private bool _isFullscreen = false;
        private FormWindowState _prevState = FormWindowState.Normal;
        private Rectangle _prevBounds;

        private TcpListener _lanTcpListener;
        private NetworkStream _lanHostStream;
        private UdpClient _udpBcast;
        private Thread _udpRecvThread;
        private readonly Dictionary<string, Dictionary<string, object>> _lanPeers = new Dictionary<string, Dictionary<string, object>>();
        private readonly Dictionary<string, RemoteViewerForm> _viewers = new Dictionary<string, RemoteViewerForm>();

        private GlassNavBar _navBar;
        private GlassPagePanel[] _pages = new GlassPagePanel[4];

        // Page 0 controls (Connect & Relay)
        private GlassCard _cardHost, _cardCtrl;
        private Label _lblHostCapId, _devIdLbl, _lblHostCapPass, _passLbl, _lblHostCapUn, _bridgeLbl;
        private TextBox _unattendedBox;
        private GlassButton _copyIdBtn, _refPassBtn, _saveUnBtn, _shareBtn;
        private GlassButton _demoBtn, _loopBtn, _dialBtn, _claimBtn;
        private Label _lblCtrlId, _lblCtrlPass, _lblCtrlBaton, _lblCtrlList;
        private TextBox _targetIdBox, _targetPassBox, _batonInputBox;
        private ListBox _onlinePeersBox;

        // Page 1 controls (LAN + WOL + Ultra File)
        private GlassCard _cardLan, _cardWol, _cardUf;
        private ListBox _lanPeersBox, _wolBox;
        private GlassButton _lanConnBtn, _wolAddBtn, _ufWebBtn, _ufOpenDlBtn;
        private TextBox _wolNameBox, _wolMacBox;
        private Label _ufInfoLbl;

        // Page 2 controls (Custom Signaling Server)
        private GlassCard _cardSrv;
        private Label _lblSrvUrl, _lblSrvTok, _srvHintLbl;
        private TextBox _wsUrlBox, _wsTokenBox;
        private GlassButton _connWsBtn, _pingBtn;

        // Page 3 controls (Security & Auto-Update)
        private GlassCard _cardPerm, _cardUpd;
        private CheckBox _cbCtrl, _cbFile, _cbTerm, _cbRelay, _cbRest, _cbAutoStart, _cbAutoChk, _cbAutoDl;
        private Label _updateBadgeLbl;
        private ProgressBar _updateBar;
        private GlassButton _checkUpdBtn, _dlUpdBtn, _applyUpdBtn;

        private readonly List<GlassCard> _allCards = new List<GlassCard>();
        private readonly List<GlassButton> _allButtons = new List<GlassButton>();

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

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Text = "WaterTube Remote v" + AppVersion + " — 纯原生液态玻璃远控";
            Size = new Size(1120, 720);
            MinimumSize = new Size(880, 600);
            StartPosition = FormStartPosition.CenterScreen;
            Font = new Font("Microsoft YaHei UI", 9.5f);
            KeyPreview = true;

            string icoPath = Path.Combine(baseDir, "assets", "icon.ico");
            Icon appIcon = File.Exists(icoPath) ? new Icon(icoPath) : SystemIcons.Application;
            Icon = appIcon;

            var trayMenu = new ContextMenuStrip();
            trayMenu.Items.Add("打开主界面", null, (s, e) => RestoreFromTray());
            trayMenu.Items.Add("检查更新", null, (s, e) => { RestoreFromTray(); SwitchTab(3); CheckUpdateAsync(); });
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出 WaterTube Remote", null, (s, e) => ShutdownCleanly());
            _tray = new NotifyIcon { Icon = appIcon, Text = "WaterTube Remote v" + AppVersion, ContextMenuStrip = trayMenu, Visible = true };
            _tray.DoubleClick += (s, e) => RestoreFromTray();

            BuildUi();
            ApplyTheme();
            ReflowLayout();

            Resize += (s, e) => ReflowLayout();
            SizeChanged += (s, e) => ReflowLayout();
            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.F11) { ToggleFullscreen(); e.Handled = true; }
                else if (e.KeyCode == Keys.Escape && _isFullscreen) { ToggleFullscreen(); e.Handled = true; }
            };

            // Silent background auto-reconnect timer every 12s when offline
            var retryTimer = new System.Windows.Forms.Timer { Interval = 12000 };
            retryTimer.Tick += (s, e) => { if (!_ws.IsConnected && !string.IsNullOrEmpty((_cfg.CustomWsUrl ?? "").Trim())) ConnectSignalingAsync(); };
            retryTimer.Start();

            Shown += (s, e) =>
            {
                ReflowLayout();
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

        public void RenderPreviewSnapshots(string outDir)
        {
            Directory.CreateDirectory(outDir);
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = new Point(-4000, -4000);
            Show();
            SwitchTab(0);

            // 1. Normal 1120x720 Pearl Glass
            _cfg.Theme = "pearl";
            _isFullscreen = false;
            ApplyTheme();
            Size = new Size(1120, 720);
            ReflowLayout();
            Application.DoEvents();
            using (var b = new Bitmap(Width, Height))
            {
                DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                b.Save(Path.Combine(outDir, "preview-normal.png"), ImageFormat.Png);
            }

            // 2. Fullscreen 1920x1080 Pearl Glass
            _isFullscreen = true;
            _navBar.IsFullscreen = true;
            Size = new Size(1920, 1080);
            ApplyTheme();
            ReflowLayout();
            Application.DoEvents();
            using (var b = new Bitmap(Width, Height))
            {
                DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                b.Save(Path.Combine(outDir, "preview-fullscreen.png"), ImageFormat.Png);
            }

            // 3. Fullscreen 1920x1080 Twilight Dark
            _cfg.Theme = "twilight";
            ApplyTheme();
            ReflowLayout();
            Application.DoEvents();
            using (var b = new Bitmap(Width, Height))
            {
                DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
                b.Save(Path.Combine(outDir, "preview-dark-fullscreen.png"), ImageFormat.Png);
            }
            Hide();
        }

        public void ToggleFullscreen()
        {
            if (!_isFullscreen)
            {
                _prevState = WindowState;
                _prevBounds = Bounds;
                FormBorderStyle = FormBorderStyle.None;
                WindowState = FormWindowState.Normal;
                Bounds = Screen.FromControl(this).Bounds;
                _isFullscreen = true;
            }
            else
            {
                FormBorderStyle = FormBorderStyle.Sizable;
                Bounds = _prevBounds;
                WindowState = _prevState;
                _isFullscreen = false;
            }
            _navBar.IsFullscreen = _isFullscreen;
            _navBar.Invalidate();
            ReflowLayout();
        }

        public void RestoreFromTray()
        {
            Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            Activate();
            BringToFront();
            ReflowLayout();
        }

        private void SwitchTab(int idx)
        {
            _currentTab = Math.Max(0, Math.Min(3, idx));
            _navBar.SetSelectedIndex(_currentTab);
            for (int i = 0; i < 4; i++) _pages[i].Visible = (i == _currentTab);
            ReflowLayout();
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

        protected override void OnPaint(PaintEventArgs e)
        {
            GlassGfx.PaintBackdrop(e.Graphics, ClientSize.Width, ClientSize.Height, _cfg.Theme == "twilight");
        }

        private GlassButton MakeBtn(string text, GlassBtnKind kind = GlassBtnKind.Subtle)
        {
            var b = new GlassButton { Text = text, Kind = kind };
            _allButtons.Add(b);
            return b;
        }

        private GlassCard MakeCard(string title, string sub)
        {
            var c = new GlassCard { TitleText = title, SubtitleText = sub };
            _allCards.Add(c);
            return c;
        }

        private void BuildUi()
        {
            _navBar = new GlassNavBar();
            _navBar.TabSelected += SwitchTab;
            _navBar.ThemeToggled += () => { _cfg.Theme = _cfg.Theme == "twilight" ? "pearl" : "twilight"; _cfg.Save(_baseDir); ApplyTheme(); };
            _navBar.FullscreenToggled += ToggleFullscreen;
            Controls.Add(_navBar);

            for (int i = 0; i < 4; i++)
            {
                _pages[i] = new GlassPagePanel { Visible = (i == 0) };
                Controls.Add(_pages[i]);
            }

            // TAB 0: Connect & Relay
            _cardHost = MakeCard("允许被远控（本机）", "P2P 直连通道 · 同网段自动发现");
            _lblHostCapId = new Label { Text = "本机 9 位设备码：", AutoSize = true, BackColor = Color.Transparent };
            _devIdLbl = new Label { Text = FormatId(_cfg.DeviceId), BackColor = Color.Transparent };
            _copyIdBtn = MakeBtn("复制设备码");
            _copyIdBtn.Click += (s, e) => { try { Clipboard.SetText(_cfg.DeviceId); } catch { } };

            _lblHostCapPass = new Label { Text = "动态连接密码：", AutoSize = true, BackColor = Color.Transparent };
            _passLbl = new Label { Text = _passcode, BackColor = Color.Transparent };
            _refPassBtn = MakeBtn("换一个");
            _refPassBtn.Click += (s, e) => { _passcode = new Random().Next(100000, 999999).ToString(); _passLbl.Text = _passcode; SendWsJson(new Dictionary<string, object> { { "type", "update-host" }, { "passcode", _passcode } }); };

            _lblHostCapUn = new Label { Text = "固定无人值守密码（可选）：", AutoSize = true, BackColor = Color.Transparent };
            _unattendedBox = new TextBox { Text = _cfg.UnattendedPass, UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle };
            _saveUnBtn = MakeBtn("保存");
            _saveUnBtn.Click += (s, e) => { _cfg.UnattendedPass = _unattendedBox.Text.Trim(); _cfg.Save(_baseDir); SendWsJson(new Dictionary<string, object> { { "type", "update-host" }, { "unattended", _cfg.UnattendedPass } }); MessageBox.Show("已保存无人值守密码。", "提示"); };

            _shareBtn = MakeBtn("本机共享已就绪 · 点击切换强制捕获", GlassBtnKind.Primary);
            _shareBtn.Click += (s, e) => { _hostSharing = !_hostSharing; _shareBtn.Text = _hostSharing ? "桌面共享捕获已开启" : "本机共享已就绪 · 点击切换强制捕获"; };
            _bridgeLbl = new Label { Text = "Win32 原生视觉引擎 · 零 WebView · 支持 Win7/10/11 & F11 全屏", BackColor = Color.Transparent };
            _cardHost.Controls.AddRange(new Control[] { _lblHostCapId, _devIdLbl, _copyIdBtn, _lblHostCapPass, _passLbl, _refPassBtn, _lblHostCapUn, _unattendedBox, _saveUnBtn, _shareBtn, _bridgeLbl });

            _cardCtrl = MakeCard("控制电脑 & 接力", "输入设备码秒连或接住伙伴传来的接力棒");
            _demoBtn = MakeBtn("预览悬浮球");
            _demoBtn.Click += (s, e) => { new RemoteViewerForm(this, "demo", "演示视口", NativeHostEngine.GetMonitorsList(), new List<Dictionary<string, object>> { new Dictionary<string, object> { { "deviceId", _cfg.DeviceId }, { "hostname", Environment.MachineName }, { "hop", 1 } } }, true).Show(); };
            _loopBtn = MakeBtn("本机演练");
            _loopBtn.Click += (s, e) => { _targetIdBox.Text = _cfg.DeviceId; _targetPassBox.Text = _passcode; DialRemote(); };

            _lblCtrlId = new Label { Text = "目标设备码：", AutoSize = true, BackColor = Color.Transparent };
            _targetIdBox = new TextBox { BorderStyle = BorderStyle.FixedSingle };
            _lblCtrlPass = new Label { Text = "连接密码：", AutoSize = true, BackColor = Color.Transparent };
            _targetPassBox = new TextBox { UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle };
            _dialBtn = MakeBtn("建立直连远控", GlassBtnKind.Primary);
            _dialBtn.Click += (s, e) => DialRemote();

            _lblCtrlBaton = new Label { Text = "接力远控 · 接棒（输入 6 位接力棒码）：", AutoSize = true, BackColor = Color.Transparent };
            _batonInputBox = new TextBox { BorderStyle = BorderStyle.FixedSingle };
            _claimBtn = MakeBtn("接住控制权");
            _claimBtn.Click += (s, e) =>
            {
                string c = _batonInputBox.Text.Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(c)) SendWsJson(new Dictionary<string, object> { { "type", "relay-accept" }, { "batonCode", c }, { "deviceId", _cfg.DeviceId }, { "hostname", Environment.MachineName } });
            };

            _lblCtrlList = new Label { Text = "在线设备列表（双击自动填入设备码）：", AutoSize = true, BackColor = Color.Transparent };
            _onlinePeersBox = new ListBox { BorderStyle = BorderStyle.FixedSingle };
            _onlinePeersBox.DoubleClick += (s, e) =>
            {
                string sel = Convert.ToString(_onlinePeersBox.SelectedItem);
                if (!string.IsNullOrEmpty(sel) && sel.Contains("|")) _targetIdBox.Text = sel.Split('|')[0].Trim();
            };
            _cardCtrl.Controls.AddRange(new Control[] { _demoBtn, _loopBtn, _lblCtrlId, _targetIdBox, _lblCtrlPass, _targetPassBox, _dialBtn, _lblCtrlBaton, _batonInputBox, _claimBtn, _lblCtrlList, _onlinePeersBox });
            _pages[0].Controls.AddRange(new Control[] { _cardHost, _cardCtrl });

            // TAB 1: LAN Direct + WOL + Ultra File
            _cardLan = MakeCard("局域网免服务器直连", "UDP 8788 自动发现 -> TCP 8789 原生直连");
            _lanPeersBox = new ListBox { BorderStyle = BorderStyle.FixedSingle };
            _lanConnBtn = MakeBtn("选定局域网设备直接 TCP 远控", GlassBtnKind.Primary);
            _lanConnBtn.Click += (s, e) => ConnectLanDirectSelected();
            _cardLan.Controls.AddRange(new Control[] { _lanPeersBox, _lanConnBtn });

            _cardWol = MakeCard("Wake-on-LAN 远程唤醒", "发送 102 字节局域网幻数包唤醒离线主机");
            _wolNameBox = new TextBox { Text = "主力电脑", BorderStyle = BorderStyle.FixedSingle };
            _wolMacBox = new TextBox { Text = "AA:BB:CC:11:22:33", BorderStyle = BorderStyle.FixedSingle };
            _wolAddBtn = MakeBtn("保存并唤醒");
            _wolBox = new ListBox { BorderStyle = BorderStyle.FixedSingle };
            _wolAddBtn.Click += (s, e) =>
            {
                try
                {
                    NetTools.SendWol(_wolMacBox.Text.Trim(), "255.255.255.255");
                    _cfg.WolDevices.Add(new Dictionary<string, object> { { "name", _wolNameBox.Text.Trim() }, { "mac", _wolMacBox.Text.Trim() } });
                    _cfg.Save(_baseDir);
                    RefreshWolList();
                    MessageBox.Show("已发送 WOL 唤醒包！", "WOL");
                }
                catch (Exception ex) { MessageBox.Show("唤醒失败：" + ex.Message); }
            };
            _cardWol.Controls.AddRange(new Control[] { _wolNameBox, _wolMacBox, _wolAddBtn, _wolBox });

            _cardUf = MakeCard("Ultra File（超级文件）远控传输集成", "兼容 ultra-file-v1 12 位配对码与 SHA-256 分片校验");
            _ufInfoLbl = new Label
            {
                Text = "远控桌面窗口可直接拖入任意文件 P2P 发送到远端 Downloads\\WaterTubeRemote。\r\n跨公网或手机互传可一键打开 Ultra File（已更名 ultra-file）网页直传：",
                BackColor = Color.Transparent
            };
            _ufWebBtn = MakeBtn("打开 Ultra File（超级文件）网页直传", GlassBtnKind.Primary);
            _ufWebBtn.Click += (s, e) => Process.Start("https://watertube-bilibili.github.io/ultra-file/");
            _ufOpenDlBtn = MakeBtn("打开本机收件目录");
            _ufOpenDlBtn.Click += (s, e) =>
            {
                string dl = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "WaterTubeRemote");
                Directory.CreateDirectory(dl);
                Process.Start("explorer.exe", dl);
            };
            _cardUf.Controls.AddRange(new Control[] { _ufInfoLbl, _ufWebBtn, _ufOpenDlBtn });
            _pages[1].Controls.AddRange(new Control[] { _cardLan, _cardWol, _cardUf });

            // TAB 2: Custom Signaling Server
            _cardSrv = MakeCard("公网自建信令服务器", "支持 ws:// 与 wss:// · 留空则进入纯局域网直连模式");
            _lblSrvUrl = new Label { Text = "信令 WebSocket 地址：", AutoSize = true, BackColor = Color.Transparent };
            _wsUrlBox = new TextBox { Text = _cfg.CustomWsUrl, BorderStyle = BorderStyle.FixedSingle };
            _lblSrvTok = new Label { Text = "访问 Token（可选）：", AutoSize = true, BackColor = Color.Transparent };
            _wsTokenBox = new TextBox { Text = _cfg.CustomToken, UseSystemPasswordChar = true, BorderStyle = BorderStyle.FixedSingle };
            _connWsBtn = MakeBtn("保存并重连信令", GlassBtnKind.Primary);
            _connWsBtn.Click += (s, e) => { _cfg.CustomWsUrl = _wsUrlBox.Text.Trim(); _cfg.CustomToken = _wsTokenBox.Text.Trim(); _cfg.Save(_baseDir); ConnectSignalingAsync(); };
            _pingBtn = MakeBtn("测试信令 RTT 延迟");
            _pingBtn.Click += (s, e) => { SendWsJson(new Dictionary<string, object> { { "type", "ping" }, { "ts", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() } }); };
            _srvHintLbl = new Label { Text = "提示：当公网信令暂不可达时，软件会自动使用局域网直连通道，绝不影响同网段远控。", BackColor = Color.Transparent };
            _cardSrv.Controls.AddRange(new Control[] { _lblSrvUrl, _wsUrlBox, _lblSrvTok, _wsTokenBox, _connWsBtn, _pingBtn, _srvHintLbl });
            _pages[2].Controls.Add(_cardSrv);

            // TAB 3: Security & Auto-Update
            _cardPerm = MakeCard("被控端安全授权策略", "细粒度控制远程键鼠、文件、终端与接力权限");
            _cbCtrl = new CheckBox { Text = "允许远程鼠标与键盘控制", Checked = _cfg.AllowControl, AutoSize = true, BackColor = Color.Transparent };
            _cbFile = new CheckBox { Text = "允许 P2P 双向文件传输", Checked = _cfg.AllowFiles, AutoSize = true, BackColor = Color.Transparent };
            _cbTerm = new CheckBox { Text = "允许远程终端 (PowerShell/CMD)", Checked = _cfg.AllowTerminal, AutoSize = true, BackColor = Color.Transparent };
            _cbRelay = new CheckBox { Text = "允许控制端发起接力远控交接 (A -> B -> C)", Checked = _cfg.AllowRelay, AutoSize = true, BackColor = Color.Transparent };
            _cbRest = new CheckBox { Text = "断开后自动恢复隐私屏与系统音量", Checked = _cfg.AutoRestore, AutoSize = true, BackColor = Color.Transparent };
            _cbAutoStart = new CheckBox { Text = "Windows 开机自启动", Checked = IsAutoStartEnabled(), AutoSize = true, BackColor = Color.Transparent };
            _cbCtrl.CheckedChanged += (s, e) => { _cfg.AllowControl = _cbCtrl.Checked; _cfg.Save(_baseDir); };
            _cbFile.CheckedChanged += (s, e) => { _cfg.AllowFiles = _cbFile.Checked; _cfg.Save(_baseDir); };
            _cbTerm.CheckedChanged += (s, e) => { _cfg.AllowTerminal = _cbTerm.Checked; _cfg.Save(_baseDir); };
            _cbRelay.CheckedChanged += (s, e) => { _cfg.AllowRelay = _cbRelay.Checked; _cfg.Save(_baseDir); SendWsJson(new Dictionary<string, object> { { "type", "update-host" }, { "allowRelay", _cfg.AllowRelay } }); };
            _cbRest.CheckedChanged += (s, e) => { _cfg.AutoRestore = _cbRest.Checked; _cfg.Save(_baseDir); };
            _cbAutoStart.CheckedChanged += (s, e) => SetAutoStart(_cbAutoStart.Checked);
            _cardPerm.Controls.AddRange(new Control[] { _cbCtrl, _cbFile, _cbTerm, _cbRelay, _cbRest, _cbAutoStart });

            _cardUpd = MakeCard("静默自动更新", "自动区分 Win7 与 Win64 包 · 绝不打断正在远控的你");
            _updateBadgeLbl = new Label { Text = "当前版本 v" + AppVersion + " · 待检查", BackColor = Color.Transparent };
            _updateBar = new ProgressBar { Visible = false };
            _checkUpdBtn = MakeBtn("检查更新");
            _checkUpdBtn.Click += (s, e) => CheckUpdateAsync();
            _dlUpdBtn = MakeBtn("后台下载新版", GlassBtnKind.Primary);
            _dlUpdBtn.Visible = false;
            _dlUpdBtn.Click += (s, e) => DownloadUpdateAsync();
            _applyUpdBtn = MakeBtn("静默覆盖并重启", GlassBtnKind.Primary);
            _applyUpdBtn.Visible = false;
            _applyUpdBtn.Click += (s, e) => ApplyUpdate();
            _cbAutoChk = new CheckBox { Text = "启动时静默检查更新", Checked = _cfg.AutoCheckUpdate, AutoSize = true, BackColor = Color.Transparent };
            _cbAutoDl = new CheckBox { Text = "发现新版后后台自动下载（需手动确认重启）", Checked = _cfg.AutoDownloadUpdate, AutoSize = true, BackColor = Color.Transparent };
            _cbAutoChk.CheckedChanged += (s, e) => { _cfg.AutoCheckUpdate = _cbAutoChk.Checked; _cfg.Save(_baseDir); };
            _cbAutoDl.CheckedChanged += (s, e) => { _cfg.AutoDownloadUpdate = _cbAutoDl.Checked; _cfg.Save(_baseDir); };
            _cardUpd.Controls.AddRange(new Control[] { _updateBadgeLbl, _updateBar, _checkUpdBtn, _dlUpdBtn, _applyUpdBtn, _cbAutoChk, _cbAutoDl });
            _pages[3].Controls.AddRange(new Control[] { _cardPerm, _cardUpd });

            RefreshWolList();
        }

        // Responsive Scaling & Reflow across 1120x720, Maximized & Fullscreen 1080p/4K!
        private void ReflowLayout()
        {
            if (_pages[0] == null || ClientSize.Width < 400 || ClientSize.Height < 300) return;
            SuspendLayout();

            int navH = 64;
            _navBar.Bounds = new Rectangle(0, 0, ClientSize.Width, navH);
            foreach (var pg in _pages)
            {
                pg.Bounds = new Rectangle(0, navH, ClientSize.Width, Math.Max(420, ClientSize.Height - navH));
            }

            int availW = ClientSize.Width;
            int availH = Math.Max(480, ClientSize.Height - navH);
            int maxW = Math.Min(1340, Math.Max(840, availW - 48));
            int ox = (availW - maxW) / 2;
            int stageH = Math.Min(availH - 44, 700);
            stageH = Math.Max(540, stageH);
            int topPad = Math.Max(16, (availH - stageH) / 2);
            int gap = Math.Max(18, Math.Min(28, availW / 55));

            float scale = Math.Max(1.0f, Math.Min(1.20f, availW / 1240f));
            foreach (var c in _allCards) c.SetHeaderFontScale(scale);

            Font bodyF = new Font("Microsoft YaHei UI", 9.5f * scale);
            Font boldF = new Font("Microsoft YaHei UI", 9.5f * scale, FontStyle.Bold);
            Font bigNumF = new Font("Consolas", 23f * scale, FontStyle.Bold);
            Font midNumF = new Font("Consolas", 18f * scale, FontStyle.Bold);
            Font inputF = new Font("Consolas", 10.5f * scale);

            int halfW = (maxW - gap) / 2;
            int headerOff = (int)(82 * scale);

            // Page 0: Connect & Relay
            _cardHost.Bounds = new Rectangle(ox, topPad, halfW, stageH);
            int hw = _cardHost.Width;
            int btnW = (int)(122 * scale), btnH = (int)(34 * scale);
            _lblHostCapId.Font = bodyF; _lblHostCapId.Location = new Point(22, headerOff + 4);
            _devIdLbl.Font = bigNumF; _devIdLbl.Bounds = new Rectangle(22, headerOff + (int)(28 * scale), hw - btnW - 56, (int)(44 * scale));
            _copyIdBtn.Font = boldF; _copyIdBtn.Bounds = new Rectangle(hw - btnW - 24, headerOff + (int)(32 * scale), btnW, btnH);

            int yPass = headerOff + (int)(92 * scale);
            _lblHostCapPass.Font = bodyF; _lblHostCapPass.Location = new Point(22, yPass);
            _passLbl.Font = midNumF; _passLbl.Bounds = new Rectangle(22, yPass + (int)(26 * scale), hw - btnW - 56, (int)(38 * scale));
            _refPassBtn.Font = boldF; _refPassBtn.Bounds = new Rectangle(hw - btnW - 24, yPass + (int)(26 * scale), btnW, btnH);

            int yUn = yPass + (int)(84 * scale);
            _lblHostCapUn.Font = bodyF; _lblHostCapUn.Location = new Point(22, yUn);
            _unattendedBox.Font = inputF; _unattendedBox.Bounds = new Rectangle(22, yUn + (int)(28 * scale), hw - btnW - 56, (int)(32 * scale));
            _saveUnBtn.Font = boldF; _saveUnBtn.Bounds = new Rectangle(hw - btnW - 24, yUn + (int)(26 * scale), btnW, btnH);

            int yShare = yUn + (int)(86 * scale);
            _shareBtn.Font = boldF; _shareBtn.Bounds = new Rectangle(22, yShare, hw - 46, (int)(44 * scale));
            _bridgeLbl.Font = new Font("Microsoft YaHei UI", 8.5f * scale);
            _bridgeLbl.Bounds = new Rectangle(22, yShare + (int)(56 * scale), hw - 46, (int)(48 * scale));

            _cardCtrl.Bounds = new Rectangle(ox + halfW + gap, topPad, halfW, stageH);
            int cw = _cardCtrl.Width;
            int miniW = (int)(112 * scale);
            _demoBtn.Font = new Font("Microsoft YaHei UI", 8.8f * scale, FontStyle.Bold); _demoBtn.Bounds = new Rectangle(cw - miniW * 2 - 32, 18, miniW, (int)(32 * scale));
            _loopBtn.Font = new Font("Microsoft YaHei UI", 8.8f * scale, FontStyle.Bold); _loopBtn.Bounds = new Rectangle(cw - miniW - 22, 18, miniW, (int)(32 * scale));

            int yCtrl = headerOff + 4;
            int idBoxW = (int)((cw - 58) * 0.56f);
            _lblCtrlId.Font = bodyF; _lblCtrlId.Location = new Point(22, yCtrl);
            _targetIdBox.Font = inputF; _targetIdBox.Bounds = new Rectangle(22, yCtrl + (int)(26 * scale), idBoxW, (int)(32 * scale));
            _lblCtrlPass.Font = bodyF; _lblCtrlPass.Location = new Point(22 + idBoxW + 14, yCtrl);
            _targetPassBox.Font = inputF; _targetPassBox.Bounds = new Rectangle(22 + idBoxW + 14, yCtrl + (int)(26 * scale), cw - idBoxW - 60, (int)(32 * scale));

            int yDial = yCtrl + (int)(74 * scale);
            _dialBtn.Font = boldF; _dialBtn.Bounds = new Rectangle(22, yDial, cw - 46, (int)(42 * scale));

            int yBat = yDial + (int)(58 * scale);
            _lblCtrlBaton.Font = bodyF; _lblCtrlBaton.Location = new Point(22, yBat);
            int claimW = (int)(136 * scale);
            _batonInputBox.Font = inputF; _batonInputBox.Bounds = new Rectangle(22, yBat + (int)(26 * scale), cw - claimW - 58, (int)(32 * scale));
            _claimBtn.Font = boldF; _claimBtn.Bounds = new Rectangle(cw - claimW - 24, yBat + (int)(24 * scale), claimW, btnH);

            int yList = yBat + (int)(74 * scale);
            _lblCtrlList.Font = bodyF; _lblCtrlList.Location = new Point(22, yList);
            _onlinePeersBox.Font = bodyF;
            _onlinePeersBox.Bounds = new Rectangle(22, yList + (int)(26 * scale), cw - 46, Math.Max(120, _cardCtrl.Height - yList - (int)(48 * scale)));

            // Page 1: LAN + WOL + Ultra File
            int topRowH = (int)(stageH * 0.56f);
            int botRowH = stageH - topRowH - gap;
            _cardLan.Bounds = new Rectangle(ox, topPad, halfW, topRowH);
            _lanPeersBox.Font = bodyF; _lanPeersBox.Bounds = new Rectangle(22, headerOff + 4, _cardLan.Width - 46, Math.Max(80, topRowH - headerOff - (int)(66 * scale)));
            _lanConnBtn.Font = boldF; _lanConnBtn.Bounds = new Rectangle(22, topRowH - (int)(54 * scale), _cardLan.Width - 46, (int)(38 * scale));

            _cardWol.Bounds = new Rectangle(ox + halfW + gap, topPad, halfW, topRowH);
            int ww = _cardWol.Width;
            int wBtn = (int)(122 * scale), wName = (int)((ww - wBtn - 68) * 0.42f);
            _wolNameBox.Font = bodyF; _wolNameBox.Bounds = new Rectangle(22, headerOff + 4, wName, (int)(32 * scale));
            _wolMacBox.Font = inputF; _wolMacBox.Bounds = new Rectangle(22 + wName + 10, headerOff + 4, ww - wName - wBtn - 72, (int)(32 * scale));
            _wolAddBtn.Font = boldF; _wolAddBtn.Bounds = new Rectangle(ww - wBtn - 24, headerOff + 2, wBtn, btnH);
            _wolBox.Font = bodyF; _wolBox.Bounds = new Rectangle(22, headerOff + (int)(46 * scale), ww - 46, Math.Max(80, topRowH - headerOff - (int)(66 * scale)));

            _cardUf.Bounds = new Rectangle(ox, topPad + topRowH + gap, maxW, botRowH);
            _ufInfoLbl.Font = bodyF; _ufInfoLbl.Bounds = new Rectangle(22, headerOff + 4, maxW - 46, (int)(52 * scale));
            _ufWebBtn.Font = boldF; _ufWebBtn.Bounds = new Rectangle(22, headerOff + (int)(64 * scale), (int)(296 * scale), (int)(40 * scale));
            _ufOpenDlBtn.Font = boldF; _ufOpenDlBtn.Bounds = new Rectangle(22 + (int)(312 * scale), headerOff + (int)(64 * scale), (int)(192 * scale), (int)(40 * scale));

            // Page 2: Custom Signaling Server
            _cardSrv.Bounds = new Rectangle(ox, topPad, maxW, Math.Min(stageH, (int)(360 * scale)));
            _lblSrvUrl.Font = bodyF; _lblSrvUrl.Location = new Point(22, headerOff + 6);
            _wsUrlBox.Font = inputF; _wsUrlBox.Bounds = new Rectangle(22, headerOff + (int)(34 * scale), Math.Min(760, maxW - 46), (int)(34 * scale));
            _lblSrvTok.Font = bodyF; _lblSrvTok.Location = new Point(22, headerOff + (int)(84 * scale));
            _wsTokenBox.Font = inputF; _wsTokenBox.Bounds = new Rectangle(22, headerOff + (int)(112 * scale), Math.Min(500, maxW - 46), (int)(34 * scale));
            _connWsBtn.Font = boldF; _connWsBtn.Bounds = new Rectangle(22, headerOff + (int)(164 * scale), (int)(190 * scale), (int)(40 * scale));
            _pingBtn.Font = boldF; _pingBtn.Bounds = new Rectangle(22 + (int)(206 * scale), headerOff + (int)(164 * scale), (int)(180 * scale), (int)(40 * scale));
            _srvHintLbl.Font = bodyF; _srvHintLbl.Bounds = new Rectangle(22, headerOff + (int)(222 * scale), maxW - 46, (int)(36 * scale));

            // Page 3: Security & Auto-Update
            _cardPerm.Bounds = new Rectangle(ox, topPad, halfW, stageH);
            CheckBox[] cbs = new[] { _cbCtrl, _cbFile, _cbTerm, _cbRelay, _cbRest, _cbAutoStart };
            for (int i = 0; i < cbs.Length; i++)
            {
                cbs[i].Font = bodyF;
                cbs[i].Location = new Point(22, headerOff + 8 + i * (int)(44 * scale));
            }

            _cardUpd.Bounds = new Rectangle(ox + halfW + gap, topPad, halfW, stageH);
            int uw = _cardUpd.Width;
            _updateBadgeLbl.Font = bodyF; _updateBadgeLbl.Bounds = new Rectangle(22, headerOff + 6, uw - 46, (int)(50 * scale));
            _updateBar.Bounds = new Rectangle(22, headerOff + (int)(62 * scale), uw - 46, (int)(18 * scale));
            int uBtnW = (int)(134 * scale);
            _checkUpdBtn.Font = boldF; _checkUpdBtn.Bounds = new Rectangle(22, headerOff + (int)(92 * scale), uBtnW, btnH + 2);
            _dlUpdBtn.Font = boldF; _dlUpdBtn.Bounds = new Rectangle(22 + uBtnW + 12, headerOff + (int)(92 * scale), uBtnW, btnH + 2);
            _applyUpdBtn.Font = boldF; _applyUpdBtn.Bounds = new Rectangle(22 + (uBtnW + 12) * 2, headerOff + (int)(92 * scale), uBtnW + 18, btnH + 2);
            _cbAutoChk.Font = bodyF; _cbAutoChk.Location = new Point(22, headerOff + (int)(152 * scale));
            _cbAutoDl.Font = bodyF; _cbAutoDl.Location = new Point(22, headerOff + (int)(196 * scale));

            ResumeLayout(true);
            Invalidate(true);
        }

        private void ApplyTheme()
        {
            bool dark = _cfg.Theme == "twilight";
            _navBar.Dark = dark;
            _navBar.Invalidate();
            foreach (var pg in _pages) { pg.Dark = dark; pg.Invalidate(); }
            BackColor = dark ? Color.FromArgb(9, 14, 28) : Color.FromArgb(241, 246, 255);
            ForeColor = dark ? Color.FromArgb(248, 250, 252) : Color.FromArgb(15, 23, 42);
            Color inputBg = dark ? Color.FromArgb(15, 23, 42) : Color.White;
            Color mutedFg = dark ? Color.FromArgb(148, 163, 184) : Color.FromArgb(71, 85, 105);

            foreach (var c in _allCards)
            {
                c.Dark = dark;
                foreach (Control child in c.Controls)
                {
                    if (child is Label)
                    {
                        child.ForeColor = (child == _bridgeLbl || child == _ufInfoLbl || child == _srvHintLbl) ? mutedFg : ForeColor;
                    }
                    else if (child is CheckBox)
                    {
                        child.ForeColor = ForeColor;
                    }
                    else if (child is TextBox || child is ListBox)
                    {
                        child.BackColor = inputBg;
                        child.ForeColor = ForeColor;
                    }
                }
                c.Invalidate();
            }
            foreach (var b in _allButtons)
            {
                b.Dark = dark;
                b.Invalidate();
            }
            Invalidate(true);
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
            if (string.IsNullOrEmpty(url))
            {
                _navBar.StatusText = "纯局域网直连";
                _navBar.StatusDotColor = Color.FromArgb(14, 165, 233);
                _navBar.Invalidate();
                return;
            }
            if (!string.IsNullOrEmpty(_cfg.CustomToken))
            {
                url += (url.Contains("?") ? "&" : "?") + "token=" + Uri.EscapeDataString(_cfg.CustomToken);
            }
            _navBar.StatusText = "正在连接信令…";
            _navBar.StatusDotColor = Color.FromArgb(245, 158, 11);
            _navBar.Invalidate();

            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    _ws.OnOpen -= HandleWsOpen; _ws.OnOpen += HandleWsOpen;
                    _ws.OnMessage -= HandleWsMessage; _ws.OnMessage += HandleWsMessage;
                    _ws.OnClose -= HandleWsClose; _ws.OnClose += HandleWsClose;
                    _ws.Connect(url);
                }
                catch
                {
                    if (!IsDisposed) BeginInvoke((Action)(() =>
                    {
                        _navBar.StatusText = "局域网直连就绪";
                        _navBar.StatusDotColor = Color.FromArgb(14, 165, 233);
                        _navBar.Invalidate();
                    }));
                }
            });
        }

        private void HandleWsOpen()
        {
            if (!IsDisposed) BeginInvoke((Action)(() =>
            {
                _navBar.StatusText = "公网信令在线";
                _navBar.StatusDotColor = Color.FromArgb(14, 218, 48);
                _navBar.Invalidate();
            }));
        }

        private void HandleWsClose(string reason)
        {
            if (!IsDisposed) BeginInvoke((Action)(() =>
            {
                _navBar.StatusText = "局域网直连就绪";
                _navBar.StatusDotColor = Color.FromArgb(14, 165, 233);
                _navBar.Invalidate();
            }));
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
                MessageBox.Show("公网信令暂未就绪，请切到「局域网 · 超级文件」使用同网段免服务器直连，或在「自建服务器」配置可用信令节点。", "提示");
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

        // Direct LAN UDP 8788 discovery + Direct TCP 8789 P2P server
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
            string cmd = "timeout /t 2 /nobreak >nul & \"" + _downloadedInstaller + "\" --silent --shortcuts --dir=\"" + _baseDir + "\" & start \"\" \"" + launcher + "\"";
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
        private static EventWaitHandle _wakeEvent;

        [STAThread]
        static int Main(string[] args)
        {
            Win32Native.EnableTlsForWin7();
            try { Win32Native.SetProcessDPIAware(); } catch { }

            string previewDir = null;
            foreach (var a in args)
            {
                if (a == "--self-test")
                {
                    var mons = NativeHostEngine.GetMonitorsList();
                    int sem = NetTools.CompareSemver("1.2.0", "1.1.0");
                    Console.WriteLine("NATIVE_SELF_TEST_OK monitors=" + mons.Count + " semver=" + sem + " os=" + Environment.OSVersion.Version);
                    return (mons.Count >= 1 && sem > 0) ? 0 : 1;
                }
                if (a.StartsWith("--render-preview=", StringComparison.OrdinalIgnoreCase))
                {
                    previewDir = a.Substring("--render-preview=".Length).Trim('"');
                }
            }

            if (!string.IsNullOrEmpty(previewDir))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var f = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory))
                {
                    f.RenderPreviewSnapshots(previewDir);
                }
                return 0;
            }

            bool createdNew;
            _mutex = new Mutex(true, "WaterTubeRemote_PureNative_v12", out createdNew);
            if (!createdNew)
            {
                // Wake existing instance window to foreground cleanly
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting("WaterTubeRemote_WakeEvent_v12"))
                    {
                        ev.Set();
                    }
                }
                catch
                {
                    MessageBox.Show("WaterTube Remote 已在后台运行，请在右下角系统托盘双击图标打开。", "WaterTube Remote", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                return 0;
            }

            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "WaterTubeRemote_WakeEvent_v12");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            var mainForm = new WaterTubeMainForm(baseDir);

            var wakeThread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        _wakeEvent.WaitOne();
                        if (!mainForm.IsDisposed && mainForm.IsHandleCreated)
                        {
                            mainForm.BeginInvoke((Action)(() => mainForm.RestoreFromTray()));
                        }
                    }
                    catch { break; }
                }
            });
            wakeThread.IsBackground = true;
            wakeThread.Start();

            Application.Run(mainForm);
            GC.KeepAlive(_mutex);
            GC.KeepAlive(_wakeEvent);
            return 0;
        }
    }
}
