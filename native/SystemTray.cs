using System;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        NotifyIcon tray;
        PopupMenu trayMenu;
        ToolStripItem trayStatus, trayOpen, trayPause, trayDisconnect, trayStopSharing;
        ActionButton toTray;
        bool trayReady, trayTipShown, exitRequested, restoringWindow, consoleWasVisible;
        FormWindowState trayRestoreState=FormWindowState.Normal;

        void InitializeTray()
        {
            trayMenu=new PopupMenu(true) {MinimumRowWidth=211};
            trayStatus=trayMenu.AddHeader("水管远控","\uE7F4");
            trayMenu.Items.Add(new ToolStripSeparator());
            trayOpen=trayMenu.AddOption("打开主窗口",RestoreFromTray,false,"\uE8A7");
            trayPause=trayMenu.AddOption("暂停共享",ToggleSharingPause,false,"\uE769");
            trayDisconnect=trayMenu.AddOption("断开会话",DisconnectFromTray,false,"\uE8CD");
            trayStopSharing=trayMenu.AddOption("关闭共享",StopSharingFromTray,false,"\uE71A");
            trayMenu.Items.Add(new ToolStripSeparator());
            // Don't dispose the persistent menu while WinForms is dispatching a click.
            trayMenu.AddOption("退出水管远控",()=>Post(ExitApplication),false,"\uE7E8",danger:true);
            trayMenu.Opening+=(s,e)=>RefreshTray();
            tray=new NotifyIcon { Icon=Icon, Text="水管远控", ContextMenuStrip=trayMenu };
            tray.MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left) RestoreFromTray();};
            tray.BalloonTipClicked+=(s,e)=>RestoreFromTray();
            RefreshTray();
        }

        void ShowTray()
        {
            try
            {
                tray.Visible=true;
                trayReady=tray.Visible;
            }
            catch (System.ComponentModel.Win32Exception) { trayReady=false; }
            toTray.Enabled=trayReady;
            if (!trayReady) Notice("系统托盘不可用，将保留普通窗口操作");
        }

        void DisposeTray()
        {
            trayReady=false;
            if (tray!=null)
            {
                tray.Visible=false;
                tray.Dispose();
                tray=null;
            }
            if (trayMenu!=null) {trayMenu.Dispose();trayMenu=null;}
        }

        void RefreshTray()
        {
            if (tray==null || closing) return;
            bool waiting=active!=null && active.Host && active.Asked && !active.Approved;
            bool hosting=active!=null && active.Host && active.Approved;
            bool connected=active!=null && active.Approved;
            string state;
            if(waiting) state="有连接请求，等待确认";
            else if(hosting) state=active.Paused?"共享已暂停":"正在共享屏幕";
            else if(connected) state="已连接远程电脑";
            else if(Busy) state="正在连接";
            else state=sharing?"已开启共享，等待连接":"共享已关闭";
            tray.Text="水管远控 · "+state;
            trayStatus.Text=state;
            trayOpen.Text=waiting?"查看连接请求":"打开主窗口";
            trayPause.Visible=hosting;
            bool paused=hosting && active.Paused;
            PopupMenu.UpdateItem(trayPause,paused?"继续共享":"暂停共享",paused?"\uE768":"\uE769");
            trayDisconnect.Enabled=Busy;
            if(waiting) trayDisconnect.Text="拒绝本次请求";
            else trayDisconnect.Text=Busy && !connected?"取消连接":"断开会话";
            trayStopSharing.Enabled=sharing;
            trayStopSharing.Text=sharing && Busy?"断开并关闭共享":"关闭共享";
        }

        void DisconnectFromTray()
        {
            if(active!=null) End("已断开连接",true);
            else if(pending!=null) Reject("已取消连接");
        }

        void StopSharingFromTray()
        {
            if(!sharing) return;
            DisconnectFromTray();
            if(sharing && !Busy) UpdateSharing();
        }

        void TrayMessage(string message)
        {
            if(!trayReady || tray==null || !tray.Visible || closing) return;
            try {tray.ShowBalloonTip(4500,"水管远控",message,ToolTipIcon.Info);}
            catch(System.ComponentModel.Win32Exception) { /* Tray menu still shows current status. */ }
        }

        void WindowResized()
        {
            if(changingFull || restoringWindow || closing) return;
            if(WindowState==FormWindowState.Minimized)
            {
                if(cfg.MinimizeToTray && Visible) HideToTray();
                return;
            }
            trayRestoreState=WindowState;
            Reflow();
        }

        bool HideToTray()
        {
            if(!trayReady || tray==null || closing || exitRequested || IsDisposed) return false;
            if(!Visible) return true;
            if(WindowState!=FormWindowState.Minimized) trayRestoreState=WindowState;
            consoleWasVisible=console!=null && !console.IsDisposed && console.Visible;
            if(consoleWasVisible) console.Hide();
            // Keep the same window handle, timer, sockets and approval state alive.
            Hide();
            RefreshTray();
            if(!trayTipShown || sharing)
            {
                trayTipShown=true;
                TrayMessage((sharing?"共享仍已开启。":"正在后台运行。")+"单击托盘图标打开窗口，右键可退出。");
            }
            return true;
        }

        public void RestoreFromTray()
        {
            if(closing || exitRequested || restoringWindow || IsDisposed) return;
            restoringWindow=true;
            try
            {
                // Show can restore the native HWND's minimized state over a
                // managed WindowState change. Normalize it after showing.
                if(!Visible) Show();
                if(WindowState==FormWindowState.Minimized) WindowState=trayRestoreState;
                if(consoleWasVisible && console!=null && !console.IsDisposed) console.Show();
                consoleWasVisible=false;
                if(!preview) Activate();
                Reflow();
            }
            finally {restoringWindow=false;}
        }

        void ExitApplication()
        {
            if(closing || exitRequested || IsDisposed) return;
            exitRequested=true;
            Close();
            if(!closing) exitRequested=false;
        }
    }
}
