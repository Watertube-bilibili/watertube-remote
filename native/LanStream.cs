using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace WaterTubeDesktop
{
    // A link is scoped to one active IPv4 interface. No discovery broadcasts,
    // DNS, external signaling, NAT traversal or fallback to another transport.
    internal sealed class LanInterface
    {
        public readonly IPAddress Address;
        readonly byte[] mask;
        readonly string name;
        LanInterface(IPAddress ip,IPAddress subnet,string label)
        {
            Address=ip;mask=subnet.GetAddressBytes();name=label;
        }
        public override string ToString() {return Address+"    "+name;}
        static bool IsLocal(IPAddress ip)
        {
            if(ip==null || ip.AddressFamily!=AddressFamily.InterNetwork) return false;
#if LAN_CHECKS
            if(ip.Equals(IPAddress.Loopback)) return true;
#endif
            var b=ip.GetAddressBytes();
            return b[0]==10 || b[0]==192 && b[1]==168 || b[0]==172 && b[1]>=16 && b[1]<=31 ||
                b[0]==169 && b[1]==254;
        }
        public bool Contains(IPAddress peer)
        {
            if(!IsLocal(peer)) return false;
            byte[] a=Address.GetAddressBytes(),b=peer.GetAddressBytes();
            int net=0,host=0,diff=0;
            for(int i=0;i<4;i++)
            {
                if(((a[i]^b[i])&mask[i])!=0) return false;
                net|=mask[i];host|=b[i]&~mask[i];diff|=(255-b[i])&~mask[i];
            }
            return net!=0 && host!=0 && diff!=0;
        }
        public static List<LanInterface> Available()
        {
            var result=new List<LanInterface>();
#if LAN_CHECKS
            result.Add(new LanInterface(IPAddress.Loopback,IPAddress.Parse("255.0.0.0"),"loopback"));
#else
            foreach(var net in NetworkInterface.GetAllNetworkInterfaces())
            {
                if(net.OperationalStatus!=OperationalStatus.Up || net.NetworkInterfaceType==NetworkInterfaceType.Loopback) continue;
                try
                {
                    var info=net.GetIPProperties();
                    foreach(var item in info.UnicastAddresses)
                    {
                        if(!IsLocal(item.Address) || item.IPv4Mask==null) continue;
                        var nic=new LanInterface(item.Address,item.IPv4Mask,net.Name);
                        bool gateway=false;
                        foreach(var route in info.GatewayAddresses)
                            if(nic.Contains(route.Address)) {gateway=true;break;}
                        if(gateway) result.Insert(0,nic);
                        else result.Add(nic);
                    }
                }
                catch(NetworkInformationException) { }
            }
#endif
            return result;
        }
    }

    // One invitation is sufficient to locate the host and pin its temporary
    // certificate. Only the holder of its random proof can request approval.
    internal sealed class LanInvite
    {
        const int PinSize=16,ProofSize=12;
        public readonly IPEndPoint EndPoint;
        public readonly bool Legacy;
        public readonly bool Gamepad;
        public int Capabilities {get{return Legacy?0:LanMedia.Supported|(Gamepad?LanMedia.Pad:0);}}
        readonly byte[] pin=new byte[PinSize];
        readonly byte[] proof=new byte[ProofSize];

        public LanInvite(IPEndPoint endPoint,X509Certificate cert,bool gamepad=false)
        {
            EndPoint=endPoint;Gamepad=gamepad;
            using(var sha=SHA256.Create()) Buffer.BlockCopy(sha.ComputeHash(cert.GetRawCertData()),0,pin,0,pin.Length);
            using(var rng=RandomNumberGenerator.Create()) rng.GetBytes(proof);
        }
        public string Export()
        {
            var data=new byte[6+PinSize+ProofSize];
            Buffer.BlockCopy(EndPoint.Address.GetAddressBytes(),0,data,0,4);
            data[4]=(byte)(EndPoint.Port>>8);data[5]=(byte)EndPoint.Port;
            Buffer.BlockCopy(pin,0,data,6,PinSize);
            Buffer.BlockCopy(proof,0,data,6+PinSize,ProofSize);
            return (Legacy?"WTL1-":Gamepad?"WTL3-":"WTL2-")+Convert.ToBase64String(data).TrimEnd('=').Replace('+','-').Replace('/','_');
        }
        public LanInvite(string text)
        {
            text=(text??"").Trim();
            Legacy=text.StartsWith("WTL1-",StringComparison.Ordinal);
            Gamepad=text.StartsWith("WTL3-",StringComparison.Ordinal);
            if(text.Length!=51 || (!Legacy && !Gamepad && !text.StartsWith("WTL2-",StringComparison.Ordinal))) throw new FormatException();
            var data=Convert.FromBase64String(text.Substring(5).Replace('-','+').Replace('_','/')+"==");
            if(data.Length!=6+PinSize+ProofSize) throw new FormatException();
            EndPoint=new IPEndPoint(new IPAddress(new byte[]{data[0],data[1],data[2],data[3]}),data[4]*256+data[5]);
            if(EndPoint.Port<1024) throw new FormatException();
            Buffer.BlockCopy(data,6,pin,0,PinSize);
            Buffer.BlockCopy(data,6+PinSize,proof,0,ProofSize);
            if(Export()!=text) throw new FormatException();
        }
        static bool Equal(byte[] expected,byte[] actual)
        {
            if(actual.Length<expected.Length) return false;
            int diff=0;
            for(int i=0;i<expected.Length;i++) diff|=expected[i]^actual[i];
            return diff==0;
        }
        public bool Verify(X509Certificate cert)
        {
            if(cert==null) return false;
            using(var sha=SHA256.Create()) return Equal(pin,sha.ComputeHash(cert.GetRawCertData()));
        }
        public void Prove(Stream stream) {stream.Write(proof,0,proof.Length);}
        public bool VerifyProof(Stream stream) {return Equal(proof,LanWire.Read(stream,ProofSize));}
    }

    internal sealed class LanOptions
    {
        public readonly Rectangle Bounds;
        public readonly int Width,Height,Fps,Quality;
        public LanOptions(Rectangle bounds,int limit,int fps,int quality)
        {
            if(bounds.Width<64 || bounds.Height<64 || fps<15 || fps>240 || quality<40 || quality>96)
                throw new ArgumentOutOfRangeException();
            Bounds=bounds;
            double scale=Math.Min(1.0,Math.Min(5120.0/bounds.Width,4320.0/bounds.Height));
            scale=Math.Min(scale,Math.Sqrt(3840.0*2160/((double)bounds.Width*bounds.Height)));
            if(limit>0) scale=Math.Min(scale,(double)limit/bounds.Height);
            Width=(int)(bounds.Width*scale)&~1;Height=(int)(bounds.Height*scale)&~1;
            if(!LanFrames.ValidSize(Width,Height)) throw new ArgumentOutOfRangeException();
            Fps=fps;Quality=quality;
        }
    }

    internal sealed class LanStream : IDisposable
    {
        public Action<string> OnInvite,OnRequest,OnEnd,OnNote,OnStats;
        public Action<LanCanvas> OnFrame;
        public Action OnStreaming;
        public Action OnBlank;
        readonly object gate=new object();
        TcpListener listener;
        TcpClient client;
        readonly ManualResetEventSlim response=new ManualResetEventSlim();
        volatile bool stopped,waiting,accepted;
        int started;
        volatile LanWire wire;
        internal volatile LanMedia Media;
        internal int Requested,Granted;
        public Action<int> OnPermissions {get;set;}
        public Action<string> OnProblem {get;set;}
        internal void Changed(int flags)
        {
            Granted=flags;
            if(OnPermissions!=null) OnPermissions(flags);
        }
        internal void Problem(string reason) {if(OnProblem!=null) OnProblem(reason);}
        public void SendInput(byte[] packet) {var m=Media;if(m!=null && !stopped) m.SendInput(packet);}
        internal void ResetPad() {var m=Media;if(m!=null && !stopped) m.SendInput(LanMedia.Neutral,true);}
        public void Revoke(int mask) {var m=Media;if(m!=null) m.Revoke(mask);}
        public void Mute(bool value) {var m=Media;if(m!=null) m.Muted=value;}
        internal void Streaming() {if(!stopped && OnStreaming!=null) OnStreaming();}
#if LAN_CHECKS
        internal Action<byte[]> TestInput {get;set;}
        internal Action<byte[]> TestSound {get;set;}
        internal Action<byte[],int> TestDecoded {get;set;}
        internal void SendTestAudio(byte[] pcm) {var m=Media;if(m!=null) m.TestAudio(pcm);}
#endif
        public bool Paused { get {var w=wire;return w!=null && w.Paused;} }
        public void SetPaused(bool value) {var w=wire;if(w!=null) w.Paused=value;}

        public void Decide(bool allow,bool sound=false,bool input=false,bool pad=false)
        {
            lock(gate)
            {
                if(!waiting || stopped) return;
                Granted=allow?Requested&(LanMedia.Runs|(sound?LanMedia.Audio:0)|(input?LanMedia.Input:0)|(pad?LanMedia.Pad:0)):0;
                accepted=allow;waiting=false;response.Set();
            }
        }
        public void Dispose()
        {
            lock(gate)
            {
                if(stopped) return;
                stopped=true;
                response.Set();
                if(listener!=null) listener.Stop();
                if(client!=null) client.Close();
            }
            var active=Media;if(active!=null) active.Dispose();
        }

        void Start(Action work)
        {
            if(Interlocked.Exchange(ref started,1)!=0) throw new InvalidOperationException();
            new Thread(()=>
            {
                string result="串流已结束";
                try { if(!stopped) work(); }
                catch(EndOfStreamException) {result="本次串流已断开";}
                catch(TimeoutException) {result="连接超时，请重新发起串流";}
                catch(FormatException) {result="串流码无效，请复制完整的 WTL3、WTL2 或 WTL1 串流码";}
                catch(AuthenticationException) {result="身份校验失败，请重新获取串流码";}
                catch(CryptographicException) {result="无法创建本次串流的临时证书";}
                catch(InvalidOperationException ex) {result=ex.Message;}
                catch(UnauthorizedAccessException) {result="对方未允许本次串流";}
                catch(Exception) {result="连接中断，请检查局域网连接后重试";}
                finally
                {
                    if(stopped) result="串流已停止";
                    Dispose();
                    response.Dispose();
                    if(OnEnd!=null) OnEnd(result);
                }
            }) {Name="WaterTube LAN",IsBackground=true}.Start();
        }

        static X509Certificate2 MakeCertificate()
        {
            using(var rsa=new RSACng(2048))
            {
                var request=new CertificateRequest("CN=WaterTube Local",rsa,HashAlgorithmName.SHA256,RSASignaturePadding.Pkcs1);
                using(var cert=request.CreateSelfSigned(DateTimeOffset.Now.AddMinutes(-5),DateTimeOffset.Now.AddHours(1)))
                {
                    // Schannel needs a key handle accessible to its TLS worker.
                    // Do not use PersistKeySet or install a trust root.
                    var bytes=cert.Export(X509ContentType.Pfx);
                    try { return new X509Certificate2(bytes); }
                    finally { Array.Clear(bytes,0,bytes.Length); }
                }
            }
        }

        public void Host(LanInterface adapter,LanOptions settings,bool gamepad=false)
        {
            Start(()=>Serve(adapter,settings,gamepad));
        }

        void Serve(LanInterface adapter,LanOptions settings,bool gamepad)
        {
            using(var cert=MakeCertificate())
            {
                lock(gate)
                {
                    if(stopped) return;
                    listener=new TcpListener(adapter.Address,0);
                    listener.Start(2);
                }
                var invite=new LanInvite((IPEndPoint)listener.LocalEndpoint,cert,gamepad);
                var expires=Stopwatch.StartNew();
                OnInvite(invite.Export());
                int failures=0;
                while(!stopped && expires.Elapsed.TotalSeconds<120 && failures<6)
                {
                    if(!listener.Pending()) {Thread.Sleep(35);continue;}
                    using(var socket=listener.AcceptTcpClient())
                    {
                        var peer=((IPEndPoint)socket.Client.RemoteEndPoint).Address;
                        if(!adapter.Contains(peer)) continue;
                        if(!Attach(socket)) return;
                        bool verified=false;
                        using(var tls=new SslStream(socket.GetStream(),false))
                        {
                            try
                            {
                                tls.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
                                verified=invite.VerifyProof(tls);
                                if(verified)
                                {
                                    Requested=tls.ReadByte();
                                    verified=Requested>=0 && (Requested&~invite.Capabilities)==0;
                                }
                            }
                            catch(IOException) { }
                            catch(AuthenticationException) { }
                            if(!verified) {failures++;continue;}
                            lock(gate)
                            {
                                if(stopped || expires.Elapsed.TotalSeconds>=120) throw new TimeoutException();
                                listener.Stop();listener=null;
                                waiting=true;
                            }
                            OnRequest(peer.ToString());
                            var consent=Stopwatch.StartNew();
                            while(!response.Wait(100))
                            {
                                if(consent.ElapsedMilliseconds>=30000) throw new TimeoutException();
                                if(socket.Client.Poll(0,SelectMode.SelectRead))
                                    throw new EndOfStreamException();
                            }
                            if(!accepted || stopped)
                            {
                                tls.WriteByte(0);
                                throw new UnauthorizedAccessException();
                            }
                            socket.ReceiveTimeout=12000;
                            wire=new LanWire(OnStats,this);
                            tls.WriteByte(1);
                            if(stopped) return;
#if LAN_CHECKS
                            if(Synthetic==null) throw new InvalidOperationException("Missing synthetic source");
                            wire.Send(tls,settings,Synthetic,()=>stopped);
#else
                            using(var capture=new LanCapture(settings.Bounds,settings.Width,settings.Height))
                                wire.Send(tls,settings,capture.Grab,()=>stopped);
#endif
                            return;
                        }
                    }
                }
                throw new TimeoutException();
            }
        }
#if LAN_CHECKS
        internal Func<Bitmap> Synthetic;
#endif

        bool Attach(TcpClient socket)
        {
            lock(gate)
            {
                if(stopped) return false;
                client=socket;
                socket.NoDelay=true;
                socket.ReceiveTimeout=socket.SendTimeout=5000;
                return true;
            }
        }

        public void Join(string code)
        {
            Start(()=>
            {
                var invite=new LanInvite(code);
                var local=LanInterface.Available().Find(a=>a.Contains(invite.EndPoint.Address));
                if(local==null) throw new InvalidOperationException("仅支持同一局域网，请检查两台电脑的网络");
                using(var socket=new TcpClient(new IPEndPoint(local.Address,0)))
                {
                    if(!Attach(socket)) return;
                    var connect=socket.ConnectAsync(invite.EndPoint.Address,invite.EndPoint.Port);
                    if(!connect.Wait(5000)) throw new TimeoutException();
                    using(var tls=new SslStream(socket.GetStream(),false,(sender,c,chain,errors)=>invite.Verify(c)))
                    {
                        tls.AuthenticateAsClient("WaterTube Local",null,SslProtocols.Tls12,false);
                        invite.Prove(tls);
                        Requested=invite.Capabilities;
                        if(!invite.Legacy) tls.WriteByte((byte)Requested);
                        socket.ReceiveTimeout=37000;
                        OnNote("等待对方在本机允许，最长 30 秒");
                        int decision=tls.ReadByte();
                        if(decision<0) throw new EndOfStreamException();
                        if(decision!=1) throw new UnauthorizedAccessException();
                        socket.ReceiveTimeout=12000;
                        wire=new LanWire(OnStats,this,invite.Legacy);
                        wire.Receive(tls,OnFrame,OnBlank,()=>stopped);
                    }
                }
            });
        }
    }
}
