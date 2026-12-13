using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Security;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Packet = System.Collections.Generic.Dictionary<string, object>;

namespace WaterTubeDesktop
{
    // Last resort for networks that cannot carry UDP. The server pairs two
    // one-use tickets. Inside that WebSocket tunnel the peers run TLS directly.
    // The trusted signaling channel authenticates the host's session certificate.
    internal sealed class RelayTransport : ISessionTransport
    {
        private const byte Control = 1, Frame = 2, Acknowledge = 3;
        private const int HeaderSize = 5;
        private readonly Func<ClientWebSocket> _create;
        private readonly string _url, _ticket;
        private readonly bool _host;
        private readonly Action<Packet> _signal, _receive;
        private readonly Action<string> _status;
        private readonly CancellationTokenSource _stop = new CancellationTokenSource();
        private readonly ManualResetEventSlim _pinned = new ManualResetEventSlim();
        private readonly Queue<byte[]> _queue = new Queue<byte[]>();
        private volatile ClientWebSocket _socket;
        private volatile bool _open;
        private string _fingerprint;
        private int _disposed, _started, _frames, _queuedImages, _queuedBytes;

        public RelayTransport(Func<ClientWebSocket> createSocket, string url, string ticket, bool host,
                              Action<Packet> signal, Action<Packet> receive, Action<string> status)
        {
            _create = createSocket;
            _url = url;
            _ticket = ticket;
            _host = host;
            _signal = signal;
            _receive = receive;
            _status = status;
        }

        public bool IsOpen { get { return _open && !_stop.IsCancellationRequested; } }
        public bool CanSendFrame { get { lock (_queue) return IsOpen && FrameWindowAvailable(); } }

        private bool FrameWindowAvailable()
        {
            // The independent queue cap also protects against bogus acknowledgements.
            return _frames < 2 && _queuedImages < 2 && _queue.Count < 512 && _queuedBytes < 256 * 1024;
        }

        public void Start()
        {
            if (Interlocked.Exchange(ref _started, 1) != 0 || _stop.IsCancellationRequested) return;
            new Thread(Run) { IsBackground = true, Name = "WaterTube relay" }.Start();
        }

        public void HandleSignal(Packet payload)
        {
            if (_host || _stop.IsCancellationRequested || SessionWire.Field(payload, "type") != "tcp-ready") return;
            string pin = SessionWire.Field(payload, "fingerprint");
            if (Regex.IsMatch(pin, @"\A[a-f0-9]{64}\z") &&
                Interlocked.CompareExchange(ref _fingerprint, pin, null) == null) _pinned.Set();
        }

