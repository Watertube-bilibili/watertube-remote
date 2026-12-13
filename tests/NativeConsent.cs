using System;
using System.Diagnostics;
using System.Drawing;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string, object>;

namespace WaterTubeDesktop
{
    // Only present in the test executable. Exercise the real session and form
    // callbacks without showing a window, adding a tray icon or reading the desktop.
    partial class WaterTubeMainForm
    {
        protected override void SetVisibleCore(bool visible)
        {
            // A tray restore fixture can only be shown as a child of its hidden host.
            if (visible && (TopLevel || !preview || trayFixtureHost==null || Parent!=trayFixtureHost))
                throw new InvalidOperationException("Consent test must stay offscreen");
            base.SetVisibleCore(visible);
        }

        static void Require(bool expected, string error)
        {
            if (!expected) throw new InvalidOperationException(error);
        }

        static void PumpUntil(Func<bool> ready, string reason)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                if (timer.ElapsedMilliseconds > 24000) throw new TimeoutException(reason);
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        // Bind one ephemeral loopback port for the two signaling streams. Never
        // start discovery, broadcast packets, or use the application's LAN ports.
        static void Link(WaterTubeMainForm owner, WaterTubeMainForm caller, string attempt, bool manualProof)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(1);
            try
            {
                var client = new TcpClient();
                client.Connect((IPEndPoint)listener.LocalEndpoint);
                var server = listener.AcceptTcpClient();
                owner.active = new Session { Host = true, Name = "测试端", Lan = new LanLink(server) };
                caller.active = new Session {
                    Id = "lan-" + Guid.NewGuid().ToString("N"), Name = "本机",
                    Pin = attempt, Lan = new LanLink(client), SentProof = manualProof
                };
            }
            finally { listener.Stop(); }
            owner.ListenLocal(owner.active);
            caller.ListenLocal(caller.active);
            caller.active.Lan.Write(new Packet {
                {"type", "hello"}, {"transport", Protocol}, {"sessionId", caller.active.Id},
                {"targetId", owner.cfg.DeviceId}
            });
        }

