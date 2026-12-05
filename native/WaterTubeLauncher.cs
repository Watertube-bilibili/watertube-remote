using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace WaterTubeLauncher
{
    static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
    }

    class TrayAppContext : ApplicationContext
    {
        private readonly string _baseDir;
        private readonly string _dataDir;
        private readonly string _logPath;
        private readonly NotifyIcon _tray;
        private readonly ToolStripMenuItem _startupItem;
        private Process _nodeProc;
        private int _port = 8787;
        private bool _ownsServer = false;

        public TrayAppContext(string baseDir)
        {
            _baseDir = baseDir;
            _dataDir = Path.Combine(_baseDir, "data");
            Directory.CreateDirectory(_dataDir);
            _logPath = Path.Combine(_dataDir, "server.log");

            Icon appIcon = SystemIcons.Application;
            string icoPath = Path.Combine(_baseDir, "assets", "icon.ico");
            if (File.Exists(icoPath))
            {
                try { appIcon = new Icon(icoPath); } catch { }
            }

            var menu = new ContextMenuStrip();
            var openItem = new ToolStripMenuItem("打开主界面");
            openItem.Font = new Font(openItem.Font, FontStyle.Bold);
            openItem.Click += (s, e) => OpenAppWindow();

            var copyItem = new ToolStripMenuItem("复制本地访问地址");
            copyItem.Click += (s, e) =>
            {
                try { Clipboard.SetText("http://127.0.0.1:" + _port + "/"); } catch { }
            };

            _startupItem = new ToolStripMenuItem("开机自启动");
            _startupItem.Checked = IsAutoStartEnabled();
            _startupItem.Click += (s, e) => ToggleAutoStart();

            var updateItem = new ToolStripMenuItem("检查更新");
            updateItem.Click += (s, e) => OpenAppWindow("#update");

            var logItem = new ToolStripMenuItem("打开运行日志");
            logItem.Click += (s, e) =>
            {
                if (File.Exists(_logPath)) Process.Start("notepad.exe", _logPath);
            };

            var exitItem = new ToolStripMenuItem("退出 WaterTube Remote");
            exitItem.Click += (s, e) => ExitGracefully();

            menu.Items.Add(openItem);
            menu.Items.Add(copyItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(_startupItem);
            menu.Items.Add(updateItem);
            menu.Items.Add(logItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _tray = new NotifyIcon
            {
                Icon = appIcon,
                Text = "WaterTube Remote",
                ContextMenuStrip = menu,
                Visible = true
            };
            _tray.DoubleClick += (s, e) => OpenAppWindow();

            StartOrAttachServerAndOpen();
        }

        private void StartOrAttachServerAndOpen()
        {
            int existingPort = FindExistingWaterTubePort();
            if (existingPort > 0)
            {
                _port = existingPort;
                _ownsServer = false;
                WriteActivePort(_port);
                OpenAppWindow();
                return;
            }

            string nodeExe = FindNodeExe();
            if (nodeExe == null)
            {
                MessageBox.Show(
                    "未检测到 Node.js（需要 Node.js >= 20）。\n安装 Node.js 后重新打开 WaterTube Remote 即可。",
                    "WaterTube Remote",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
                ExitGracefully();
                return;
            }

            string serverScript = Path.Combine(_baseDir, "server", "signaling-server.js");
            if (!File.Exists(serverScript))
            {
                MessageBox.Show("找不到服务端文件：" + serverScript, "WaterTube Remote", MessageBoxButtons.OK, MessageBoxIcon.Error);
                ExitGracefully();
                return;
            }

            _port = PickFreePort(8787);
            WriteActivePort(_port);

            try { File.WriteAllText(_logPath, "[" + DateTime.Now.ToString("s") + "] Starting on port " + _port + Environment.NewLine, Encoding.UTF8); } catch { }

            var psi = new ProcessStartInfo
            {
                FileName = nodeExe,
                Arguments = "\"" + serverScript + "\"",
                WorkingDirectory = _baseDir,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.EnvironmentVariables["PORT"] = _port.ToString();

            _nodeProc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            _nodeProc.OutputDataReceived += (s, e) => AppendLog(e.Data);
            _nodeProc.ErrorDataReceived += (s, e) => AppendLog(e.Data);
            _nodeProc.Start();
            _nodeProc.BeginOutputReadLine();
            _nodeProc.BeginErrorReadLine();
            _ownsServer = true;

            // Wait until http://127.0.0.1:<port>/api/info responds HTTP 200 before opening window
            bool ready = WaitUntilServerReady(_port, 8000);
            if (!ready)
            {
                MessageBox.Show(
                    "本地服务启动超时（端口 " + _port + "）。\n可右键托盘图标打开运行日志排查。",
                    "WaterTube Remote",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error
                );
                ExitGracefully();
                return;
            }

            _tray.Text = "WaterTube Remote · 运行中 (:" + _port + ")";
            OpenAppWindow();
        }

        private void AppendLog(string line)
        {
            if (string.IsNullOrEmpty(line)) return;
            try
            {
                lock (_logPath)
                {
                    File.AppendAllText(_logPath, line + Environment.NewLine, Encoding.UTF8);
                }
            }
            catch { }
        }

        private void WriteActivePort(int port)
        {
            try { File.WriteAllText(Path.Combine(_dataDir, "active-port.txt"), port.ToString()); } catch { }
        }

        public static int FindExistingWaterTubePort()
        {
            for (int p = 8787; p <= 8795; p++)
            {
                if (ProbeApiInfo(p, 250)) return p;
            }
            return 0;
        }

        private static bool WaitUntilServerReady(int port, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                if (ProbeApiInfo(port, 400)) return true;
                Thread.Sleep(150);
            }
            return false;
        }

        private static bool ProbeApiInfo(int port, int timeoutMs)
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + port + "/api/info");
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream()))
                {
                    string body = sr.ReadToEnd();
                    return resp.StatusCode == HttpStatusCode.OK && body.Contains("WaterTube Remote");
                }
            }
            catch
            {
                return false;
            }
        }

        private static int PickFreePort(int startPort)
        {
            for (int p = startPort; p < startPort + 30; p++)
            {
                TcpListener l = null;
                try
                {
                    l = new TcpListener(IPAddress.Loopback, p);
                    l.Start();
                    l.Stop();
                    return p;
                }
                catch
                {
                    if (l != null) try { l.Stop(); } catch { }
                }
            }
            return startPort;
        }

        public void OpenAppWindow()
        {
            OpenBrowserWindow(_baseDir, _port, "");
        }

        public void OpenAppWindow(string hash)
        {
            OpenBrowserWindow(_baseDir, _port, hash);
        }

        public static void OpenBrowserWindow(string baseDir, int port, string hash = "")
        {
            string url = "http://127.0.0.1:" + port + "/?mode=desktop" + (hash ?? "");
            string browser = FindAppBrowser();
            if (browser != null)
            {
                string profile = Path.Combine(baseDir, "data", "webview");
                Directory.CreateDirectory(profile);
                Process.Start(new ProcessStartInfo
                {
                    FileName = browser,
                    Arguments = "--app=\"" + url + "\" --user-data-dir=\"" + profile + "\" --window-size=1260,820 --no-first-run --no-default-browser-check",
                    UseShellExecute = false
                });
            }
            else
            {
                Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            }
        }

        private static string FindAppBrowser()
        {
            string[] candidates = {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"
            };
            foreach (var c in candidates)
            {
                if (File.Exists(c)) return c;
            }
            return null;
        }

        private static string FindNodeExe()
        {
            string[] known = {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe"),
                @"D:\nodejs\node.exe",
                @"C:\nodejs\node.exe"
            };
            foreach (var k in known)
            {
                if (File.Exists(k)) return k;
            }
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (var dir in pathEnv.Split(';'))
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), "node.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            return null;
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

        private void ToggleAutoStart()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null) return;
                    if (_startupItem.Checked)
                    {
                        key.DeleteValue("WaterTubeRemote", false);
                        _startupItem.Checked = false;
                    }
                    else
                    {
                        key.SetValue("WaterTubeRemote", "\"" + Application.ExecutablePath + "\"");
                        _startupItem.Checked = true;
                    }
                }
            }
            catch { }
        }

        private void ExitGracefully()
        {
            _tray.Visible = false;
            _tray.Dispose();
            if (_ownsServer && _nodeProc != null && !_nodeProc.HasExited)
            {
                try { _nodeProc.Kill(); } catch { }
            }
            Application.Exit();
        }
    }

    static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        static void Main()
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            bool createdNew;
            _mutex = new Mutex(true, "WaterTubeRemote_SingleInstance_v1", out createdNew);
            if (!createdNew)
            {
                int port = 8787;
                try
                {
                    string pFile = Path.Combine(baseDir, "data", "active-port.txt");
                    if (File.Exists(pFile)) int.TryParse(File.ReadAllText(pFile).Trim(), out port);
                }
                catch { }
                int live = TrayAppContext.FindExistingWaterTubePort();
                if (live > 0) port = live;
                TrayAppContext.OpenBrowserWindow(baseDir, port);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new TrayAppContext(baseDir));
            GC.KeepAlive(_mutex);
        }
    }
}
