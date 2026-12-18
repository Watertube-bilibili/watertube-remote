using System;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        // Tests keep the real NotifyIcon unregistered. Simulate only the
        // availability flag and the managed Visible bit on the hidden form.
        void SimulateTray()
        {
            if(tray==null) InitializeTray();
            Require(!tray.Visible,"Unexpected desktop icon from hidden fixture");
            trayReady=true;
            SimulateOpen(this);
        }

        Form trayFixtureHost;
        static void VerifyTrayRestore(string path)
        {
            // Only the child form can be shown. The host has no visible HWND.
            using(var hostForm=new Form { ShowInTaskbar=false })
            using(var form=new WaterTubeMainForm(path,true))
            {
                form.trayFixtureHost=hostForm;
                form.ShowInTaskbar=false;
                form.TopLevel=false;
                hostForm.Controls.Add(form);
                SimulateOpen(hostForm);
                form.SimulateTray();
                var click=typeof(NotifyIcon).GetMethod("OnMouseClick",BindingFlags.Instance|BindingFlags.NonPublic);
                var balloon=typeof(NotifyIcon).GetMethod("OnBalloonTipClicked",BindingFlags.Instance|BindingFlags.NonPublic);
                for(int i=0;i<12;i++)
                {
                    if(i%2==0) form.Close();
                    else form.WindowState=FormWindowState.Minimized;
                    Application.DoEvents();
                    Require(!form.Visible && !form.IsDisposed,"Failed to hide on close or minimize");
                    click.Invoke(form.tray,new object[]{new MouseEventArgs(MouseButtons.Right,1,0,0,0)});
                    Require(!form.Visible,"Right click raised main window");
                    switch(i%4)
                    {
                        case 0: form.trayOpen.PerformClick();break;
                        case 1: click.Invoke(form.tray,new object[]{new MouseEventArgs(MouseButtons.Left,1,0,0,0)});break;
                        case 2: balloon.Invoke(form.tray,null);break;
                        default: form.RestoreFromTray();break;
                    }
                    Application.DoEvents();
                    Require(form.Visible && form.WindowState==FormWindowState.Normal && !form.sharing,
                        "Restore left the window minimized or enabled sharing");
                }
                form.cfg.MinimizeToTray=false;
                form.WindowState=FormWindowState.Minimized;
                Require(form.Visible && form.WindowState==FormWindowState.Minimized,"Minimize preference ignored");
                form.ExitApplication();
                Require(form.IsDisposed,"Cannot exit after tray restores");
            }
            Console.WriteLine("[native-tray] 12 minimize/close cycles, left/right clicks, notification, menu and second launch restore passed");
        }

        static void VerifyTrayLifecycle(string path)
        {
            VerifyTrayRestore(path);
            Directory.CreateDirectory(Path.Combine(path,"data"));
            File.WriteAllText(DesktopConfig.GetConfigPath(path),"{\"deviceId\":\"123456789\",\"version\":2}");
            using(var form=new WaterTubeMainForm(path))
            {
                Require(form.cfg.MinimizeToTray && form.cfg.CloseToTray,"Upgrade did not pick up tray defaults");
                Require(!form.HideToTray(),"No tray registered, must not hide main window");
                form.SimulateTray();
                form.timer.Start();
                IntPtr handle=form.Handle;
                form.Close();
                Require(!form.Visible && form.Handle==handle && !form.IsDisposed && !form.closing &&
                    form.timer.Enabled && !form.sharing && form.trayReady,"Close should keep idle application alive");
                Require(!form.trayStopSharing.Enabled && !form.trayDisconnect.Enabled &&
                    form.tray.Text.Contains("共享已关闭"),"Tray idle state");
                SimulateOpen(form);
                var pendingCall=form.pending=new ConnectionRequest("123456789","654321");
                form.RefreshState();
                form.trayDisconnect.PerformClick();
                Require(!form.Busy && pendingCall.Pin=="","Cancel via tray did not clear pending PIN");
                form.sharing=true;
                form.active=new Session {Host=true, Asked=true};
                form.RefreshState();
                Require(form.trayOpen.Text.Contains("请求") && form.trayDisconnect.Text.Contains("拒绝") &&
                    !form.active.Approved,"Incoming request lost authorization gate");
                form.trayDisconnect.PerformClick();
                Require(!form.Busy && form.sharing,"Rejecting one request should keep sharing enabled");
                form.trayStopSharing.PerformClick();
                Require(!form.sharing && !form.trayStopSharing.Enabled,"Stop sharing via tray failed");

                int preferenceCount=0;
                form.ChangePage(3);
                foreach(Control item in form.options.Controls)
                {
                    var option=item as CheckBox;
                    if(option==null || !option.Text.Contains("托盘")) continue;
                    option.Checked=false;
                    preferenceCount++;
                }
                var saved=DesktopConfig.Load(path);
                Require(preferenceCount==2 && !saved.CloseToTray && !saved.MinimizeToTray,
                    "Tray preferences did not persist");
                form.Close();
                Require(form.IsDisposed && form.tray==null && form.trayMenu==null,"Close opt-out didn't exit");
            }
            using(var form=new WaterTubeMainForm(path))
            {
                Require(!form.cfg.MinimizeToTray && !form.cfg.CloseToTray,"Tray opt-out lost after restart");
                form.SimulateTray();
                form.cfg.CloseToTray=true;
                form.Close();
                var menu=form.trayMenu;
                menu.Items[menu.Items.Count-1].PerformClick();
                Require(!form.IsDisposed,"Tray click handler disposed its own menu");
                Application.DoEvents();
                Require(form.IsDisposed && menu.IsDisposed && form.tray==null,"Tray exit did not release resources");
            }
            using(var form=new WaterTubeMainForm(path,true))
            {
                form.SimulateTray();
                var shutdown=new FormClosingEventArgs(CloseReason.WindowsShutDown,false);
                form.OnFormClosing(shutdown);
                Require(!shutdown.Cancel && form.closing && !form.trayReady && form.tray==null,"Shutdown cancelled");
            }
            Console.WriteLine("[native-tray] close, request rejection, cancel, stop sharing, preferences, deferred quit and shutdown passed");
        }

        void CheckBackgroundSharing()
        {
            SimulateTray();
            string oldPin=pin;
            var oldSession=active;
            Close();
            Require(!Visible && !closing && !IsDisposed && active==oldSession && active.Approved &&
                sharing && pin==oldPin && tray.Text.Contains("正在共享"),"Closing dropped the approved session");
        }
    }
}
