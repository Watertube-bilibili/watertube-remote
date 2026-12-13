#if !LAN_CHECKS
#error This fixture requires the synthetic loopback-only transport.
#endif
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Threading;
using WaterTubeDesktop;

internal static class LanStreamChecks
{
    const int W = 320, H = 240;

    static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    static void Invalid(Action operation, string reason)
    {
        try { operation(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Accepted " + reason);
    }

    static Bitmap Scene(int w, int h, int phase)
    {
        var frame = new Bitmap(w, h, PixelFormat.Format32bppRgb);
        using (var g = Graphics.FromImage(frame))
        {
            g.Clear(Color.MidnightBlue);
            for (int y = 0; y < h; y += 32)
                for (int x = phase * 8 - 64; x < w; x += 64)
                {
                    g.FillRectangle((y & 32) == 0 ? Brushes.CornflowerBlue : Brushes.DarkCyan,
                        x, y, 53, 24);
                    g.FillRectangle(Brushes.WhiteSmoke, x + 6, y + 6, 11 + ((y + 2 * x) & 31), 4);
                }
        }
        return frame;
    }

    static Color At(LanCanvas canvas, int x, int y)
    {
        using (var view = new Bitmap(W, H))
        using (var g = Graphics.FromImage(view))
        {
            g.Clear(Color.Magenta);
            canvas.Draw(g, new Rectangle(0, 0, W, H));
            return view.GetPixel(x, y);
        }
    }

    // Split reads and collect acknowledgments without writing over unread input.
    sealed class FixtureStream : MemoryStream
    {
        internal int Acks;
        internal FixtureStream(byte[] bytes) : base(bytes, false) {}
        public override int Read(byte[] b, int offset, int count)
        {
            return base.Read(b, offset, Math.Min(count, 13));
        }
        public override void Write(byte[] b, int offset, int count)
        {
            Check(count == 4 && BitConverter.ToInt32(b, offset) == Acks + 1, "Unexpected acknowledgment");
            Acks++;
        }
    }

    static void Playback(byte[] full, byte[] following, bool valid)
    {
        using (var data = new MemoryStream())
        using (var output = new BinaryWriter(data))
        {
            output.Write(0x314c5457); output.Write(W); output.Write(H);
            output.Write(1); output.Write(full.Length); output.Write(full);
            output.Write(2); output.Write(-1); // blank
            output.Write(3); output.Write(0);  // idle heartbeat
            output.Write(4); output.Write(following.Length); output.Write(following);
            using (var stream = new FixtureStream(data.ToArray()))
            {
                int frames = 0, blanks = 0;
                LanCanvas previous = null;
                Action play = () => new LanWire(null).Receive(stream,
                    frame => { previous = frame; ++frames; },
                    () =>
                    {
                        ++blanks;
                        Check(previous != null && At(previous, 8, 8).ToArgb() == Color.Magenta.ToArgb(),
                            "Blank left the previous image drawable");
                    },
                    () => stream.Acks == 4);
                if (valid) play(); else Invalid(play, "a partial frame after a blank");
                Check(blanks == 1 && frames == (valid ? 2 : 1) && stream.Acks == (valid ? 4 : 3),
                    "Unexpected frame, blank or acknowledgment count");
            }
        }
    }

    static void RejectHeader(int sequence, int length)
    {
        using (var data = new MemoryStream())
        using (var output = new BinaryWriter(data))
        {
            output.Write(0x314c5457); output.Write(W); output.Write(H);
            output.Write(sequence); output.Write(length);
            using (var stream = new FixtureStream(data.ToArray()))
            {
                Invalid(() => new LanWire(null).Receive(stream, canvas => {}, () => {}, () => false),
                    "invalid wire sequence or frame length");
                Check(stream.Acks == 0, "Malformed packet received an acknowledgment");
            }
        }
    }

    static void Frames()
    {
        using (var image = new Bitmap(W, H, PixelFormat.Format32bppRgb))
        using (var encoder = new LanFrames(W, H))
        using (var canvas = new LanCanvas(W, H))
        {
            using (var g = Graphics.FromImage(image)) g.Clear(Color.Blue);
            byte[] full = encoder.Encode(image, 85).ToArray();
            Check(encoder.Encode(image, 85) == null, "An unchanged image generated traffic");
            using (var g = Graphics.FromImage(image)) g.FillRectangle(Brushes.Lime, 32, 32, 32, 16);
            byte[] patch = encoder.Encode(image, 85).ToArray();
            Check(patch[0] == 1 && BitConverter.ToUInt16(patch, 3) == 16, "Expected one changed 16-row strip");
            Invalid(() => canvas.Apply(patch, patch.Length), "partial initial frame");
            canvas.Apply(full, full.Length);
            Check(At(canvas, 40, 40).B > 220, "Initial frame did not render");
            canvas.Apply(patch, patch.Length);
            Check(At(canvas, 40, 40).G > 220 && At(canvas, 40, 200).B > 220, "Patch did not preserve untouched rows");
            Check(encoder.Encode(image, 85) == null, "A repeated patch generated traffic");
            encoder.Reset();
            byte[] fresh = encoder.Encode(image, 85).ToArray();
            using (var other = new LanCanvas(W, H)) other.Apply(fresh, fresh.Length);

            Invalid(() => canvas.Apply(full, full.Length - 1), "truncated frame");
            Invalid(() => canvas.Apply(full, full.Length + 1), "oversize length");
            Invalid(() => canvas.Apply(new byte[] { 0 }, 1), "empty patch table");
            Invalid(() => canvas.Apply(new byte[] { LanFrames.MaxBands + 1 }, 1), "excessive patch count");
            foreach (int index in new[] { 2, 4, 8, 9, full.Length - 1 })
            {
                var invalid = (byte[])full.Clone();
                invalid[index] ^= 255;
                Invalid(() => canvas.Apply(invalid, invalid.Length), "bad geometry, length or JPEG marker");
            }
            using (var wrong = new LanCanvas(W + 2, H))
                Invalid(() => wrong.Apply(full, full.Length), "inconsistent JPEG width");
            Check(At(canvas, 40, 40).G > 220, "A malformed update replaced the last valid frame");
            Playback(full, patch, false);
            Playback(full, fresh, true);
            RejectHeader(2, 0);
            RejectHeader(1, -2);
            RejectHeader(1, LanFrames.MaxBytes + 1);
        }
        Console.WriteLine("Static, partial, malformed, pause/clear and full refresh checks passed.");
    }

    static void Runs()
    {
        using (var frame = new Bitmap(W, H, PixelFormat.Format32bppRgb))
        using (var codec = new LanFrames(W, H, true))
        using (var canvas = new LanCanvas(W, H, true))
        using (var legacy = new LanCanvas(W, H))
        {
            using (var g = Graphics.FromImage(frame)) g.Clear(Color.Lime);
            byte[] packet = codec.Encode(frame, 80).ToArray();
            Check(BitConverter.ToInt32(packet, 5) < 0, "Run encoding not selected");
            Invalid(() => legacy.Apply(packet, packet.Length), "unnegotiated runs");
            canvas.Apply(packet, packet.Length);
            Check(At(canvas, 24, 24).ToArgb() == Color.Lime.ToArgb(), "Lossless pixel mismatch");
            foreach (int index in new[] { 9, 11, 12, 16, 18 })
            {
                var bad = (byte[])packet.Clone();
                bad[index] = (byte)(bad[index] ^ 255);
                Invalid(() => canvas.Apply(bad, bad.Length), "invalid run length or repetition");
                Check(At(canvas, 24, 24).ToArgb() == Color.Lime.ToArgb(), "Partial run published");
            }
            using (var g = Graphics.FromImage(frame)) g.FillRectangle(Brushes.Blue, 15, 19, 9, 4);
            var partial = codec.Encode(frame, 80).ToArray();
            canvas.Apply(partial, partial.Length);
            Check(At(canvas, 17, 19).ToArgb()==Color.Blue.ToArgb() &&
                At(canvas, 17, 23).ToArgb()==Color.Lime.ToArgb(), "Wrong partial update");
            canvas.Blank();
            Invalid(() => canvas.Apply(partial, partial.Length), "partial after blank");
        }
    }

    static void PatchSize(int w, int h)
    {
        using (var frame = Scene(w, h, 0))
        using (var codec = new LanFrames(w, h))
        {
            long full = codec.Encode(frame, 80).Length;
            using (var g = Graphics.FromImage(frame)) g.FillRectangle(Brushes.Red, 32, 32, 16, 16);
            long patch = codec.Encode(frame, 80).Length;
            Check(patch < full && codec.Encode(frame, 80) == null, "Patch or idle regression");
            Console.WriteLine("{0}x{1} Q80: full {2} B, 16x16 change {3} B ({4:F2}% of full), static 0 B.",
                w, h, full, patch, 100.0 * patch / full);
        }
    }

    sealed class Session : IDisposable
    {
        readonly LanStream host = new LanStream(), viewer = new LanStream();
        readonly Bitmap[] scenes = new Bitmap[4];
        readonly LanOptions options;
        volatile string code, peer, waiting, hostEnd, viewerEnd, stats;
        volatile bool moving = true;
        int approved, grabs, frames, blanks;

        internal Session(int w, int h)
        {
            options = new LanOptions(new Rectangle(0, 0, w, h), 0, 240, 80);
            for (int i = 0; i < scenes.Length; ++i) scenes[i] = Scene(w, h, i);
            host.OnInvite = text => code = text;
            host.OnRequest = address => peer = address;
            host.OnEnd = text => hostEnd = text;
            host.OnStreaming = viewer.OnStreaming = () => Interlocked.Increment(ref approved);
            host.Synthetic = () =>
            {
                int index = Interlocked.Increment(ref grabs);
                return scenes[moving ? index % scenes.Length : 0];
            };
            viewer.OnNote = note => waiting = note;
            viewer.OnFrame = frame => Interlocked.Increment(ref frames);
            viewer.OnBlank = () => Interlocked.Increment(ref blanks);
            viewer.OnStats = text => stats = text;
            viewer.OnEnd = text => viewerEnd = text;
        }

        void Wait(Func<bool> ready, string stage, bool ending = false)
        {
            var timer = Stopwatch.StartNew();
            while (!ready())
            {
                if (timer.ElapsedMilliseconds > 20000 || (!ending && (hostEnd != null || viewerEnd != null)))
                    throw new Exception(stage + " failed. Host: " + hostEnd + "  Viewer: " + viewerEnd);
                Thread.Sleep(10);
            }
        }

        void CheckInvalidInvite(string text)
        {
            using (var other = new LanStream())
            using (var ended = new ManualResetEventSlim())
            {
                int opened = 0;
                other.OnNote = _ => {};
                other.OnEnd = _ => ended.Set();
                other.OnStreaming = () => Interlocked.Increment(ref opened);
                other.OnFrame = _ => Interlocked.Increment(ref opened);
                other.Join(text);
                Check(ended.Wait(10000) && peer == null && opened == 0 && grabs == 0 && hostEnd == null,
                    "Forged invitation opened a request or terminated the valid listener");
            }
        }

        internal string Request(bool negativeTests = false)
        {
            var adapters = LanInterface.Available();
            Check(adapters.Count == 1 && adapters[0].Address.Equals(IPAddress.Loopback),
                "Fixture must bind exclusively to IPv4 loopback");
            host.Host(adapters[0], options);
            Wait(() => code != null, "invite");
            var invite = new LanInvite(code);
            Check(invite.EndPoint.Address.Equals(IPAddress.Loopback) && invite.Export() == code, "Invalid invitation");
            if (negativeTests)
            {
                CheckInvalidInvite(code.Substring(1));
                // Replace one character inside each of the random portions,
                // leaving the test endpoint at the loopback address.
                foreach (int index in new[] { 20, 42 })
                    CheckInvalidInvite(code.Substring(0, index) + (code[index] == 'B' ? 'A' : 'B') + code.Substring(index + 1));
                Check(!adapters[0].Contains(IPAddress.Parse("203.0.113.2")) &&
                    !adapters[0].Contains(IPAddress.Parse("10.1.1.1")) && !adapters[0].Contains(IPAddress.IPv6Loopback),
                    "Accepted an out-of-subnet endpoint");
            }
            host.Decide(true); // must have no effect before a verified peer arrives
            viewer.Join(code);
            Wait(() => peer != null && waiting != null, "TLS consent request");
            Thread.Sleep(125);
            Check(peer == "127.0.0.1" && approved == 0 && grabs == 0 && frames == 0 &&
                hostEnd == null && viewerEnd == null, "A preemptive decision allowed streaming");
            return code;
        }

        internal void Deny()
        {
            host.Decide(false);
            Wait(() => hostEnd != null && viewerEnd != null, "rejection", true);
            Check(approved == 0 && grabs == 0 && frames == 0 && viewerEnd.Contains("未允许"), "Denial did not stop streaming");
        }

        internal void CancelRequest()
        {
            viewer.Dispose();
            Wait(() => hostEnd != null && viewerEnd != null, "withdrawal while awaiting consent", true);
            host.Decide(true);
            Check(approved == 0 && grabs == 0 && frames == 0, "A withdrawn request exposed frames");
        }

        internal void Stream(bool stopViewer)
        {
            host.Decide(true);
            Wait(() => approved == 2 && frames > 0 && stats != null, "TLS frame delivery");
            Console.WriteLine("Loopback TLS synthetic motion, receiver: " + stats);
            int seconds;
            if (Int32.TryParse(Environment.GetEnvironmentVariable("WT_LAN_BENCH_SECONDS"), out seconds) &&
                seconds > 0 && seconds <= 300)
            {
                int start = Volatile.Read(ref frames);
                var watch = Stopwatch.StartNew();
                for(int i=0; i<seconds; ++i)
                {
                    Thread.Sleep(1000);
                    Check(hostEnd == null && viewerEnd == null, "Unexpected disconnect during endurance check");
                }
                int total = Volatile.Read(ref frames) - start;
                Check(total > 0, "No frames during endurance check");
                Console.WriteLine("Sustained synthetic encode + TLS + decode: {0} frames in {1:F1} s, {2:F1} FPS",
                    total, watch.Elapsed.TotalSeconds, total / watch.Elapsed.TotalSeconds);
            }
            moving = false;
            int stopAt = grabs + 4;
            Wait(() => grabs >= stopAt, "settle static source");
            host.SetPaused(true);
            Wait(() => blanks > 0 && host.Paused, "blank on pause");
            int before = grabs, displayed = frames;
            Thread.Sleep(150);
            Check(grabs == before && frames == displayed, "Paused source was captured or displayed");
            host.SetPaused(false);
            Wait(() => frames > displayed && !host.Paused, "full refresh of unchanged image on resume");
            int oldBlanks = blanks, oldFrames = frames;
            host.SetPaused(true);
            host.SetPaused(false);
            Wait(() => blanks > oldBlanks && frames > oldFrames, "immediate pause and resume");
            if (stopViewer) viewer.Dispose(); else host.Dispose();
            Wait(() => hostEnd != null && viewerEnd != null, "disconnect", true);
        }

        public void Dispose()
        {
            host.Dispose();
            viewer.Dispose();
            if (hostEnd != null) foreach (var scene in scenes) scene.Dispose();
        }
    }

    public static int Main()
    {
        try
        {
            Frames();Runs();
            string old;
            using (var pending = new Session(W, H)) { pending.Request(); pending.CancelRequest(); }
            using (var request = new Session(W, H)) { old = request.Request(true); request.Deny(); }
            foreach (int height in new[] { 720, 1080 })
            {
                int width = height * 16 / 9;
                PatchSize(width, height);
                using (var session = new Session(width, height))
                {
                    string code = session.Request();
                    Check(code != old, "Invitation was reused");
                    old = code;
                    session.Stream(height == 720);
                }
            }
            Console.WriteLine("Loopback TLS consent, withdrawal, denial, pause, disconnect and fresh reconnection passed.");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
