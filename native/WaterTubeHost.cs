using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace WaterTubeHost
{
    static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll")]
        public static extern int GetSystemMetrics(int nIndex);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();

        [DllImport("user32.dll")]
        public static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        public const int SM_XVIRTUALSCREEN = 76;
        public const int SM_YVIRTUALSCREEN = 77;
        public const int SM_CXVIRTUALSCREEN = 78;
        public const int SM_CYVIRTUALSCREEN = 79;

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
        public const uint MOUSEEVENTF_HWHEEL = 0x1000;
        public const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        public const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

        public const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        public const uint KEYEVENTF_KEYUP = 0x0002;

        public const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;
        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOOLWINDOW = 0x00000080;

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
    }

    // CoreAudio COM interfaces for deterministic master mute control
    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumeratorCom { }

    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        int NotImpl1();
        [PreserveSig]
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppDevice);
    }

    [Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        [PreserveSig]
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioEndpointVolume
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
        [PreserveSig]
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        [PreserveSig]
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    class PrivacyForm : Form
    {
        private readonly Action _onDismiss;

        public PrivacyForm(Rectangle bounds, Action onDismiss)
        {
            _onDismiss = onDismiss;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(8, 12, 24);
            KeyPreview = true;

            var card = new Panel
            {
                Size = new Size(460, 190),
                BackColor = Color.FromArgb(16, 26, 48)
            };
            card.Location = new Point((bounds.Width - card.Width) / 2, (bounds.Height - card.Height) / 2);

            var title = new Label
            {
                Text = "WaterTube Remote · 远控隐私遮罩已开启",
                ForeColor = Color.FromArgb(241, 245, 249),
                Font = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 64
            };
            var hint = new Label
            {
                Text = "当前桌面画面仅对远端授权控制方可见。按 Esc 或 Ctrl+Alt+P 可随时退出。",
                ForeColor = Color.FromArgb(158, 176, 204),
                Font = new Font("Microsoft YaHei UI", 9.5f),
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleCenter,
                Dock = DockStyle.Top,
                Height = 46
            };
            var btn = new Button
            {
                Text = "退出隐私遮罩",
                ForeColor = Color.White,
                BackColor = Color.FromArgb(0, 122, 255),
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold),
                Size = new Size(164, 38),
                Location = new Point((card.Width - 164) / 2, 126),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (s, e) => _onDismiss();

            card.Controls.Add(btn);
            card.Controls.Add(hint);
            card.Controls.Add(title);
            Controls.Add(card);

            KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Escape)
                {
                    _onDismiss();
                }
            };
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { NativeMethods.SetWindowDisplayAffinity(Handle, NativeMethods.WDA_EXCLUDEFROMCAPTURE); } catch { }
            try { NativeMethods.RegisterHotKey(Handle, 9001, 0x0002 | 0x0001, (uint)Keys.P); } catch { }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            try { NativeMethods.UnregisterHotKey(Handle, 9001); } catch { }
            base.OnHandleDestroyed(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == 9001)
            {
                _onDismiss();
            }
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

    class AnnotationForm : Form
    {
        private readonly List<AnnotationStroke> _strokes = new List<AnnotationStroke>();
        private readonly System.Windows.Forms.Timer _timer;

        public AnnotationForm(Rectangle bounds)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = bounds;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(1, 2, 3);
            TransparencyKey = BackColor;
            DoubleBuffered = true;

            _timer = new System.Windows.Forms.Timer { Interval = 120 };
            _timer.Tick += (s, e) =>
            {
                var now = DateTime.UtcNow;
                int removed = _strokes.RemoveAll(st => st.Laser && (now - st.CreatedAt).TotalMilliseconds > 1600);
                if (removed > 0) Invalidate();
            };
            _timer.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int ex = NativeMethods.GetWindowLong(Handle, NativeMethods.GWL_EXSTYLE);
            NativeMethods.SetWindowLong(Handle, NativeMethods.GWL_EXSTYLE, ex | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_TOOLWINDOW);
        }

        public void AddStroke(AnnotationStroke stroke)
        {
            _strokes.Add(stroke);
            if (_strokes.Count > 150) _strokes.RemoveAt(0);
            Invalidate();
        }

        public void ClearAll()
        {
            _strokes.Clear();
            Invalidate();
        }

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
                    pen.LineJoin = LineJoin.Round;
                    var pts = new PointF[st.Points.Count];
                    for (int i = 0; i < st.Points.Count; i++)
                    {
                        pts[i] = new PointF(st.Points[i].X * Width, st.Points[i].Y * Height);
                    }
                    e.Graphics.DrawLines(pen, pts);
                }
            }
        }
    }

    class HostBridgeForm : Form
    {
        private PrivacyForm _privacyForm;
        private AnnotationForm _annotationForm;

        public HostBridgeForm()
        {
            ShowInTaskbar = false;
            FormBorderStyle = FormBorderStyle.None;
            Size = new Size(0, 0);
            Opacity = 0;
        }

        protected override void SetVisibleCore(bool value)
        {
            if (!IsHandleCreated) CreateHandle();
            base.SetVisibleCore(false);
        }

        public void SetPrivacy(bool enable, int monitorIndex)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => SetPrivacy(enable, monitorIndex))); return; }
            if (_privacyForm != null)
            {
                _privacyForm.Close();
                _privacyForm.Dispose();
                _privacyForm = null;
            }
            if (enable)
            {
                var screens = Screen.AllScreens;
                var scr = (monitorIndex >= 0 && monitorIndex < screens.Length) ? screens[monitorIndex] : Screen.PrimaryScreen;
                _privacyForm = new PrivacyForm(scr.Bounds, () => SetPrivacy(false, monitorIndex));
                _privacyForm.Show();
            }
        }

        public void HandleAnnotate(string action, List<PointF> points, Color color, float width, bool laser, int monitorIndex)
        {
            if (InvokeRequired) { BeginInvoke((Action)(() => HandleAnnotate(action, points, color, width, laser, monitorIndex))); return; }
            if (action == "clear")
            {
                if (_annotationForm != null) _annotationForm.ClearAll();
                return;
            }
            if (_annotationForm == null || _annotationForm.IsDisposed)
            {
                var screens = Screen.AllScreens;
                var scr = (monitorIndex >= 0 && monitorIndex < screens.Length) ? screens[monitorIndex] : Screen.PrimaryScreen;
                _annotationForm = new AnnotationForm(scr.Bounds);
                _annotationForm.Show();
            }
            if (points != null && points.Count >= 2)
            {
                _annotationForm.AddStroke(new AnnotationStroke
                {
                    Points = points,
                    StrokeColor = color,
                    Width = width,
                    Laser = laser
                });
            }
        }
    }

    static class Program
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
        private static readonly object StdoutLock = new object();
        private static HostBridgeForm _uiForm;

        [STAThread]
        static void Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            _uiForm = new HostBridgeForm();

            var readerThread = new Thread(ReadStdinLoop) { IsBackground = true };
            readerThread.Start();

            Application.Run(_uiForm);
        }

        static void WriteJson(object obj)
        {
            lock (StdoutLock)
            {
                Console.Out.WriteLine(Json.Serialize(obj));
                Console.Out.Flush();
            }
        }

        static void ReadStdinLoop()
        {
            try
            {
                string line;
                while ((line = Console.In.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0) continue;
                    try
                    {
                        var cmd = Json.Deserialize<Dictionary<string, object>>(line);
                        if (cmd != null) Dispatch(cmd);
                    }
                    catch (Exception ex)
                    {
                        WriteJson(new Dictionary<string, object> { { "ok", false }, { "error", ex.Message } });
                    }
                }
            }
            catch { }
            try { _uiForm.BeginInvoke((Action)(() => Application.Exit())); } catch { }
        }

        static int GetInt(Dictionary<string, object> d, string k, int def)
        {
            if (!d.ContainsKey(k) || d[k] == null) return def;
            return Convert.ToInt32(d[k]);
        }

        static double GetDouble(Dictionary<string, object> d, string k, double def)
        {
            if (!d.ContainsKey(k) || d[k] == null) return def;
            return Convert.ToDouble(d[k]);
        }

        static string GetStr(Dictionary<string, object> d, string k, string def)
        {
            if (!d.ContainsKey(k) || d[k] == null) return def;
            return Convert.ToString(d[k]);
        }

        static bool GetBool(Dictionary<string, object> d, string k, bool def)
        {
            if (!d.ContainsKey(k) || d[k] == null) return def;
            return Convert.ToBoolean(d[k]);
        }

        static void Dispatch(Dictionary<string, object> cmd)
        {
            string type = GetStr(cmd, "type", "");
            object reqId = cmd.ContainsKey("id") ? cmd["id"] : null;

            switch (type)
            {
                case "monitors":
                    var screens = Screen.AllScreens;
                    var list = new List<Dictionary<string, object>>();
                    for (int i = 0; i < screens.Length; i++)
                    {
                        var b = screens[i].Bounds;
                        list.Add(new Dictionary<string, object>
                        {
                            { "index", i },
                            { "name", screens[i].DeviceName },
                            { "x", b.X },
                            { "y", b.Y },
                            { "width", b.Width },
                            { "height", b.Height },
                            { "primary", screens[i].Primary }
                        });
                    }
                    if (reqId != null)
                        WriteJson(new Dictionary<string, object> { { "ok", true }, { "id", reqId }, { "monitors", list } });
                    break;

                case "move":
                    MoveToNormalized(GetDouble(cmd, "x", 0.5), GetDouble(cmd, "y", 0.5), GetInt(cmd, "monitor", 0));
                    break;

                case "mouse":
                    MoveToNormalized(GetDouble(cmd, "x", -1), GetDouble(cmd, "y", -1), GetInt(cmd, "monitor", 0));
                    DoMouseButton(GetStr(cmd, "button", "left"), GetStr(cmd, "action", "click"));
                    break;

                case "wheel":
                    DoWheel(GetInt(cmd, "dx", 0), GetInt(cmd, "dy", 0));
                    break;

                case "key":
                    DoKey((ushort)GetInt(cmd, "vk", 0), GetStr(cmd, "action", "down") == "up");
                    break;

                case "combo":
                    DoCombo(GetStr(cmd, "name", ""));
                    break;

                case "releaseAll":
                    ReleaseAllModifiers();
                    break;

                case "mute":
                    bool muted = SetSystemMute(GetBool(cmd, "enable", false));
                    if (reqId != null)
                        WriteJson(new Dictionary<string, object> { { "ok", true }, { "id", reqId }, { "muted", muted } });
                    break;

                case "privacy":
                    _uiForm.SetPrivacy(GetBool(cmd, "enable", false), GetInt(cmd, "monitor", 0));
                    if (reqId != null)
                        WriteJson(new Dictionary<string, object> { { "ok", true }, { "id", reqId } });
                    break;

                case "annotate":
                    string act = GetStr(cmd, "action", "stroke");
                    int mon = GetInt(cmd, "monitor", 0);
                    Color col = ColorTranslator.FromHtml(GetStr(cmd, "color", "#007AFF"));
                    float w = (float)GetDouble(cmd, "width", 4.0);
                    bool laser = GetBool(cmd, "laser", false);
                    var pts = new List<PointF>();
                    var arr = cmd.ContainsKey("points") ? cmd["points"] as System.Collections.ArrayList : null;
                    if (arr != null)
                    {
                        foreach (var item in arr)
                        {
                            var pt = item as Dictionary<string, object>;
                            if (pt != null) pts.Add(new PointF((float)GetDouble(pt, "x", 0), (float)GetDouble(pt, "y", 0)));
                        }
                    }
                    _uiForm.HandleAnnotate(act, pts, col, w, laser, mon);
                    break;

                case "ping":
                    WriteJson(new Dictionary<string, object> { { "ok", true }, { "id", reqId }, { "pong", true } });
                    break;
            }
        }

        static void MoveToNormalized(double nx, double ny, int monitorIndex)
        {
            if (nx < 0 || ny < 0) return;
            nx = Math.Max(0.0, Math.Min(1.0, nx));
            ny = Math.Max(0.0, Math.Min(1.0, ny));

            var screens = Screen.AllScreens;
            var scr = (monitorIndex >= 0 && monitorIndex < screens.Length) ? screens[monitorIndex] : Screen.PrimaryScreen;
            double px = scr.Bounds.X + nx * Math.Max(1, scr.Bounds.Width - 1);
            double py = scr.Bounds.Y + ny * Math.Max(1, scr.Bounds.Height - 1);

            int vx = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
            int vy = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);
            int vw = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN));
            int vh = Math.Max(1, NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN));

            int absX = (int)Math.Round(((px - vx) * 65535.0) / Math.Max(1, vw - 1));
            int absY = (int)Math.Round(((py - vy) * 65535.0) / Math.Max(1, vh - 1));

            var input = new NativeMethods.INPUT[1];
            input[0].type = NativeMethods.INPUT_MOUSE;
            input[0].U.mi.dx = absX;
            input[0].U.mi.dy = absY;
            input[0].U.mi.dwFlags = NativeMethods.MOUSEEVENTF_MOVE | NativeMethods.MOUSEEVENTF_ABSOLUTE | NativeMethods.MOUSEEVENTF_VIRTUALDESK;
            NativeMethods.SendInput(1, input, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        static void DoMouseButton(string button, string action)
        {
            uint downFlag = NativeMethods.MOUSEEVENTF_LEFTDOWN;
            uint upFlag = NativeMethods.MOUSEEVENTF_LEFTUP;
            if (button == "right") { downFlag = NativeMethods.MOUSEEVENTF_RIGHTDOWN; upFlag = NativeMethods.MOUSEEVENTF_RIGHTUP; }
            else if (button == "middle") { downFlag = NativeMethods.MOUSEEVENTF_MIDDLEDOWN; upFlag = NativeMethods.MOUSEEVENTF_MIDDLEUP; }

            var list = new List<NativeMethods.INPUT>();
            Action<uint> addFlag = (f) =>
            {
                var inp = new NativeMethods.INPUT { type = NativeMethods.INPUT_MOUSE };
                inp.U.mi.dwFlags = f;
                list.Add(inp);
            };

            if (action == "down") addFlag(downFlag);
            else if (action == "up") addFlag(upFlag);
            else if (action == "dblclick") { addFlag(downFlag); addFlag(upFlag); addFlag(downFlag); addFlag(upFlag); }
            else { addFlag(downFlag); addFlag(upFlag); }

            NativeMethods.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        static void DoWheel(int dx, int dy)
        {
            var list = new List<NativeMethods.INPUT>();
            if (dy != 0)
            {
                var inp = new NativeMethods.INPUT { type = NativeMethods.INPUT_MOUSE };
                inp.U.mi.dwFlags = NativeMethods.MOUSEEVENTF_WHEEL;
                inp.U.mi.mouseData = unchecked((uint)dy);
                list.Add(inp);
            }
            if (dx != 0)
            {
                var inp = new NativeMethods.INPUT { type = NativeMethods.INPUT_MOUSE };
                inp.U.mi.dwFlags = NativeMethods.MOUSEEVENTF_HWHEEL;
                inp.U.mi.mouseData = unchecked((uint)dx);
                list.Add(inp);
            }
            if (list.Count > 0)
                NativeMethods.SendInput((uint)list.Count, list.ToArray(), Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        static bool IsExtendedKey(ushort vk)
        {
            return (vk >= 0x21 && vk <= 0x2E) || vk == 0x5B || vk == 0x5C || vk == 0x6F || vk == 0xA3 || vk == 0xA5;
        }

        static void DoKey(ushort vk, bool keyUp)
        {
            if (vk == 0) return;
            var inp = new NativeMethods.INPUT { type = NativeMethods.INPUT_KEYBOARD };
            inp.U.ki.wVk = vk;
            uint flags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0;
            if (IsExtendedKey(vk)) flags |= NativeMethods.KEYEVENTF_EXTENDEDKEY;
            inp.U.ki.dwFlags = flags;
            NativeMethods.SendInput(1, new[] { inp }, Marshal.SizeOf(typeof(NativeMethods.INPUT)));
        }

        static void DoCombo(string name)
        {
            if (name == "showDesktop")
            {
                DoKey(0x5B, false); DoKey(0x44, false); DoKey(0x44, true); DoKey(0x5B, true);
            }
            else if (name == "altTab")
            {
                DoKey(0x12, false); DoKey(0x09, false); DoKey(0x09, true); DoKey(0x12, true);
            }
            else if (name == "taskMgr")
            {
                DoKey(0x11, false); DoKey(0x10, false); DoKey(0x1B, false);
                DoKey(0x1B, true); DoKey(0x10, true); DoKey(0x11, true);
            }
            else if (name == "lock")
            {
                NativeMethods.LockWorkStation();
            }
        }

        static void ReleaseAllModifiers()
        {
            ushort[] mods = { 0x10, 0xA0, 0xA1, 0x11, 0xA2, 0xA3, 0x12, 0xA4, 0xA5, 0x5B, 0x5C };
            foreach (var vk in mods) DoKey(vk, true);
        }

        static bool SetSystemMute(bool enable)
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
    }
}
