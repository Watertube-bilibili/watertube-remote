using System;
using System.Linq;
using System.Threading;
using WaterTubeDesktop;
using Packet = System.Collections.Generic.Dictionary<string, object>;

// No desktop, screen capture, input injection, public signaling, or external STUN
// service is needed. Set WATERTUBE_TEST_TURN to an authorized turn: URI to also
// exercise a forced UDP TURN route.
internal static class PeerSmoke
{
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static Packet Data(string text)
    {
        return new Packet {
            { "type", "native-meta" }, { "sessionId", "test-id" },
            { "payload", new Packet { { "text", text } } }
        };
    }

    private static void Run(string turn)
    {
        bool relay = !String.IsNullOrEmpty(turn);
        string[] ice = relay ? new [] { turn } : new string[0];
        string expected = relay ? "relay" : "direct";
        var ack = new ManualResetEvent(false);
        var image = new ManualResetEvent(false);
        var releaseImage = new ManualResetEvent(false);
        int frames = 0, delivered = 0, candidates = 0;
        string aRoute = "", bRoute = "";
        byte[] jpeg = new byte[350000];
        new Random(42).NextBytes(jpeg);
        PeerTransport a = null, b = null;
        Packet pendingOffer = null;
        Action<Packet, PeerTransport> signal = (p, destination) => {
            string type = (string)p["type"];
            if (type == "candidate")
            {
                if (relay) Require(((string)p["candidate"]).Contains(" typ relay"), "Leaked host candidate");
                Interlocked.Increment(ref candidates);
            }
            else Require(((string)p["sdp"]).Contains("a=fingerprint:"), "Missing DTLS fingerprint");
            // Simulate signaling reordering by delivering the first ICE candidate
            // before its corresponding SDP offer.
            if (type == "offer" && candidates == 0) { pendingOffer = p; return; }
            destination.HandleSignal(p);
            if (destination == b && pendingOffer != null)
            {
                destination.HandleSignal(pendingOffer);
                pendingOffer = null;
            }
        };
        using (a = new PeerTransport(ice, p => signal(p, b), p => {
            Require((string)p["sessionId"] == "test-id", "Session mismatch");
            var body = (Packet)p["payload"];
            if ((string)p["type"] == "native-frame")
            {
                Require((int)body["revision"]==(frames==0?123456:0),"Display revision mismatch");
                Require((int)body["w"] == 1920 && (int)body["h"] == 1080 &&
                        jpeg.SequenceEqual((byte[])body["jpegBytes"]), "Invalid image");
                Interlocked.Increment(ref frames);
                image.Set();
                releaseImage.WaitOne(5000);
            }
            else if ((string)body["text"] == "ack") ack.Set();
        }, route => { aRoute = route; Console.WriteLine("[peer] A " + route); }, relay))
        using (b = new PeerTransport(ice, p => signal(p, a), p => {
            Require((string)p["sessionId"] == "test-id", "Session mismatch");
            Require((string)((Packet)p["payload"])["text"] == "水管 " + delivered, "Ordering or UTF-8 mismatch");
            if (++delivered == 50) Require(b.TrySend(Data("ack")), "Cannot acknowledge");
        }, route => { bRoute = route; Console.WriteLine("[peer] B " + route); }, relay))
        {
            Require(!a.TrySend(Data("early")), "Accepted unauthenticated transport data");
            Require(!a.CanSendFrame && !b.CanSendFrame, "Allowed capture before peer connection");
            b.Start(false);
            b.HandleSignal(new Packet { { "type", "offer" }, { "sdp", "m=application 9" } });
            a.Start(true);
            SpinWait.SpinUntil(() => (aRoute == expected && bRoute == expected) ||
                aRoute == "failed" || bRoute == "failed", 22000);
            Require(a.IsOpen && b.IsOpen && aRoute == expected && bRoute == expected, "Incorrect route");
            Require(candidates > 0, "No trickle ICE candidates");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Require(!a.TrySend(new Packet { { "type", "end-session" } }), "Allowed signaling over SCTP");
            for (int i = 0; i < 50; ++i) Require(a.TrySend(Data("水管 " + i)), "Cannot send control data");
            Require(ack.WaitOne(5000), "Missing ordered response");
            Require(b.CanSendFrame, "No initial capture capacity");
            Require(b.TrySendFrame(jpeg, 1920, 1080, "test-id",123456), "Frame send failed");
            Require(image.WaitOne(8000), "Frame did not arrive");
            for (int i = 0; i < 24; ++i)
                Require(b.TrySendFrame(jpeg, 1920, 1080, "test-id"), "Backpressure failed");
            Require(!b.CanSendFrame, "Capture not paused while receiver stalled");
            releaseImage.Set();
            Require(SpinWait.SpinUntil(() => b.CanSendFrame, 5000), "Capture capacity did not recover");
            Require(frames <= 2, "Frame backlog");
            int previous = frames;
            Require(b.TrySendFrame(jpeg, 1920, 1080, "test-id"), "Frame resume failed");
            Require(SpinWait.SpinUntil(() => frames > previous, 8000), "Frame delivery did not resume");
        }
        Require(!a.TrySend(Data("late")) && !b.IsOpen && !b.CanSendFrame, "Peer remained open after disposal");
        Thread.Sleep(250);
        Console.WriteLine("[peer] " + expected + " ordering, binary frames, backpressure and teardown passed");
    }

    public static int Main()
    {
        try
        {
            Run(null);
            string turn = Environment.GetEnvironmentVariable("WATERTUBE_TEST_TURN");
            if (!String.IsNullOrWhiteSpace(turn)) Run(turn);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine("[peer] FAIL: " + e.Message);
            return 1;
        }
    }
}
