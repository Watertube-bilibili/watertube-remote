using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        const string Protocol = "rtc-v1";
        sealed class Session
        {
            public string Id, Name, Route = "协商中", Pin;
            public bool Host, Approved, Asked, HandedOff, SentProof;
            public LanLink Lan;
            public ISessionTransport Peer;
            public string RelayTicket="";
            public bool UsingRelay, Manual, AcceptsFiles;
            public volatile string OutgoingFile;
            public readonly List<Packet> Replies = new List<Packet>();
            public DateTime FallbackAt = DateTime.UtcNow.AddSeconds(9);
            public RemoteViewerForm Viewer;
            public List<Packet> Monitors, Chain;
            public DateTime Deadline = DateTime.UtcNow.AddSeconds(35);
            public volatile bool Closed, Paused;
            public int FramesPending;
        }

        sealed class Device
        {
            public string Id, Name;
            public IPAddress Address;
            public bool PinOptional;
            public DateTime Seen;
            public override string ToString() { return Name + "      " + FormatId(Id) + "       " + (Address == null ? "信令在线" : "局域网") + (PinOptional?"   ·   免密码":""); }
        }

        readonly Dictionary<string, Device> nearby = new Dictionary<string, Device>();
        readonly Dictionary<string, Device> online = new Dictionary<string, Device>();
        readonly LocalNetwork network;
        readonly NativeHostEngine host;
        SignalSocket socket;
        Session active;
        string pendingId = "", pendingPin = "", networkState = "仅局域网";
        bool sharing, authenticated, registered, skipNext;
        bool OptionalPin { get { return skipNext || cfg.PinOff; } }
        DateTime nextAttempt, dialTimeout, blocked, lastPong, lastPing;
        int failures;
        public int LastRttMs = -1;
        public Action<string> RelayBatonHook;

        static string Field(Packet packet, string key) { return JsonHelper.Str(packet,key,""); }
        static Packet Body(Packet msg) { object value; return msg.TryGetValue("payload",out value) ? value as Packet : null; }
        static List<T> Items<T>(Packet msg,string key) where T : class
        {
            var result = new List<T>();
            if (msg.ContainsKey(key) && msg[key] is IList)
                foreach (object obj in (IList)msg[key]) if (obj is T) result.Add((T)obj);
            return result;
        }

        void Post(Action work)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)(() => { if (!IsDisposed && !closing) work(); })); }
            catch (InvalidOperationException) { }
        }

        // Diagnostics never enable discovery, registration or incoming sessions.
        public int CheckSavedServer()
        {
            if (!preview || cfg.CustomWsUrl=="") return 2;
            var handle=Handle;
            Reconnect();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            bool sent=false;
            while (clock.ElapsedMilliseconds<25000 && socket!=null)
            {
                Application.DoEvents();
                if (authenticated && !sent) { sent=true;PingServer(); }
                if (sent && serverResult.Text!="") return 0;
                Thread.Sleep(15);
            }
            return 3;
        }

        void StartNetwork()
        {
            network.OptionalPin=OptionalPin;
            network.Found += (id,name,ip,optional) =>
            {
                if (nearby.Count >= 64 && !nearby.ContainsKey(id)) return;
                nearby[id] = new Device { Id=id, Name=CleanName(name), Address=ip, PinOptional=optional, Seen=DateTime.UtcNow };
                RefreshDevices();
            };
            network.Incoming += link =>
            {
                if (!sharing || Busy || DateTime.UtcNow < blocked) { link.Dispose(); return; }
                var session = new Session { Host=true, Lan=link, Name=link.Address, Deadline=DateTime.UtcNow.AddSeconds(7) };
                active = session;
                ListenLocal(session);
                RefreshState();
            };
            network.Discover();
            Reconnect();
            int ticks = 0;
            timer.Tick += (s,e) =>
            {
                DateTime now = DateTime.UtcNow;
                if (++ticks % 3 == 0)
                {
                    network.Announce();
                    int removed = 0;
                    foreach (var item in new List<Device>(nearby.Values))
                        if ((now-item.Seen).TotalSeconds > 12) { nearby.Remove(item.Id); removed++; }
                    if (removed != 0) RefreshDevices();
                }
                if (socket == null && cfg.CustomWsUrl.Length != 0 && now >= nextAttempt) Reconnect();
                if (authenticated && (now-lastPing).TotalSeconds > 20)
                {
                    if ((now-lastPong).TotalSeconds > 55) DropSocket("信令超时");
                    else { lastPing=now; PingServer(); }
                }
                if(active != null && !active.Host && !active.SentProof && !active.UsingRelay && active.RelayTicket!="" && now>=active.FallbackAt)
                    StartPeer(active,null,true);
                if (active != null && !active.Approved && now > active.Deadline)
                    End("连接超时，请检查网络或 TURN 配置",true);
                else if (pendingId != "" && now > dialTimeout) Reject("请求超时，请重试");
                if (active != null && active.Approved && !active.Host)
                    Send(active,"ping",new Packet{{"ts",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}});
            };
            timer.Start();
        }

        static string CleanName(string s)
        {
            s = System.Text.RegularExpressions.Regex.Replace(s, @"[^\p{L}\p{N}_. -]", "");
            if (s.Length == 0) return "远程电脑";
            return s.Substring(0,Math.Min(s.Length,32));
        }
        bool Busy { get { return active != null || pendingId.Length > 0; } }

        void UpdateSharing()
        {
            if (active != null) { End("已断开连接",true); return; }
            if (pendingId != "") return;
            sharing = !sharing;
            try { network.SetListening(sharing); }
            catch (System.Net.Sockets.SocketException) { Notice("局域网端口 8789 不可用，请检查端口占用"); }
            if (!sharing)
            {
                NewPin();
                if (socket != null) Reconnect();
            }
            else if (authenticated) Register();
            RefreshState();
        }

        void NewPin()
        {
            pin = Pairing.Digits(6);
            network.OptionalPin=OptionalPin;
            network.Announce();
            if (registered && sharing) SendWsJson(new Packet{{"type","update-host"},{"pinOptional",OptionalPin},{"passcode",OptionalPin?"":pin}});
            RefreshState();
        }

        void DropSocket(string state)
        {
            var old = socket;
            socket = null;
            authenticated = registered = false;
            if (old != null) old.Dispose();
            if (active != null && !active.Manual && active.Lan == null) End("信令断开，会话已结束",false);
            if (pendingId != "" && !nearby.ContainsKey(pendingId)) Reject("信令已断开");
            online.Clear();
            RefreshDevices();
            nextAttempt = DateTime.UtcNow.AddSeconds(15);
            networkState = state;
            RefreshState();
        }

        async void Reconnect()
        {
            DropSocket(cfg.CustomWsUrl.Length == 0 ? "仅局域网" : "连接信令中");
            if (cfg.CustomWsUrl.Length == 0 || closing) return;
            SignalSocket.ConfigureTrust(cfg.CustomWsUrl,cfg.CertPin);
            var current = new SignalSocket();
            socket = current;
            try
            {
                await current.Run(cfg.CustomWsUrl, msg => Post(() =>
                {
                    if (current != socket) return;
                    try { HandleSignalMessage(msg); }
                    catch (Exception) { DropSocket("信令格式错误"); }
                }));
            }
            catch (Exception) { }
            if (!closing && current == socket) DropSocket("信令离线，重试中");
        }

        void Register()
        {
            SendWsJson(new Packet {{"type","register-host"},{"transport",Protocol},{"deviceId",cfg.DeviceId},
                {"passcode",OptionalPin?"":pin},{"pinOptional",OptionalPin},{"hostname",Environment.MachineName},{"clientType","native-win32"},
                {"monitors",NativeHostEngine.GetMonitorsList()},{"allowRelay",cfg.AllowRelay}});
        }

        public void SendWsJson(Packet msg)
        {
            if (socket != null) socket.Send(msg);
        }

        void PingServer()
        {
            if (!authenticated) { Notice("请先连接信令服务器"); return; }
            SendWsJson(new Packet{{"type","ping"},{"ts",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}});
        }

        void HandleSignalMessage(Packet msg)
        {
            string type = Field(msg,"type"), id = Field(msg,"sessionId");
            if (type == "welcome")
            {
                if (!Items<string>(msg,"transports").Contains(Protocol))
                { DropSocket("请更新信令服务"); nextAttempt=DateTime.MaxValue; return; }
                if (!JsonHelper.Bool(msg,"authenticated",false))
                { SendWsJson(new Packet{{"type","auth"},{"token",cfg.CustomToken}}); return; }
            }
            if (type == "auth-error")
            { DropSocket("令牌无效"); nextAttempt=DateTime.MaxValue; Notice("请检查访问令牌"); return; }
            if (type == "welcome" || type == "auth-ok")
            {
                authenticated = true;
                networkState = "信令在线";
                lastPong = lastPing = DateTime.UtcNow;
                if (sharing) Register();
                SendWsJson(new Packet{{"type","list-peers"}});
                RefreshState();
                return;
            }
            if (!authenticated) return;
            if (diagnostics && type!="pong") return;
            switch (type)
            {
                case "host-registered":
                    registered = true; RefreshState(); break;
                case "pong":
                    lastPong = DateTime.UtcNow;
                    serverResult.Text = "信令往返延迟  " + Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - (long)JsonHelper.Dbl(msg,"ts",0)) + " ms";
                    if(consoleLog!=null) consoleLog(serverResult.Text);
                    break;
                case "peers-list":
                    online.Clear();
                    foreach (var item in Items<Packet>(msg,"peers"))
                    {
                        string key = Field(item,"deviceId");
                        if (Pairing.IsId(key) && key != cfg.DeviceId && Field(item,"transport") == Protocol)
                            online[key] = new Device { Id=key, Name=CleanName(Field(item,"hostname")), PinOptional=JsonHelper.Bool(item,"pinOptional",false) };
                    }
                    RefreshDevices(); break;
                case "connect-rejected": Reject(Field(msg,"reason")); break;
                case "error":
                case "relay-error": Reject(Field(msg,"error")); break;
                case "relay-baton-created":
                    if (RelayBatonHook != null) RelayBatonHook(Field(msg,"batonCode")); break;
                case "relay-offer":
                    if (!Busy && MessageBox.Show(this,CleanName(Field(msg,"fromHostname")) + " 邀请你接手远程会话，是否接受？","接力邀请",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                        Claim(Field(msg,"batonCode"));
                    else SendWsJson(new Packet{{"type","relay-decline"},{"batonCode",Field(msg,"batonCode")}});
                    break;
                case "relay-declined": Notice("对方拒绝了接力"); break;
                case "connect-accepted":
                case "incoming-session":
                    bool incoming = type == "incoming-session", handoff = JsonHelper.Bool(msg,"isRelayHandoff",false);
                    if (active != null || Field(msg,"transport") != Protocol || id.Length < 8 ||
                        (incoming ? !registered || !sharing || Busy || (handoff && !cfg.AllowRelay)
                                  : pendingId == "" || (handoff ? pendingId!="relay" : pendingId!=Field(msg,"targetId"))))
                    { SendWsJson(new Packet{{"type","end-session"},{"sessionId",id}}); break; }
                    var session = new Session { Id=id, Host=incoming, HandedOff=handoff, Pin=pendingPin, RelayTicket=Field(msg,"tcpRelayTicket"),
                        Name=CleanName(Field(msg,incoming?"ctrlHostname":"hostname")),
                        Monitors=Items<Packet>(msg,"monitors"), Chain=Items<Packet>(msg,"relayChain") };
                    pendingId=pendingPin="";
                    active=session;
                    StartPeer(session, Items<string>(msg,"rtcIceServers").ToArray(), !incoming && cfg.PreferRelay && session.RelayTicket!="");
                    break;
                case "signal":
                    if (active == null || active.Manual || active.Lan != null || id != active.Id || Body(msg)==null) break;
                    if (Field(Body(msg),"type")=="tcp-fallback")
                    {
                        if (active.Host && !active.UsingRelay && !active.Asked && !active.Approved && active.RelayTicket!="")
                            StartPeer(active,null,true);
                    }
                    else if (active.UsingRelay == (Field(Body(msg),"type")=="tcp-ready")) active.Peer.HandleSignal(Body(msg));
                    break;
                case "relay-handed-off":
                case "session-ended":
                    if (active != null && !active.Manual && active.Lan == null && id == active.Id) End(type=="session-ended"?"对方已断开连接":"已移交控制权",false);
                    break;
            }
        }

        void Claim(string code)
        {
            if (Busy || !authenticated || code.Length != 6) { Notice("请先连接信令服务，再填写六位接力码"); return; }
            pendingId="relay"; dialTimeout=DateTime.UtcNow.AddSeconds(15);
            SendWsJson(new Packet {{"type","relay-accept"},{"transport",Protocol},{"batonCode",code.ToUpperInvariant()},
                {"deviceId",cfg.DeviceId},{"hostname",Environment.MachineName}});
            RefreshState();
        }

        void Reject(string reason)
        {
            pendingId=pendingPin="";
            RefreshState();
            Notice(reason);
        }

        async void Dial()
        {
            if (active != null) { End("已断开连接",true); return; }
            if (pendingId != "") { Reject("已取消"); return; }
            string id=target.Value.Replace(" ","").Trim(), password=secret.Value.Trim();
            if (!Pairing.IsId(id) || id==cfg.DeviceId) { Notice("请输入对方的 9 位设备码"); target.FocusField(); return; }
            if (password!="" && !System.Text.RegularExpressions.Regex.IsMatch(password,@"^[0-9]{6}$")) { Notice("请输入对方的 6 位临时密码"); secret.FocusField(); return; }
            pendingId=id; pendingPin=password; dialTimeout=DateTime.UtcNow.AddSeconds(12);
            RefreshState();
            Device device;
            if (!(cfg.PreferRelay && authenticated && online.ContainsKey(id)) && nearby.TryGetValue(id,out device))
            {
                try
                {
                    var link = await LocalNetwork.Dial(device.Address);
                    if (pendingId!=id || closing) { link.Dispose(); return; }
                    active = new Session {Id="lan-"+Guid.NewGuid().ToString("N"),Lan=link,Name=device.Name,Pin=password};
                    pendingId=pendingPin="";
                    ListenLocal(active);
                    link.Write(new Packet{{"type","hello"},{"transport",Protocol},{"sessionId",active.Id},{"targetId",id}});
                    RefreshState();
                    return;
                }
                catch
                {
                    if (active != null && active.Lan != null) { End("局域网握手失败",false); return; }
                    if (pendingId!=id) return;
                }
            }
            if (!authenticated) { Reject("未发现设备，请让对方开启共享，或在「网络」中配置同一信令服务"); return; }
            SendWsJson(new Packet {{"type","connect-request"},{"transport",Protocol},{"targetId",id},{"passcode",password},
                {"mode","desktop"},{"ctrlDeviceId",cfg.DeviceId},{"ctrlHostname",Environment.MachineName}});
        }

        void ListenLocal(Session s)
        {
            s.Lan.Listen(msg=>Post(()=>
            {
                if (active!=s) return;
                try
                {
                    string type = Field(msg,"type"), sid=Field(msg,"sessionId");
                    if (s.Peer == null && Field(msg,"transport") == Protocol)
                    {
                        if (s.Host && type=="hello" && Field(msg,"targetId")==cfg.DeviceId && System.Text.RegularExpressions.Regex.IsMatch(sid,@"^lan-[0-9a-f]{32}$"))
                        {
                            s.Id=sid;
                            s.Lan.Write(new Packet{{"type","ready"},{"transport",Protocol},{"sessionId",sid},{"monitors", NativeHostEngine.GetMonitorsList()}});
                        }
                        else if (!s.Host && type=="ready" && sid==s.Id) s.Monitors=Items<Packet>(msg,"monitors");
                        else throw new InvalidDataException();
                        StartPeer(s,new string[0]);
                    }
                    else if (type=="signal" && sid==s.Id && Body(msg)!=null && s.Peer!=null) s.Peer.HandleSignal(Body(msg));
                    else throw new InvalidDataException();
                }
                catch { End("局域网握手失败",false); }
            }),()=>Post(()=>{ if (active==s) End("对方已离线或拒绝连接",false); }));
        }


        void StartPeer(Session s, string[] ice, bool relay=false)
        {
            s.Deadline = DateTime.UtcNow.AddSeconds(s.Manual ? 180 : 30);
            var connection = socket;
            if (relay)
            {
                s.UsingRelay = true;
                if (s.Peer!=null) s.Peer.Dispose();
                s.Route="中转中";
                if (!s.Host) connection.Send(new Packet{{"type","signal"},{"sessionId",s.Id},{"payload",new Packet{{"type","tcp-fallback"}}}});
            }
            ISessionTransport transport=null;
            Action<Packet> signal = payload =>
            {
                if (s.Closed || transport!=s.Peer) return;
                if (s.Manual)
                {
                    Post(()=>{if (active==s && s.Replies.Count<100) s.Replies.Add(payload);});
                    return;
                }
                var envelope = new Packet{{"type","signal"},{"sessionId",s.Id},{"payload",payload}};
                if (s.Lan!=null) s.Lan.Write(envelope);
                else connection.Send(envelope);
            };
            Action<Packet> receive = msg =>
            {
                if (s.Closed || Field(msg,"sessionId")!=s.Id) return;
                bool frame = Field(msg,"type")=="native-frame";
                if (frame && Interlocked.Exchange(ref s.FramesPending,1)!=0) return;
                Post(()=>
                {
                    try { if (active==s && s.Peer==transport) Receive(s,msg); }
                    catch (Exception) { if (active==s) End("无法处理对方的数据",true); }
                    finally { if (frame) Interlocked.Exchange(ref s.FramesPending,0); }
                });
            };
            Action<string> onStatus = state => Post(()=>
            {
                if (active!=s || s.Peer!=transport) return;
                if ((state=="failed" || state=="closed") && !relay && !s.SentProof && !s.Approved && !s.Asked && s.RelayTicket!="")
                {
                    if (!s.Host) StartPeer(s,null,true);
                    return;
                }
                if (state=="failed" || state=="closed")
                { End(state=="closed"?"对方已断开":"连接失败，请检查 WebRTC 运行库、网络和 TURN 配置",true); return; }
                if (state=="connecting") return;
                s.Route=state=="tcp-relay"?"TCP 中转":state=="relay"?"TURN":state=="direct"?"P2P":"已连接";
                if (s.Viewer!=null) s.Viewer.SetRoute(s.Route);
                if (!s.Host && !s.SentProof && s.Peer.IsOpen)
                {
                    s.SentProof=true;
                    s.Deadline=DateTime.UtcNow.AddSeconds(55);
                    Send(s,"pair",new Packet{{"pin",s.Pin}});
                    s.Pin="";
                }
                RefreshState();
            });
            if (relay)
            {
                var fallback=new RelayTransport(()=>new System.Net.WebSockets.ClientWebSocket(),cfg.CustomWsUrl,s.RelayTicket,s.Host,signal,receive,onStatus);
                s.Peer=transport=fallback;
                fallback.Start();
            }
            else
            {
                var direct=new PeerTransport(ice,signal,receive,onStatus,false,s.Manual?180000:20000);
                s.Peer=transport=direct;
                direct.Start(!s.Host);
            }
            RefreshState();
        }

        static bool Send(Session s,string type,Packet payload)
        {
            if (s==null || s.Closed || s.Peer==null) return false;
            bool meta=!type.StartsWith("native-");
            if (meta) payload["type"]=type;
            return s.Peer.TrySend(new Packet{{"type",meta?"native-meta":type},{"sessionId",s.Id},{"payload",payload}});
        }

        void Receive(Session s,Packet msg)
        {
            var payload=Body(msg);
            if (payload==null || s.Peer==null || !s.Peer.IsOpen) return;
            string type=Field(msg,"type"), kind=Field(payload,"type");
            if (!s.Approved)
            {
                if (type!="native-meta") return;
                if (s.Host && kind=="pair" && !s.Asked)
                {
                    if (!sharing || DateTime.UtcNow < blocked || (!s.HandedOff && (OptionalPin?Field(payload,"pin")!="":Field(payload,"pin")!=pin)))
                    {
                        if (++failures>=5) { blocked=DateTime.UtcNow.AddMinutes(1); failures=0; }
                        Send(s,"denied",new Packet());
                        End("已拒绝无效的配对请求",true);
                        return;
                    }
                    failures=0;
                    s.Asked=true;
                    s.Deadline=DateTime.UtcNow.AddSeconds(45);
                    if (manualWindow!=null) manualWindow.Close();
                    ShowApproval(s.Name,s.HandedOff);
                }
                else if (!s.Host && kind=="approved" && s.SentProof)
                {
                    s.Approved=true;
                    secret.Value="";
                    LastRttMs=-1;
                    s.Viewer=new RemoteViewerForm(this,s.Id,s.Name,s.Monitors,s.Chain,false);
                    s.Viewer.SetRoute(s.Route);
                    s.Viewer.SetViewOnly(!JsonHelper.Bool(payload,"control",false));
                    s.AcceptsFiles=JsonHelper.Bool(payload,"files",false);
                    s.Viewer.SetFilePermission(s.AcceptsFiles);
                    if (!preview) s.Viewer.Show();
                    RefreshState();
                }
                else if (!s.Host && kind=="denied") End("密码错误或对方拒绝了请求",true);
                return;
            }

            if (type=="native-meta")
            {
                if (kind=="ping" && s.Host) Send(s,"pong",payload);
                if (kind=="pong" && !s.Host)
                    LastRttMs=(int)Math.Max(0,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()-(long)JsonHelper.Dbl(payload,"ts",0));
            }
            else if (s.Host && s.Paused)
            {
                if (type=="native-bulk" && kind=="file-chunk")
                    Send(s,"native-bulk",new Packet{{"type","file-error"},{"transferId",Field(payload,"transferId")},{"error","对方已暂停共享"}});
            }
            else if (s.Host && type=="native-input") host.ExecuteInputCommand(payload);
            else if (!s.Host && type=="native-frame" && s.Viewer!=null)
                s.Viewer.PushFrame(payload["jpegBytes"] as byte[]);
            else if (type=="native-bulk")
            {
                if (s.Host && (kind=="file-chunk" || kind=="file-cancel"))
                {
                    try
                    {
                        var reply=host.HandleFileMessage(payload);
                        if (reply!=null) Send(s,"native-bulk",reply);
                    }
                    catch { Send(s,"native-bulk",new Packet{{"type","file-error"},{"transferId",Field(payload,"transferId")},{"error","无法写入文件，请检查文件名、大小或重名文件"}}); }
                }
                else if (!s.Host && (kind=="file-saved" || kind=="file-error"))
                {
                    if (s.OutgoingFile!=null && Field(payload,"transferId")==s.OutgoingFile)
                    {
                        s.OutgoingFile=null;
                        Notice(kind=="file-saved"?"对方已收到文件":"对方无法接收，请检查文件名、大小或重名文件");
                    }
                }
            }
        }

        void ToggleSharingPause()
        {
            var s=active;
            if (s==null || !s.Host || !s.Approved || s.Closed) return;
            s.Paused=!s.Paused;
            if (s.Paused)
            {
                host.ReleaseAllModifiers();
                host.CancelTransfers();
            }
            RefreshState();
            Notice(s.Paused?"已暂停画面、键鼠和文件接收，点击继续即可恢复":"已继续共享");
        }

        void ConsumeOneTimePin()
        {
            if (skipNext) { skipNext=false; NewPin(); }
        }

        void Approve()
        {
            Session s=active;
            if (s==null || !sharing || !s.Host || !s.Asked || s.Approved || s.Closed || !s.Peer.IsOpen || DateTime.UtcNow>s.Deadline) return;
            s.Approved=true;
            host.QualityPreset=s.UsingRelay?"540p":"native";
            host.TargetFps=s.UsingRelay?20:60;
            if (!Send(s,"approved",new Packet{{"control",cfg.AllowControl},{"files",cfg.AllowFiles},{"monitors",NativeHostEngine.GetMonitorsList()}})) { End("确认失败，已断开",true); return; }
            ConsumeOneTimePin();
            RefreshState();
            new Thread(()=>
            {
                int consecutiveErrors=0;
                byte[] placeholder=null;
                DateTime nextBlank=DateTime.MinValue;
                while (!s.Closed && s.Peer.IsOpen)
                {
                    if (!s.Peer.CanSendFrame) { Thread.Sleep(8); continue; }
                    var watch=System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        int w=960,h=540;
                        bool paused=s.Paused;
                        byte[] frame;
                        if (paused)
                        {
                            if (DateTime.UtcNow<nextBlank) { Thread.Sleep(35);continue; }
                            if (placeholder==null) placeholder=NativeHostEngine.PausedFrame();
                            frame=placeholder;
                            nextBlank=DateTime.UtcNow.AddSeconds(1);
                        }
                        else
                        {
                            nextBlank=DateTime.MinValue;
                            frame=host.CaptureScreenJpegBytes(out w,out h);
                        }
                        if (s.Closed) break;
                        if (paused!=s.Paused) continue;
                        if (frame.Length>SessionWire.MaxFrame-160)
                        {
                            Post(()=>{ if (s==active) End("单帧超过 8 MiB，连接已结束，请改用较低画质",true); });
                            break;
                        }
                        if (s.Peer.TrySendFrame(frame,w,h,s.Id)) consecutiveErrors=0;
                        else consecutiveErrors++;
                    }
                    catch { consecutiveErrors++; }
                    if (consecutiveErrors>=30)
                    {
                        Post(()=>{ if (s==active) End("桌面采集或发送失败",true); }); break;
                    }
                    Thread.Sleep(Math.Max(1,1000/Math.Max(15,host.TargetFps)-(int)watch.ElapsedMilliseconds));
                }
            }) { IsBackground=true,Name="WaterTube capture" }.Start();
        }

        void End(string reason,bool notify)
        {
            var s=active;
            if (s==null) return;
            active=null;
            s.Closed=true;
            if (s.Lan!=null) s.Lan.Dispose();
            else if (notify && !s.Manual) SendWsJson(new Packet{{"type","end-session"},{"sessionId",s.Id}});
            if (s.Peer!=null) s.Peer.Dispose();
            if (s.Viewer!=null && !s.Viewer.IsDisposed) s.Viewer.Close();
            if (s.Host && s.Approved) { host.RestoreOnDisconnect(); NewPin(); }
            if (s.Manual && manualWindow!=null) manualWindow.Close();
            RefreshState();
            Notice(reason);
        }

        public void NotifyViewerClosed(string id)
        {
            if (active!=null && active.Id==id) End("已断开连接",true);
        }

        public void SendSessionInput(string id,Packet payload)
        {
            if (active!=null && active.Id==id && active.Approved && !active.Host)
                Send(active,"native-input",payload);
        }

        public void SendFileOverSession(string id,string path)
        {
            var s=active;
            if (s==null || s.Host || !s.Approved || s.Id!=id || !s.AcceptsFiles) return;
            if (s.OutgoingFile!=null) {Notice("正在发送上一个文件");return;}
            string tid=Guid.NewGuid().ToString("N");
            s.OutgoingFile=tid;
            Notice("正在发送 "+Path.GetFileName(path));
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    using (var file=File.OpenRead(path))
                    {
                        if (file.Length > 1024L*1024*1024) throw new IOException("单个文件不能超过 1 GB");
                        var buffer=new byte[32768];
                        do
                        {
                            if(s.Closed || s.OutgoingFile!=tid) return;
                            long offset=file.Position;
                            int size=file.Read(buffer,0,buffer.Length);
                            if (!Send(s,"native-bulk",new Packet{{"type","file-chunk"},{"transferId",tid},{"offset",offset},
                                {"fileName",Path.GetFileName(path)},{"dataBase64",Convert.ToBase64String(buffer,0,size)},{"done",file.Position==file.Length}}))
                                throw new IOException("连接中断");
                        } while (file.Position < file.Length);
                    }
                }
                catch (Exception ex) { Send(s,"native-bulk",new Packet{{"type","file-cancel"},{"transferId",tid}}); Post(()=>{if(active==s && s.OutgoingFile==tid){s.OutgoingFile=null;Notice("发送失败  "+ex.Message);}}); }
            });
        }
    }
}
