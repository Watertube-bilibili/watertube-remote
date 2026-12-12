using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using WaterTubeDesktop;
using Packet = System.Collections.Generic.Dictionary<string, object>;

// Exercise the native protocol without opening a window or invoking desktop APIs.
internal static class NativeSession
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
        readonly Task reader;
        string localId, session, remoteId;
        volatile string route = "";
        PeerTransport rtc;
        public string Session { get { return session; } }
        public bool Direct { get { return route == "direct" && rtc.IsOpen; } }

        public Endpoint(string url)
        {
            reader = socket.Run(url, messages.Add);
        }

        public void Authenticate()
        {
            var welcome = Expect("welcome");
            Check(!JsonHelper.Bool(welcome, "authenticated", true), "Missing token challenge");
            Check(((IList)welcome["transports"]).Contains("rtc-v1"), "Native transport unavailable");
            localId = (string)welcome["peerId"];
            Send(new Packet { {"type", "auth"}, {"token", Environment.GetEnvironmentVariable("WT_TEST_TOKEN")} });
            Expect("auth-ok");
        }

        public void Send(Packet packet) { socket.Send(packet); }

        public Packet Expect(string wanted)
        {
            var clock = Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < 4000)
            {
                Packet next;
                if (!messages.TryTake(out next, 50)) { CheckSocket(); continue; }
                string type = (string)next["type"];
                if (type == "peers-list") continue;
                if (type == "signal" && rtc != null) { AcceptSignal(next); continue; }
                Check(type == wanted, "Expected " + wanted + ", got " + type);
                return next;
            }
            throw new TimeoutException("Waiting for " + wanted);
        }

        void CheckSocket()
        {
            if (reader.IsFaulted) throw reader.Exception.GetBaseException();
            Check(!reader.IsCompleted, "Signaling connection closed");
        }

        public void Attach(Packet info, Endpoint other, bool offerer)
        {
            remoteId = other.localId;
            Check((string)info["transport"] == "rtc-v1", "Wrong session transport");
            Check((string)info[offerer ? "hostPeerId" : "ctrlPeerId"] == remoteId, "Wrong peer");
            Check(((IList)info["rtcIceServers"]).Count == 0, "Unexpected external ICE configuration");
            session = (string)info["sessionId"];
            rtc = new PeerTransport(new string[0], p =>
                Send(new Packet { {"type", "signal"}, {"sessionId", session}, {"payload", p} }),
                data.Add, state => { route = state; });
            rtc.Start(offerer);
        }

        void AcceptSignal(Packet message)
        {
            Check((string)message["sessionId"] == session && (string)message["fromPeerId"] == remoteId,
                  "SDP / ICE from wrong session");
            var signal = (Packet)message["payload"];
            if ((string)signal["type"] != "candidate")
                Check(((string)signal["sdp"]).Contains("a=fingerprint:"), "Missing DTLS fingerprint");
            rtc.HandleSignal(signal);
        }

        public void Pump()
        {
            CheckSocket();
            Check(route != "failed" && route != "closed", "Peer failed during negotiation");
            Packet next;
            while (messages.TryTake(out next))
            {
                if ((string)next["type"] == "peers-list") continue;
                Check((string)next["type"] == "signal", "Unexpected signaling message");
                AcceptSignal(next);
            }
        }

        public void SendMeta(Packet body)
        {
            Check(rtc.TrySend(new Packet {
                {"type", "native-meta"}, {"sessionId", session}, {"payload", body}
            }), "Control channel send failed");
        }

        public Packet Receive(string expected)
        {
            Packet packet;
            Check(data.TryTake(out packet, 6000), "Missing " + expected + " packet");
            Check((string)packet["type"] == expected && (string)packet["sessionId"] == session,
                  "Data from wrong session or channel");
            return (Packet)packet["payload"];
        }

        public void SendImage(byte[] jpeg)
        {
            Check(rtc.TrySendFrame(jpeg, 640, 360, session), "Frame send failed");
        }

        public void Dispose()
        {
            if (rtc != null) rtc.Dispose();
            socket.Dispose();
            try { reader.Wait(1000); } catch (AggregateException) { /* socket cancelled */ }
        }
    }

    static byte[] SyntheticJpeg()
    {
        using (var image = new Bitmap(640, 360, PixelFormat.Format24bppRgb))
        using (var stream = new MemoryStream())
        {
            var pixels = image.LockBits(new Rectangle(0, 0, 640, 360), ImageLockMode.WriteOnly, image.PixelFormat);
            try
            {
                var buffer = new byte[pixels.Stride * 360];
                new Random(428).NextBytes(buffer);
                Marshal.Copy(buffer, 0, pixels.Scan0, buffer.Length);
            }
            finally { image.UnlockBits(pixels); }
            image.Save(stream, ImageFormat.Jpeg);
            return stream.ToArray();
        }
    }

    static void Run(string url)
    {
        using (var host = new Endpoint(url))
        using (var client = new Endpoint(url))
        {
            host.Authenticate();
            client.Authenticate();
            string device = Pairing.Digits(9), pin = Pairing.Digits(6);
            host.Send(new Packet {
                {"type", "register-host"}, {"deviceId", device}, {"passcode", pin}, {"transport", "rtc-v1"},
                {"hostname", "合成画面"}, {"monitors", new [] { new { width = 640, height = 360, primary = true } }}
            });
            host.Expect("host-registered");
            var dial = new Packet {
                {"type", "connect-request"}, {"targetId", device}, {"passcode", "000000"},
                {"ctrlHostname", "测试端"}, {"transport", "rtc-v1"}
            };
            client.Send(dial);
            client.Expect("connect-rejected");
            dial["passcode"] = pin;
            client.Send(dial);
            var accepted = client.Expect("connect-accepted");
            var incoming = host.Expect("incoming-session");
            Check(((IList)accepted["monitors"]).Count == 1, "Host monitor list missing");
            Check((string)incoming["ctrlHostname"] == "测试端", "UTF-8 peer label mismatch");
            host.Attach(incoming, client, false);
            client.Attach(accepted, host, true);
            Check(host.Session == client.Session, "Mismatched session IDs");

            var timer = Stopwatch.StartNew();
            while (!host.Direct || !client.Direct)
            {
                Check(timer.ElapsedMilliseconds < 22000, "ICE did not select a direct pair");
                host.Pump();
                client.Pump();
                Thread.Sleep(5);
            }
            // Simulate the second PIN check and explicit view-only acknowledgement.
            // These two messages travel over the encrypted channel, not the server.
            client.SendMeta(new Packet { {"type", "pair"}, {"pin", pin}, {"text", "双向测试"} });
            var proof = host.Receive("native-meta");
            Check((string)proof["type"] == "pair" && (string)proof["pin"] == pin &&
                  (string)proof["text"] == "双向测试", "Host message mismatch");
            host.SendMeta(new Packet { {"type", "approved"}, {"control", false}, {"text", "收到"} });
            var reply = client.Receive("native-meta");
            Check((string)reply["type"] == "approved" && !(bool)reply["control"] &&
                  (string)reply["text"] == "收到", "Reply mismatch");
            byte[] jpeg = SyntheticJpeg();
            Check(jpeg.Length > 65536, "JPEG too small for fragmentation test");
            host.SendImage(jpeg);
            var frame = client.Receive("native-frame");
            Check((int)frame["w"] == 640 && (int)frame["h"] == 360 &&
                  jpeg.SequenceEqual((byte[])frame["jpegBytes"]), "JPEG content or size mismatch");
            client.Send(new Packet { {"type", "end-session"}, {"sessionId", client.Session} });
            Check((string)host.Expect("session-ended")["sessionId"] == host.Session, "Bad session end");
            Console.WriteLine("[native-session] Auth, pairing, SDP/ICE, direct WebRTC, UTF-8 exchange, {0} JPEG bytes and teardown passed", jpeg.Length);
        }
    }

    public static int Main(string[] args)
    {
        try
        {
            Run("ws://127.0.0.1:" + int.Parse(args[0]) + "/ws");
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[native-session] " + e);
            return 1;
        }
    }
}
