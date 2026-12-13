#if !LAN_CHECKS
#error The media fixture must never use production capture or input.
#endif
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using WaterTubeDesktop;

internal static class LanMediaChecks
{
    const int W=128,H=96,Audio=1,Input=2,Extras=Audio|Input;

    static void Check(bool ok,string why)
    {
        if(!ok) throw new InvalidOperationException(why);
    }
    static void Wait(Func<bool> condition,string why)
    {
        var timer=Stopwatch.StartNew();
        while(!condition())
        {
            if(timer.ElapsedMilliseconds>12000) throw new TimeoutException(why);
            Thread.Sleep(5);
        }
    }
    static byte[] Key(int key)
    {
        // WTL2 little-endian tag, keyboard operation, key and down state.
        var b=new byte[16] {254,255,255,255,1,0,0,0,(byte)key,0,0,0,1,0,0,0};
        return b;
    }
    static byte[] Sound(int marker)
    {
        var b=new byte[1920];
        for(int i=0;i<b.Length;i++) b[i]=(byte)(marker+13*i);
        return b;
    }
    static bool Equal(byte[] a,byte[] b)
    {
        if(a==null || b==null || a.Length!=b.Length) return false;
        for(int i=0;i<a.Length;i++) if(a[i]!=b[i]) return false;
        return true;
    }

    sealed class Session : IDisposable
    {
        readonly LanStream host=new LanStream(),viewer=new LanStream();
        readonly Bitmap a=new Bitmap(W,H,PixelFormat.Format32bppRgb);
        readonly Bitmap b=new Bitmap(W,H,PixelFormat.Format32bppRgb);
        readonly ManualResetEventSlim firstAck=new ManualResetEventSlim(false);
        volatile string code,peer,hostEnd,viewerEnd,fault;
        volatile byte[] lastSound,lastInput;
        int blanks,frames,controls,sounds,resets,grabs,opened,wrongWay;
        int viewerFlags=-1;

        internal Session()
        {
            using(var g=Graphics.FromImage(a)) g.Clear(Color.SeaGreen);
            using(var g=Graphics.FromImage(b)) g.Clear(Color.DodgerBlue);
            host.OnInvite=s=>code=s;
            host.OnRequest=s=>peer=s;
            host.OnEnd=s=>hostEnd=s;
            viewer.OnEnd=s=>viewerEnd=s;
            host.OnProblem=viewer.OnProblem=s=>fault=s;
            host.OnStats=viewer.OnStats=_=>{};
            host.OnStreaming=viewer.OnStreaming=()=>Interlocked.Increment(ref opened);
            host.Synthetic=()=>Interlocked.Increment(ref grabs)%2==0?a:b;
            viewer.OnPermissions=mask=>Interlocked.Exchange(ref viewerFlags,mask);
            viewer.OnNote=_=>{};
            viewer.OnFrame=canvas=>{
                Interlocked.Increment(ref frames);
                if(!firstAck.Wait(10000)) fault="First ACK timeout";
            };
            viewer.OnBlank=()=>Interlocked.Increment(ref blanks);
            host.TestSound=viewer.TestInput=_=>Interlocked.Increment(ref wrongWay);
            host.TestInput=record=>{
                if(record.Length==16 && BitConverter.ToInt32(record,0)==-2 && BitConverter.ToInt32(record,4)==6)
                    Interlocked.Increment(ref resets);
                else {lastInput=record;Interlocked.Increment(ref controls);}
            };
            viewer.TestSound=pcm=>{lastSound=pcm;Interlocked.Increment(ref sounds);};
        }

