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
                    Require(form.page[1]==null && form.page[2]==null && form.page[3]==null,
                        "Initial password actions constructed secondary pages");
                    form.ChangePage(3);
                    Require(form.page[1]==null && form.page[2]==null && form.files.Checked &&
                        form.pinPreference.Text.Contains("已关闭") && form.files.ForeColor==Ink.Text && Ink.Night,
                        "First settings visit lost theme or permissions, or constructed unrelated tabs");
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

        static void VerifyPanelBehavior()
        {
            int calls=0;
            using(var action=new ActionButton())
            {
                action.Click+=(s,e)=>calls++;
                var click=typeof(ActionButton).GetMethod("OnClick",BindingFlags.Instance|BindingFlags.NonPublic);
                foreach(var button in new[]{MouseButtons.Right,MouseButtons.Middle,MouseButtons.Left})
                    click.Invoke(action,new object[]{new MouseEventArgs(button,1,1,1,0)});
                click.Invoke(action,new object[]{EventArgs.Empty});
                Require(calls==2,"Only the primary button and keyboard can activate an action");
            }
            using(var popup=new SheetDialog("长文本测试",484,266))
            {
                var box=new MemoBox(500) {Bounds=new Rectangle(P(20),P(20),P(440),P(128))};
                popup.Body.Controls.Add(box);
                SimulateOpen(popup);
                box.Value=String.Join("\r\n",new string('a',30).ToCharArray());
                IntPtr handle=box.Editor.Handle;
                box.Editor.Select(0,0);box.Editor.ScrollToCaret();
                int first=box.Editor.GetCharIndexFromPosition(Point.Empty);
                var scroll=typeof(Control).GetMethod("OnMouseWheel",BindingFlags.Instance|BindingFlags.NonPublic);
                scroll.Invoke(box.Editor,new object[]{new HandledMouseEventArgs(MouseButtons.None,0,2,3,-120)});
                if(SystemInformation.MouseWheelScrollLines!=0)
                    Require(box.Editor.GetCharIndexFromPosition(Point.Empty)>first,"Cannot scroll a long memo");
                Require(box.Editor.ContextMenuStrip is PopupMenu,"Memo still uses a system menu");
                popup.FitTo(new Rectangle(-360,0,360,240));
                Require(popup.Width<=360 && popup.Height<=240 && popup.Body.AutoScroll,"Oversized modal on secondary monitor");
                Require(popup.Region!=null && popup.ClientRectangle.Contains(popup.Controls[1].Bounds),"Unreachable close button");
            }
            Console.WriteLine("[native-ui] Primary-click filtering, long memo scroll and small secondary display passed");
        }

        static void VerifyWorkspaceFit()
        {
            var screens=new[]{new Size(800,556),new Size(1024,728),new Size(1366,720),new Size(1920,1040),new Size(3840,2080)};
            foreach(var screen in screens)
            foreach(int dpi in new[]{96,120,144,192})
            {
                var frame=new Size(16*dpi/96,39*dpi/96);
                float scale;
                var client=InitialWorkspace(screen,frame,dpi,out scale);
                Require(client.Width+frame.Width<=screen.Width*.9 && client.Height+frame.Height<=screen.Height*.9,
                    "Window fills working area at "+screen+" / "+dpi);
                Require(client.Width>=Math.Round(CompactWorkspace.Width*scale) &&
                    client.Height>=Math.Round(CompactWorkspace.Height*scale),"Client smaller than compact layout");
            }
        }

        static void VerifyControlBounds(Control container)
        {
            foreach(Control c in container.Controls)
            {
                if(!c.Visible) continue;
                if(c is Label || c is ActionButton || c is CheckBox || c is TextBox || c is ListBox)
                    Require(c.Font.Name==AppFonts.FamilyName,"Wrong UI font on "+c.GetType().Name+" "+c.Text);
                if(c is Label && c.Text.Length>0)
                    Require(c.GetPreferredSize(new Size(c.Width,0)).Height<=c.Height,"Label clipped: "+c.Text);
                Require(c.Width>0 && c.Height>0 && container.ClientRectangle.Contains(c.Bounds),
                    "Clipped "+c.GetType().Name+" "+c.Text+" "+c.Bounds+" in "+container.ClientRectangle);
                foreach(Control sibling in container.Controls)
                    Require(c==sibling || !sibling.Visible || !c.Bounds.IntersectsWith(sibling.Bounds),
                        "Overlapping controls: "+c.Text+" "+c.Bounds+" and "+sibling.Text+" "+sibling.Bounds);
                if(c is ActionButton && c.Text.Length>0)
                {
                    var button=(ActionButton)c;
                    int prefix=button.Glyph.Length==0?0:P(button.Mode=="nav"?40:25);
                    int textWidth=TextRenderer.MeasureText(c.Text,c.Font,new Size(int.MaxValue,int.MaxValue),
                        TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine).Width;
                    Require(prefix+textWidth<=c.Width,"Button text clipped: "+c.Text);
                }
                VerifyControlBounds(c);
            }
        }

        void VerifyStableLayout()
        {
            Require(preview,"Layout test requires preview mode");
            Require(IsHandleCreated && !Visible,"Expected a hidden UI dispatcher");
            VerifyWorkspaceFit();
            Require(ClientSize==new Size(840,544) && CompactWorkspace==new Size(736,484),
                "Initial workspace dimensions changed");
            MinimumSize=Size.Empty;
            ShowInTaskbar=false;
            FormBorderStyle=FormBorderStyle.None;
            StartPosition=FormStartPosition.Manual;
            Location=new Point(-8000,-8000);
            SimulateOpen(this);
            list.CreateControl();
            foreach(var size in new[]{DefaultWorkspace,CompactWorkspace,new Size(1920,1080)})
            {
                ClientSize=size;
                for(int i=0;i<page.Length;i++)
                {
                    ChangePage(i);
                    Require(streamButton.Visible && streamButton.Enabled && streamButton.Text=="局域网串流" &&
                        streamButton.Name=="lanStream" && streamButton.Parent==rail,"Missing stream entry");
                    VerifyControlBounds(this);
                }
            }
            ChangePage(0);
            for(int w=CompactWorkspace.Width; w<=1100; ++w)
            {
                int previousWidth=header.Width;
                int previousLeft=header.Left;
                ClientSize=new Size(w,CompactWorkspace.Height);
                if(w==CompactWorkspace.Width)continue;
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
            ClientSize=CompactWorkspace;
            Require(list.Height>=2*list.ItemHeight && list.Height%list.ItemHeight==0,"Compact device list cut off a row");
            active=new Session { Host=true,Asked=true };
            ShowApproval(new string('测',32),true);
            Require(!list.Visible && !empty.Visible && accept.Visible && !more.Visible,"Approval overlapped the device list");
            VerifyControlBounds(this);
            active.Approved=true;
            active.Name=new string('测',32);
            active.Route="TCP 中转";
            RefreshState();
            Require(share.Visible && pause.Visible,"Missing controls during sharing");
            VerifyControlBounds(this);
            active=null;
            RefreshState();
            Require(list.Visible && more.Visible && !accept.Visible,"Device list hidden after decline");
            Hide();
            Console.WriteLine("[native-ui] 20 screen/DPI combinations, 365 resize widths, all tabs, stream entry, scroll and approval layout passed");
        }

        public static void RegressionUi()
        {
            var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"menu-test-home");
            VerifyPanelBehavior();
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
