#if !LAN_CHECKS
#error This UI fixture requires synthetic frames and loopback-only connections.
#endif
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using WaterTubeDesktop;

namespace WaterTubeDesktop
{
    // Keep the main application and remote desktop viewer out of the fixture.
    // Supply only the launcher context and isolate clipboard access.
    partial class WaterTubeMainForm : Form
    {
        bool preview=true,sharing=false;
        bool Busy {get{return false;}}
        void Notice(string text) {throw new NotSupportedException();}
    }
    static class Clipboard
    {
        internal static int Attempts;
        public static string GetText() {Attempts++;throw new NotSupportedException();}
        public static void SetText(string value) {Attempts++;throw new NotSupportedException();}
    }
}

internal static class LanWindowChecks
{
    const BindingFlags Hidden=BindingFlags.Instance|BindingFlags.NonPublic;
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

    static void Check(bool condition,string error)
    {
        if(!condition) throw new InvalidOperationException(error);
    }
    static T Field<T>(object owner,string name)
    {
        return (T)owner.GetType().GetField(name,Hidden|BindingFlags.Public).GetValue(owner);
    }

    static void Wait(Func<bool> ready,string message)
    {
        var timer=Stopwatch.StartNew();
        while(!ready())
        {
            if(timer.ElapsedMilliseconds>15000) throw new TimeoutException(message);
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }

    static void CheckLayout(Control container)
    {
        foreach(Control c in container.Controls)
        {
            if(!c.Visible) continue;
            Check(c.Width>0 && c.Height>0 && container.ClientRectangle.Contains(c.Bounds),
                "Clipped "+c.GetType().Name+" "+c.Bounds+" in "+container.ClientRectangle);
            foreach(Control other in container.Controls)
                Check(c==other || !other.Visible || !c.Bounds.IntersectsWith(other.Bounds),
                    "Overlap "+c.GetType().Name+" "+c.Bounds+" and "+other.GetType().Name+" "+other.Bounds);
            if(c is Label)
                Check(c.GetPreferredSize(new Size(c.Width,0)).Height<=c.Height,"Clipped caption "+c.Text);
            var button=c as ActionButton;
            if(button!=null)
            {
                int width=TextRenderer.MeasureText(button.Text,button.Font,new Size(int.MaxValue,int.MaxValue),
                    TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine).Width;
                Check(width+(button.Glyph.Length==0?0:Ink.Px(25))<=button.Width,"Clipped button "+button.Text);
            }
            CheckLayout(c);
        }
    }

    // Managed visibility allows WinForms layout, docking and BeginInvoke to run.
    // The owner HWND is never shown. Even fullscreen stays a non-top-level child.
    static void MarkVisible(Control c)
    {
        IntPtr handle=c.Handle;
        typeof(Control).GetMethod("SetState",Hidden).Invoke(c,new object[]{2,true});
        Check(!IsWindowVisible(handle) && c.Visible && !c.CanFocus,"Fixture is not hidden");
    }

    sealed class Window : IDisposable
    {
        readonly Form shell=new Form { ShowInTaskbar=false };
        readonly LanStreamWindow form=new LanStreamWindow(false) { TopLevel=false,ShowInTaskbar=false };
        public T Get<T>(string name) {return Field<T>(form,name);}
        public Control Panel(string name) {return Get<Control>(name);}
        public LanStream Link {get{return Get<LanStream>("current");}}
        public bool Full {get{return Get<bool>("full");}}
        public Rectangle Bounds {get{return form.Bounds;}}
        public Control ScreenView {get{return Panel("screen");}}
        public bool HasFrame {get{return Field<LanCanvas>(ScreenView,"Picture")!=null;}}
        public Window()
        {
            shell.Controls.Add(form);
            // A simulated scale may exceed the runner's physical display. WinForms
            // constrains top-level bounds until we host the window as a child.
            form.ClientSize=Get<Size>("setupSize");
            MarkVisible(shell);MarkVisible(form);
            form.CreateControl();
            form.PerformLayout();
            Check(!form.TopLevel && form.ClientSize==new Size(Ink.Px(612),Ink.Px(414)),
                "Bad setup size: "+form.ClientSize+" at "+Ink.Scale);
            Check(Panel("send").Visible && !Panel("join").Visible,"Wrong initial role");
            CheckLayout(form);
        }
        public void Layout()
        {
            Check(!form.TopLevel && !IsWindowVisible(form.Handle) && !form.CanFocus,"Window escaped hidden host");
            CheckLayout(form);
        }
        public void Choices()
        {
            Check(Panel("offerPad") is RoundedCheck,"System checkbox leaked into setup");
            foreach(var name in new[]{"devices","monitors","limits","rate","quality"})
            {
                var field=Get<LanChoice>(name);
                int initial=field.SelectedIndex;
                Check(initial>=0 && field.TabStop && field.AccessibilityObject.Role==AccessibleRole.ComboBox &&
                    field.AccessibilityObject.Value==field.SelectedItem.ToString(),"Choice accessibility "+name);
                using(var menu=field.Options())
                {
                    Check(menu.Items.Count==field.Items.Count,"Missing options "+name);
                    // ToolStrip may collapse its width to that of the longest label,
                    // clipping the selected row and checkmark on short labels.
                    menu.Arrange();
                    menu.Size=menu.GetPreferredSize(Size.Empty);
                    MarkVisible(menu);menu.PerformLayout();
                    Check(menu.ClientSize.Width>=field.Width-1,"Popup narrower than "+name);
                    for(int i=0;i<field.Items.Count;i++)
                    {
                        var row=menu.Items[i].Bounds;
                        Check(row.Left>=0 && row.Width>0 && row.Right<=menu.ClientSize.Width,
                            "Clipped "+name+" row "+row+" in "+menu.ClientSize);
                        Check(((ToolStripMenuItem)menu.Items[i]).Checked==(i==initial),"Wrong checkmark "+name);
                    }
                    menu.Items[0].PerformClick();
                    Check(field.SelectedIndex==0 && field.Text==field.Items[0].ToString(),"Click failed "+name);
                }
                field.SelectedIndex=initial;
            }
            var rate=Get<LanChoice>("rate");
            var process=typeof(LanChoice).GetMethod("ProcessCmdKey",Hidden);
            foreach(var key in new[]{Keys.End,Keys.Up,Keys.Home,Keys.Down})
            {
                int expected=key==Keys.End?6:key==Keys.Up?5:key==Keys.Home?0:1;
                Check((bool)process.Invoke(rate,new object[]{new Message(),key}) &&
                    rate.SelectedIndex==expected && rate.Text==rate.Items[expected].ToString(),"Choice key "+key);
            }
            var digit=new KeyPressEventArgs('9');
            typeof(LanChoice).GetMethod("OnKeyPress",Hidden).Invoke(rate,new object[]{digit});
            Check(digit.Handled && rate.Text=="90 FPS","Type-to-select failed");
            var network=Get<LanChoice>("devices");
            string label="172.16.0.1    "+new string('A',100);
            network.Items.Add(label);
            network.SelectedIndex=network.Items.Count-1;
            using(var image=new Bitmap(network.Width,network.Height)) network.DrawToBitmap(image,network.ClientRectangle);
            Check(network.AccessibilityObject.Value==label,"Truncated the underlying interface name");
            Layout();
        }
        static ActionButton Find(Control parent,string text)
        {
            foreach(Control child in parent.Controls)
            {
                if(!child.Visible) continue;
                if(child is ActionButton && child.Text==text) return (ActionButton)child;
                var nested=Find(child,text);
                if(nested!=null) return nested;
            }
            return null;
        }
        public void Click(string text)
        {
            var button=Find(form,text);
            Check(button!=null && button.Enabled,"Missing enabled button "+text);
            typeof(Control).GetMethod("OnClick",Hidden).Invoke(button,new object[]{EventArgs.Empty});
        }
        public void Key(Keys key,bool full,bool repeat=false)
        {
            var msg=new Message {LParam=new IntPtr(repeat?1<<30:0)};
            bool handled=(bool)typeof(LanStreamWindow).GetMethod("ProcessCmdKey",Hidden)
                .Invoke(form,new object[]{msg,key});
            Check(handled && Full==full && (form.FormBorderStyle==FormBorderStyle.None)==full,"Failed "+key);
            Check(Panel("meters").Visible!=full && (!full || ScreenView.Bounds==Panel("viewer").ClientRectangle),
                "Fullscreen toolbar or viewport mismatch");
            Layout();
        }
        public void MinimumView()
        {
            form.Size=form.MinimumSize;
            Wait(()=>Panel("meters").Text.Contains("FPS"),"No viewer statistics");
            Layout();
        }
        public bool Green()
        {
            using(var image=new Bitmap(ScreenView.Width,ScreenView.Height))
            {
                ScreenView.DrawToBitmap(image,ScreenView.ClientRectangle);
                Color pixel=image.GetPixel(image.Width/2,image.Height/3);
                return pixel.G>220 && pixel.R<35 && pixel.B<35;
            }
        }
        public void Close()
        {
            form.Close();
            Check(form.IsDisposed && Link==null,"Closed window retained a link");
        }
        public void Dispose() {form.Dispose();shell.Dispose();}
    }

    sealed class Attempt : IDisposable
    {
        readonly Window sender;
        readonly Bitmap source;
        readonly LanStream link;
        int captures;
        volatile bool senderEnded,viewerEnded;
        public readonly string Invite;
        public Attempt(Window host)
        {
            sender=host;
            var devices=host.Get<LanChoice>("devices");
            Check(devices.Items.Count==1 && ((LanInterface)devices.SelectedItem).Address.Equals(IPAddress.Loopback),
                "Expected a loopback-only sender");
            host.Get<LanChoice>("limits").SelectedIndex=0;
            host.Get<LanChoice>("rate").SelectedIndex=0;
            var display=host.Get<Screen[]>("displays")[host.Get<LanChoice>("monitors").SelectedIndex];
            var dimensions=new LanOptions(display.Bounds,720,30,80);
            source=new Bitmap(dimensions.Width,dimensions.Height,PixelFormat.Format32bppRgb);
            using(var g=Graphics.FromImage(source)) g.Clear(Color.Lime);
            host.Click("生成串流码");
            link=host.Link;
            Check(link!=null,"Create button did not start a session");
            link.OnEnd+=reason=>senderEnded=true;
            Wait(()=>host.Panel("code").Visible && host.Panel("code").Text.Length>0,"No invitation");
            Invite=host.Panel("code").Text;
            Check(new LanInvite(Invite).EndPoint.Address.Equals(IPAddress.Loopback) && host.Panel("copy").Visible &&
                !host.Panel("sender").Enabled && !host.Panel("receiver").Enabled,"Unsafe or missing invitation");
            link.Synthetic=()=>{Interlocked.Increment(ref captures);return source;};
            host.Layout();
        }
        public void Join(Window receiver)
        {
            receiver.Get<Entry>("entry").Value=Invite;
            receiver.Click("连接并观看");
            Check(receiver.Link!=null,"Connect button did not start a session");
            receiver.Link.OnEnd+=reason=>viewerEnded=true;
            Wait(()=>sender.Panel("accept").Visible && receiver.Panel("instruction").Text.Contains("等待"),"No approval UI");
            Check(sender.Panel("decline").Visible && !sender.Panel("code").Visible && !sender.Panel("copy").Visible &&
                !sender.Panel("stop").Visible && !receiver.Panel("viewer").Visible && !receiver.HasFrame &&
                Volatile.Read(ref captures)==0,"Waiting state exposed a frame or invitation");
            sender.Layout();receiver.Layout();
        }
        public void Accept(Window receiver,bool play=false)
        {
            var sound=sender.Get<CheckBox>("shareSound");
            var input=sender.Get<CheckBox>("shareInput");
            Check(sound.Visible && input.Visible && sound.Checked && !input.Checked,
                "Permissions were hidden or input was granted by default");
            var pad=sender.Get<CheckBox>("sharePad");
            Check(pad is RoundedCheck && sound is RoundedCheck && input is RoundedCheck,"System checkbox in consent");
            Check(pad.Visible && !pad.Checked && Invite.StartsWith("WTL3-"),"Missing or default-on gamepad");
            pad.Checked=input.Checked=play;
            sender.Click("允许本次串流");
            Wait(()=>receiver.HasFrame && sender.Panel("pause").Visible,"No approved frame");
            Check(receiver.Panel("viewer").Visible && receiver.Green() && Volatile.Read(ref captures)>0,
                "Synthetic image did not reach the viewer");
            Wait(()=>receiver.Link.Granted==(play?15:5),"Unexpected grant flags");
            Check(receiver.Panel("mute").Enabled && receiver.Panel("control").Enabled==play &&
                sender.Panel("revokeInput").Visible==play && sender.Panel("revokeSound").Visible,
                "Grant controls are not in sync");
            sender.Layout();receiver.Layout();
        }
        public void Pause(Window receiver)
        {
            sender.Click("暂停串流");
            Wait(()=>link.Paused && !receiver.HasFrame && receiver.ScreenView.Text.Contains("暂停"),"No pause/clear");
            Check(!receiver.Get<LanGameSender>("game").Enabled,"Paused input remained enabled");
            int before=Volatile.Read(ref captures);
            Thread.Sleep(130);Application.DoEvents();
            Check(before==Volatile.Read(ref captures) && !receiver.HasFrame && !receiver.Green(),"Frame remained visible during pause");
            sender.Click("恢复串流");
            Wait(()=>!link.Paused && receiver.HasFrame,"No keyframe after resume");
            Check(receiver.Green() && Volatile.Read(ref captures)>before,"Resume left a blank viewer");
        }
        public void End(Window receiver,bool denied=false)
        {
            Wait(()=>senderEnded && sender.Link==null && (receiver==null || viewerEnded && receiver.Link==null),
                "A session worker survived disconnect or window close");
            Check(Field<bool>(link,"stopped"),"Sender not stopped");
            if(denied) Check(Volatile.Read(ref captures)==0,"Rejected session captured an image");
        }
        public void Dispose()
        {
            link.Dispose();
            if(senderEnded) source.Dispose();
        }
    }

    static void PhysicalController()
    {
        int reports=0,resets=0,plugged=1;
        byte[] last=null;
        using(var pad=new LanPadReader(packet=>{
            last=(byte[])packet.Clone();Interlocked.Increment(ref reports);
        },()=>Interlocked.Increment(ref resets)))
        {
            pad.Read=(slot,packet)=>{
                if(slot!=2 || Volatile.Read(ref plugged)==0) return 1;
                byte[] state={1,0,0,0,0,28,1,128,1,0,2,0,0,128,255,127};
                Buffer.BlockCopy(state,0,packet,0,16);
                return 0;
            };
            pad.Enable(true);
            Wait(()=>Volatile.Read(ref reports)>=2,"XInput heartbeat missing");
            Check(LanMedia.RecordType(last)==LanMedia.Pad && last[5]==16 && last[6]==1 && last[7]==128 &&
                BitConverter.ToInt32(last,8)==0 && BitConverter.ToInt32(last,12)==0x7fff8000,"Pad report conversion");
            Interlocked.Exchange(ref plugged,0);
            Wait(()=>Volatile.Read(ref resets)==1,"Controller detach did not reset input");
            pad.Enable(false);
            int before=Volatile.Read(ref reports);
            Interlocked.Exchange(ref plugged,1);
            pad.Enable(true);
            Wait(()=>Volatile.Read(ref reports)>before,"Controller did not reattach");
            pad.Enable(false);
            Check(resets==2,"Focus loss retained controller state");
        }
    }

    static void Exercise()
    {
        using(var host=new Window())
        using(var viewer=new Window())
        {
            viewer.Click("接收画面");
            viewer.Get<Entry>("entry").Value="incomplete";
            viewer.Click("连接并观看");
            Check(viewer.Link==null && viewer.Panel("note").Text.Contains("WTL1"),"Invalid code started a link");
            var initial=viewer.Bounds;
            string old;
            using(var attempt=new Attempt(host))
            {
                old=attempt.Invite;
                attempt.Join(viewer);host.Click("拒绝");attempt.End(viewer,true);
                Check(viewer.Panel("note").Text.Contains("未允许") && host.Panel("send").Visible &&
                    viewer.Panel("join").Visible && viewer.Get<Entry>("entry").Value=="","Denial did not reset both windows");
            }
            using(var attempt=new Attempt(host))
            {
                Check(old!=attempt.Invite,"Invitation reused after denial");
                attempt.Join(viewer);attempt.Accept(viewer,true);
                Check(viewer.Panel("padSwitch").Enabled && host.Panel("revokePad").Visible,"Missing pad controls");
                viewer.Click("手柄关");
                Check(viewer.Panel("padSwitch").Text=="手柄开","Pad toggle ignored");
                viewer.Click("有声");Check(viewer.Link.Media.Muted,"Mute ignored");
                viewer.Click("静音");Check(!viewer.Link.Media.Muted,"Unmute ignored");
                viewer.Click("绝对");Check(viewer.Get<LanGameSender>("game").Relative,"Relative mouse ignored");
                viewer.Click("相对");viewer.Click("可控");
                Check(!viewer.Get<LanGameSender>("game").Enabled,"View-only still controls");
                viewer.Click("只看");
                Check(viewer.Get<LanGameSender>("game").Enabled,"Control toggle ignored");
                var normal=viewer.Bounds;
                viewer.Key(Keys.F11,true);viewer.Key(Keys.F11,true,true);viewer.Key(Keys.Escape,false);
                Check(viewer.Bounds==normal,"Escape changed normal viewing bounds");
                viewer.Click("全屏  F11");viewer.Key(Keys.F11,false);
                viewer.MinimumView();
                attempt.Pause(viewer);
                host.Click("收回键鼠");
                Wait(()=>!viewer.Panel("control").Enabled && !viewer.Get<LanGameSender>("game").Enabled,
                    "Revocation left input enabled");
                Check(viewer.Panel("padSwitch").Text=="手柄关" && viewer.Panel("padSwitch").Enabled,"Pause or permissions left pad active");
                host.Click("收回手柄");
                Wait(()=>!viewer.Panel("padSwitch").Enabled,"Pad still enabled after revoke");
                host.Click("关闭声音");
                Wait(()=>!viewer.Panel("mute").Enabled && viewer.Link.Granted==4,"Revocation left sound enabled");
                host.Layout();viewer.Layout();
                viewer.Click("断开");attempt.End(viewer);
                Check(!viewer.HasFrame && viewer.Bounds==initial && viewer.Panel("join").Visible,"Bad disconnect restore");
            }
            using(var attempt=new Attempt(host))
            {
                attempt.Join(viewer);attempt.Accept(viewer);viewer.Key(Keys.F11,true);
                host.Close();attempt.End(viewer);
                Check(!viewer.Full && !viewer.HasFrame && viewer.Bounds==initial,"Host close did not reset fullscreen viewer");
            }
        }
        using(var host=new Window())
        {
            using(var offer=new Attempt(host)) {host.Click("停止串流");offer.End(null,true);}
            using(var offer=new Attempt(host)) {host.Close();offer.End(null,true);}
        }
        using(var host=new Window())
        using(var viewer=new Window())
        using(var offer=new Attempt(host))
        {
            viewer.Click("接收画面");offer.Join(viewer);
            viewer.Close();offer.End(viewer,true);
            Check(host.Panel("send").Visible && !host.Panel("accept").Visible,"Stale request after viewer close");
        }
    }

    [STAThread]
    public static int Main()
    {
        try
        {
            SetProcessDPIAware();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            foreach(float scale in new[]{.875f,1f,1.25f,1.5f,1.75f,2f})
            {
                Ink.Scale=scale;Ink.Night=!Ink.Night;
                using(var window=new Window())
                {
                    window.Choices();
                    window.Click("接收画面");window.Layout();
                    window.Click("发送画面");window.Layout();
                }
            }
            Ink.Scale=1;
            PhysicalController();Exercise();
            Check(WaterTubeDesktop.Clipboard.Attempts==0,"Unexpected clipboard request");
            Console.WriteLine("[lan-window] Hidden choices, keyboard, accessibility, six scales, denial, video, pause/resume, fullscreen, reconnect and shutdown passed.");
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
