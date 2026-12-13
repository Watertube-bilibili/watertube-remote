using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Net.WebSockets;
using System.Threading;
using System.Threading.Tasks;
using WaterTubeDesktop;
using Packet = System.Collections.Generic.Dictionary<string, object>;

// Two real native clients. No screen or input APIs invoked.
internal static class RelaySmoke
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    sealed class Endpoint : IDisposable
    {
        readonly SignalSocket socket = new SignalSocket();
        readonly BlockingCollection<Packet> messages = new BlockingCollection<Packet>();
        readonly BlockingCollection<Packet> data = new BlockingCollection<Packet>();
        readonly string url;
        readonly Task reader;
        public volatile string State;
        public RelayTransport Relay;
        public readonly ManualResetEventSlim Render = new ManualResetEventSlim();
        public string Id;

        public Endpoint(string address)
        {
            url = address;
            reader = socket.Run(url, messages.Add);
            Expect("welcome");
            Send(new Packet { { "type", "auth" }, { "token", Environment.GetEnvironmentVariable("WT_TEST_TOKEN") } });
            Expect("auth-ok");
        }

        public void Send(Packet packet) { socket.Send(packet); }

        public Packet Expect(string type)
        {
            Packet msg;
            do
            {
                if (!messages.TryTake(out msg, 9000))
                {
                    if (reader.IsFaulted) throw reader.Exception.GetBaseException();
                    throw new TimeoutException("Timeout waiting for " + type);
                }
            }
            while ((string)msg["type"] == "peers-list");
            Check((string)msg["type"] == type, "Unexpected signaling packet " + msg["type"]);
            return msg;
        }

        public void Start(Packet session, bool host)
        {
            Id = (string)session["sessionId"];
            Relay = new RelayTransport(() => new ClientWebSocket(), url, (string)session["tcpRelayTicket"], host,
                p => Send(new Packet { { "type", "signal" }, { "sessionId", Id }, { "payload", p } }),
                p => {
                    data.Add(p);
                    if ((string)p["type"] == "native-frame") Render.Wait(5000);
                }, state => State = state);
            Check(!Relay.CanSendFrame, "Allowed capture before relay connected");
            Relay.Start();
        }

        public Packet Receive(string type)
        {
            Packet message;
            Check(data.TryTake(out message, 8000), "Missing message on encrypted relay");
            Check((string)message["type"] == type && (string)message["sessionId"] == Id, "Bad relay envelope");
            return (Packet)message["payload"];
        }

        public void Dispose()
        {
            Render.Set();
            if (Relay != null) Relay.Dispose();
            socket.Dispose();
        }
    }

    static void Run(string url, bool wrongPin)
    {
        using (var host = new Endpoint(url))
        using (var viewer = new Endpoint(url))
        {
            string device = Pairing.Digits(9), passcode = Pairing.Digits(6);
            host.Send(new Packet { { "type", "register-host" }, { "deviceId", device },
                { "passcode", passcode }, { "transport", "rtc-v1" }, { "hostname", "Test" } });
            host.Expect("host-registered");
            viewer.Send(new Packet { { "type", "connect-request" }, { "targetId", device },
                { "passcode", passcode }, { "transport", "rtc-v1" } });
            var accepted = viewer.Expect("connect-accepted");
            var incoming = host.Expect("incoming-session");
            viewer.Send(new Packet { { "type", "signal" }, { "sessionId", accepted["sessionId"] },
                { "payload", new Packet { { "type", "tcp-fallback" } } } });
            viewer.Start(accepted, false);
            var fallback = (Packet)host.Expect("signal")["payload"];
            Check((string)fallback["type"] == "tcp-fallback", "Missing fallback request");
            host.Start(incoming, true);
            var signal = (Packet)viewer.Expect("signal")["payload"];
            Check((string)signal["type"] == "tcp-ready", "Missing TLS fingerprint");
            if (wrongPin) signal["fingerprint"] = new string('0', 64);
            viewer.Relay.HandleSignal(signal);
            Check(SpinWait.SpinUntil(() => viewer.State != null && host.State != null, 15000), "TLS timeout");
            if (wrongPin)
            {
                Check(!viewer.Relay.IsOpen && viewer.State == "failed", "Wrong certificate was accepted");
                return;
            }
            Check(host.State == "tcp-relay" && viewer.State == "tcp-relay", "TLS failure");
            for (int i = 0; i < 40; ++i)
                Check(viewer.Relay.TrySend(new Packet {
                    { "type", "native-meta" }, { "sessionId", viewer.Id },
                    { "payload", new Packet { { "text", "watertube-opaque-测试-" + i } } }
                }), "Cannot send metadata");
            for (int i = 0; i < 40; ++i)
                Check((string)host.Receive("native-meta")["text"] == "watertube-opaque-测试-" + i, "Order mismatch");
            var image = new byte[450000];
            new Random(98).NextBytes(image);
            Check(host.Relay.CanSendFrame, "No initial capture capacity");
            Check(host.Relay.TrySendFrame(image, 1280, 720, host.Id, 3001), "Cannot send frame");
            var frame = viewer.Receive("native-frame");
            Check((int)frame["revision"]==3001 && (int)frame["w"] == 1280 && (int)frame["h"] == 720 &&
                image.SequenceEqual((byte[])frame["jpegBytes"]), "Binary relay mismatch");
            Check(host.Relay.CanSendFrame && host.Relay.TrySendFrame(image, 1280, 720, host.Id), "Second frame failed");
            Check(!host.Relay.CanSendFrame, "Capture not paused while receiver stalled");
            viewer.Render.Set();
            Check(SpinWait.SpinUntil(() => host.Relay.CanSendFrame, 5000), "Capture capacity did not recover");
            Check(image.SequenceEqual((byte[])viewer.Receive("native-frame")["jpegBytes"]), "Second frame mismatch");
            host.Relay.Dispose();
            Check(!host.Relay.CanSendFrame, "Allowed capture after relay disconnected");
            Check(SpinWait.SpinUntil(() => !viewer.Relay.IsOpen, 5000), "Relay remained open");
        }
    }

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
        try
        {
            string pin = Environment.GetEnvironmentVariable("WT_TEST_PIN");
            string url = (String.IsNullOrEmpty(pin) ? "ws" : "wss") + "://127.0.0.1:" + Int32.Parse(args[0]) + "/ws";
            if (!String.IsNullOrEmpty(pin))
            {
                SignalSocket.ConfigureTrust(url, new string('0', 64));
                using (var bad = new SignalSocket())
                {
                    bool blocked = false;
                    try { bad.Run(url, p => { throw new InvalidOperationException("Untrusted WSS delivered data"); })
                             .GetAwaiter().GetResult(); }
                    catch (WebSocketException) { blocked = true; }
                    Check(blocked, "Wrong signaling pin was accepted");
                }
                SignalSocket.ConfigureTrust(url, pin);
            }
            Run(url, false);
            Run(url, true);
            Console.WriteLine("[relay] TLS, ordered controls, 900000 frame bytes, backpressure, disconnect and certificate mismatch passed");
            return 0;
        }
        catch (Exception e) { Console.Error.WriteLine("[relay] " + e); return 1; }
    }
}