        private static string Fingerprint(X509Certificate cert)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(cert.GetRawCertData())).Replace("-", "").ToLowerInvariant();
        }

        private static X509Certificate2 CreateCertificate()
        {
            using (var key = new RSACng(2048))
            {
                var request = new CertificateRequest("CN=WaterTube Session", key,
                    HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                var now = DateTimeOffset.UtcNow;
                using (var cert = request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(12)))
                {
                    // Framework Schannel requires a provider-backed key. Import
                    // without PersistKeySet or installing anything in a trust store.
                    string password = Guid.NewGuid().ToString("N");
                    byte[] pfx = cert.Export(X509ContentType.Pfx, password);
                    try { return new X509Certificate2(pfx, password, X509KeyStorageFlags.UserKeySet); }
                    finally { Array.Clear(pfx, 0, pfx.Length); }
                }
            }
        }

        private void Join(ClientWebSocket socket)
        {
            if (!SignalSocket.ValidUrl(_url) || !Regex.IsMatch(_ticket ?? "", @"\A[0-9a-f]{64}\z"))
                throw new InvalidDataException();
            var endpoint = new UriBuilder(_url) { Path = "/relay", Query = "", Fragment = "" }.Uri;
            var token = _stop.Token;
            socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            socket.ConnectAsync(endpoint, token).GetAwaiter().GetResult();
            var json = new JavaScriptSerializer { MaxJsonLength = 4096, RecursionLimit = 4 };
            byte[] auth = Encoding.UTF8.GetBytes(json.Serialize(new { type = "relay-auth", ticket = _ticket }));
            socket.SendAsync(new ArraySegment<byte>(auth), WebSocketMessageType.Text, true, token).GetAwaiter().GetResult();
            byte[] reply = new byte[4096];
            int used = 0;
            for (;;)
            {
                var segment = new ArraySegment<byte>(reply, used, reply.Length - used);
                var part = socket.ReceiveAsync(segment, token).GetAwaiter().GetResult();
                if (part.MessageType != WebSocketMessageType.Text || part.Count == 0) throw new InvalidDataException();
                used += part.Count;
                if (part.EndOfMessage) break;
                if (used == reply.Length) throw new InvalidDataException();
            }
            var ready = json.DeserializeObject(Encoding.UTF8.GetString(reply, 0, used)) as Packet;
            if (SessionWire.Field(ready, "type") != "relay-ready") throw new InvalidDataException();
        }

        private void Run()
        {
            try
            {
                _stop.CancelAfter(25000);
                using (var cert = _host ? CreateCertificate() : null)
                using (var socket = _create())
                {
                    _socket = socket;
                    _stop.Token.ThrowIfCancellationRequested();
                    if (_host) _signal(new Packet { { "type", "tcp-ready" }, { "fingerprint", Fingerprint(cert) } });
                    else _pinned.Wait(_stop.Token);
                    Join(socket);
                    using (var tunnel = new BinaryStream(socket, _stop.Token))
                    using (var tls = _host ? new SslStream(tunnel, false) : new SslStream(tunnel, false,
                        (sender, remote, chain, errors) => remote != null && Fingerprint(remote) == _fingerprint))
                    {
                        if (_host) tls.AuthenticateAsServer(cert, false, SslProtocols.Tls12, false);
                        else tls.AuthenticateAsClient("wt-" + _fingerprint.Substring(0, 32) + ".invalid",
                            null, SslProtocols.Tls12, false);
                        if (!tls.IsAuthenticated || !tls.IsEncrypted || !tls.IsSigned) throw new AuthenticationException();
                        _stop.CancelAfter(Timeout.Infinite);
                        _stop.Token.ThrowIfCancellationRequested();
                        _open = true;
                        new Thread(() => WriteLoop(tls)) { IsBackground = true, Name = "WaterTube relay writer" }.Start();
                        _status("tcp-relay");
                        ReadLoop(tls);
                    }
                }
            }
            catch (Exception) { } // Neither endpoint details nor credentials belong in an error message.
            finally { End(IsOpen ? "closed" : "failed"); }
        }

        // Messages have a one-byte type followed by a little-endian Int32 length.
        // Read and write on separate workers so UI input never blocks on the relay.
        private static void ReadAll(Stream stream, byte[] data)
        {
            int used = 0;
            while (used < data.Length)
            {
                int n = stream.Read(data, used, data.Length - used);
                if (n == 0) throw new EndOfStreamException();
                used += n;
            }
        }

        private void ReadLoop(Stream stream)
        {
            byte[] header = new byte[HeaderSize];
            while (IsOpen)
            {
                ReadAll(stream, header);
                int length = BitConverter.ToInt32(header, 1);
                if (header[0] == Acknowledge && length == 0)
                {
                    lock (_queue) { if (_frames > 0) --_frames; }
                    continue;
                }
                bool image = header[0] == Frame;
                if ((!image && header[0] != Control) || length <= 0 ||
                    length > (image ? SessionWire.MaxFrame : SessionWire.MaxControl))
                    throw new InvalidDataException();
                var body = new byte[length];
                ReadAll(stream, body);
                Packet packet = image ? SessionWire.DecodeFrame(body) : SessionWire.DecodeControl(body);
                if (packet == null) throw new InvalidDataException();
                if (!IsOpen) break;
                _receive(packet);
                if (image && !Enqueue(Acknowledge, new byte[HeaderSize], false)) break;
            }
        }

        private void WriteLoop(Stream stream)
        {
            try
            {
                while (IsOpen)
                {
                    byte[] item;
                    lock (_queue)
                    {
                        while (_queue.Count == 0 && IsOpen) Monitor.Wait(_queue);
                        if (!IsOpen) return;
                        item = _queue.Dequeue();
                        if (item[0] == Control) _queuedBytes -= item.Length;
                        if (item[0] == Frame) --_queuedImages;
                        Monitor.PulseAll(_queue);
                    }
                    // Avoid sending a separate five-byte TLS record for every payload.
                    stream.Write(item, 0, item.Length);
                }
            }
            catch (Exception) { End("closed"); }
        }

        private bool Enqueue(byte type, byte[] bytes, bool bulk)
        {
            lock (_queue)
            {
                if (bulk)
                {
                    var elapsed = Stopwatch.StartNew();
                    while (IsOpen && _queuedBytes >= 256 * 1024)
                    {
                        if (elapsed.ElapsedMilliseconds > 15000) return false;
                        Monitor.Wait(_queue, 100);
                    }
                }
                if (!IsOpen) return false;
                if (_queue.Count >= 512 || _queuedBytes > 2 * 1024 * 1024) return false;
                int length = bytes.Length - HeaderSize;
                bytes[0] = type;
                bytes[1] = (byte)length;
                bytes[2] = (byte)(length >> 8);
                bytes[3] = (byte)(length >> 16);
                bytes[4] = (byte)(length >> 24);
                if (type == Control) _queuedBytes += bytes.Length;
                _queue.Enqueue(bytes);
                Monitor.PulseAll(_queue);
                return true;
            }
        }

        public bool TrySend(Packet packet)
        {
            string type = SessionWire.Field(packet, "type");
            if (!IsOpen || !SessionWire.IsControl(type)) return false;
            string json = new JavaScriptSerializer().Serialize(packet);
            int length = Encoding.UTF8.GetByteCount(json);
            if (length > SessionWire.MaxControl) return false;
            byte[] bytes = new byte[HeaderSize + length];
            Encoding.UTF8.GetBytes(json, 0, json.Length, bytes, HeaderSize);
            bool bulk = type == "native-bulk" && SessionWire.Field(packet["payload"] as Packet, "type") == "file-chunk";
            return Enqueue(Control, bytes, bulk);
        }

        public bool TrySendFrame(byte[] jpeg, int width, int height, string sessionId, int revision=0)
        {
            lock (_queue)
            {
                if (!IsOpen) return false;
                if (!FrameWindowAvailable()) return true;
                byte[] bytes = SessionWire.Frame(jpeg, width, height, sessionId, HeaderSize, revision);
                if (bytes == null || !Enqueue(Frame, bytes, false)) return false;
                ++_queuedImages;
                ++_frames;
                return true;
            }
        }

        private void End(string state)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _open = false;
            _stop.Cancel();
            try { if (_socket != null) _socket.Abort(); } catch (ObjectDisposedException) { }
            lock (_queue) { _queue.Clear(); Monitor.PulseAll(_queue); }
            if (state != null) try { _status(state); } catch (Exception) { }
        }

        public void Dispose() { End(null); }

        private sealed class BinaryStream : Stream
        {
            private readonly ClientWebSocket _ws;
            private readonly CancellationToken _token;

            public BinaryStream(ClientWebSocket socket, CancellationToken token) { _ws = socket; _token = token; }
            public override bool CanRead { get { return true; } }
            public override bool CanWrite { get { return true; } }
            public override bool CanSeek { get { return false; } }
            public override long Length { get { throw new NotSupportedException(); } }
            public override long Position
            {
                get { throw new NotSupportedException(); }
                set { throw new NotSupportedException(); }
            }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
            public override void SetLength(long value) { throw new NotSupportedException(); }
            public override int Read(byte[] buffer, int offset, int count)
            {
                if (count == 0) return 0;
                var segment = new ArraySegment<byte>(buffer, offset, count);
                var frame = _ws.ReceiveAsync(segment, _token).GetAwaiter().GetResult();
                if (frame.MessageType == WebSocketMessageType.Close) return 0;
                if (frame.MessageType != WebSocketMessageType.Binary || frame.Count == 0)
                    throw new InvalidDataException();
                return frame.Count;
            }
            public override void Write(byte[] buffer, int offset, int count)
            {
                while (count > 0)
                {
                    int take = Math.Min(count, 32768);
                    var segment = new ArraySegment<byte>(buffer, offset, take);
                    _ws.SendAsync(segment, WebSocketMessageType.Binary, true, _token).GetAwaiter().GetResult();
                    offset += take;
                    count -= take;
                }
            }
        }
    }
}
