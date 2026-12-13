using System;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        void OpenLanStream()
        {
            if(preview) return;
            if(Busy || sharing)
            {
                Notice("请先结束当前会话并关闭共享，再打开局域网串流");
                return;
            }
            using(var window=new LanStreamWindow(false))
            {
                window.Icon=Icon;
                window.ShowDialog(this);
            }
        }
    }

    sealed class LanStreamWindow : Form
    {
        // A slow paint coalesces updates. Network threads never queue a bitmap
        // per frame on the UI thread or synchronously wait for the window.
        sealed class ScreenView : Control
        {
            public LanCanvas Picture;
            public ScreenView()
            {
                SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                    ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
                BackColor=Color.Black;
                ForeColor=Color.White;
                Font=Ink.Face(16);
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var frame=Picture;
                if(frame!=null) frame.Draw(e.Graphics,ClientRectangle);
                else TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,ForeColor,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            }
        }

        readonly BufferedPanel home=new BufferedPanel(),viewer=new BufferedPanel(),bar=new BufferedPanel();
        readonly Surface send=new Surface(),join=new Surface(),live=new Surface {Identity=true};
        readonly ScreenView screen=new ScreenView();
        readonly ComboBox devices,monitors,limits,rate,quality;
        readonly Entry entry;
        readonly ActionButton sender,receiver,accept,decline,copy,pause,stop;
        readonly Label note,title,instruction,details,meters;
        readonly TextBox code;
        readonly Screen[] displays;
        readonly bool preview;
        readonly int[] rates={30,60,90,120,144,165,240};
        readonly int[] heights={720,1080,1440,0};
        readonly int[] qualities={65,80,92};
        volatile LanStream current;
        bool sending,full,receiving,restoring;
        Rectangle saved;
        FormWindowState savedState;
        Size setupSize;
        static int P(int value) {return Ink.Px(value);}
        static T Place<T>(Control container,T control,int x,int y,int w,int h) where T:Control
        {
            container.Controls.Add(control);
            control.SetBounds(P(x),P(y),P(w),P(h));
            return control;
        }
        static Label Caption(Control parent,string text,int x,int y,int w,int h,int size=13,bool bold=false)
        {
            return Place(parent,new Label {Text=text,Font=Ink.Face(size,bold),TextAlign=ContentAlignment.MiddleLeft,
                AutoEllipsis=true,UseMnemonic=false,BackColor=Color.Transparent,ForeColor=bold?Ink.Text:Ink.Muted},x,y,w,h);
        }
        static ActionButton Button(Control parent,string text,int x,int y,int w,Action action,string mode="subtle",string glyph="")
        {
            var button=Place(parent,new ActionButton {Text=text,Mode=mode,Glyph=glyph,AccessibleName=text},x,y,w,36);
            button.Click+=(o,e)=>action();
            return button;
        }
        ComboBox Choice(string caption,int x,int y,int w,int index,params string[] labels)
        {
            Caption(send,caption,x,y,w,22,12,true);
            var c=Place(send,new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,
                AccessibleName=caption,FlatStyle=FlatStyle.Flat,BackColor=Ink.Canvas,ForeColor=Ink.Text,
                Font=Ink.Face(14)},x,y+27,w,30);
            c.Items.AddRange(labels);
            if(labels.Length>0) c.SelectedIndex=index;
            return c;
        }

        protected override bool ShowWithoutActivation {get{return preview;}}
        public LanStreamWindow(bool sample)
        {
            preview=sample;
            AutoScaleMode=AutoScaleMode.None;
            Text="局域网串流  ·  水管远控";
            Font=Ink.Face(13);
            BackColor=Ink.Canvas;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.FixedSingle;
            MaximizeBox=false;
            KeyPreview=true;
            setupSize=new Size(P(612),P(414));
            ClientSize=setupSize;
            home.Dock=viewer.Dock=DockStyle.Fill;
            Controls.Add(home);Controls.Add(viewer);
            viewer.Visible=false;
            Caption(home,"局域网串流",22,13,240,39,23,true);
            sender=Button(home,"发送画面",335,16,121,()=>SelectRole(true),"","\uE7F4");
            receiver=Button(home,"接收画面",464,16,125,()=>SelectRole(false),"","\uE7F8");
            Caption(home,"同网段直连   ·   仅传画面   ·   无需服务器",23,52,564,23);
            Place(home,send,22,89,568,261);
            Place(home,join,22,89,568,261);
            Place(home,live,22,89,568,261);
            note=Caption(home,"",23,359,565,40,12);
            devices=Choice("本机网络",22,18,256,0);
            monitors=Choice("共享屏幕",292,18,254,0);
            limits=Choice("分辨率上限",22,92,169,1,"720p","1080p","1440p","原始尺寸（最高 4K）");
            rate=Choice("目标帧率",204,92,161,3,Array.ConvertAll(rates,n=>n+" FPS"));
            quality=Choice("画质偏好",378,92,168,1,"流畅","均衡","清晰");
            if(sample)
            {
                devices.Items.Add("家庭 WLAN");monitors.Items.Add("主屏    2560 × 1440");
                devices.SelectedIndex=monitors.SelectedIndex=0;
            }
            else
            {
                displays=Screen.AllScreens;
                for(int i=0;i<displays.Length;i++)
                {
                    var d=displays[i];
                    monitors.Items.Add((d.Primary?"主屏":"屏幕 "+(i+1))+"    "+d.Bounds.Width+" × "+d.Bounds.Height);
                    if(d.Primary || i==0) monitors.SelectedIndex=i;
                }
                try {foreach(var d in LanInterface.Available()) devices.Items.Add(d);} catch(System.Net.NetworkInformation.NetworkInformationException) {}
                if(devices.Items.Count>0) devices.SelectedIndex=0;
            }
            Caption(send,"只在你点允许后开始采集。串流时会根据回执自动调整压缩质量。",21,162,528,28,12);
            Caption(send,"串流码 2 分钟内有效，仅可使用一次",21,202,326,36);
            var start=Button(send,"生成串流码",383,202,163,StartSending,"primary","\uE8FA");
            start.Enabled=devices.SelectedIndex>=0 && monitors.SelectedIndex>=0;

            Caption(join,"连接发送端",22,19,510,32,18,true);
            Caption(join,"让另一台 Windows 电脑选择「发送画面」，把生成的串流码粘贴到这里。",22,57,526,28);
            entry=Place(join,new Entry("串流码",80,false,StartReceiving),22,100,524,42);
            Caption(join,"仅连接你信任的设备，发送端还需手动确认。",22,151,524,28,12);
            Button(join,"粘贴串流码",22,202,146,Paste,"subtle","\uE77F");
            Button(join,"连接并观看",383,202,163,StartReceiving,"primary","\uE768");

            title=Caption(live,"",22,20,444,36,19,true);
            instruction=Caption(live,"",22,62,462,42);
            code=Place(live,new TextBox {BorderStyle=BorderStyle.None,ReadOnly=true,AccessibleName="一次性串流码",
                Font=Ink.Face(14),BackColor=Ink.Soft,ForeColor=Ink.Text},22,117,515,28);
            details=Caption(live,"",22,108,520,45,13,true);
            copy=Button(live,"复制串流码",22,198,144,Copy,"primary","\uE8C8");
            pause=Button(live,"暂停串流",22,198,144,Pause,"primary","\uE769");
            accept=Button(live,"允许观看",22,198,144,()=>Respond(true),"primary");
            decline=Button(live,"拒绝",182,198,115,()=>Respond(false));
            stop=Button(live,"停止串流",417,198,129,()=>Reset("已停止本次串流"),"danger");

            Place(viewer,bar,0,0,612,54);
            bar.Dock=DockStyle.Top;
            meters=Caption(bar,"正在接收画面…",14,6,366,42,13,true);
            meters.Anchor=AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top;
            Button(bar,"全屏  F11",391,9,104,ToggleFull).Anchor=AnchorStyles.Top|AnchorStyles.Right;
            Button(bar,"断开",506,9,92,()=>Reset("已断开串流"),"danger").Anchor=AnchorStyles.Top|AnchorStyles.Right;
            viewer.Controls.Add(screen);screen.Dock=DockStyle.Fill;screen.BringToFront();
            screen.DoubleClick+=(o,e)=>ToggleFull();
            SelectRole(true);
        }

        void SelectRole(bool host)
        {
            if(current!=null) return;
            sender.Selected=sending=host;
            receiver.Selected=!host;
            sender.Invalidate();receiver.Invalidate();
            send.Visible=host;join.Visible=!host;live.Visible=false;
            note.Text=host?(devices.SelectedIndex<0?"未找到局域网 IPv4 地址，请连接网络后重新打开此页。":
                "只在可信网络使用。生成串流码时，Windows 可能会询问网络权限。"):
                "画面中双击或按 F11 切换全屏，按 Esc 退出全屏。";
            if(!host && !preview) entry.FocusField();
        }
        void Paste()
        {
            try {entry.Value=Clipboard.GetText().Trim();entry.FocusField();}
            catch {note.Text="无法读取剪贴板，请手动粘贴串流码。";}
        }
        void Copy()
        {
            try {Clipboard.SetText(code.Text);note.Text="已复制串流码，请只发给本次观看的人。";}
            catch {note.Text="剪贴板暂时不可用，请手动复制。";code.SelectAll();}
        }
        void Stage(string heading,string hint,string info="")
        {
            title.Text=heading;instruction.Text=hint;details.Text=info;
            details.Visible=true;
            copy.Visible=code.Visible=accept.Visible=decline.Visible=pause.Visible=false;
            stop.Visible=true;
            code.Clear();
            note.Text="";
        }
        void Pause()
        {
            var link=current;if(link==null) return;
            bool paused=!link.Paused;
            link.SetPaused(paused);
            pause.Text=paused?"恢复串流":"暂停串流";
            pause.Glyph=paused?"\uE768":"\uE769";
            title.Text=paused?"本机已暂停采集":"正在发送画面";
            instruction.Text=paused?"清屏指令将按顺序送达，已发出的画面可能短暂保留。":"仅共享所选屏幕，随时可以暂停或停止。";
        }
        void Respond(bool allow)
        {
            if(current==null) return;
            Stage(allow?"正在启动串流…":"已拒绝观看请求","");
            current.Decide(allow);
        }
        void Post(LanStream link,Action action)
        {
            if(current!=link || !IsHandleCreated) return;
            try {BeginInvoke((MethodInvoker)(()=>{if(current==link && !IsDisposed) action();}));}
            catch(InvalidOperationException) {}
        }
        LanStream BeginSession()
        {
            var link=current=new LanStream();
            sender.Enabled=receiver.Enabled=false;
            send.Visible=join.Visible=false;live.Visible=true;
            link.OnEnd=reason=>Post(link,()=>Reset(reason));
            link.OnNote=message=>Post(link,()=>instruction.Text=message);
            link.OnStats=message=>Post(link,()=>{if(sending) details.Text=message;else meters.Text=message;});
            return link;
        }
        void StartSending()
        {
            if(preview || current!=null || !sending || devices.SelectedIndex<0 || monitors.SelectedIndex<0) return;
            LanOptions settings;
            try
            {
                settings=new LanOptions(displays[monitors.SelectedIndex].Bounds,heights[limits.SelectedIndex],
                    rates[rate.SelectedIndex],qualities[quality.SelectedIndex]);
            }
            catch(ArgumentOutOfRangeException) {note.Text="此屏幕无法按所选尺寸采集，请选择其他屏幕。";return;}
            var link=BeginSession();
            Stage("正在生成串流码…","正在为本次连接创建临时证书。");
            link.OnInvite=value=>Post(link,()=>{
                Stage("等待观看端连接","将下方串流码发给观看端。2 分钟内有效，请勿公开分享。");
                details.Visible=false;code.Text=value;code.Visible=copy.Visible=true;
                note.Text="本机尚未开始采集。关闭窗口会立即使串流码失效。";
            });
            link.OnRequest=peer=>Post(link,()=>{
                Stage("允许这台设备观看吗？",peer+" 请求观看 "+monitors.Text,"对方会看到整个屏幕，包括通知。30 秒内未确认将自动取消。");
                accept.Visible=decline.Visible=true;stop.Visible=false;decline.Focus();
            });
            link.OnStreaming=()=>Post(link,()=>{
                Stage("正在发送画面","仅共享所选屏幕，随时可以暂停或停止。","正在测量实际帧率…");
                pause.Text="暂停串流";pause.Glyph="\uE769";pause.Visible=true;
                note.Text="静止画面会跳过重复帧。回执时间包含传输与解码，Q 表示当前压缩质量。";
            });
            link.Host((LanInterface)devices.SelectedItem,settings);
        }
        void StartReceiving()
        {
            if(preview || current!=null || sending) return;
            var value=entry.Value.Trim();
            if(value.Length!=51 || !value.StartsWith("WTL1-",StringComparison.Ordinal))
            {note.Text="请粘贴完整的 WTL1 串流码。";entry.FocusField();return;}
            var link=BeginSession();
            Stage("正在连接发送端…","正在核验串流码中的证书指纹。");
            link.OnStreaming=()=>Post(link,OpenViewer);
            int pending=0;
            link.OnFrame=picture=>{
                if(Interlocked.Exchange(ref pending,1)!=0) return;
                Post(link,()=>{
                    Interlocked.Exchange(ref pending,0);
                    screen.Picture=picture;screen.Invalidate();
                });
            };
            link.OnBlank=()=>Post(link,()=>{
                screen.Picture=null;screen.Text="发送端已暂停串流";screen.Invalidate();
            });
            link.Join(value);
        }
        void OpenViewer()
        {
            receiving=true;
            WindowState=FormWindowState.Normal;
            saved=Bounds;
            FormBorderStyle=FormBorderStyle.Sizable;
            MaximizeBox=true;
            MinimumSize=SizeFromClientSize(new Size(P(510),P(305)));
            Size area=Screen.FromControl(this).WorkingArea.Size;
            int w=Math.Min(P(1088),Math.Min(area.Width-P(64),(area.Height-P(160))*16/9));
            ClientSize=new Size(w,w*9/16+P(54));
            CenterToParent();
            home.Visible=false;viewer.Visible=true;
            meters.Text="正在接收画面…";screen.Text="正在等待首帧";screen.Focus();
        }
        void ToggleFull()
        {
            if(!receiving || restoring) return;
            if(!full)
            {
                savedState=WindowState;
                WindowState=FormWindowState.Normal;
                Rectangle bounds=Screen.FromControl(this).Bounds;
                normalView=Bounds;
                bar.Visible=false;
                FormBorderStyle=FormBorderStyle.None;
                Bounds=bounds;full=true;
            }
            else
            {
                FormBorderStyle=FormBorderStyle.Sizable;
                Bounds=normalView;WindowState=savedState;
                bar.Visible=true;full=false;
            }
        }
        Rectangle normalView;
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(receiving && (key==Keys.F11 || (key==Keys.Escape && full)))
            {
                if((msg.LParam.ToInt64() & (1L<<30))==0) ToggleFull();
                return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        void CloseSession()
        {
            var link=current;current=null;
            if(link!=null) link.Dispose();
        }
        void Reset(string message)
        {
            CloseSession();
            if(full) ToggleFull();
            if(receiving)
            {
                receiving=false;restoring=true;
                viewer.Visible=false;home.Visible=true;
                screen.Picture=null;
                WindowState=FormWindowState.Normal;MinimumSize=Size.Empty;
                FormBorderStyle=FormBorderStyle.FixedSingle;MaximizeBox=false;
                ClientSize=setupSize;Location=saved.Location;
                restoring=false;
            }
            sender.Enabled=receiver.Enabled=true;
            code.Clear();entry.Value="";
            SelectRole(sending);
            note.Text=message;
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            CloseSession();
            base.OnFormClosed(e);
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing) CloseSession();
            base.Dispose(disposing);
        }

        public static void Render(string dir)
        {
            using(var form=new LanStreamWindow(true))
            {
                form.FormBorderStyle=FormBorderStyle.None;
                form.ShowInTaskbar=false;
                form.StartPosition=FormStartPosition.Manual;
                form.Location=new Point(-8000,-8000);
                form.Show();
                foreach(bool isHost in new[]{true,false})
                {
                    form.SelectRole(isHost);
                    using(var b=new Bitmap(form.Width,form.Height))
                    {
                        form.DrawToBitmap(b,form.ClientRectangle);
                        b.Save(Path.Combine(dir,isHost?"preview-stream.png":"preview-stream-join.png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                form.Hide();
            }
        }
    }
}
