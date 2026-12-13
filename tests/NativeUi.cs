using System;
using System.Drawing;
using System.IO;
using System.Net;
using System.Reflection;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        // Exercise the real ToolStripItem click and dropdown close stack. Set only
        // WinForms' managed visibility bit. The HWND stays hidden, so the menu
        // never takes focus or captures the mouse on the test machine.
        static void SimulateOpen(Control control)
        {
            IntPtr handle=control.Handle;
            typeof(Control).GetMethod("SetState",BindingFlags.Instance|BindingFlags.NonPublic)
                .Invoke(control,new object[]{2,true}); // .NET Framework STATE_VISIBLE
        }

        void ChoosePasswordOption(int index)
        {
            using(var menu=BuildPasswordMenu())
            {
                SimulateOpen(menu);
                Require(menu.Visible && menu.IsHandleCreated, "Dropdown test setup failed");
                int checkedIndex=skipNext?1:cfg.PinOff?2:0;
                Require(((ToolStripMenuItem)menu.Items[checkedIndex]).Checked,"Wrong checked password mode");
                bool clicked=false;
                if(index>=0)
                {
                    var item=menu.Items[index];
                    item.Click+=(s,e)=>clicked=true;
                    item.PerformClick();
                }
                else menu.Close(ToolStripDropDownCloseReason.Keyboard);
                Require(!menu.Visible && !menu.IsDisposed && clicked==(index>=0),
                    "Dropdown disposed during click dispatch or click lost");
                Application.DoEvents();
                Require(menu.IsDisposed,"Closed menu outlived next UI turn");
            }
        }

        static void VerifyPasswordMenu(string path)
        {
            // Seed a v2 configuration to keep the real per-user profile out of
            // the test. Don't show the form or start any discovery or sharing.
            var initial=new DesktopConfig {DeviceId="132456789",AllowFiles=true,Theme="twilight"};
            Require(initial.Save(path),"Cannot seed isolated settings");
            using(var form=new WaterTubeMainForm(path))
            {
                try
                {
                    form.ChoosePasswordOption(-1);
                    Require(!form.OptionalPin,"Dismissal changed PIN");
                    form.ChoosePasswordOption(2);
                    Require(form.cfg.PinOff && !form.skipNext && form.pinMode.Text=="启用密码",
                        "Always-off menu failed");
                    Require(DesktopConfig.Load(path).PinOff,"Always-off was not saved");
                }
                finally {form.Close();}
            }
            using(var form=new WaterTubeMainForm(path))
            {
                try
                {
                    Require(form.OptionalPin && form.cfg.AllowFiles && form.cfg.Theme=="twilight" &&
                        form.cfg.DeviceId==initial.DeviceId && !form.sharing,"Restart changed settings or enabled sharing");
                    form.PasswordMenu(form.pinMode);
                    Require(!form.OptionalPin && !DesktopConfig.Load(path).PinOff,"Quick re-enable failed");
                    for(int i=0; i<10; i++)
                    {
                        form.ChangePage(3);
                        form.ChoosePasswordOption(2);
                        Require(form.cfg.PinOff && !form.skipNext,"Always-off failed in settings");
                        form.ChoosePasswordOption(1);
                        Require(!form.cfg.PinOff && form.skipNext && !DesktopConfig.Load(path).PinOff,
                            "One-time option persisted");
                        form.ChoosePasswordOption(0);
                        Require(!form.OptionalPin && form.pin.Length==6,"PIN failed to return");
                        form.ChangePage(0);
                        form.ChoosePasswordOption(-1);
                    }
                    form.pending=new ConnectionRequest("123456782","");
                    form.ChoosePasswordOption(2);
                    Require(!form.OptionalPin && !DesktopConfig.Load(path).PinOff,"Pending connection changed PIN mode");
                    form.ClearPending();
                    form.ChoosePasswordOption(1);
                }
                finally {form.Close();}
            }
            using(var form=new WaterTubeMainForm(path))
            {
                try {Require(!form.OptionalPin && form.pin.Length==6,"One-time setting survived restart");}
                finally {form.Close();}
            }
            Console.WriteLine("[native-ui] dropdown clicks, cancel, quick enable, busy gate and two restarts passed");
        }

        void VerifyStableLayout()
        {
            Require(preview,"Layout test requires preview mode");
            MinimumSize=Size.Empty;
            ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            Location=new Point(-8000,-8000);
            SimulateOpen(this);
            list.CreateControl();
            for(int w=980; w<=1100; ++w)
            {
                int previousWidth=header.Width;
                int previousLeft=header.Left;
                ClientSize=new Size(w,704);
                if(w==980)continue;
                Require(header.Width>=previousWidth && header.Width<=previousWidth+1 &&
                    Math.Abs(header.Left-previousLeft)<=1,"Layout jumped at width "+w);
            }
            for(int i=0;i<24;i++)
            {
                string id=(234560000+i).ToString();
                nearby[id]=new Device{Id=id,Name="Device "+i,Address=IPAddress.Loopback};
            }
            RefreshDevices();
            list.SelectedIndex=10;
            list.TopIndex=8;
            int top=list.TopIndex;
            string selected=((Device)list.SelectedItem).Id;
            string first=((Device)list.Items[top]).Id;
            int selectionChanges=0;
            list.SelectedIndexChanged+=(s,e)=>selectionChanges++;
            for(int i=0;i<60;i++)
            {
                nearby[selected]=new Device{ Id=selected, Name="Device 10",Address=IPAddress.Loopback,Seen=DateTime.UtcNow };
                RefreshState();
            }
            Require(selectionChanges==0 && list.TopIndex==top,"Heartbeats rebuilt the visible list");
            nearby.Remove("234560000");
            nearby[selected].PinOptional=true;
            RefreshDevices();
            Require(((Device)list.SelectedItem).Id==selected && ((Device)list.SelectedItem).PinOptional &&
                ((Device)list.Items[list.TopIndex]).Id==first,"A real update lost selection or scroll anchor");
            ChangePage(1);
            Require(devices.Parent==page[1] && !more.Visible && wake.Visible,"Bad devices page");
            ChangePage(0);
            Require(devices.Parent==page[0] && more.Visible && list.Visible,"Bad devices return");
            active=new Session { Host=true,Asked=true };
            RefreshState();
            Require(!list.Visible && !empty.Visible && accept.Visible && !more.Visible,"Approval overlapped the device list");
            active=null;
            RefreshState();
            Require(list.Visible && more.Visible && !accept.Visible,"Device list hidden after decline");
            Hide();
            Console.WriteLine("[native-ui] 121 resize widths, 60 identical heartbeats, scroll, tabs and approval layout passed");
        }

        public static void RegressionUi()
        {
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"menu-test-home");
            VerifyPasswordMenu(path);
            VerifyTrayLifecycle(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"tray-test-home"));
            using(var previewForm=new WaterTubeMainForm(path,true))
            {
                try {previewForm.VerifyStableLayout();}
                finally {previewForm.Close();}
            }
        }
    }
}
