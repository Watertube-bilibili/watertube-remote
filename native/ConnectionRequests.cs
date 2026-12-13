using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        // Device IDs can be retried immediately. Keep an identity per attempt so
        // an old LAN completion can't reopen a cancelled call to the same ID.
        sealed class ConnectionRequest
        {
            public readonly string Target;
            public readonly DateTime Deadline;
            public string Pin;
            public bool Local;
            public bool Handoff { get { return Target==""; } }

            public ConnectionRequest(string target,string password)
            {
                Target=target;
                Pin=password;
                Deadline=DateTime.UtcNow.AddSeconds(Handoff?15:12);
            }
        }

        ConnectionRequest pending;
        readonly List<ConnectionRequest> awaitingReplies=new List<ConnectionRequest>();
        bool Busy {get {return active!=null || pending!=null;}}

        void ClearPending()
        {
            if(pending!=null) pending.Pin="";
            pending=null;
        }

        void Reject(string reason)
        {
            ClearPending();
            RefreshState();
            Notice(reason);
        }

        // This server answers connect-request in order without an attempt ID.
        // Keep cancelled placeholders until their reply arrives, with no PIN.
        bool TakeReply(string target,bool handoff)
        {
            if(!handoff && !Pairing.IsId(target)) return false;
            int i=awaitingReplies.FindIndex(r=>r.Handoff==handoff && (handoff || r.Target==target));
            if(i<0) return false;
            var request=awaitingReplies[i];
            awaitingReplies.RemoveAt(i);
            return request==pending;
        }

        bool QueueRequest(ConnectionRequest request)
        {
            // A connection that never answers must not accumulate state forever.
            if(awaitingReplies.Count>=16)
            {
                DropSocket("信令无响应，正在重连");
                return false;
            }
            request.Local=false;
            awaitingReplies.Add(request);
            return true;
        }

        void Claim(string code)
        {
            if(Busy || !authenticated || code.Length!=6) {Notice("请先连接信令服务，再填写六位接力码");return;}
            pending=new ConnectionRequest("","");
            if(!QueueRequest(pending)) return;
            SendWsJson(new Packet {{"type","relay-accept"},{"transport",Protocol},{"batonCode",code.ToUpperInvariant()},
                {"deviceId",cfg.DeviceId},{"hostname",Environment.MachineName}});
            RefreshState();
        }

        void Dial()
        {
            if(active!=null) {End("已断开连接",true);return;}
            if(pending!=null) {Reject("已取消");return;}
            string id=target.Value.Replace(" ","").Trim(), password=secret.Value.Trim();
            if(!Pairing.IsId(id) || id==cfg.DeviceId) {Notice("请输入对方的 9 位设备码");target.FocusField();return;}
            if(password!="" && !System.Text.RegularExpressions.Regex.IsMatch(password,@"\A[0-9]{6}\z"))
            {Notice("请输入正确的临时密码");secret.FocusField();return;}
            var request=pending=new ConnectionRequest(id,password);
            RefreshState();
            Device device;
            if(!(cfg.PreferRelay && authenticated && online.ContainsKey(id)) && nearby.TryGetValue(id,out device))
            {
                request.Local=true;
                DialLocal(request,device.Name,LocalNetwork.Dial(device.Address));
            }
            else DialViaServer(request);
        }

        async void DialLocal(ConnectionRequest request,string name,Task<LanLink> operation)
        {
            LanLink link;
            try {link=await operation;}
            catch
            {
                if(request==pending && !closing) DialViaServer(request);
                return;
            }
            if(request!=pending || closing || IsDisposed) {link.Dispose();return;}
            var session=new Session {Id="lan-"+Guid.NewGuid().ToString("N"),Lan=link,Name=name,Pin=request.Pin};
            ClearPending();
            active=session;
            try
            {
                ListenLocal(session);
                link.Write(new Packet{{"type","hello"},{"transport",Protocol},{"sessionId",session.Id},{"targetId",request.Target}});
                RefreshState();
            }
            catch {End("局域网握手失败",false);}
        }

        void DialViaServer(ConnectionRequest request)
        {
            request.Local=false;
            if(!authenticated)
            {
                Reject(network.Discovering?"未发现设备，请让对方开启共享，或在「网络」中配置同一信令服务":
                    "请在「网络」中启用局域网发现，或让双方连接同一台信令服务器");
                return;
            }
            if(!QueueRequest(request)) return;
            SendWsJson(new Packet {{"type","connect-request"},{"transport",Protocol},{"targetId",request.Target},
                {"passcode",request.Pin},{"mode","desktop"},{"ctrlDeviceId",cfg.DeviceId},{"ctrlHostname",Environment.MachineName}});
        }
    }
}
