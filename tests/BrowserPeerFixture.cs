using System;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using WaterTubeDesktop;
using Packet = System.Collections.Generic.Dictionary<string, object>;

// No capture or input engine is linked. Only synthetic frame data can be sent.
internal static class BrowserPeerFixture
{
    const string Session = "browser-test";
    static PeerTransport peer;
    static bool approved;
    static int revision;

    static void Emit(Packet packet)
    {
        Console.WriteLine(new JavaScriptSerializer().Serialize(packet));
    }

    static void Receive(Packet packet)
    {
        if ((string)packet["sessionId"] != Session) throw new InvalidOperationException();
        var data = (Packet)packet["payload"];
        if ((string)packet["type"] == "native-meta" && (string)data["type"] == "pair")
        {
            if ((string)data["pin"] != "123456") throw new InvalidOperationException();
            approved = true;
            peer.TrySend(new Packet {
                { "type", "native-meta" }, { "sessionId", Session },
                { "payload", new Packet { { "type", "approved" }, { "control", false }, { "monitorRevision", true } } }
            });
        }
        else if ((string)packet["type"] == "native-input")
        {
            if (approved && (string)data["type"]=="monitor")
            {
                revision=(int)data["revision"];
                if (revision!=1 || (int)data["monitor"]!=1) throw new InvalidOperationException("Invalid monitor request");
                return;
            }
            if (!approved || revision!=1 || (string)data["type"] != "stream-config" ||
                (string)data["quality"] != "unlimited" || (int)data["fps"] != 144)
                throw new InvalidOperationException("Invalid view-only command");
            byte[] image = new byte[700000];
            for (int i = 0; i < image.Length; ++i) image[i] = (byte)(i % 251);
            if (!peer.TrySendFrame(image, 1920, 1080, Session,revision)) throw new InvalidOperationException("Frame failed");
        }
    }

    public static void Main()
    {
        Console.InputEncoding = Encoding.UTF8;
        Console.OutputEncoding = new UTF8Encoding(false);
        using (peer = new PeerTransport(null, Emit, Receive, state => Emit(new Packet { { "state", state } })))
        {
            peer.Start(false);
            string line;
            while ((line = Console.ReadLine()) != null)
                peer.HandleSignal(new JavaScriptSerializer().Deserialize<Packet>(line));
        }
        Thread.Sleep(250);
    }
}
