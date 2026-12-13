using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace WaterTubeDesktop
{
    static class FramedTcpHelper
    {
        public static void SendJson(NetworkStream ns, string json)
        {
            byte[] payload = Encoding.UTF8.GetBytes(json ?? "");
            byte[] hdr = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(payload.Length));
            ns.Write(hdr, 0, 4);
            ns.Write(payload, 0, payload.Length);
            ns.Flush();
        }

        public static string ReadJson(NetworkStream ns)
        {
            byte[] hdr = new byte[4];
            int got = 0;
            while (got < 4)
            {
                int r = ns.Read(hdr, got, 4 - got);
                if (r <= 0) return null;
                got += r;
            }
            int len = IPAddress.NetworkToHostOrder(BitConverter.ToInt32(hdr, 0));
            if (len <= 0 || len > 128 * 1024) return null;
            byte[] payload = new byte[len];
            got = 0;
            while (got < len)
            {
                int r = ns.Read(payload, got, len - got);
                if (r <= 0) return null;
                got += r;
            }
            return Encoding.UTF8.GetString(payload);
        }
    }


    // TCP carries SDP and candidate messages only. PIN validation happens on
    // the encrypted channel. A discovery packet never authorizes a session.
    sealed class LanLink : IDisposable
    {
        readonly TcpClient client;
        readonly NetworkStream stream;
        public readonly string Address;

        public LanLink(TcpClient tcp)
        {
            client = tcp;
            client.NoDelay = true;
            client.SendTimeout = 3000;
            stream = tcp.GetStream();
            Address = ((IPEndPoint)tcp.Client.RemoteEndPoint).Address.ToString();
        }

        public void Write(Dictionary<string,object> message)
        {
            lock (stream) FramedTcpHelper.SendJson(stream, JsonHelper.Serialize(message));
        }

        public void Listen(Action<Dictionary<string,object>> receive, Action closed)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    string raw;
                    int count = 0;
                    while ((raw = FramedTcpHelper.ReadJson(stream)) != null && ++count <= 128)
                        receive(JsonHelper.DeserializeDict(raw));
                }
                catch (Exception) { }
                finally { closed(); }
            });
        }

        public void Dispose() { client.Close(); }
    }

    sealed class LocalNetwork : IDisposable
    {
        const string Magic = "WATERTUBE_RTC_1";
        readonly string id;
        UdpClient udp;
        TcpListener incoming;
        public event Action<LanLink> Incoming;
        public bool OptionalPin;
        public event Action<string,string,IPAddress,bool> Found;
        public bool Listening { get { return incoming != null; } }
        public bool Discovering { get { return udp != null; } }

        static IPEndPoint BindAddress(int port)
        {
#if TEST_CAPTURE
            // The automated test never opens a LAN port or sends a broadcast.
            return new IPEndPoint(IPAddress.Loopback,0);
#else
            return new IPEndPoint(IPAddress.Any,port);
#endif
        }

        public LocalNetwork(string deviceId) { id = deviceId; }

        static bool PrivateAddress(IPAddress addr)
        {
            if (addr.AddressFamily != AddressFamily.InterNetwork) return false;
            byte[] b = addr.GetAddressBytes();
            return b[0] == 10 || (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                   (b[0] == 169 && b[1] == 254);
        }

        // Discovery and hosting are independent of outbound signaling.
        // Do not bind either LAN port until the user opts in.
        public void Configure(bool enabled,bool sharing)
        {
            if(!enabled)
            {
                SetListening(false);
                var old=udp;
                udp=null;
                if(old!=null) old.Close();
                return;
            }
            if(udp==null)
            {
                udp=new UdpClient(BindAddress(8788));
                udp.EnableBroadcast=true;
                ReceiveAnnouncements(udp);
            }
            SetListening(sharing);
        }

        async void ReceiveAnnouncements(UdpClient receiver)
        {
            try
            {
                while (udp==receiver)
                {
                    var msg = await receiver.ReceiveAsync();
                    if(udp!=receiver) break;
                    if (!PrivateAddress(msg.RemoteEndPoint.Address) || msg.Buffer.Length > 512) continue;
                    try
                    {
                        var obj = JsonHelper.DeserializeDict(Encoding.UTF8.GetString(msg.Buffer));
                        string peerId = JsonHelper.Str(obj, "deviceId", "");
                        if (JsonHelper.Str(obj,"magic","") != Magic || peerId == id || !Pairing.IsId(peerId)) continue;
                        if (Found != null) Found(peerId, JsonHelper.Str(obj,"name","电脑"), msg.RemoteEndPoint.Address, JsonHelper.Bool(obj,"pinOptional",false));
                    }
                    catch (ArgumentException) { }
                    catch (InvalidOperationException) { }
                }
            }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            finally
            {
                // A late read from an old socket must not close a new one.
                if(udp==receiver) {udp=null;receiver.Close();}
            }
        }

        public void Announce()
        {
#if !TEST_CAPTURE
            if (!Listening || udp == null) return;
            byte[] data = Encoding.UTF8.GetBytes(JsonHelper.Serialize(new { magic = Magic, deviceId = id, name = Environment.MachineName, pinOptional = OptionalPin }));
            try { udp.Send(data, data.Length, new IPEndPoint(IPAddress.Broadcast, 8788)); }
            catch (SocketException) { }
#endif
        }

        void SetListening(bool enabled)
        {
            if(enabled==Listening) return;
            if (incoming != null) { incoming.Stop(); incoming = null; }
            if (!enabled) return;
            var listener = new TcpListener(BindAddress(8789));
            try { listener.Start(4); }
            catch {listener.Stop();throw;}
            incoming = listener;
            Accept(listener);
            Announce();
        }

        async void Accept(TcpListener listener)
        {
            try
            {
                while (incoming == listener)
                {
                    var client = await listener.AcceptTcpClientAsync();
                    if (listener == incoming && PrivateAddress(((IPEndPoint)client.Client.RemoteEndPoint).Address) && Incoming != null)
                        Incoming(new LanLink(client));
                    else client.Close();
                }
            }
            catch (ObjectDisposedException) { }
            catch (SocketException) { }
            finally { if (incoming == listener) SetListening(false); }
        }

        public static async Task<LanLink> Dial(IPAddress address)
        {
            if (!PrivateAddress(address)) throw new ArgumentException("请选择局域网地址");
            var client = new TcpClient();
            try
            {
                var connect = client.ConnectAsync(address, 8789);
                if (await Task.WhenAny(connect, Task.Delay(5000)) != connect)
                    throw new TimeoutException("局域网连接超时");
                await connect;
                return new LanLink(client);
            }
            catch { client.Close(); throw; }
        }

        public void Dispose()
        {
            Configure(false,false);
        }
    }
}