        void Active()
        {
            Check(fault==null && hostEnd==null && viewerEnd==null,
                "Unexpected end or fault: "+fault+" / "+hostEnd+" / "+viewerEnd);
            Check(wrongWay==0,"Sound or input callback ran on the wrong endpoint");
        }
        void Expect(Func<bool> ready,string stage)
        {
            Wait(()=>{Active();return ready();},stage);
        }
        void Quiet(Action attempt,string why)
        {
            int i=controls,s=sounds,r=resets;
            attempt();
            Thread.Sleep(120);
            Check(i==controls && s==sounds && r==resets && wrongWay==0,why);
        }
        void Both()
        {
            host.SendTestAudio(Sound(5));
            viewer.SendInput(Key(87));
        }
        void Confirm(int expected)
        {
            Expect(()=>viewerFlags>=0 && (viewerFlags&Extras)==expected &&
                (host.Granted&Extras)==expected && (viewer.Granted&Extras)==expected,"Permission propagation");
            Check((viewerFlags&LanMedia.Runs)!=0,"Media change disabled negotiated image encoding");
        }
        internal void Open(int permissions)
        {
            var local=LanInterface.Available();
            Check(local.Count==1 && local[0].Address.Equals(IPAddress.Loopback),"Non-loopback fixture");
            host.Host(local[0],new LanOptions(new Rectangle(0,0,W,H),0,30,80));
            Expect(()=>code!=null,"Invite");
            Check(code.StartsWith("WTL2-",StringComparison.Ordinal),"Wrong invite revision");
            viewer.Join(code);
            Expect(()=>peer!=null,"Consent request");
            Check(host.Requested==LanMedia.Supported && peer=="127.0.0.1","Invalid request flags or source");
            Quiet(Both,"Side channel opened before approval");
            Check(grabs==0 && opened==0 && host.Media==null && viewer.Media==null,"Early session start");
            if(permissions==0) host.Decide(true);
            else host.Decide(true,(permissions&Audio)!=0,(permissions&Input)!=0);
            Expect(()=>opened==2 && frames==1,"First video frame");
            Confirm(permissions);
            try
            {
                // The client deliberately withholds the first video ACK.
                Quiet(()=>viewer.SendInput(Key(87)),"Input accepted before the first full frame ACK");
            }
            finally {firstAck.Set();}
            Expect(()=>frames>=3,"Video ACK loop");
            Quiet(()=>{
                host.SendInput(Key(83));
                viewer.SendTestAudio(Sound(3));
                viewer.SendInput(new byte[15]);
                viewer.SendInput(new byte[16]);
                host.SendTestAudio(new byte[1919]);
                viewer.Revoke(Extras);
            },"Reverse or malformed media crossed the connection");
            Confirm(permissions);
        }
        internal void Exercise(int expected,int marker)
        {
            int s=sounds,i=controls,v=frames;
            var pcm=Sound(marker);
            var key=Key(65+marker%20);
            host.SendTestAudio(pcm);
            viewer.SendInput(key);
            int wantS=s+((expected&Audio)!=0?1:0),wantI=i+((expected&Input)!=0?1:0);
            Expect(()=>sounds>=wantS && controls>=wantI && frames>=v+3,"Media alongside video ACKs");
            Check(controls==wantI && sounds==wantS,"Unapproved or duplicated media");
            if(wantI>i) Check(Equal(lastInput,key),"Changed input record");
            if(wantS>s) Check(Equal(lastSound,pcm),"Changed audio packet");
        }
        internal void Mute(int flags)
        {
            viewer.Mute(true);
            Exercise(flags&~Audio,11);
            viewer.Mute(false);
            Confirm(flags);
            Exercise(flags,12);
        }
        internal void Pause()
        {
            int before=blanks,released=resets;
            host.SetPaused(true);
            Expect(()=>blanks>before && host.Paused,"Pause acknowledgement");
            Check(resets>released,"Pause did not release held input");
            int still=frames;
            Quiet(Both,"Media received during pause");
            Check(still==frames,"Fresh pictures during pause");
            firstAck.Reset();
        }
        internal void Resume()
        {
            int before=frames;
            host.SetPaused(false);
            Expect(()=>frames==before+1 && !host.Paused,"Resumed key frame");
            try {Quiet(()=>viewer.SendInput(Key(87)),"Input accepted before the resumed key frame ACK");}
            finally {firstAck.Set();}
            Expect(()=>frames>=before+3 && !host.Paused,"Reopened video ACK gate");
        }
        internal void Withdraw(int mask,int remaining,bool quickResume)
        {
            int released=resets;
            host.Revoke(mask);
            if(quickResume) Resume();
            Confirm(remaining);
            if((mask&Input)!=0) Check(resets>released,"Revocation left input held");
            Exercise(remaining,7);
        }
        internal void Close(bool fromViewer,bool held)
        {
            int released=resets;
            if(fromViewer) viewer.Dispose(); else host.Dispose();
            Wait(()=>hostEnd!=null && viewerEnd!=null,"Shutdown");
            if(held) Check(resets>released,"Disconnect did not release held input");
            Quiet(Both,"Callbacks survived shutdown");
            Check(fault==null,"Unexpected device failure: "+fault);
        }
        public void Dispose()
        {
            firstAck.Set();
            viewer.Dispose();host.Dispose();
            if(hostEnd!=null) {a.Dispose();b.Dispose();}
            if(viewerEnd!=null) firstAck.Dispose();
        }
    }

    static void RejectAuxiliary(int initial,int size,byte[] body)
    {
        using(var stream=new MemoryStream(body))
        using(var link=new LanStream())
        using(var media=new LanMedia(link,stream,false,initial,Rectangle.Empty))
        {
            try {media.Auxiliary(size);}
            catch(InvalidDataException) {Check(media.Flags==initial,"Malformed media changed grants");return;}
            throw new Exception("Accepted malformed or privilege-increasing record");
        }
    }