        static void ExerciseApproval(WaterTubeMainForm owner, WaterTubeMainForm caller)
        {
            Require(owner.preview && caller.preview, "Synthetic video requires preview mode");
            owner.cfg.AllowControl = false;
            Link(owner, caller, "", false);
            var request = owner.active;
            var client = caller.active;

            // Release exactly one synthetic bitmap after each preset has reached
            // the host. The real capture thread encodes it and waits for the ACK.
            int permit = 0, produced = 0;
            owner.host.TestFrame = () =>
            {
                while (!request.Closed && Interlocked.Exchange(ref permit, 0) == 0)
                    Thread.Sleep(5);
                if (request.Closed) throw new OperationCanceledException();
                var frame = new Bitmap(1600, 900);
                using (var g = Graphics.FromImage(frame))
                {
                    g.Clear(Color.MidnightBlue);
                    g.FillEllipse(Brushes.SkyBlue, 150 * Interlocked.Increment(ref produced), 200, 400, 400);
                }
                return frame;
            };

            PumpUntil(() => request.Asked || request.Closed, "No request after declining one-time access");
            Require(request.Asked && !request.Approved && !request.Closed && owner.skipNext &&
                    client.Viewer == null, "One-time access bypassed confirmation");
            owner.Approve();
            PumpUntil(() => client.Viewer != null || client.Closed, "Approval did not reach the viewer");
            var viewer = client.Viewer;
            Require(request.Approved && client.Approved && !client.Closed && viewer != null &&
                    !viewer.Visible && viewer.Text.Contains("仅查看"), "Expected a hidden view-only viewer");
            Require(!owner.skipNext && !owner.OptionalPin && owner.pin.Length == 6,
                    "Approval did not consume the one-time PIN option");

            owner.CheckBackgroundSharing();
            var steps = new[] {
                new { Quality = "native", Fps = 60, Width = 1600, Height = 900 },
                new { Quality = "540p", Fps = 20, Width = 960, Height = 540 },
                new { Quality = "unlimited", Fps = 144, Width = 1600, Height = 900 }
            };
            foreach (var step in steps)
            {
                if (step.Quality != "native") viewer.SendStreamConfig(step.Quality, step.Fps);
                PumpUntil(() => owner.host.QualityPreset == step.Quality && owner.host.TargetFps == step.Fps,
                          "Host did not apply " + step.Quality);
                int before = viewer.TestFrameCount;
                Interlocked.Exchange(ref permit, 1);
                PumpUntil(() => viewer.TestFrameCount > before || client.Closed, "No decoded " + step.Quality + " frame");
                Require(!client.Closed && viewer.TestFrameWidth == step.Width && viewer.TestFrameHeight == step.Height,
                        "Unexpected JPEG dimensions for " + step.Quality);
            }
            Require(Volatile.Read(ref produced) == 3 && viewer.TestFrameCount == 3, "Dropped or duplicated frame");
            Require(caller.LocalCommand("stats").Contains("unlimited"),"Console has stale quality");
            Require(caller.LocalCommand("quality 540p").Contains("540p"),"Quality command failed");
            PumpUntil(()=>owner.host.QualityPreset=="540p","Quality command not applied");
            caller.LocalCommand("fps 45");
            PumpUntil(()=>owner.host.TargetFps==45,"Custom frame rate not applied");
            Require(caller.LocalCommand("view off").Contains("仅允许查看"),"Console overrode view-only");
            Require(caller.LocalCommand("zoom 150").Contains("150%"),"Zoom command failed");
            caller.LocalCommand("fit");
            Require(caller.LocalCommand("screen 99").Contains("范围"),"Invalid screen was accepted");
            Require(caller.LocalCommand("unknown").Contains("找不到"),"Unknown command accepted");
            Require(caller.LocalCommand("devices")!=null && caller.LocalCommand("help").Contains("status"),"Local command list failed");
            owner.trayPause.PerformClick();
            Require(owner.tray.Text.Contains("已暂停"),"Tray did not reflect pause");
            Require(request.Paused && owner.pass.Text=="已暂停","Privacy pause failed");
            Interlocked.Exchange(ref permit,1);
            PumpUntil(()=>viewer.TestFrameWidth==960 && viewer.TestFrameCount>3,"No paused frame");
            int previous=owner.host.TargetFps;
            owner.Receive(request,new Packet {{"type","native-input"},{"payload",new Packet{{"type","stream-config"},{"fps",55}}}});
            Require(owner.host.TargetFps==previous,"Input applied while paused");
            var beforePauseDisplay=owner.host.Display;
            owner.Receive(request,new Packet {{"type","native-input"},{"payload",new Packet{{"type","monitor"},{"monitor",0}}}});
            Require(owner.host.Display==beforePauseDisplay && request.DeferredMonitor!=null,"Monitor changed during privacy pause");
            owner.trayPause.PerformClick();
            Require(!request.Paused && owner.host.Display!=beforePauseDisplay && request.DeferredMonitor==null,"Resume failed");
            caller.LocalCommand("quality native");
            PumpUntil(()=>owner.host.QualityPreset=="native","Session did not resume");
            Interlocked.Exchange(ref permit,1);
            PumpUntil(()=>viewer.TestFrameWidth==1600,"No resumed screen");
            Console.WriteLine("[native-consent] privacy pause, blocked input, placeholder and resumed frame passed");
            Console.WriteLine("[native-consent] console statistics, FPS, quality, monitor bounds and view-only enforcement passed");
            viewer.Close();
            PumpUntil(() => !owner.Busy && !caller.Busy, "Viewer close did not disconnect both peers");
            Require(viewer.IsDisposed && request.Closed && client.Closed && !request.Peer.IsOpen &&
                    !client.Peer.IsOpen && !owner.OptionalPin, "Viewer or one-time access survived disconnect");
            owner.host.TestFrame = null;
            owner.DisposeTray();
            Console.WriteLine("[native-tray] WebRTC streaming and privacy pause/resume survived close to tray");

            Link(owner, caller, "", false);
            var replay = owner.active;
            PumpUntil(() => replay.Asked || (replay.Closed && !caller.Busy), "One-time PIN reuse was not resolved");
            Require(!replay.Asked && !replay.Approved && owner.failures == 1,
                    "A second blank PIN reached the approval prompt");
            Console.WriteLine("[native-consent] approved view-only, one-time PIN consumed, synthetic JPEG 1600x900 -> 960x540 -> 1600x900, viewer closed");
        }

