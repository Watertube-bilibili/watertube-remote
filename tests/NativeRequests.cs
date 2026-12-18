using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        static void VerifyLanPreference()
        {
            using(var app=new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory,true))
            {
                try
                {
                    app.StartNetwork();
                    var lan=app.network;
                    app.ChangePage(2);
                    Require(!lan.Discovering && !lan.Listening && !app.lanSwitch.Checked &&
                        app.networkState=="仅手动配对","Unexpected listeners on initial launch");
                    app.UpdateSharing();
                    Require(app.sharing && !lan.Discovering && !lan.Listening &&
                        app.localStatus.Text.Contains("网页配对"),"Sharing enabled LAN without permission");
                    // TEST_CAPTURE confines every bind to an ephemeral loopback port.
                    for(int i=0;i<12;i++)
                    {
                        app.lanSwitch.Checked=true;
                        Application.DoEvents();
                        Require(lan.Discovering && lan.Listening && app.networkState=="仅局域网",
                            "Re-enabled socket lost to an old callback");
                        app.nearby["123456780"]=new Device{Id="123456780",Name="fixture",Address=IPAddress.Loopback};
                        app.lanSwitch.Checked=false;
                        Require(!lan.Discovering && !lan.Listening && app.sharing && app.nearby.Count==0,
                            "Disabling LAN retained sockets, cached a peer or cancelled sharing");
                    }
                    app.UpdateSharing();
                    app.lanSwitch.Checked=true;
                    Require(lan.Discovering && !lan.Listening && !app.sharing,"Discovery alone enabled sharing");
                    app.UpdateSharing();
                    Require(lan.Discovering && lan.Listening,"Explicit LAN opt-in failed");
                    app.UpdateSharing();
                    Require(lan.Discovering && !lan.Listening,"Share off retained listener");
                    app.lanSwitch.Checked=false;
                    Application.DoEvents();
                    Require(!lan.Listening && !lan.Discovering,"LAN opt-out leaked sockets");
                }
                finally {app.Close();}
            }
            Console.WriteLine("[network] no default LAN bind, manual sharing, opt-in, 12 toggles and cleanup passed");
        }

        static void VerifyConnectionRequests()
        {
            VerifyLanPreference();
            using(var caller=new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory,true))
            {
                try
                {
                    caller.CheckLateDial();
                    caller.CheckServerResponses();
                    caller.CheckTimeouts();
                }
                finally {caller.Close();}
            }
            Console.WriteLine("[requests] stale LAN callbacks, repeat dial, late receipts, login/pairing timeouts and registration passed");
        }

        void CheckLateDial()
        {
            const string id="123456710";
            var old=pending=new ConnectionRequest(id,"111111"){Local=true};
            var failure=new TaskCompletionSource<LanLink>();
            DialLocal(old,"old",failure.Task);
            Reject("cancel");
            var current=pending=new ConnectionRequest(id,"222222"){Local=true};
            failure.SetException(new IOException("late failure"));
            Application.DoEvents();
            Require(pending==current && current.Pin=="222222" && old.Pin=="" && !authenticated,
                "A late failed dial cancelled a newer call to the same device");

            var connection=new TaskCompletionSource<LanLink>();
            DialLocal(current,"second",connection.Task);
            Reject("cancel");
            var third=pending=new ConnectionRequest(id,"333333"){Local=true};
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start();
            try
            {
                using(var socket=new TcpClient())
                {
                    socket.Connect((IPEndPoint)listener.LocalEndpoint);
                    using(var server=listener.AcceptTcpClient())
                    {
                        connection.SetResult(new LanLink(socket));
                        Application.DoEvents();
                        Require(pending==third && active==null && !socket.Connected,
                            "Stale LAN success replaced the current request or leaked a socket");
                    }
                }
            }
            finally {listener.Stop();}
            DropSocket("offline");
            Require(pending==third,"Loss of unrelated signaling interrupted local discovery");
            ClearPending();
        }

        void CheckServerResponses()
        {
            string id="123456711";
            authenticated=true;
            HandleSignalMessage(new Packet{{"type","pong"},{"ts",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}});
            Require(serverLatency!="" && netBox==null,"Heartbeat opened network settings");
            var first=pending=new ConnectionRequest(id,"444444");
            ChangePage(2);
            Require(serverResult.Text==serverLatency && !lanSwitch.Enabled && !preferRelay.Enabled,
                "First network visit lost latency or enabled busy settings");
            ws.Value="wss://example.invalid/";
            ChangePage(0);
            ChangePage(2);
            Require(ws.Value=="wss://example.invalid/" && cfg.CustomWsUrl=="","Tab switch lost or saved an edit");
            ChangePage(0);
            QueueRequest(first);
            Reject("cancel");
            var retry=pending=new ConnectionRequest(id,"555555");
            QueueRequest(retry);
            HandleSignalMessage(new Packet{{"type","connect-rejected"},{"targetId","123456712"},{"reason","unrelated"}});
            Require(pending==retry && awaitingReplies.Count==2,"Unknown rejection cancelled retry");
            HandleSignalMessage(new Packet{{"type","connect-accepted"},{"targetId",id},{"sessionId","stale-session"},{"transport",Protocol}});
            Require(active==null && pending==retry && first.Pin=="" && retry.Pin=="555555","Old acceptance stole a newer PIN");
            HandleSignalMessage(new Packet{{"type","connect-rejected"},{"targetId",id},{"reason","new reply"}});
            Require(!Busy && awaitingReplies.Count==0 && retry.Pin=="" && feedback.Text=="new reply","Matching reply ignored");
            Claim("ABC123");
            HandleSignalMessage(new Packet{{"type","relay-error"},{"error","invalid"}});
            Require(!Busy && awaitingReplies.Count==0,"Bad handoff code left stale state");
            nearby[id]=new Device{Id=id,Name="peer",Address=IPAddress.Loopback};
            pending=new ConnectionRequest(id,"666666");
            QueueRequest(pending);
            DropSocket("offline");
            Require(!Busy && awaitingReplies.Count==0,"Signaling loss ignored because LAN cache also had this ID");
            nearby.Clear();

            authenticated=sharing=true;
            Register();
            SetPinMode(2);
            Require(hostUpdatePending,"PIN toggle during registration lost");
            HandleSignalMessage(new Packet{{"type","host-registered"},{"deviceId","123456711"}});
            Require(!registered,"Wrong device acknowledged registration");
            HandleSignalMessage(new Packet{{"type","host-registered"},{"deviceId",cfg.DeviceId}});
            Require(!hostUpdatePending && registered && OptionalPin,"Host settings not synchronized");
            sharing=false;
            DropSocket("offline");
        }

        void CheckTimeouts()
        {
            var now=DateTime.UtcNow;
            socket=new SignalSocket();
            authDeadline=now.AddSeconds(30);
            MaintainConnections(now);
            Require(socket!=null,"Fresh transport timed out early");
            MaintainConnections(authDeadline);
            Require(socket==null && networkState.Contains("超时"),"Silent authentication never timed out");
            var call=pending=new ConnectionRequest("123456713","777777");
            MaintainConnections(call.Deadline.AddSeconds(1));
            Require(!Busy && call.Pin=="","Expired request retained password");
            var manual=active=new Session {Host=true,Manual=true,Asked=true,Deadline=now.AddSeconds(-1)};
            MaintainConnections(now);
            Require(!Busy && manual.Closed && !manual.Approved,"Expired prompt not released");
            var connected=active=new Session {Host=true,Manual=true,Approved=false};
            DropSocket("offline");
            Require(active==connected && !connected.Closed,"Manual pairing dropped on unrelated WSS loss");
            End("",false);
        }
    }
}
