using System;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    // Test-only entry point. Exercise the actual session callbacks while the
    // preview form remains hidden. Do not open the clipboard or approve sharing.
    partial class WaterTubeMainForm
    {
        protected override void SetVisibleCore(bool visible)
        {
            if (visible) throw new InvalidOperationException("Manual test must stay offscreen");
            base.SetVisibleCore(false);
        }

        static void CheckManual(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        static void PumpManual(Func<bool> ready, string reason)
        {
            var clock = Stopwatch.StartNew();
            while (!ready())
            {
                if (clock.ElapsedMilliseconds > 20000) throw new TimeoutException(reason);
                Application.DoEvents();
                Thread.Sleep(5);
            }
        }

        static void ExerciseManual(WaterTubeMainForm owner)
        {
            CheckManual(owner.IsHandleCreated && !owner.Visible && owner.tray == null &&
                !owner.network.Listening && owner.socket == null, "Unexpected UI or network service");
            owner.pin = "482617";
            owner.sharing = true;
            owner.cfg.PinOff = false;
            owner.RefreshState();
            var noIceServers = new string[0];

            // A controller description mislabeled as an answer is not an offer.
            string invalid = Console.ReadLine();
            bool rejected = false;
            try { owner.BeginManual(invalid, noIceServers); }
            catch (FormatException) { rejected = true; }
            CheckManual(rejected && !owner.Busy, "Wrong WT1 offer was not rejected as malformed");
            Console.WriteLine("INVALID_REJECTED");

            owner.ChangePage(2);
            var request = owner.BeginManual(Console.ReadLine(), noIceServers);
            CheckManual(request != null && owner.active == request && request.Manual && request.Host &&
                !request.Approved && !request.Asked, "Expected pending manual host session");
            string answer = "";
            PumpManual(() => {
                if (request.Closed) return true;
                answer = ManualAnswer(request);
                if (String.IsNullOrEmpty(answer)) return false;
                return request.Replies.Exists(p => Field(p, "type") == "candidate");
            }, "No manual SDP answer and ICE candidates");
            CheckManual(!request.Closed && answer.StartsWith("WT1."), "Invalid manual response");
            Console.WriteLine(answer);

            PumpManual(() => request.Asked || request.Closed, "No local confirmation request");
            CheckManual(request.Asked && !request.Approved && !request.Closed && request.Peer.IsOpen &&
                request.Route == "P2P" && !request.UsingRelay && request.Lan == null &&
                owner.failures == 0 && owner.active == request, "PIN did not reach pending approval");
            CheckManual(owner.tab == 0 && owner.approval.Text.Contains(request.Name) && !owner.Visible &&
                request.Viewer == null && owner.socket == null && !owner.network.Listening,
                "Unexpected window, viewer or signaling service");
            Console.WriteLine("PENDING");

            Task<string> command = Task.Run(() => Console.ReadLine());
            PumpManual(() => command.IsCompleted || request.Closed, "Missing controller test acknowledgement");
            CheckManual(!request.Closed && command.Result == "DECLINE" && !request.Approved, "Unexpected access");
            owner.End("已拒绝连接", true);
            CheckManual(!owner.Busy && request.Closed && !request.Peer.IsOpen && !request.Peer.CanSendFrame,
                "Declined manual session remained active");
            Console.WriteLine("DECLINED");
            Thread.Sleep(250);
        }

        [STAThread]
        public static int Main()
        {
            Console.InputEncoding = new UTF8Encoding(false);
            Console.OutputEncoding = new UTF8Encoding(false);
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var owner = new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory, true))
                {
                    try { ExerciseManual(owner); }
                    finally { owner.Close(); }
                }
                return 0;
            }
            catch (Exception e)
            {
                Console.Error.WriteLine("[manual-interop] " + e.GetType().Name + ": " + e.Message);
                return 1;
            }
        }
    }
}
