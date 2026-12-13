using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string, object>;

namespace WaterTubeDesktop
{
    // This partial exists in the test process only. Both forms have hidden
    // dispatchers. Neither instance starts discovery, a tray icon or a viewer.
    partial class WaterTubeMainForm
    {
        protected override void SetVisibleCore(bool visible)
        {
            if (visible) throw new InvalidOperationException("Test attempted to display a window");
            base.SetVisibleCore(false);
        }

        static void Require(bool ok, string reason)
        {
            if (!ok) throw new InvalidOperationException(reason);
        }

        static void Until(Func<bool> predicate, string reason)
        {
            var watch = Stopwatch.StartNew();
            while (!predicate())
            {
                if (watch.ElapsedMilliseconds > 20000) throw new TimeoutException(reason);
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        void ConfigureLocal(int port, string device)
        {
            Require(preview && tray == null && !Visible && IsHandleCreated, "Expected an offscreen preview");
            Require(!network.Listening && !timer.Enabled && nearby.Count == 0, "Background network is active");
            cfg.CustomWsUrl = "wss://127.0.0.1:" + port + "/ws";
            cfg.CustomToken = Environment.GetEnvironmentVariable("WT_NETWORK_TOKEN");
            cfg.CertPin = Environment.GetEnvironmentVariable("WT_NETWORK_PIN");
            Require(cfg.CustomToken.Length == 64 && cfg.CertPin.Length == 64, "Missing ephemeral test credentials");
            cfg.DeviceId = device;
            cfg.AllowControl = cfg.AllowFiles = cfg.AllowRelay = false;
        }

        void AwaitRegistration(WaterTubeMainForm owner)
        {
            try
            {
                Until(() => authenticated && owner.registered && online.ContainsKey(owner.cfg.DeviceId),
                      "PIN-protected WSS registration or device listing timed out");
            }
            catch
            {
                Console.Error.WriteLine("owner auth={0} reg={1} {2}, caller auth={3} listed={4} {5}",
                    owner.authenticated, owner.registered, owner.networkState, authenticated, online.Count, networkState);
                throw;
            }
            Require(!registered && !sharing && !owner.network.Listening && !network.Listening,
                    "Controller was unexpectedly registered or LAN discovery started");
        }

        void Request(WaterTubeMainForm owner, string attempt)
        {
            owner.ChangePage(2);
            target.Value = FormatId(owner.cfg.DeviceId);
            secret.Value = attempt;
            Dial();
            Until(() => (owner.active != null && owner.active.Asked) || !Busy, "No local confirmation request");
            var local = active;
            var incoming = owner.active;
            Require(local != null && incoming != null && incoming.Asked, "Connection ended before confirmation");
            Require(local.UsingRelay && incoming.UsingRelay && local.Peer is RelayTransport &&
                    incoming.Peer is RelayTransport && local.Peer.IsOpen && incoming.Peer.IsOpen,
                    "The selected TCP relay did not open on both endpoints");
            Require(incoming.Id == local.Id && incoming.Lan == null && local.Lan == null &&
                    local.SentProof && local.Pin == "" && pending == null, "Unexpected pairing state");
            Require(!incoming.Approved && !local.Approved && local.Viewer == null &&
                    owner.tab == 0 && owner.approval.Text.Contains("请求连接"), "Approval was skipped");
        }

        static void Exercise(int port, WaterTubeMainForm owner, WaterTubeMainForm caller)
        {
            owner.ConfigureLocal(port, "123456781");
            caller.ConfigureLocal(port, "123456782");
            caller.cfg.PreferRelay = true;
            owner.StartNetwork();
            caller.StartNetwork();
            owner.UpdateSharing();
            caller.AwaitRegistration(owner);

            caller.target.Value = owner.cfg.DeviceId;
            caller.secret.Value = owner.pin == "123456" ? "123457" : "123456";
            caller.Dial();
            Until(() => !caller.Busy, "Invalid credential did not receive a rejection");
            Require(!owner.Busy && caller.feedback.Text.Contains("密码"), "Invalid credential reached the host");

            caller.Request(owner, owner.pin);
            var original = caller.active;
            var prompt = owner.active;
            owner.End("已拒绝连接", true);
            Until(() => !caller.Busy, "Remote decline left the caller active");
            Require(prompt.Closed && original.Closed && !original.Peer.IsOpen && !prompt.Peer.IsOpen &&
                    !original.Approved && !prompt.Approved, "Declined relay retained access");
            Console.WriteLine("[native-network] WSS registration, PIN rejection, TCP relay and pending approval passed");

            owner.skipNext = true;
            owner.NewPin();
            Until(() => caller.online.ContainsKey(owner.cfg.DeviceId) && caller.online[owner.cfg.DeviceId].PinOptional,
                  "Optional PIN update did not reach the controller");
            caller.Request(owner, "");
            Require(caller.active.Id != original.Id && owner.skipNext, "Incorrect optional PIN approval state");

            // The local fixture closes only this controller's signaling stream
            // when it sees the marker. Verify cleanup before a fresh connection.
            var interrupted = caller.active;
            var previousSocket = caller.socket;
            caller.SendWsJson(new Packet { {"type","ping"}, {"ts",-1234} });
            Until(() => caller.socket == null && !caller.authenticated && !owner.Busy && !caller.Busy,
                  "A lost signaling connection retained a pending request");
            Require(interrupted.Closed && !interrupted.Peer.IsOpen && !interrupted.Approved &&
                    caller.online.Count == 0 && owner.registered, "Stale state survived the disconnect");
            caller.Reconnect();
            caller.AwaitRegistration(owner);
            Require(previousSocket != caller.socket && caller.online[owner.cfg.DeviceId].PinOptional,
                    "The controller did not refresh signaling state");
            Require(!owner.Visible && !caller.Visible && !owner.network.Listening && !caller.network.Listening &&
                    !owner.network.Discovering && !caller.network.Discovering,
                    "Unexpected UI or LAN listener");
            Console.WriteLine("[native-network] optional PIN still required consent, WSS loss, reconnect and no LAN listeners passed");
        }

        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Console.OutputEncoding = new System.Text.UTF8Encoding(false);
                // Match the production entry point, which this test replaces.
                ServicePointManager.UseNagleAlgorithm = false;
                ServicePointManager.DefaultConnectionLimit = 16;
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                int port = int.Parse(args[0]);
                Require(port > 0 && port < 65536, "Invalid fixture port");
                using (var owner = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory, true))
                using (var caller = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory, true))
                {
                    try { Exercise(port, owner, caller); }
                    finally { caller.Close(); owner.Close(); }
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("[native-network] " + error);
                return 1;
            }
        }
    }
}
