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
    static class Program
    {
        private static Mutex _mutex;
        private static EventWaitHandle _wakeEvent;

        [STAThread]
        static int Main(string[] args)
        {
            ServicePointManager.UseNagleAlgorithm = false;
            ServicePointManager.DefaultConnectionLimit = 16;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            try { Win32Native.SetProcessDPIAware(); } catch { }

            string previewDir = null;
            foreach (var a in args)
            {
                if (a == "--check-server")
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    using (var form=new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory,false,true))
                    {
                        try {return form.CheckSavedServer();}
                        finally {form.Close();}
                    }
                }
                if (a == "--self-test")
                {
                    var mons = NativeHostEngine.GetMonitorsList();
                    int sem = NetTools.CompareSemver("1.3.0", "1.2.0");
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
                using (var f = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory, true))
                {
                    f.RenderPreviewSnapshots(previewDir);
                    LanStreamWindow.Render(previewDir);
                }
                return 0;
            }

            bool createdNew;
            _mutex = new Mutex(true, "WaterTubeRemote_PureNative_v13", out createdNew);
            if (!createdNew)
            {
                // Wake existing instance window to foreground cleanly
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting("WaterTubeRemote_WakeEvent_v13"))
                    {
                        ev.Set();
                    }
                }
                catch
                {
                    Application.EnableVisualStyles();
                    SheetDialog.Confirm(null,"水管远控已在运行","请点击任务栏右侧的水管远控托盘图标，打开主窗口。","知道了",false);
                }
                return 0;
            }

            _wakeEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "WaterTubeRemote_WakeEvent_v13");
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
