using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm : Form
    {
        static readonly Size DefaultWorkspace=new Size(840,544);
        static readonly Size CompactWorkspace=new Size(736,484);
        static readonly string AppVersion=typeof(WaterTubeMainForm).Assembly.GetName().Version.ToString(3);
        readonly string baseDir;
        readonly DesktopConfig cfg;
        readonly bool preview,diagnostics;
        readonly Timer timer=new Timer { Interval=1000 };
        readonly ToolTip tips=new ToolTip();
        readonly List<Action> palette=new List<Action>();
        readonly string[] pages={"远程连接","设备列表","网络","设置"};
        readonly ActionButton[] nav=new ActionButton[4];
        readonly Panel[] page=new Panel[4];
        Panel rail,header;
        Surface identity,remote,devices,access,options,netBox,wake;
        Label title,feedback,pass,pinLabel,deviceId,localStatus,peerTitle,empty,serverResult,version,approval,localName,policy,fontCredit,macLabel;
        ActionButton manual,pause,share,connect,status,theme,accept,deny,copy,rotate,more,refresh,relay,pinMode,pinPreference;
        ActionButton streamButton,wakeButton;
        readonly ActionButton[] preferences=new ActionButton[6];
        Entry target,secret,ws,token,wolName,wolMac,fingerprint;
        CheckBox control,files,handoff,preferRelay,lanSwitch;
        ListBox list,saved;
        string pin;
        bool closing,fullscreen,changingFull,fullKeyDown;
        Size layoutSize;
        int layoutTab=-1;
        bool layoutHosting;
        int tab;
        Rectangle restore;
        FormWindowState previous;

        static int P(int value) {return Ink.Px(value);}
        static string FormatId(string id) {return !Pairing.IsId(id)?id:id.Substring(0,3)+" "+id.Substring(3,3)+" "+id.Substring(6);}
        // Round the two edges together. At fractional DPI, separately rounding a
        // position and width can leave neighboring controls a pixel out of alignment.
        static void Place(Control c,int x,int y,int width,int height)
        {
            int left=P(x),top=P(y);
            c.SetBounds(left,top,P(x+width)-left,P(y+height)-top);
        }
        protected override bool ShowWithoutActivation {get{return preview;}}

        // Reserve space around the entire window, including the native title bar.
        // Keep the requested DPI until the compact layout would no longer fit.
        static Size InitialWorkspace(Size area,Size frame,float dpi,out float scale)
        {
            int width=Math.Max(1,(int)(area.Width*.9)-frame.Width);
            int height=Math.Max(1,(int)(area.Height*.9)-frame.Height);
            scale=Math.Min(dpi/96f,Math.Min(width/(float)CompactWorkspace.Width,height/(float)CompactWorkspace.Height));
            return new Size(Math.Min(width,(int)Math.Round(DefaultWorkspace.Width*scale)),
                Math.Min(height,(int)Math.Round(DefaultWorkspace.Height*scale)));
        }

        public WaterTubeMainForm(string folder, bool previewOnly=false, bool checkOnly=false)
        {
            diagnostics=checkOnly;
            preview=previewOnly || checkOnly;
            baseDir=folder;
            cfg=previewOnly?new DesktopConfig {DeviceId="683205914"}:DesktopConfig.Load(folder);
            pin=preview?"482617":Pairing.Digits(6);
            network=new LocalNetwork(cfg.DeviceId);
            host=new NativeHostEngine(cfg,preview);
            AutoScaleMode=AutoScaleMode.None;
            DoubleBuffered=true;
            KeyPreview=true;
            Text="水管远控  ·  WaterTube Remote";
            StartPosition=FormStartPosition.CenterScreen;
            Size workspace=DefaultWorkspace;
            // Hidden diagnostics also need the form handle for BeginInvoke.
            using(var g=CreateGraphics())
            {
                if(preview) Ink.Scale=1;
                else workspace=InitialWorkspace(Screen.PrimaryScreen.WorkingArea.Size,SizeFromClientSize(Size.Empty),g.DpiX,out Ink.Scale);
            }
            Font=Ink.Face(13);
            MinimumSize=SizeFromClientSize(new Size(P(CompactWorkspace.Width),P(CompactWorkspace.Height)));
            ClientSize=workspace;
            string ico=Path.Combine(folder,"assets","icon.ico");
            Icon=File.Exists(ico)?new Icon(ico,48,48):SystemIcons.Application;
            WindowStyle.Apply(this);
            WindowStyle.Tooltips(tips);
            Build();
            ChangePage(0);
            ApplyTheme();
            RefreshState();
            Resize+=(s,e)=>WindowResized();
            KeyDown+=(s,e)=>
            {
                if (e.KeyCode==Keys.F11)
                {
                    if(!fullKeyDown) {fullKeyDown=true;ToggleFull();}
                    e.Handled=true;
                }
                if (fullscreen && e.KeyCode==Keys.Escape) { ToggleFull(); e.Handled=true; }
                if (e.Control && e.KeyCode==Keys.K) {OpenConsole();e.SuppressKeyPress=true;}
                if (e.Control && e.KeyCode==Keys.L) {ChangePage(0); target.FocusField(); e.Handled=true;}
            };
            KeyUp+=(s,e)=>{if(e.KeyCode==Keys.F11)fullKeyDown=false;};
            Deactivate+=(s,e)=>fullKeyDown=false;
            if (preview) return;
            InitializeTray();
            Shown+=(s,e)=>
            {
                ShowTray();
                StartNetwork();
                if (!String.IsNullOrEmpty(cfg.LoadNotice)) Notice(cfg.LoadNotice);
                else if(cfg.AutoCheckUpdate) CheckUpdate();
            };
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if(e.CloseReason==CloseReason.UserClosing && cfg.CloseToTray && !exitRequested && HideToTray())
                e.Cancel=true;
            base.OnFormClosing(e);
            if(e.Cancel || closing) return;
            closing=true;
            ClearPending();
            awaitingReplies.Clear();
            timer.Stop();
            End("",true);
            network.Dispose();
            if(socket!=null) socket.Dispose();
            DisposeTray();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) {DisposeTray();timer.Dispose();tips.Dispose();if(network!=null)network.Dispose();}
            base.Dispose(disposing);
        }

        void ToggleFull()
        {
            if (changingFull) return;
            changingFull=true;
            try
            {
                if (!fullscreen)
                {
                    previous=WindowState;
                    restore=previous==FormWindowState.Normal?Bounds:RestoreBounds;
                    var display=Screen.FromControl(this).Bounds;
                    WindowState=FormWindowState.Normal;
                    FormBorderStyle=FormBorderStyle.None;
                    Bounds=display;
                }
                else { FormBorderStyle=FormBorderStyle.Sizable;Bounds=restore;WindowState=previous; }
                fullscreen=!fullscreen;
            }
            finally { changingFull=false;Reflow(); }
        }

        Label Caption(Control parent,string text,int size=13,bool bold=false,bool muted=false)
        {
            var label=new Label {Text=text,Font=Ink.Face(size,bold),TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,AutoEllipsis=true,BackColor=Color.Transparent};
            palette.Add(()=>label.ForeColor=muted?Ink.Muted:Ink.Text);
            parent.Controls.Add(label);return label;
        }
        ActionButton ButtonFor(Control parent,string text,string glyph,Action action,string mode="",string hint="")
        {
            var b=new ActionButton{Text=text,Glyph=glyph,Mode=mode,AccessibleName=hint==""?text:hint};
            if(hint!="") tips.SetToolTip(b,hint);
            b.Click+=(s,e)=>action();
            parent.Controls.Add(b);return b;
        }
        Entry Input(Control parent,string label,int max,bool masked,Action enter)
        {
            var field=new Entry(label,max,masked,enter);
            parent.Controls.Add(field);palette.Add(field.Apply);return field;
        }
        CheckBox Check(Control parent,string label,int y,bool initial,Action<bool> set)
        {
            var box=new RoundedCheck {Text=label,Checked=initial,SwitchStyle=true};
            palette.Add(()=>box.ForeColor=Ink.Text);
            Place(box,19,y,238,30);parent.Controls.Add(box);
            box.CheckedChanged+=(s,e)=>{set(box.Checked);Save();RefreshState();};
            return box;
        }
        Surface Sheet(Control parent,string text)
        {
            var box=new Surface();
            parent.Controls.Add(box);
            if(text.Length==0)return box;
            var label=Caption(box,text,16,true);
            Place(label,17,12,text.Length*16+16,26);
            return box;
        }
        ListBox Rows(Control parent)
        {
            var rows=new ListBox {BorderStyle=BorderStyle.None,IntegralHeight=false,Font=Ink.Face(13),ItemHeight=P(28),DrawMode=DrawMode.OwnerDrawFixed};
            palette.Add(()=>{rows.ForeColor=Ink.Text;rows.BackColor=Ink.Sheet;});
            rows.DrawItem+=(s,e)=>
            {
                if(e.Index<0 || e.Index>=rows.Items.Count) return;
                bool selected=(e.State&DrawItemState.Selected)!=0;
                using(var brush=new SolidBrush(Ink.Sheet)) e.Graphics.FillRectangle(brush,e.Bounds);
                if(selected) Ink.Round(e.Graphics,Rectangle.Inflate(e.Bounds,-P(2),-P(1)),7,Ink.Soft,Color.Empty);
                var rc=e.Bounds;rc.Inflate(-P(10),0);
                TextRenderer.DrawText(e.Graphics,rows.Items[e.Index].ToString(),rows.Font,rc,selected?Ink.Blue:Ink.Text,
                    TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
            };
            parent.Controls.Add(rows);return rows;
        }
        bool Save()
        {
            if (preview || cfg.Save(baseDir)) return true;
            Notice("无法保存设置，改动仅本次生效");
            return false;
        }
        void Notice(string text) {feedback.Text=text;}
        void Build()
        {
            rail=new BufferedPanel(); Controls.Add(rail);
            var logo=new PictureBox {SizeMode=PictureBoxSizeMode.Zoom};
            // Read a PNG frame directly. Some .NET Framework Icon.ToBitmap versions
            // interpret compressed ICO frames as raw Windows bitmap pixels.
            byte[] ico=File.Exists(Path.Combine(baseDir,"assets","icon.ico")) ? File.ReadAllBytes(Path.Combine(baseDir,"assets","icon.ico")) : new byte[0];
            for(int i=6;i+16<=ico.Length && i<6+16*BitConverter.ToUInt16(ico,4);i+=16)
            {
                if(ico[i]!=64)continue;
                using(var stream=new MemoryStream(ico,BitConverter.ToInt32(ico,i+12),BitConverter.ToInt32(ico,i+8)))
                using(var frame=Image.FromStream(stream)) logo.Image=new Bitmap(frame);
                break;
            }
            logo.Disposed+=(o,e)=>{if(logo.Image!=null)logo.Image.Dispose();};
            Place(logo,16,19,33,33);rail.Controls.Add(logo);
            Place(Caption(rail,"水管远控",16,true),55,14,86,23);
            Place(Caption(rail,"WaterTube",12,false,true),56,38,86,19);
            var glyphs=new[]{"\uE8AF","\uE7F8","\uE774","\uE713"};
            for(int i=0;i<4;i++)
            {
                int index=i;
                nav[i]=ButtonFor(rail,pages[i],glyphs[i],()=>ChangePage(index),"nav");
                Place(nav[i],10,74+(i==0?0:i+1)*42,126,37);
            }
            page[0]=new BufferedPanel {Visible=false};
            Controls.Add(page[0]);
            streamButton=ButtonFor(rail,"局域网串流","\uE7F4",OpenLanStream,"nav","在独立窗口打开局域网串流");
            streamButton.Name="lanStream";
            Place(streamButton,10,116,126,37);
            Place(ButtonFor(rail,"命令行","\uE756",OpenConsole,"nav","打开水管命令行  Ctrl + K"),10,284,126,37);
            toTray=ButtonFor(rail,"收起到托盘","\uE74A",()=>HideToTray(),"nav","收起到托盘，保持后台运行");
            theme=ButtonFor(rail,"深色模式","\uE708",()=>{cfg.Theme=Ink.Night?"pearl":"twilight";Save();ApplyTheme();},"nav");
            version=Caption(rail,"v"+AppVersion+"  Windows x64",11,false,true);
            fontCredit=Caption(rail,AppFonts.FamilyName==AppFonts.Preferred?"字体  HarmonyOS Sans":"字体  系统回退",11,false,true);
            header=new BufferedPanel();Controls.Add(header);
            title=Caption(header,"",21,true);
            manual=ButtonFor(header,"网页配对","\uE774",OpenManual,"subtle","用网页、手机或 Mac 生成的邀请配对");
            status=ButtonFor(header,"仅手动配对","\uE839",()=>{if(active!=null&&active.Approved)End("已断开",true);else ChangePage(2);},"","查看连接状态");
            var full=ButtonFor(header,"","\uE740",ToggleFull,"","全屏  F11");full.Name="full";
            feedback=Caption(this,"",12,false,true); feedback.AccessibleRole=AccessibleRole.StatusBar;
            identity=Sheet(page[0],"本机信息");identity.Identity=true;
            localName=Caption(identity,preview?"STUDIO-PC":Environment.MachineName,12,false,true);
            Place(Caption(identity,"设备码",13,false,true),18,54,160,22);
            deviceId=Caption(identity,FormatId(cfg.DeviceId),26,true);
            copy=ButtonFor(identity,"","\uE8C8",()=>{try{Clipboard.SetText(cfg.DeviceId);Notice("已复制本机设备码");}catch{Notice("剪贴板暂时不可用");}},"","复制设备码");
            pinLabel=Caption(identity,"临时密码",13,false,true);
            Place(pinLabel,18,122,213,22);
            pass=Caption(identity,"",16,true);
            pinMode=ButtonFor(identity,"密码选项  ▾","",()=>PasswordMenu(pinMode),"","切换临时密码设置");
            rotate=ButtonFor(identity,"","\uE72C",NewPin,"","更换临时密码");
            share=ButtonFor(identity,"开启共享","\uE8FA",UpdateSharing,"subtle");
            pause=ButtonFor(identity,"暂停","\uE769",ToggleSharingPause,"subtle","暂停或继续当前共享");
            localStatus=Caption(identity,"",12,false,true);
            remote=Sheet(page[0],"连接远程设备");
            Place(Caption(remote,"对方设备码",13,false,true),18,54,184,22);
            target=Input(remote,"对方设备码",13,false,()=>secret.FocusField());
            Place(Caption(remote,"临时密码",13,false,true),18,122,184,22);
            secret=Input(remote,"临时密码",6,true,Dial);
            connect=ButtonFor(remote,"连接设备","\uE72A",Dial,"primary");
            connect.Font=Ink.Face(14,true);
            policy=Caption(remote,"优先直连，连接前由对方确认",12,false,true);
            relay=ButtonFor(remote,"接力码","\uE71B",OpenRelay,"","使用一次性接力码");
            devices=Sheet(page[0],"");
            peerTitle=Caption(devices,"在线设备",15,true);
            more=ButtonFor(devices,"全部设备  ›","",()=>ChangePage(1));
            refresh=ButtonFor(devices,"","\uE72C",()=>{if(authenticated)SendWsJson(new Packet{{"type","list-peers"}});network.Announce();RefreshDevices();Notice("设备列表已刷新");},"","刷新设备列表");
            list=Rows(devices);tips.SetToolTip(list,"双击设备即可填入设备码");
            list.DoubleClick+=(s,e)=>PickDevice();
            list.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter)PickDevice();};
            empty=Caption(devices,"暂未发现设备。请在另一台电脑上开启共享。",13,false,true);
            empty.TextAlign=ContentAlignment.MiddleCenter;
            approval=Caption(devices,"",13,true);
            accept=ButtonFor(devices,"允许本次连接","",Approve,"primary");
            deny=ButtonFor(devices,"拒绝","",()=>End("已拒绝连接",true),"danger");
        }

        // A tray-only session never needs the secondary controls or their menus.
        // Keep each page once visited so switching tabs preserves unsaved edits.
        void EnsurePage(int index)
        {
            if(page[index]!=null) return;
            int first=palette.Count;
            page[index]=new BufferedPanel {Visible=false};
            Controls.Add(page[index]);
            if(index==1) BuildWakePage();
            else if(index==2) BuildNetworkPage();
            else BuildSettingsPage();
            for(int i=first;i<palette.Count;i++) palette[i]();
            RefreshToolState();
        }

        void BuildWakePage()
        {
            wake=Sheet(page[1],"局域网唤醒");
            Place(Caption(wake,"设备名称",13,false,true),18,45,132,23);
            wolName=Input(wake,"设备名称",36,false,()=>wolMac.FocusField());
            macLabel=Caption(wake,"MAC 地址",13,false,true);
            wolMac=Input(wake,"MAC 地址",17,false,Wake);
            wakeButton=ButtonFor(wake,"保存并唤醒","",Wake,"primary");
            saved=Rows(wake);saved.DoubleClick+=(s,e)=>{int i=saved.SelectedIndex; if(i>=0){wolName.Value=Field(cfg.WolDevices[i],"name");wolMac.Value=Field(cfg.WolDevices[i],"mac");Wake();}};
            RefreshWol();
        }

        void BuildNetworkPage()
        {
            netBox=Sheet(page[2],"信令服务");
            Place(Caption(netBox,"中转无需开启局域网。局域网或 P2P 直连可能触发 Windows 联网提示。",12,false,true),18,40,524,23);
            Place(Caption(netBox,"服务器地址   ·   wss://remote.example.com/ws"),18,74,465,22);
            ws=Input(netBox,"信令地址",512,false,()=>token.FocusField());ws.Value=cfg.CustomWsUrl;
            Place(Caption(netBox,"访问令牌"),18,143,75,22);
            Place(ButtonFor(netBox,"复制令牌","\uE8C8",()=>{
                if(token.Value.Length==0){Notice("当前没有令牌");return;}
                try{Clipboard.SetText(token.Value);Notice("已复制访问令牌，请只分享给可信设备");}catch{Notice("剪贴板暂时不可用");}
            }),96,140,102,28);
            token=Input(netBox,"访问令牌",512,true,ApplyServer);token.Value=cfg.CustomToken;
            Place(Caption(netBox,"证书指纹   ·   仅自签名服务器需要，填写 SHA-256"),18,213,465,22);
            fingerprint=Input(netBox,"证书指纹",100,false,ApplyServer);fingerprint.Value=cfg.CertPin;
            Place(ButtonFor(netBox,"保存并连接","",ApplyServer,"primary"),18,293,126,37);
            Place(ButtonFor(netBox,"测试延迟","",PingServer,"subtle"),154,293,108,37);
            serverResult=Caption(netBox,serverLatency,13,false,true);
            preferRelay=Check(netBox,"连接时优先使用 TCP 中转",346,cfg.PreferRelay,v=>cfg.PreferRelay=v);
            lanSwitch=Check(netBox,"启用局域网发现与连接",346,cfg.LanEnabled,v=>
            {
                cfg.LanEnabled=v;
                ApplyLanMode();
                if(!v) Notice("已关闭局域网发现与连接。仍可使用服务器和网页配对");
                else if(network.Discovering && (!sharing || network.Listening)) Notice("局域网已启用。请只在可信网络中使用");
            });
            tips.SetToolTip(lanSwitch,"同一网络的两台电脑都要开启。发现使用 UDP 8788，共享期间另用 TCP 8789");
            tips.SetToolTip(preferRelay,"仅用于支持 TCP 中转的服务器。未勾选时优先尝试 P2P 直连");
            Place(lanSwitch,274,346,255,30);
        }

        void BuildSettingsPage()
        {
            access=Sheet(page[3],"共享权限");
            control=Check(access,"允许操作键盘和鼠标",48,cfg.AllowControl,v=>cfg.AllowControl=v);
            files=Check(access,"允许接收文件",86,cfg.AllowFiles,v=>cfg.AllowFiles=v);
            handoff=Check(access,"允许接力，每次重新确认",124,cfg.AllowRelay,v=>{cfg.AllowRelay=v;PublishHostSettings();});
            pinPreference=ButtonFor(access,"","",()=>PasswordMenu(pinPreference),"subtle");
            Place(Caption(access,"免密码时，仍需在本机确认每次连接。",12,false,true),18,213,239,37);
            Place(ButtonFor(access,"打开收件目录","\uE8B7",OpenDownloads,"subtle"),18,262,148,36);
            options=Sheet(page[3],"应用偏好");
            Check(options,"最小化时收起到托盘",48,cfg.MinimizeToTray,v=>cfg.MinimizeToTray=v);
            Check(options,"点关闭按钮时在托盘后台运行",86,cfg.CloseToTray,v=>cfg.CloseToTray=v);
            Check(options,"开机时启动水管远控",124,!preview&&IsAutoStartEnabled(),SetAutoStart);
            Check(options,"启动时检查新版本",162,cfg.AutoCheckUpdate,v=>cfg.AutoCheckUpdate=v);
            Place(Caption(options,"WaterTube Remote     "+AppVersion,14,true),18,207,239,28);
            preferences[0]=ButtonFor(options,"检查更新","",CheckUpdate,"subtle");
            preferences[1]=ButtonFor(options,"版本发布页","\uE8A7",()=>Process.Start("https://github.com/Watertube-bilibili/watertube-remote/releases"));
            preferences[2]=ButtonFor(options,"本机 CMD","",()=>LocalTerminal(false),"subtle");
            preferences[3]=ButtonFor(options,"本机 PowerShell","",()=>LocalTerminal(true),"subtle");
            preferences[4]=ButtonFor(options,"退出应用","",ExitApplication,"subtle");
            preferences[5]=ButtonFor(options,"预览远控窗口","\uE7F4",()=>new RemoteViewerForm(this,"demo","离线预览",NativeHostEngine.GetMonitorsList(),null,true).Show(),"subtle");
        }


        void SetPinMode(int mode)
        {
            if (Busy) return;
            skipNext=mode==1;
            cfg.PinOff=mode==2;
            bool savedMode=Save();NewPin();
            if (savedMode) Notice(mode==0?"已开启临时密码":mode==1?"仅下一次允许的连接免密码，拒绝请求不消耗次数":"已关闭密码，仍需手动允许每次连接。可在设置里重新开启");
        }

        void PasswordMenu(Control anchor)
        {
            if (Busy)return;
            if (anchor==pinMode && OptionalPin) {SetPinMode(0);return;}
            BuildPasswordMenu().Show(anchor,0,anchor.Height+P(4));
        }

        PopupMenu BuildPasswordMenu()
        {
            var menu=new PopupMenu {MinimumRowWidth=255};
            menu.AddOption("开启临时密码",()=>SetPinMode(0),!OptionalPin,"\uE72E",detail:"连接时验证本机临时密码");
            menu.AddOption("仅下次免密码",()=>SetPinMode(1),skipNext,"\uE823",detail:"允许一次连接后自动恢复");
            menu.AddOption("始终免密码",()=>SetPinMode(2),!skipNext && cfg.PinOff,"\uE785",detail:"每次连接仍需你在本机确认");
            return menu;
        }

        SheetDialog BuildRelayEntry()
        {
            var popup=new SheetDialog("接力连接",368,166,"\uE71B");
            var note=new Label {Text="输入对方提供的 6 位接力码",ForeColor=Ink.Muted,
                TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            popup.Body.Controls.Add(note);Place(note,22,0,324,28);
            Entry code=null;
            Action submit=()=>{
                string value=code.Value.Trim();
                if(value.Length!=6) {note.Text="请填入完整的 6 位接力码";code.FocusField();return;}
                Claim(value);popup.Close();
            };
            code=new Entry("接力码",6,false,submit);
            popup.Body.Controls.Add(code);Place(code,22,37,324,44);
            Place(ButtonFor(popup.Body,"取消","",popup.Close,"subtle"),118,102,95,40);
            Place(ButtonFor(popup.Body,"确认接力","\uE72A",submit,"primary"),225,102,121,40);
            popup.Shown+=(s,e)=>code.FocusField();
            return popup;
        }
        void OpenRelay()
        {
            if (Busy) return;
            using(var popup=BuildRelayEntry()) popup.ShowDialog(this);
        }
        void PickDevice()
        {
            Device selected=list.SelectedItem as Device;
            if(selected==null || Busy)return;
            target.Value=FormatId(selected.Id);secret.Value="";ChangePage(0);
            if(selected.PinOptional) {Notice("对方已免密码，直接点击连接即可");connect.Focus();} else secret.FocusField();
        }
        void RefreshWol()
        {
            saved.Items.Clear();
            foreach(var item in cfg.WolDevices) saved.Items.Add(Field(item,"name")+"        "+Field(item,"mac"));
        }
        void Wake()
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(wolMac.Value,@"^([A-Fa-f0-9]{2}[:-]?){5}[A-Fa-f0-9]{2}$")) {Notice("请输入有效的 MAC 地址");return;}
            try
            {
                NetTools.SendWol(wolMac.Value,"255.255.255.255");
                cfg.WolDevices.RemoveAll(x=>Field(x,"mac")==wolMac.Value);
                cfg.WolDevices.Insert(0,new Packet{{"name",wolName.Value},{"mac",wolMac.Value}});
                Save();RefreshWol();Notice("已发出唤醒请求");
            }
            catch(Exception ex){Notice("唤醒失败  "+ex.Message);}
        }
        void OpenDownloads()
        {
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads","WaterTubeRemote");
            Directory.CreateDirectory(dir);Process.Start("explorer.exe","\""+dir+"\"");
        }
        void ApplyServer()
        {
            if(Busy){Notice("请先断开当前会话");return;}
            string url=ws.Value.Trim();
            if(url!=""&&!SignalSocket.ValidUrl(url)) {Notice("公网信令请使用 wss:// 地址，令牌须单独填写");return;}
            string digest=fingerprint.Value.Trim().Replace(":","").Replace(" ","").ToUpperInvariant();
            if (url!="" && digest!="" && (!url.StartsWith("wss://",StringComparison.OrdinalIgnoreCase) || !System.Text.RegularExpressions.Regex.IsMatch(digest,@"^[A-F0-9]{64}$")))
            { Notice("请填写完整的 SHA-256 证书指纹，或在使用公认 CA 证书时留空"); return; }
            cfg.CertPin=url==""?"":digest;fingerprint.Value=cfg.CertPin;
            cfg.CustomWsUrl=url;cfg.CustomToken=url==""?"":token.Value.Trim();token.Value=cfg.CustomToken;
            bool savedServer=Save();serverResult.Text=serverLatency="";Reconnect();if(savedServer) Notice(url==""?"已清除服务器配置，当前"+OfflineLabel:"已保存服务器配置");
        }
        async void CheckUpdate()
        {
            Notice("正在检查更新…");
            try
            {
                using(var client=new WebClient())
                {
                    client.Headers.Add("User-Agent","WaterTube-Remote/"+AppVersion);
                    var response=await client.DownloadStringTaskAsync("https://api.github.com/repos/Watertube-bilibili/watertube-remote/releases/latest");
                    string tag=Field(JsonHelper.DeserializeDict(response),"tag_name").TrimStart('v','V');
                    Notice(NetTools.CompareSemver(tag,AppVersion)>0?"发现新版 "+tag+"，可从版本发布页下载安装":"已是最新版本");
                }
            }
            catch {Notice("未能检查更新，请稍后再试");}
        }

        void ChangePage(int index)
        {
            if (active!=null && active.Asked && !active.Approved && index!=0) return;
            if(tab==index && nav[index].Selected) return;
            SuspendLayout();
            try
            {
                int old=tab;
                EnsurePage(index);
                tab=index;
                if(index<2 && devices.Parent!=page[index]) devices.Parent=page[index];
                title.Text=pages[index];feedback.Text="";
                more.Visible=index==0 && !(active!=null && active.Asked && !active.Approved);
                Reflow();
                nav[old].Selected=false;
                nav[index].Selected=true;
                nav[old].Invalidate();nav[index].Invalidate();
                page[index].Visible=true;
                if(old!=index) page[old].Visible=false;
            }
            finally { ResumeLayout(false); }
        }

        void ApplyTheme()
        {
            Ink.Night=cfg.Theme=="twilight";
            WindowStyle.Refresh(this);
            BackColor=Ink.Canvas; rail.BackColor=Ink.Sheet;
            theme.Text=Ink.Night?"浅色模式":"深色模式";
            theme.Glyph=Ink.Night?"\uE706":"\uE708";
            foreach(var apply in palette) apply();
            Invalidate(true);
        }

        void RefreshDevices()
        {
            var rows=new List<Device>(nearby.Values);
            foreach(var peer in online.Values) if(!nearby.ContainsKey(peer.Id)) rows.Add(peer);

            // Discovery updates Seen every few seconds. Leave the native list alone
            // when the displayed rows haven't changed, including while scrolling.
            bool changed=list.Items.Count!=rows.Count;
            for(int i=0; !changed && i<rows.Count; i++)
            {
                var old=(Device)list.Items[i];
                var peer=rows[i];
                changed=old.Id!=peer.Id || old.Name!=peer.Name || old.PinOptional!=peer.PinOptional ||
                    !Equals(old.Address,peer.Address);
            }
            if(changed)
            {
                var selected=list.SelectedItem as Device;
                int top=list.TopIndex;
                var first=top>=0 && top<list.Items.Count?(Device)list.Items[top]:null;
                list.BeginUpdate();
                try
                {
                    list.Items.Clear();
                    list.Items.AddRange(rows.ToArray());
                    if(selected!=null) list.SelectedIndex=rows.FindIndex(d=>d.Id==selected.Id);
                    if(first!=null && rows.Count>0)
                    {
                        int at=rows.FindIndex(d=>d.Id==first.Id);
                        list.TopIndex=at<0?Math.Min(top,rows.Count-1):at;
                    }
                }
                finally { list.EndUpdate(); }
            }
            peerTitle.Text="在线设备   "+rows.Count;
            bool approving=active!=null && active.Asked && !active.Approved;
            empty.Text=!network.Discovering && cfg.CustomWsUrl.Length==0?
                "在「网络」开启局域网发现，或连接同一台信令服务器。":"暂未发现设备。请在另一台电脑上开启共享。";
            empty.Visible=!approving && rows.Count==0;
            list.Visible=!approving && rows.Count!=0;
        }

        void ShowApproval(string name,bool handover)
        {
            ChangePage(0);
            approval.Text=CleanName(name)+(handover?" 请求接力":" 请求连接")+"   ·   "+(cfg.AllowControl?"允许控制电脑":"仅查看屏幕")+(cfg.AllowFiles?"，可发文件":"");
            TrayMessage("有新的连接请求，单击查看。需要你在主窗口确认。");
            RefreshState();
        }

        void RefreshToolState()
        {
            if(lanSwitch!=null) preferRelay.Enabled=lanSwitch.Enabled=!Busy;
            if(pinPreference==null) return;
            pinPreference.Text="临时密码    "+(skipNext?"下次免密码":cfg.PinOff?"已关闭":"已开启")+"    ▾";
            pinPreference.Enabled=control.Enabled=files.Enabled=handoff.Enabled=!Busy;
        }

        void RefreshState()
        {
            bool incoming=active!=null && active.Host;
            bool approving=incoming&&active.Asked&&!active.Approved;
            bool hosting=incoming&&active.Approved;
            pause.Visible=hosting;
            pause.Text=hosting&&active.Paused?"继续":"暂停";
            pause.Glyph=hosting&&active.Paused?"\uE768":"\uE769";
            pinLabel.Text=hosting?"共享状态   ·   "+active.Route:"临时密码";
            pass.Text=hosting?(active.Paused?"已暂停":"共享中"):OptionalPin?(skipNext?"下次免密码":"已关闭"):!sharing?"••••••":pin;
            pinMode.Text=OptionalPin?"启用密码":"密码选项  ▾";
            manual.Enabled=!Busy;
            pinMode.Enabled=!Busy;
            bool deviceCodes=network.Listening || registered;
            if(hosting) localStatus.Text="对方  "+active.Name;
            else if(!sharing) localStatus.Text=cfg.CustomWsUrl.Length==0 && !network.Discovering?
                "开启后可使用上方的「网页配对」":"开启后，对方可用设备码请求连接";
            else if(deviceCodes) localStatus.Text=network.Listening?
                (registered?"局域网与公网已开启":"局域网共享已开启，连接前需要确认"):"已在服务器上线，连接前需要确认";
            else localStatus.Text=cfg.CustomWsUrl.Length==0?"等待网页配对 · 可在「网络」开启局域网":"等待信令注册，也可使用网页配对";
            share.Text=incoming?"断开连接":sharing?"关闭共享":"开启共享";
            share.Glyph=incoming?"\uE71A":sharing?"\uE711":"\uE8FA";
            share.Mode=sharing?"danger":"subtle";
            share.Enabled=incoming||!Busy;
            rotate.Visible=!OptionalPin;rotate.Enabled=sharing&&!Busy;
            RefreshToolState();
            status.Text=active!=null&&active.Approved?active.Route+"  ·  断开":networkState;
            status.Glyph=active!=null&&active.Approved?"\uE711":"\uE839";
            status.Mode=active!=null&&active.Approved?"danger":"";
            connect.Text=Busy?(active!=null&&active.Approved?"断开连接":"取消连接"):"连接设备";
            connect.Enabled=!incoming;
            target.Enabled=secret.Enabled=relay.Enabled=!Busy;
            policy.Text=Busy?(approving?"请确认下方的连接请求":active!=null&&active.Approved?active.Route+"  ·  已连接":"正在建立加密连接…"):"对方已关闭密码时，密码框留空即可";
            peerTitle.Visible=refresh.Visible=!approving;more.Visible=!approving&&tab==0;
            accept.Visible=deny.Visible=approval.Visible=approving;
            RefreshDevices();RefreshTray();Reflow();
        }

        void Reflow()
        {
            if (changingFull || version==null || ClientSize.Width<50 || WindowState==FormWindowState.Minimized)return;
            bool hosting=active!=null && active.Host && active.Approved;
            if(layoutSize==ClientSize && layoutTab==tab && layoutHosting==hosting) return;
            layoutSize=ClientSize;layoutTab=tab;layoutHosting=hosting;
            int w=(int)Math.Round(ClientSize.Width/Ink.Scale),h=(int)Math.Round(ClientSize.Height/Ink.Scale);
            const int railWidth=146,gap=12;
            int margins=28+Math.Min(36,Math.Max(0,w-CompactWorkspace.Width)/6);
            int full=Math.Min(980,w-railWidth-margins);
            int left=railWidth+(w-railWidth-full)/2;
            int top=Math.Max(0,(h-704)/3);
            int room=Math.Min(750,h-top-88);
            int col=(full-gap)/2;
            int col2=full-col-gap;
            rail.SetBounds(0,0,P(railWidth),ClientSize.Height);
            Place(toTray,10,h-144,126,37);Place(theme,10,h-102,126,37);
            Place(version,14,h-55,130,20);Place(fontCredit,14,h-34,130,20);
            header.SetBounds(P(left),P(top+10),P(full),P(40));Place(title,0,0,178,40);
            Place(manual,full-300,3,106,34);Place(status,full-186,3,146,34);Place(header.Controls["full"],full-34,3,34,34);
            Place(feedback,left,top+room+62,full,24);
            page[tab].SetBounds(P(left),P(top+60),P(full),P(room));
            if(tab==2)
            {
                Place(netBox,0,0,full,Math.Min(room,400));
                Place(ws,18,100,full-36,36);Place(token,18,170,full-36,36);Place(fingerprint,18,240,full-36,36);Place(serverResult,274,293,full-292,37);
                return;
            }
            if(tab==3)
            {
                Place(access,0,0,col,Math.Min(400,room));Place(options,col+gap,0,col2,Math.Min(400,room));
                Place(pinPreference,18,172,col-36,36);
                int buttonWidth=(col2-74)/2;
                for(int i=0;i<preferences.Length;i++)
                    Place(preferences[i],i%2==0?18:26+buttonWidth,246+i/2*46,i%2==0?buttonWidth:col2-44-buttonWidth,36);
                return;
            }
            // Leave enough vertical space for two complete device rows at minimum height.
            int boxHeight=Math.Min(310,room-120);
            Place(identity,0,0,col,boxHeight);Place(remote,col+gap,0,col2,boxHeight);
            Place(localName,99,13,col-167,26);
            Place(deviceId,15,78,col-76,39);Place(copy,col-51,80,34,34);
            Place(pass,17,146,col-163,38);Place(rotate,col-145,148,34,34);Place(pinMode,col-110,148,96,34);
            Place(share,18,boxHeight-83,col-36-(hosting?88:0),38);
            Place(pause,col-98,boxHeight-83,80,38);
            Place(localStatus,18,boxHeight-43,col-34,38);
            Place(target,18,79,col2-36,37); Place(secret,18,147,col2-36,37);
            Place(connect,18,boxHeight-83,col2-36,38);
            Place(policy,18,boxHeight-43,col2-34,38);
            Place(relay,col2-102,9,88,32);
            int dy=tab==1?0:boxHeight+gap,dh=tab==1?room-202:room-dy;
            Place(devices,0,dy,full,dh);
            Place(peerTitle,17,8,105,28);Place(refresh,122,7,30,30);
            Place(more,full-113,7,98,30);
            int rows=Math.Max(1,P(dh-50)/list.ItemHeight);
            list.SetBounds(P(16),P(40),P(full-32),rows*list.ItemHeight);
            Place(empty,18,39,full-36,dh-49);
            Place(approval,18,0,full-240,dh);Place(accept,full-212,(dh-38)/2,116,38);Place(deny,full-88,(dh-38)/2,70,38);
            if(tab!=1) return;
            int nameWidth=(full-200)/2;
            Place(wake,0,room-190,full,190);
            saved.SetBounds(P(18),P(120),P(full-36),2*saved.ItemHeight);
            Place(wolName,18,71,nameWidth,36);Place(macLabel,30+nameWidth,45,165,23);
            Place(wolMac,30+nameWidth,71,full-nameWidth-178,36);Place(wakeButton,full-136,71,118,36);
        }

        public void RenderPreviewSnapshots(string dir)
        {
            if(!preview) throw new InvalidOperationException();
            Directory.CreateDirectory(dir);
            MinimumSize=Size.Empty;
            FormBorderStyle=FormBorderStyle.None;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.Manual;
            Location=new Point(-8000,-8000);
            Show();
            for(int index=0;index<7;index++)
            {
                ClientSize=index==2?CompactWorkspace:index==6?new Size(1920,1080):DefaultWorkspace;
                cfg.Theme=index==1?"twilight":"pearl";
                sharing=index==1;
                ChangePage(index>=3 && index<=5 ? index-2 : 0);
                ApplyTheme();RefreshState();Reflow();
                Application.DoEvents();
                using(var b=new Bitmap(Width,Height))
                {
                    DrawToBitmap(b,new Rectangle(0,0,Width,Height));
                    string name=new[]{"normal","dark","compact","devices","network","settings","full"}[index];
                    b.Save(Path.Combine(dir,"preview-"+name+".png"),System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            Hide();
        }
    }
}