        static void Exercise(WaterTubeMainForm owner, WaterTubeMainForm caller)
        {
            Require(owner.IsHandleCreated && caller.IsHandleCreated, "Missing hidden dispatcher");
            Require(!owner.Visible && !caller.Visible && owner.tray == null && caller.tray == null, "Unexpected window");
            Require(!owner.network.Listening && !caller.network.Listening, "Unexpected LAN listener");
            owner.sharing = true;
            owner.RefreshState();

            // The caller uses the app's automatic PIN proof on encrypted WebRTC.
            string wrong = owner.pin == "123456" ? "654321" : "123456";
            Link(owner, caller, wrong, false);
            var rejected = owner.active;
            var invalid = caller.active;
            PumpUntil(() => !owner.Busy && !caller.Busy, "Wrong PIN did not end both sessions");
            Require(owner.failures == 1 && !rejected.Asked && !rejected.Approved, "Wrong PIN reached approval");
            Require(invalid.SentProof && invalid.Pin == "", "Caller retained a sent PIN");
            Require(rejected.Closed && invalid.Closed && !invalid.Peer.IsOpen && !rejected.Peer.IsOpen,
                    "Wrong PIN left an open channel");
            Require(owner.feedback.Text.Contains("拒绝"), "Missing local rejection feedback");
            Console.WriteLine("[native-consent] incorrect PIN rejected before the approval prompt");

            // Hold the next proof so the ordered control stream can deliver two
            // untrusted packets before the real request. Only use an inert stream
            // setting as a sentinel. No OS input, file, clipboard or audio commands.
            owner.ChangePage(2);
            Link(owner, caller, "", true);
            var request = owner.active;
            var client = caller.active;
            PumpUntil(() => request.Closed || (request.Route == "P2P" && client.Route == "P2P"), "LAN ICE timeout");
            Require(!request.Closed && request.Id == client.Id && !request.Asked, "Unexpected LAN session state");
            int baseline = owner.host.TargetFps;
            var streamSetting = new Packet { {"type","stream-config"}, {"fps",baseline == 15 ? 30 : 15} };
            Require(Send(client, "native-input", streamSetting), "Cannot send pre-consent test setting");
            Require(client.Peer.TrySend(new Packet {
                {"type","native-meta"}, {"sessionId",invalid.Id},
                {"payload",new Packet { {"type","pair"}, {"pin",wrong} }}
            }), "Cannot test stale session");
            Require(Send(client, "pair", new Packet { {"pin",owner.pin} }), "Cannot send current PIN");
            PumpUntil(() => request.Asked || request.Closed, "No local confirmation request");
            Require(request.Asked && !request.Approved && !request.Closed && owner.failures == 0,
                    "Stale proof interfered with the active session");
            Require(owner.tab == 0 && owner.approval.Text.Contains("测试端") && client.Viewer == null,
                    "Missing confirmation prompt or premature viewer");
            Require(owner.host.TargetFps == baseline, "Pre-consent setting reached the host");
            owner.Receive(request, new Packet {
                {"type","native-input"}, {"sessionId",request.Id}, {"payload",streamSetting}
            });
            Require(owner.host.TargetFps == baseline && !request.Approved, "Pending consent did not block input");
            owner.NotifyViewerClosed(invalid.Id);
            Require(owner.active == request && !request.Closed, "Stale close cancelled current session");
            Console.WriteLine("[native-consent] LAN WebRTC, stale PIN isolation, pre-consent input gate and pending approval passed");

            // Reject this request before testing approval in a fresh session.
            owner.End("已拒绝连接", true);
            PumpUntil(() => !caller.Busy, "Caller stayed active after the owner declined");
            Require(request.Closed && client.Closed && !client.Approved && client.Viewer == null,
                    "Declined session retained access");
            Require(!Send(client, "ping", new Packet()), "Closed session still accepted traffic");

            owner.SetPinMode(1);
            Require(owner.OptionalPin && !owner.cfg.PinOff, "Missing one-time option");
            Link(owner,caller,"",false);
            PumpUntil(()=>owner.active==null || owner.active.Asked,"One-time request stuck");
            Require(owner.active!=null && owner.active.Asked && !owner.active.Approved,"No consent prompt on PIN-free connection");
            owner.End("拒绝",true);
            PumpUntil(()=>!caller.Busy,"Caller not disconnected");
            Require(owner.skipNext && owner.OptionalPin,"Rejection consumed one-time PIN bypass");
            ExerciseApproval(owner, caller);
            owner.SetPinMode(2);
            owner.ConsumeOneTimePin();
            Require(owner.OptionalPin && owner.cfg.PinOff,"Persistent option did not persist");
            owner.SetPinMode(0);
            Require(!owner.OptionalPin && owner.pin.Length==6,"PIN did not reactivate");
            Console.WriteLine("[native-consent] PIN-free request still needs local approval, one-time and persistent toggles passed");

            // Ignore stale server events and tear down the matching pending request.
            owner.authenticated = true;
            var pending = new Session { Id = "test-pending", Host = true };
            owner.active = pending;
            owner.HandleSignalMessage(new Packet { {"type","session-ended"}, {"sessionId",invalid.Id} });
            Require(owner.active == pending, "Stale remote teardown cancelled the current session");
            owner.HandleSignalMessage(new Packet { {"type","session-ended"}, {"sessionId",pending.Id} });
            Require(owner.active == null && pending.Closed, "Matching teardown left a stale session");
            owner.authenticated = false;

            // Closing a window while the local approval prompt is pending must
            // cancel the in-flight request, detach the links and notify its peer.
            Link(owner, caller, owner.pin, false);
            request = owner.active;
            client = caller.active;
            PumpUntil(() => request.Asked || request.Closed, "No pending request on final connection");
            Require(request.Asked && !request.Approved && !request.Closed, "Expected pending final request");
            owner.Close();
            PumpUntil(() => !caller.Busy, "Close() did not notify the peer");
            Require(owner.IsDisposed && request.Closed && client.Closed && !client.Peer.IsOpen &&
                    !request.Peer.IsOpen && !owner.Busy, "Window close left an active peer");
            caller.Close();
            Require(caller.IsDisposed, "Controller did not dispose");
            Console.WriteLine("[native-consent] rejection, stale end-session filtering and window-close cleanup passed");
        }

        [STAThread]
        public static int Main()
        {
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                RegressionUi();
                RegressionViewer();
                VerifyFileUploads();
                VerifyConnectionRequests();
                using (var owner = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory, true))
                using (var caller = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory, true))
                {
                    try { Exercise(owner, caller); }
                    finally
                    {
                        if (!owner.IsDisposed) owner.Close();
                        if (!caller.IsDisposed) caller.Close();
                    }
                }
                return 0;
            }
            catch (Exception error)
            {
                Console.Error.WriteLine("[native-consent] " + error);
                return 1;
            }
        }
    }
}
