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
        Label title,feedback,pass,deviceId,localStatus,peerTitle,empty,serverResult,version,approval,localName,policy;
        ActionButton manual,pause,share,connect,status,theme,accept,deny,copy,rotate,more,refresh,relay,pinMode,pinPreference;
        Entry target,secret,ws,token,wolName,wolMac,baton,fingerprint;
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
        static void Place(Control c,int x,int y,int width,int height) { c.SetBounds(P(x),P(y),P(width),P(height)); }
        protected override bool ShowWithoutActivation {get{return preview;}}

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
            var area=Screen.PrimaryScreen.WorkingArea;
            using (var g=CreateGraphics())
                Ink.Scale=preview?1:Math.Max(.8f,Math.Min(g.DpiX/96f,Math.Min((area.Width-42)/948f,(area.Height-60)/640f)));
            Font=Ink.Face(14);
            MinimumSize=SizeFromClientSize(new Size(P(928),P(616)));
            ClientSize=new Size(Math.Min(area.Width-28,P(1120)),Math.Min(area.Height-48,P(704)));
            string ico=Path.Combine(folder,"assets","icon.ico");
            Icon=File.Exists(ico)?new Icon(ico,48,48):SystemIcons.Application;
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

        Label Caption(Control parent,string text,int size=14,bool bold=false,bool muted=false,string family="Microsoft YaHei UI")
        {
            var label=new Label {Text=text,Font=Ink.Face(size,bold,family),TextAlign=ContentAlignment.MiddleLeft,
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
            var box=new CheckBox {Text="  "+label,Checked=initial,BackColor=Color.Transparent,Cursor=Cursors.Hand};
            palette.Add(()=>box.ForeColor=Ink.Text);
            Place(box,29,y,284,32);parent.Controls.Add(box);
            box.CheckedChanged+=(s,e)=>{set(box.Checked);Save();RefreshState();};
            return box;
        }
        Surface Sheet(Control parent,string text)
        {
            var box=new Surface();
            parent.Controls.Add(box);
            if(text.Length==0)return box;
            var label=Caption(box,text,19,true);
            Place(label,28,23,218,32);
            return box;
        }
        ListBox Rows(Control parent)
        {
            var rows=new ListBox {BorderStyle=BorderStyle.None,IntegralHeight=false,Font=Ink.Face(15),ItemHeight=P(34),DrawMode=DrawMode.OwnerDrawFixed};
            palette.Add(()=>{rows.ForeColor=Ink.Text;rows.BackColor=Ink.Sheet;});
            rows.DrawItem+=(s,e)=>
            {
                if(e.Index<0 || e.Index>=rows.Items.Count) return;
                bool selected=(e.State&DrawItemState.Selected)!=0;
                using(var brush=new SolidBrush(selected?Ink.Soft:Ink.Sheet)) e.Graphics.FillRectangle(brush,e.Bounds);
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
            Place(logo,21,31,39,39);rail.Controls.Add(logo);
            Place(Caption(rail,"水管远控",19,true),68,23,115,34);
            Place(Caption(rail,"WaterTube",13,false,true,"Segoe UI"),70,51,102,21);
            var glyphs=new[]{"\uE8AF","\uE7F8","\uE774","\uE713"};
            for(int i=0;i<4;i++)
            {
                int index=i;
                nav[i]=ButtonFor(rail,pages[i],glyphs[i],()=>ChangePage(index),"nav");
                Place(nav[i],14,111+i*55,160,44);
                page[i]=new BufferedPanel {Visible=false};
                Controls.Add(page[i]);
            }
            Place(ButtonFor(rail,"命令行","\uE756",OpenConsole,"nav","打开水管命令行  Ctrl + K"),14,331,160,44);
            toTray=ButtonFor(rail,"收起到托盘","\uE74A",()=>HideToTray(),"nav","收起到托盘，保持后台运行");
            theme=ButtonFor(rail,"深色模式","\uE708",()=>{cfg.Theme=Ink.Night?"pearl":"twilight";Save();ApplyTheme();},"nav");
            version=Caption(rail,"v"+AppVersion+"   ·   Windows x64",12,false,true,"Segoe UI");
            header=new BufferedPanel();Controls.Add(header);
            title=Caption(header,"",25,true);
            manual=ButtonFor(header,"网页配对","\uE774",OpenManual,"subtle","用网页、手机或 Mac 生成的邀请配对");
            status=ButtonFor(header,"仅手动配对","\uE839",()=>{if(active!=null&&active.Approved)End("已断开",true);else ChangePage(2);},"","查看连接状态");
            var full=ButtonFor(header,"","\uE740",ToggleFull,"","全屏  F11");full.Name="full";
            feedback=Caption(this,"",13,false,true); feedback.AccessibleRole=AccessibleRole.StatusBar;
            identity=Sheet(page[0],"本机信息");identity.Identity=true;
            localName=Caption(identity,preview?"STUDIO-PC":Environment.MachineName,14,false,true,"Segoe UI");
            Place(Caption(identity,"设备码",14,false,true),28,99,160,23);
            deviceId=Caption(identity,FormatId(cfg.DeviceId),32,true,false,"Segoe UI");
            copy=ButtonFor(identity,"","\uE8C8",()=>{try{Clipboard.SetText(cfg.DeviceId);Notice("已复制本机设备码");}catch{Notice("剪贴板暂时不可用");}},"","复制设备码");
            Place(Caption(identity,"临时密码",14,false,true),28,192,144,23);
            pass=Caption(identity,"",25,true,false,"Consolas");
            pinMode=ButtonFor(identity,"密码选项  ▾","",()=>PasswordMenu(pinMode),"","切换临时密码设置");
            rotate=ButtonFor(identity,"","\uE72C",NewPin,"","更换临时密码");
            share=ButtonFor(identity,"开启共享","\uE8FA",UpdateSharing,"subtle");
            pause=ButtonFor(identity,"暂停","\uE769",ToggleSharingPause,"subtle","暂停或继续当前共享");
            localStatus=Caption(identity,"",13,false,true);
            remote=Sheet(page[0],"连接远程设备");
            Place(Caption(remote,"对方设备码",14,false,true),28,77,184,24);
            target=Input(remote,"对方设备码",13,false,()=>secret.FocusField());
            Place(Caption(remote,"临时密码",14,false,true),28,172,184,24);
            secret=Input(remote,"临时密码",6,true,Dial);
            connect=ButtonFor(remote,"连接设备","\uE72A",Dial,"primary");
            connect.Font=Ink.Face(16,true);
            policy=Caption(remote,"优先直连，连接前由对方确认",13,false,true);
            relay=ButtonFor(remote,"接力码","\uE71B",OpenRelay,"","使用一次性接力码");
            devices=Sheet(page[0],"");
            peerTitle=Caption(devices,"在线设备",17,true);
            more=ButtonFor(devices,"全部设备  ›","",()=>ChangePage(1));
            refresh=ButtonFor(devices,"","\uE72C",()=>{if(authenticated)SendWsJson(new Packet{{"type","list-peers"}});network.Announce();RefreshDevices();Notice("设备列表已刷新");},"","刷新设备列表");
            list=Rows(devices);tips.SetToolTip(list,"双击设备即可填入设备码");
            list.DoubleClick+=(s,e)=>PickDevice();
            list.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter)PickDevice();};
            empty=Caption(devices,"暂未发现设备。请在另一台电脑上开启共享。",14,false,true);
            empty.TextAlign=ContentAlignment.MiddleCenter;
            approval=Caption(devices,"",14,true);
            accept=ButtonFor(devices,"允许本次连接","",Approve,"primary");
            deny=ButtonFor(devices,"拒绝","",()=>End("已拒绝连接",true),"danger");
            BuildTools();
        }

        void BuildTools()
        {
            wake=Sheet(page[1],"局域网唤醒");
            Place(Caption(wake,"设备名称",14,false,true),28,76,180,24);
            wolName=Input(wake,"设备名称",36,false,()=>wolMac.FocusField());
            Place(wolName,28,108,181,43);
            Place(Caption(wake,"MAC 地址",14,false,true),227,76,190,24);
            wolMac=Input(wake,"MAC 地址",17,false,Wake);
            Place(wolMac,227,108,230,43);
            Place(ButtonFor(wake,"保存并唤醒","",Wake,"primary"),477,108,138,43);
            saved=Rows(wake);saved.DoubleClick+=(s,e)=>{int i=saved.SelectedIndex; if(i>=0){wolName.Value=Field(cfg.WolDevices[i],"name");wolMac.Value=Field(cfg.WolDevices[i],"mac");Wake();}};
            RefreshWol();
            netBox=Sheet(page[2],"信令服务");
            Place(Caption(netBox,"使用中转无需开启局域网。启用局域网或 P2P 直连时，Windows 可能询问联网权限。",14,false,true),28,63,610,30);
            Place(Caption(netBox,"服务器地址   ·   wss://remote.example.com/ws"),28,117,540,25);
            ws=Input(netBox,"信令地址",512,false,()=>token.FocusField());ws.Value=cfg.CustomWsUrl;
            Place(Caption(netBox,"访问令牌"),28,215,185,25);
            Place(ButtonFor(netBox,"复制令牌","\uE8C8",()=>{
                if(token.Value.Length==0){Notice("当前没有令牌");return;}
                try{Clipboard.SetText(token.Value);Notice("已复制访问令牌，请只分享给可信设备");}catch{Notice("剪贴板暂时不可用");}
            }),158,210,122,33);
            token=Input(netBox,"访问令牌",512,true,ApplyServer);token.Value=cfg.CustomToken;
            Place(Caption(netBox,"证书指纹   ·   仅自签名服务器需要，填写 SHA-256"),28,304,560,25);
            fingerprint=Input(netBox,"证书指纹",100,false,ApplyServer);fingerprint.Value=cfg.CertPin;
            Place(ButtonFor(netBox,"保存并连接","",ApplyServer,"primary"),28,403,150,44);
            Place(ButtonFor(netBox,"测试延迟","",PingServer,"subtle"),191,403,140,44);
            serverResult=Caption(netBox,"",14,false,true);
            preferRelay=Check(netBox,"连接时优先使用 TCP 中转",454,cfg.PreferRelay,v=>cfg.PreferRelay=v);
            lanSwitch=Check(netBox,"启用局域网发现与连接",454,cfg.LanEnabled,v=>
            {
                cfg.LanEnabled=v;
                ApplyLanMode();
                if(!v) Notice("已关闭局域网发现与连接。仍可使用服务器和网页配对");
                else if(network.Discovering && (!sharing || network.Listening)) Notice("局域网已启用。请只在可信网络中使用");
            });
            tips.SetToolTip(lanSwitch,"同一网络的两台电脑都要开启。发现使用 UDP 8788，共享期间另用 TCP 8789");
            tips.SetToolTip(preferRelay,"仅用于支持 TCP 中转的服务器。未勾选时优先尝试 P2P 直连");
            access=Sheet(page[3],"共享权限");
            control=Check(access,"允许操作键盘和鼠标",84,cfg.AllowControl,v=>cfg.AllowControl=v);
            files=Check(access,"允许接收文件",138,cfg.AllowFiles,v=>cfg.AllowFiles=v);
            handoff=Check(access,"允许接力，每次重新确认",192,cfg.AllowRelay,v=>{cfg.AllowRelay=v;PublishHostSettings();});
            pinPreference=ButtonFor(access,"","",()=>PasswordMenu(pinPreference),"subtle");
            Place(pinPreference,28,240,264,42);
            Place(Caption(access,"即使免密码，仍需在本机确认每次连接。",13,false,true),28,285,290,39);
            Place(ButtonFor(access,"打开收件目录","\uE8B7",OpenDownloads,"subtle"),28,334,164,42);
            options=Sheet(page[3],"应用偏好");
            Check(options,"最小化时收起到托盘",72,cfg.MinimizeToTray,v=>cfg.MinimizeToTray=v);
            Check(options,"点关闭按钮时在托盘后台运行",113,cfg.CloseToTray,v=>cfg.CloseToTray=v);
            Check(options,"开机时启动水管远控",154,!preview&&IsAutoStartEnabled(),SetAutoStart);
            Check(options,"启动时检查新版本",195,cfg.AutoCheckUpdate,v=>cfg.AutoCheckUpdate=v);
            Place(Caption(options,"WaterTube Remote     "+AppVersion,16,true,false,"Segoe UI"),28,243,284,34);
            Place(ButtonFor(options,"检查更新","",CheckUpdate,"subtle"),28,288,122,42);
            Place(ButtonFor(options,"版本发布页","\uE8A7",()=>Process.Start("https://github.com/Watertube-bilibili/watertube-remote/releases")),159,288,150,42);
            Place(ButtonFor(options,"本机 CMD","",()=>LocalTerminal(false),"subtle"),28,344,122,42);
            Place(ButtonFor(options,"本机 PowerShell","",()=>LocalTerminal(true),"subtle"),159,344,150,42);
            Place(ButtonFor(options,"退出应用","",ExitApplication,"subtle"),28,400,122,42);
            Place(ButtonFor(options,"预览远控窗口","\uE7F4",()=>new RemoteViewerForm(this,"demo","离线预览",NativeHostEngine.GetMonitorsList(),null,true).Show(),"subtle"),159,400,150,42);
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
            BuildPasswordMenu().Show(anchor,0,anchor.Height);
        }

        PopupMenu BuildPasswordMenu()
        {
            var menu=new PopupMenu {Font=Font};
            string[] labels={"开启临时密码","仅下次免密码","始终免密码"};
            for (int i=0;i<labels.Length;i++)
            {
                int mode=i;
                var option=new ToolStripMenuItem(labels[i]) {Checked=mode==(skipNext?1:cfg.PinOff?2:0)};
                option.Click+=(s,e)=>SetPinMode(mode);
                menu.Items.Add(option);
            }
            return menu;
        }

        void OpenRelay()
        {
            if (Busy) return;
            using(var popup=new Form {Text="接力连接",ClientSize=new Size(P(335),P(168)),StartPosition=FormStartPosition.CenterParent,
                BackColor=Ink.Sheet,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false})
            {
                var text=Caption(popup,"输入对方提供的 6 位接力码");text.ForeColor=Ink.Text;Place(text,21,13,292,26);
                Action action=()=>{Claim(baton.Value.Trim());popup.Close();};
                baton=Input(popup,"接力码",6,false,action);Place(baton,21,49,292,42);
                Place(ButtonFor(popup,"确认接力","",action,"primary"),21,104,292,42);
                popup.ShowDialog(this);
                palette.RemoveRange(palette.Count-2,2);
            }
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
            bool savedServer=Save();serverResult.Text="";Reconnect();if(savedServer) Notice(url==""?"已清除服务器配置，当前"+OfflineLabel:"已保存服务器配置");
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

        void RefreshState()
        {
            bool incoming=active!=null && active.Host;
            bool approving=incoming&&active.Asked&&!active.Approved;
            bool hosting=incoming&&active.Approved;
            pause.Visible=hosting;
            pause.Text=hosting&&active.Paused?"继续":"暂停";
            pause.Glyph=hosting&&active.Paused?"\uE768":"\uE769";
            pass.Text=hosting?(active.Paused?"已暂停":"共享中"):OptionalPin?(skipNext?"下次免密码":"已关闭"):!sharing?"••••••":pin;
            pinPreference.Text="临时密码    "+(skipNext?"下次免密码":cfg.PinOff?"已关闭":"已开启")+"    ▾";
            pinMode.Text=OptionalPin?"启用密码":"密码选项  ▾";
            manual.Enabled=!Busy;
            pinMode.Enabled=pinPreference.Enabled=!Busy;
            bool deviceCodes=network.Listening || registered;
            if(hosting) localStatus.Text="正在向 "+active.Name+" 共享  ·  "+active.Route;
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
            control.Enabled=files.Enabled=handoff.Enabled=preferRelay.Enabled=lanSwitch.Enabled=!Busy;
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
            // Spread the transition from compact to regular margins across 84px.
            int margins=44+Math.Min(28,Math.Max(0,w-984)/3);
            int full=Math.Min(1080,w-188-margins);
            int left=188+(w-188-full)/2;
            int top=Math.Min(154,Math.Max(0,(h-760)/3));
            int room=Math.Min(780,h-top-130);
            int col=(full-20)/2;
            int col2=full-col-20;
            Place(rail,0,0,188,h);Place(toTray,14,h-173,160,42);Place(theme,14,h-118,160,42);Place(version,31,h-65,146,30);
            Place(header,left,top+18,full,56);Place(title,0,0,250,56);
            Place(manual,full-356,8,121,40);Place(status,full-223,8,171,40);Place(header.Controls["full"],full-40,8,40,40);
            Place(feedback,left,top+room+91,full,34);
            foreach(var p in page) Place(p,left,top+90,full,room);
            int boxHeight=Math.Min(394,room-116);
            Place(identity,0,0,col,boxHeight);Place(remote,col+20,0,col2,boxHeight);
            Place(localName,29,53,col-138,27);
            Place(deviceId,25,123,col-79,48);Place(copy,col-64,127,40,40);
            Place(pass,27,217,col-181,41);Place(rotate,col-166,216,40,40);Place(pinMode,col-126,216,104,40);
            Place(share,28,boxHeight-103,col-56-(hosting?114:0),46);
            Place(pause,col-132,boxHeight-103,104,46);
            Place(localStatus,28,boxHeight-51,col-50,35);
            Place(target,28,106,col2-56,48); Place(secret,28,201,col2-56,48);
            Place(connect,28,boxHeight-103,col2-56,46);
            Place(policy,28,boxHeight-51,col2-49,35);
            Place(relay,col2-126,19,105,38);
            int dy=tab==1?0:boxHeight+18,dh=tab==1?room-278:room-dy;
            Place(devices,0,dy,full,dh);
            Place(peerTitle,25,14,155,31); Place(refresh,145,12,34,34);
            Place(more,full-132,12,112,34);
            Place(list,21,54,full-42,Math.Max(34,dh-68));Place(empty,25,43,full-50,dh-52);
            Place(approval,25,0,full-315,dh);Place(accept,full-265,(dh-44)/2,140,44);Place(deny,full-110,(dh-44)/2,85,44);
            Place(wake,0,room-260,full,260); Place(saved,28,171,full-56,72);
            Place(netBox,0,0,full,Math.Min(room,555));
            int networkRow=Math.Min(470,room-38);
            Place(preferRelay,29,networkRow,300,32);Place(lanSwitch,342,networkRow,315,32);
            Place(ws,28,149,full-56,46);Place(token,28,247,full-56,46);Place(fingerprint,28,334,full-56,46);Place(serverResult,351,403,full-381,44);
            Place(access,0,0,col,Math.Min(470,room));Place(options,col+20,0,col2,Math.Min(470,room));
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
                ClientSize=index==2?new Size(928,616):index==6?new Size(1920,1080):new Size(1120,704);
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
