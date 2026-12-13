using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Packet = System.Collections.Generic.Dictionary<string, object>;

namespace WaterTubeDesktop
{
    internal interface ISessionTransport : IDisposable
    {
        bool IsOpen { get; }
        bool CanSendFrame { get; }
        bool TrySend(Packet packet);
        bool TrySendFrame(byte[] jpeg,int width,int height,string sessionId,int revision=0);
        void HandleSignal(Packet payload);
    }

    // The direct and TCP transports carry identical application messages.
    internal static class SessionWire
    {
        internal const int MaxFrame = 8 * 1024 * 1024;
        internal const int MaxControl = 256 * 1024;

        internal static string Field(Packet packet, string key)
        {
            object value;
            return packet != null && packet.TryGetValue(key, out value) ? value as string ?? "" : "";
        }

        internal static bool IsControl(string type)
        {
            return type == "native-input" || type == "native-meta" || type == "native-bulk";
        }

        internal static Packet DecodeControl(byte[] data)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = MaxControl, RecursionLimit = 16 };
            var packet = serializer.DeserializeObject(Encoding.UTF8.GetString(data)) as Packet;
            return IsControl(Field(packet, "type")) ? packet : null;
        }

        // LE16 dimensions, byte ID length, UTF-8 session ID, optional WTM1 + LE32, JPEG.
        // Send the extra 8 bytes only when the controller requested a display
        // revision. Pre-1.3.3 peers and single-screen sessions keep their wire format.
        internal static byte[] Frame(byte[] jpeg, int width, int height, string sessionId, int prefix = 0, int revision = 0)
        {
            if (String.IsNullOrEmpty(sessionId) || jpeg == null || jpeg.Length == 0 ||
                width < 1 || width > 65535 || height < 1 || height > 65535) return null;
            byte[] id = Encoding.UTF8.GetBytes(sessionId);
            int tag = revision > 0 ? 8 : 0;
            if (id.Length > 128 || jpeg.Length > MaxFrame - 5 - id.Length - tag) return null;
            // Reserve the TCP envelope in the same allocation for a single TLS write.
            byte[] bytes = new byte[prefix + 5 + id.Length + tag + jpeg.Length];
            bytes[prefix] = (byte)width; bytes[prefix + 1] = (byte)(width >> 8);
            bytes[prefix + 2] = (byte)height; bytes[prefix + 3] = (byte)(height >> 8);
            bytes[prefix + 4] = (byte)id.Length;
            Buffer.BlockCopy(id, 0, bytes, prefix + 5, id.Length);
            int offset = prefix + 5 + id.Length;
            if (tag > 0)
            {
                bytes[offset] = (byte)'W'; bytes[offset+1] = (byte)'T';
                bytes[offset+2] = (byte)'M'; bytes[offset+3] = (byte)'1';
                for (int i=0; i<4; i++) bytes[offset+4+i] = (byte)(revision >> (8*i));
            }
            Buffer.BlockCopy(jpeg, 0, bytes, offset + tag, jpeg.Length);
            return bytes;
        }

        internal static Packet DecodeFrame(byte[] data)
        {
            if (data.Length <= 5 || data[4] < 1 || data[4] > 128 || 5 + data[4] >= data.Length) return null;
            int offset = 5 + data[4], revision = 0;
            if (data.Length >= offset + 4 && data[offset]=='W' && data[offset+1]=='T' &&
                data[offset+2]=='M' && data[offset+3]=='1')
            {
                if (data.Length <= offset + 8) return null;
                revision = BitConverter.ToInt32(data, offset+4);
                if (revision <= 0) return null;
                offset += 8;
            }
            byte[] jpeg = new byte[data.Length - offset];
            Buffer.BlockCopy(data, offset, jpeg, 0, jpeg.Length);
            var payload = new Packet {
                { "w", data[0] | (data[1] << 8) }, { "h", data[2] | (data[3] << 8) }, { "jpegBytes", jpeg }, { "revision", revision }
            };
            return new Packet {
                { "type", "native-frame" }, { "sessionId", Encoding.UTF8.GetString(data, 5, data[4]) },
                { "payload", payload }
            };
        }
    }

    // One instance per authorized native session. Signaling remains outside this class.
    // Both peers negotiate the same ordered, reliable SCTP streams out of band.
    internal sealed class PeerTransport : ISessionTransport
    {
        private const int MaxFrame = SessionWire.MaxFrame;
        private const int MaxControl = SessionWire.MaxControl;
        private const int MaxCandidates = 64;
        private readonly string[] _ice;
        private readonly bool _relayOnly;
        private readonly int _connectTimeoutMs;
        private readonly Action<Packet> _signal, _receive;
        private readonly Action<string> _status;
        private readonly object _sendLock = new object();
        private readonly BlockingCollection<Action> _work = new BlockingCollection<Action>(512);
        private readonly List<Packet> _pending = new List<Packet>();
        private int _pc = -1, _control = -1, _frames = -1;
        private int _remoteMax;
        private int _started, _disposed, _pendingBytes, _inFlight, _candidates, _localPort;
        private bool _offerer, _remoteSet, _controlOpen, _framesOpen;
        private volatile bool _open, _overflow;
        private string _route;

        public PeerTransport(string[] iceServers, Action<Packet> signal, Action<Packet> receive,
                             Action<string> status, bool relayOnly = false, int connectTimeoutMs = 20000)
        {
            _ice = iceServers == null ? new string[0] : (string[])iceServers.Clone();
            _signal = signal;
            _receive = receive;
            _status = status;
            _relayOnly = relayOnly;
            _connectTimeoutMs = Math.Max(5000, Math.Min(300000, connectTimeoutMs));
        }

        public bool IsOpen { get { return _open && !Disposed; } }
        public bool CanSendFrame { get { lock (_sendLock) return IsOpen && FrameWindowAvailable(); } }
        private bool Disposed { get { return Thread.VolatileRead(ref _disposed) != 0; } }

        // Check once before capture and again at send time under the same lock.
        private bool FrameWindowAvailable()
        {
            return _inFlight < 2 && Rtc.rtcGetBufferedAmount(_frames) == 0;
        }

        public void Start(bool offerer)
        {
            if (Interlocked.Exchange(ref _started, 1) != 0 || Disposed) return;
            _offerer = offerer;
            new Thread(Run) { IsBackground = true, Name = "WaterTube WebRTC" }.Start();
        }

        // Never run application code on a native callback thread. In particular the
        // library's deletion routines can wait for outstanding callbacks to return.
        private void Post(Action action)
        {
            if (Disposed) return;
            try { if (!_work.TryAdd(action)) _overflow = true; }
            catch (InvalidOperationException) { } // concurrent Dispose
        }

        private void Run()
        {
            try
            {
                if (Disposed) return;
                _status("connecting");
                var clock = Stopwatch.StartNew();
                Initialize();
                long nextCheck = 0;
                while (!Disposed)
                {
                    if (_overflow || (!_open && clock.ElapsedMilliseconds > _connectTimeoutMs))
                        throw new InvalidOperationException("WebRTC queue overflow or ICE timeout");
                    Action action;
                    if (_work.TryTake(out action, 500) && !Disposed) action();
                    else if (!_open && !Disposed) WakeIcePoll();
                    if (!Disposed && _controlOpen && _framesOpen && clock.ElapsedMilliseconds >= nextCheck)
                    {
                        ReportRoute();
                        nextCheck = clock.ElapsedMilliseconds + 3000;
                    }
                }
            }
            catch (Exception)
            {
                // Do not include native exception text here. It may contain TURN credentials.
                End("failed");
            }
            finally
            {
                Dispose();
                lock (_sendLock)
                {
                    Unregister(_frames);
                    Unregister(_control);
                    Unregister(_pc);
                    if (_frames >= 0) Rtc.rtcDeleteDataChannel(_frames);
                    if (_control >= 0) Rtc.rtcDeleteDataChannel(_control);
                    if (_pc >= 0) Rtc.rtcDeletePeerConnection(_pc);
                }
                lock (_work) _work.Dispose();
            }
        }

        private static int Check(int result)
        {
            if (result < 0) throw new InvalidOperationException("WebRTC operation failed");
            return result;
        }

        // The official Windows binary uses libjuice (one STUN, up to two UDP TURN).
        // Keep the credentials URI-encoded until libdatachannel decodes them.
        private int CreatePeer()
        {
            var servers = new List<IntPtr>();
            int stun = 0, turn = 0;
            var config = new Rtc.Config {
                disableAutoNegotiation = 1, iceTransportPolicy = _relayOnly ? 1 : 0,
                maxMessageSize = MaxFrame
            };
            try
            {
                foreach (var raw in _ice)
                {
                    if (String.IsNullOrEmpty(raw) || raw.Length > 1024) continue;
                    string url = raw.Trim();
                    var match = Regex.Match(url,
                        @"^(stun|turn):(?://)?(?:([^:@/\s]+):([^@/\s]+)@)?([a-zA-Z0-9.-]{1,253})(?::(\d{1,5}))?(?:\?transport=udp)?$");
                    ushort port;
                    if (!match.Success || (match.Groups[5].Success &&
                        (!UInt16.TryParse(match.Groups[5].Value, out port) || port == 0))) continue;
                    if (match.Groups[1].Value == "turn")
                    {
                        if (!match.Groups[2].Success || turn >= 2) continue;
                        ++turn;
                    }
                    else
                    {
                        if (match.Groups[2].Success || stun >= 1 || _relayOnly) continue;
                        ++stun;
                    }
                    servers.Add(Marshal.StringToHGlobalAnsi(url));
                }
                if (_relayOnly && turn == 0) throw new InvalidOperationException("TURN required");
                if (_relayOnly)
                {
                    // Relay-only policy hides host candidates. Select an ephemeral
                    // port here so we can still wake libjuice locally when needed.
                    using (var udp = new UdpClient(0))
                    {
                        _localPort = ((IPEndPoint)udp.Client.LocalEndPoint).Port;
                        config.portRangeBegin = config.portRangeEnd = (ushort)_localPort;
                    }
                }
                config.iceServersCount = servers.Count;
                if (servers.Count > 0)
                {
                    config.iceServers = Marshal.AllocHGlobal(IntPtr.Size * servers.Count);
                    Marshal.Copy(servers.ToArray(), 0, config.iceServers, servers.Count);
                }
                return Check(Rtc.rtcCreatePeerConnection(ref config));
            }
            finally
            {
                foreach (IntPtr value in servers) Marshal.FreeHGlobal(value);
                Marshal.FreeHGlobal(config.iceServers);
            }
        }

        private void Initialize()
        {
            _pc = CreatePeer();
            Owners[_pc] = this;
            Check(Rtc.rtcSetLocalDescriptionCallback(_pc, Description));
            Check(Rtc.rtcSetLocalCandidateCallback(_pc, Candidate));
            Check(Rtc.rtcSetStateChangeCallback(_pc, State));
            _control = CreateChannel("watertube.control.v1", 0);
            _frames = CreateChannel("watertube.frames.v1", 1);
            if (_offerer) Check(Rtc.rtcSetLocalDescription(_pc, "offer"));
        }

        private int CreateChannel(string label, ushort stream)
        {
            var init = new Rtc.ChannelInit { negotiated = 1, manualStream = 1, stream = stream };
            int dc = Check(Rtc.rtcCreateDataChannelEx(_pc, label, ref init));
            Owners[dc] = this;
            try
            {
                Check(Rtc.rtcSetOpenCallback(dc, Open));
                Check(Rtc.rtcSetClosedCallback(dc, Close));
                Check(Rtc.rtcSetMessageCallback(dc, Message));
                return dc;
            }
            catch
            {
                Unregister(dc);
                Rtc.rtcDeleteDataChannel(dc);
                throw;
            }
        }

        private static string Field(Packet packet, string key)
        {
            object value;
            return packet != null && packet.TryGetValue(key, out value) ? value as string ?? "" : "";
        }

        public void HandleSignal(Packet payload)
        {
            Post(() => {
                string type = Field(payload, "type");
                if (type == "candidate")
                {
                    if (++_candidates > MaxCandidates) return;
                    if (!_remoteSet) _pending.Add(payload);
                    else AddCandidate(payload);
                    return;
                }
                if (_remoteSet || type != (_offerer ? "answer" : "offer")) return;
                string sdp = Field(payload, "sdp");
                if (sdp.Length > 65536 || sdp.IndexOf('\0') >= 0 ||
                    !sdp.Contains("a=fingerprint:") || !sdp.Contains("m=application ")) return;
                Check(Rtc.rtcSetRemoteDescription(_pc, sdp, type));
                _remoteSet = true;
                if (!_offerer) Check(Rtc.rtcSetLocalDescription(_pc, "answer"));
                foreach (Packet candidate in _pending) AddCandidate(candidate);
                _pending.Clear();
            });
        }

        private void AddCandidate(Packet payload)
        {
            string candidate = Field(payload, "candidate"), mid = Field(payload, "mid");
            if (candidate.Length > 2048 || !candidate.StartsWith("candidate:", StringComparison.Ordinal) ||
                mid.Length > 64 || (candidate + mid).IndexOfAny(new [] { '\0', '\r', '\n' }) >= 0) return;
            // A single unsupported candidate (e.g. an unavailable interface) is not fatal.
            Rtc.rtcAddRemoteCandidate(_pc, candidate, mid);
            WakeIcePoll();
        }

        // libjuice's Windows poll thread wakes on an empty UDP datagram sent
        // through localhost. Some dual-stack systems cannot deliver that IPv6
        // loopback packet and otherwise wait up to 60 s before checking ICE.
        // Wake only our own ICE sockets, using ports from local host callbacks.
        private static void WakeIcePoll()
        {
            try
            {
                using (var udp = new UdpClient(AddressFamily.InterNetwork))
                {
                    foreach (var item in Owners)
                    {
                        var p = item.Value;
                        if (item.Key != p._pc || p.Disposed || p.IsOpen || p._localPort < 1) continue;
                        udp.Send(new byte[0], 0, new IPEndPoint(IPAddress.Loopback, p._localPort));
                    }
                }
            }
            catch (SocketException) { } // An IPv6-only device can use the native wakeup.
        }

        private void ReportRoute()
        {
            var local = new StringBuilder(2048);
            var remote = new StringBuilder(2048);
            string route = "connected";
            if (Rtc.rtcGetSelectedCandidatePair(_pc, local, local.Capacity, remote, remote.Capacity) >= 0)
            {
                string a = local.ToString(), b = remote.ToString();
                if (a.Contains(" typ relay") || b.Contains(" typ relay")) route = "relay";
                else if (HasDirectType(a) && HasDirectType(b)) route = "direct";
            }
            if (_relayOnly && route != "relay") throw new InvalidOperationException("No TURN route");
            if (!_open) _remoteMax = Rtc.rtcGetRemoteMaxMessageSize(_pc);
            _open = true;
            if (route != _route) { _route = route; _status(route); }
        }

        private static bool HasDirectType(string candidate)
        {
            return candidate.Contains(" typ host") || candidate.Contains(" typ srflx") ||
                   candidate.Contains(" typ prflx");
        }

        public bool TrySend(Packet packet)
        {
            if (!IsOpen) return false;
            string type = Field(packet, "type");
            if (type == "native-frame")
            {
                var payload = packet["payload"] as Packet;
                return TrySendFrame(Convert.FromBase64String(Field(payload, "jpegBase64")),
                    Convert.ToInt32(payload["w"]), Convert.ToInt32(payload["h"]), Field(packet, "sessionId"));
            }
            if (!SessionWire.IsControl(type)) return false;
            byte[] data = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(packet));
            if (data.Length > MaxControl) return false;
            // Large file transfers originate on a background worker. Throttle that
            // producer without holding the lock needed by keyboard/mouse updates.
            bool bulk = type == "native-bulk" && Field(packet["payload"] as Packet, "type") == "file-chunk";
            var elapsed = Stopwatch.StartNew();
            while (IsOpen)
            {
                lock (_sendLock)
                {
                    if (!IsOpen) return false;
                    int buffered = Rtc.rtcGetBufferedAmount(_control);
                    if (buffered < 0 || buffered > 2 * 1024 * 1024) return false;
                    if (!bulk || buffered <= 256 * 1024)
                        return Rtc.rtcSendMessage(_control, data, data.Length) >= 0;
                }
                if (elapsed.ElapsedMilliseconds >= 15000) return false;
                Thread.Sleep(5);
            }
            return false;
        }

        // A single zero byte acknowledges a consumed frame.
        // Keep at most two images in flight even when the SCTP socket buffers are empty.
        public bool TrySendFrame(byte[] jpeg, int width, int height, string sessionId, int revision=0)
        {
            lock (_sendLock)
            {
                if (!IsOpen) return false;
                if (!FrameWindowAvailable()) return true;
                byte[] bytes = SessionWire.Frame(jpeg, width, height, sessionId, 0, revision);
                if (bytes == null) return false;
                if (!SendImage(bytes)) return false;
                ++_inFlight;
                return true;
            }
        }

        // Browsers can negotiate a much smaller SCTP message limit than native
        // peers. Preserve the original single-message format whenever it fits.
        // The ordered image stream and send lock keep each sequence contiguous.
        private bool SendImage(byte[] image)
        {
            if (_remoteMax <= 0 || image.Length <= _remoteMax)
                return Rtc.rtcSendMessage(_frames, image, image.Length) >= 0;
            const int header = 12; // zero width+height marker, LE32 total, LE32 offset
            int chunk = Math.Min(65536, _remoteMax) - header;
            if (chunk < 1024) return false;
            byte[] segment = new byte[header + chunk];
            Buffer.BlockCopy(BitConverter.GetBytes(image.Length), 0, segment, 4, 4);
            for (int offset = 0; offset < image.Length; offset += chunk)
            {
                int length = Math.Min(chunk, image.Length - offset);
                Buffer.BlockCopy(BitConverter.GetBytes(offset), 0, segment, 8, 4);
                Buffer.BlockCopy(image, offset, segment, header, length);
                if (!IsOpen || Rtc.rtcSendMessage(_frames, segment, header + length) < 0) return false;
            }
            return true;
        }

        private void Deliver(int channel, byte[] data)
        {
            if (channel == _control)
            {
                var packet = SessionWire.DecodeControl(data);
                if (packet != null) _receive(packet);
                return;
            }
            if (data.Length == 1 && data[0] == 0)
            {
                lock (_sendLock) { if (_inFlight > 0) --_inFlight; }
                return;
            }
            var frame = SessionWire.DecodeFrame(data);
            if (frame == null) return;
            _receive(frame);
            if (!Disposed) Check(Rtc.rtcSendMessage(channel, new byte[] { 0 }, 1));
        }

        private void End(string state)
        {
            if (Disposed) return;
            Dispose();
            try { _status(state); } catch (Exception) { }
        }

        public void Dispose()
        {
            lock (_work)
            {
                if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
                _open = false;
                _work.CompleteAdding();
            }
        }

        // Native callbacks may outlive a given peer. Keep only process-lifetime
        // delegates in unmanaged code and detach each native ID before deletion.
        private static readonly ConcurrentDictionary<int, PeerTransport> Owners =
            new ConcurrentDictionary<int, PeerTransport>();

        private static void Unregister(int id)
        {
            PeerTransport unused;
            Owners.TryRemove(id, out unused);
        }

        private static readonly Rtc.TextPair Description = (id, sdp, type, ptr) => {
            PeerTransport p;
            if (Owners.TryGetValue(id, out p))
                p.Post(() => p._signal(new Packet { { "type", type }, { "sdp", sdp } }));
        };

        private static readonly Rtc.TextPair Candidate = (id, value, mid, ptr) => {
            PeerTransport p;
            if (Owners.TryGetValue(id, out p))
                p.Post(() => {
                    string[] fields = value.Split(' ');
                    ushort port;
                    if (fields.Length >= 8 && fields[2] == "UDP" && fields[7] == "host" &&
                        UInt16.TryParse(fields[5], out port))
                    {
                        p._localPort = port;
                        WakeIcePoll();
                    }
                    p._signal(new Packet { { "type", "candidate" }, { "candidate", value }, { "mid", mid } });
                });
        };

        private static readonly Rtc.StateChange State = (id, state, ptr) => {
            PeerTransport p;
            if (state >= 3 && Owners.TryGetValue(id, out p))
                p.Post(() => p.End(state == 5 ? "closed" : "failed"));
        };

        private static readonly Rtc.Event Open = (id, ptr) => {
            PeerTransport p;
            if (!Owners.TryGetValue(id, out p)) return;
            p.Post(() => {
                if (id == p._frames) p._framesOpen = true;
                if (id == p._control) p._controlOpen = true;
            });
        };

        private static readonly Rtc.Event Close = (id, ptr) => {
            PeerTransport p;
            if (Owners.TryGetValue(id, out p)) p.Post(() => p.End("closed"));
        };

        private static readonly Rtc.Binary Message = (id, ptr, size, user) => {
            PeerTransport p;
            if (!Owners.TryGetValue(id, out p) || p.Disposed || p._overflow) return;
            if (size <= 0 || size > (id == p._frames ? MaxFrame : MaxControl) ||
                Interlocked.Add(ref p._pendingBytes, size) > 3 * MaxFrame)
            {
                p._overflow = true;
                return;
            }
            byte[] data = new byte[size];
            Marshal.Copy(ptr, data, 0, size);
            p.Post(() => {
                Interlocked.Add(ref p._pendingBytes, -size);
                p.Deliver(id, data);
            });
        };

        // ABI from libdatachannel v0.25.0 include/rtc/rtc.h. C bool occupies one byte.
        private static class Rtc
        {
            [StructLayout(LayoutKind.Sequential)]
            public struct Config
            {
                public IntPtr iceServers;
                public int iceServersCount;
                public IntPtr proxyServer, bindAddress;
                public int certificateType;
                public IntPtr certificatePemFile, keyPemFile, keyPemPass;
                public int iceTransportPolicy;
                public byte enableIceTcp, enableIceUdpMux, disableAutoNegotiation, forceMediaTransport;
                public ushort portRangeBegin, portRangeEnd;
                public int mtu, maxMessageSize;
                public byte disableFingerprintVerification;
            }

            [StructLayout(LayoutKind.Sequential)]
            public struct ChannelInit
            {
                public byte unordered, unreliable;
                public uint maxPacketLifeTime, maxRetransmits;
                public IntPtr protocol;
                public byte negotiated, manualStream;
                public ushort stream;
            }

            private const string Dll = "datachannel.dll";
            private const CallingConvention C = CallingConvention.Cdecl;
            private const DllImportSearchPath Search = DllImportSearchPath.ApplicationDirectory | DllImportSearchPath.System32;
            [UnmanagedFunctionPointer(C)] public delegate void TextPair(int id, string a, string b, IntPtr user);
            [UnmanagedFunctionPointer(C)] public delegate void StateChange(int id, int state, IntPtr user);
            [UnmanagedFunctionPointer(C)] public delegate void Event(int id, IntPtr user);
            [UnmanagedFunctionPointer(C)] public delegate void Binary(int id, IntPtr data, int size, IntPtr user);

            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcCreatePeerConnection(ref Config config);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcDeletePeerConnection(int pc);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetLocalDescriptionCallback(int pc, TextPair callback);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetLocalCandidateCallback(int pc, TextPair callback);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetStateChangeCallback(int pc, StateChange callback);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetLocalDescription(int pc, string type);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetRemoteDescription(int pc, string sdp, string type);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcAddRemoteCandidate(int pc, string candidate, string mid);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcGetRemoteMaxMessageSize(int pc);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcGetSelectedCandidatePair(int pc, StringBuilder local, int n, StringBuilder remote, int m);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcCreateDataChannelEx(int pc, string label, ref ChannelInit init);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcDeleteDataChannel(int dc);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetOpenCallback(int dc, Event callback);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetClosedCallback(int dc, Event callback);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSetMessageCallback(int dc, Binary callback);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcGetBufferedAmount(int dc);
            [DefaultDllImportSearchPaths(Search), DllImport(Dll, CallingConvention = C)]
            public static extern int rtcSendMessage(int dc, byte[] data, int length);
        }
    }
}