    static void Legacy()
    {
        // An independent WTL1 sender: 12-byte header, baseline JPEG patch,
        // pause, key frame. Its ACKs must be exactly four bytes with no
        // negotiation byte or viewer input leaking into the old protocol.
        var make=typeof(LanStream).GetMethod("MakeCertificate",BindingFlags.Static|BindingFlags.NonPublic);
        using(var cert=(X509Certificate2)make.Invoke(null,null))
        using(var viewer=new LanStream())
        using(var frame=new Bitmap(W,H))
        using(var jpeg=new MemoryStream())
        {
            using(var g=Graphics.FromImage(frame)) g.Clear(Color.Crimson);
            frame.Save(jpeg,ImageFormat.Jpeg);
            int shown=0,blank=0,extras=0,flags=-1;
            viewer.OnFrame=_=>Interlocked.Increment(ref shown);
            viewer.OnBlank=()=>Interlocked.Increment(ref blank);
            viewer.TestInput=viewer.TestSound=_=>Interlocked.Increment(ref extras);
            viewer.OnPermissions=f=>Interlocked.Exchange(ref flags,f);
            viewer.OnNote=_=>{};
            var listener=new TcpListener(IPAddress.Loopback,0);
            listener.Start(1);
            try
            {
                var invite=new LanInvite((IPEndPoint)listener.LocalEndpoint,cert);
                viewer.Join("WTL1-"+invite.Export().Substring(5));
                Wait(()=>listener.Pending(),"Legacy connection");
                using(var socket=listener.AcceptTcpClient())
                using(var tls=new SslStream(socket.GetStream(),false))
                {
                    socket.ReceiveTimeout=socket.SendTimeout=8000;
                    tls.AuthenticateAsServer(cert,false,SslProtocols.Tls12,false);
                    Check(invite.VerifyProof(tls),"Old invitation handshake");
                    using(var writer=new BinaryWriter(tls))
                    {
                        writer.Write((byte)1);
                        writer.Write(0x314c5457);writer.Write(W);writer.Write(H);
                        for(int seq=1;seq<=3;seq++)
                        {
                            writer.Write(seq);
                            if(seq==2) writer.Write(-1);
                            else
                            {
                                writer.Write((int)jpeg.Length+9);
                                writer.Write((byte)1);writer.Write((ushort)0);writer.Write((ushort)H);
                                writer.Write((int)jpeg.Length);writer.Write(jpeg.ToArray());
                            }
                            writer.Flush();
                            Check(BitConverter.ToInt32(LanWire.Read(tls,4),0)==seq,"Legacy framing or ACK changed");
                            viewer.SendInput(Key(87));viewer.SendTestAudio(Sound(seq));
                        }
                        Check(shown==2 && blank==1 && flags==0 && viewer.Media==null && extras==0,"Legacy media exposure");
                    }
                }
            }
            finally {listener.Stop();}
        }
    }

    public static int Main()
    {
        try
        {
            RejectAuxiliary(0,1920,Sound(1));
            RejectAuxiliary(Audio,1919,Sound(2));
            RejectAuxiliary(Audio,-2,BitConverter.GetBytes(Extras));
            RejectAuxiliary(LanMedia.Runs,-2,BitConverter.GetBytes(0));
            using(var session=new Session())
            {
                session.Open(0);session.Exercise(0,1);session.Close(true,false);
            }
            using(var session=new Session())
            {
                session.Open(Audio);session.Mute(Audio);session.Withdraw(Audio,0,false);session.Close(false,false);
            }
            using(var session=new Session())
            {
                session.Open(Input);session.Exercise(Input,2);session.Close(true,true);
            }
            using(var session=new Session())
            {
                session.Open(Extras);session.Mute(Extras);
                session.Pause();session.Resume();session.Exercise(Extras,3);
                session.Withdraw(Input,Audio,false);session.Withdraw(Audio,0,false);session.Close(false,false);
            }
            using(var session=new Session())
            {
                session.Open(Extras);session.Exercise(Extras,4);
                session.Pause();session.Withdraw(Audio,Input,true);session.Close(false,true);
            }
            Legacy();
            Console.WriteLine("[lan-media] WTL2 TLS loopback: four grant combinations, first ACK, mute, pause, release, live and paused revocation, shutdown, WTL1 viewer passed.");
            return 0;
        }
        catch(Exception e) {Console.Error.WriteLine(e);return 1;}
    }
}
