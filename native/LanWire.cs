using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;

namespace WaterTubeDesktop
{
    // WTL1 runs on its own TLS stream. Images travel in one direction only.
    // The return path has exactly one operation: acknowledge a decoded sequence.
    internal sealed class LanWire
    {
        const int Window=2;
        const int Deadline=12000;
        readonly Action<string> report;
        readonly Stopwatch interval=Stopwatch.StartNew();
        readonly object timing=new object();
        readonly long[] sentAt=new long[Window];
        readonly SemaphoreSlim credit=new SemaphoreSlim(Window,Window);
        int frames;
        volatile int latency;
        long bytes;
        volatile bool failed;
        int pauseVersion;
        int Version {get{return Volatile.Read(ref pauseVersion);}}
        public bool Paused
        {
            get {return (Version&1)!=0;}
            set {if(Paused!=value) Interlocked.Increment(ref pauseVersion);}
        }
        public LanWire(Action<string> stats) {report=stats;}

        [DllImport("winmm.dll")] static extern uint timeBeginPeriod(uint ms);
        [DllImport("winmm.dll")] static extern uint timeEndPeriod(uint ms);

        public static byte[] Read(Stream s,int amount)
        {
            var b=new byte[amount];ReadInto(s,b,amount);return b;
        }
        static void ReadInto(Stream s,byte[] b,int size)
        {
            for(int n=0;n<size;)
            {
                int got=s.Read(b,n,size-n);
                if(got==0) throw new EndOfStreamException();
                n+=got;
            }
        }
        static void Set(byte[] bytes,int offset,int number)
        {
            for(int i=0;i<4;i++) bytes[offset+i]=(byte)(number>>(8*i));
        }

        void WatchAcks(Stream stream)
        {
            var ack=new byte[4];
            try
            {
                for(int n=1;;n++)
                {
                    ReadInto(stream,ack,4);
                    int slot=n&(Window-1);
                    lock(timing)
                    {
                        long stamp=sentAt[slot];
                        if(stamp==0 || BitConverter.ToInt32(ack,0)!=n) throw new InvalidDataException();
                        sentAt[slot]=0;
                        int ms=(int)((Stopwatch.GetTimestamp()-stamp)*1000/Stopwatch.Frequency);
                        latency=latency==0?ms:(latency*3+ms+2)/4;
                    }
                    credit.Release();
                }
            }
            catch(Exception)
            {
                failed=true;
                try {credit.Release();} catch(SemaphoreFullException) {}
            }
        }

        void Count(int w,int h,int size,int quality,bool host)
        {
            if(size>0) {frames++;bytes+=size;}
            double seconds=interval.Elapsed.TotalSeconds;
            if(seconds<1) return;
            if(report!=null)
            {
                string details=String.Format("{0} × {1}    {2:0} FPS    {3:0.0} Mbps",w,h,frames/seconds,bytes*8e-6/seconds);
                if(host) details+="    回执 "+latency+" ms    Q"+quality;
                report(details);
            }
            frames=0;bytes=0;interval.Restart();
        }

        static void Pace(long target)
        {
            // The timer resolution is requested only while an approved stream
            // is running. Do not spin on idle screens or overrun a missed tick.
            long remain=target-Stopwatch.GetTimestamp();
            if(remain<=0) return;
            int ms=(int)(remain*1000/Stopwatch.Frequency);
            if(ms>0) Thread.Sleep(ms);
        }

        public void Send(Stream stream,LanOptions options,Func<Bitmap> grab,Func<bool> stop)
        {
            int w=options.Width,h=options.Height,quality=options.Quality;
            var header=new byte[12];
            Set(header,0,0x314c5457);Set(header,4,w);Set(header,8,h);
            stream.Write(header,0,header.Length);
            var reader=new Thread(()=>WatchAcks(stream)) { IsBackground=true,Name="WaterTube LAN acknowledgments" };
            reader.Start();
            long step=Stopwatch.Frequency/options.Fps;
            int seq=0,unchanged=0,priorPause=0,pressure=0;
            long next=Stopwatch.GetTimestamp(),last=0;
            bool precise=timeBeginPeriod(1)==0;
            try
            {
                using(var codec=new LanFrames(w,h))
                {
                    while(!stop() && !failed)
                    {
                        Pace(next);
                        long waitStart=Stopwatch.GetTimestamp();
                        if(!credit.Wait(Deadline)) throw new TimeoutException();
                        if(stop() || failed) break;
                        long now=Stopwatch.GetTimestamp();
                        next=Math.Max(next+step,now+step/2);
                        int version=Version;
                        // A quick pause and resume must still clear the receiver
                        // before sending a new key frame.
                        bool missed=(version&1)==0 && version!=priorPause && (priorPause&1)==0;
                        bool blank=missed || (version&1)!=0;
                        if(blank && priorPause==version && now-last<Stopwatch.Frequency)
                        {
                            credit.Release();Thread.Sleep(35);continue;
                        }
                        MemoryStream frame=null;
                        if(!blank)
                        {
                            if(priorPause!=version) codec.Reset();
                            Bitmap source=grab();
                            if(stop()) break;
                            if(source!=null && version==Version) frame=codec.Encode(source,quality);
                        }
                        if(stop()) break;
                        if(version!=Version)
                        {
                            codec.Reset();
                            credit.Release();continue;
                        }
                        priorPause=missed?version-1:version;
                        int length=blank?-1:frame==null?0:(int)frame.Length;
                        if(length==0)
                        {
                            if(++unchanged>options.Fps/3) next=Math.Max(next,now+Stopwatch.Frequency/60);
                            if(now-last<Stopwatch.Frequency) {credit.Release();continue;}
                        }
                        else unchanged=0;
                        last=now;
                        seq++;
                        Set(header,0,seq);Set(header,4,length);
                        lock(timing) sentAt[seq&(Window-1)]=Stopwatch.GetTimestamp();
                        stream.Write(header,0,8);
                        if(length>0) stream.Write(frame.GetBuffer(),0,length);
                        Count(w,h,length,quality,true);
                        // Respond to sustained ACK delay instead of a single slow
                        // frame. Never queue a third frame behind a slow viewer.
                        if(length>0)
                        {
                            double budget=Window*1000.0/options.Fps;
                            if(latency>budget*1.12 || now-waitStart>step/3) pressure=Math.Min(6,pressure+2);
                            else if(latency<budget*.72) pressure=Math.Max(-30,pressure-1);
                            else pressure=0;
                            if(pressure>=6) {quality=Math.Max(Math.Min(50,options.Quality),quality-4);pressure=0;}
                            if(pressure<=-30) {quality=Math.Min(options.Quality,quality+2);pressure=0;}
                        }
                    }
                }
                if(failed && !stop()) throw new EndOfStreamException();
            }
            finally
            {
                if(precise) timeEndPeriod(1);
                // Terminate the read before releasing the capacity semaphore.
                try {stream.Close();} catch(IOException) {}
                if(reader.Join(1000)) credit.Dispose();
            }
        }

        public void Receive(Stream stream,Action<LanCanvas> publish,Action clear,Func<bool> stop)
        {
            var header=Read(stream,12);
            if(BitConverter.ToInt32(header,0)!=0x314c5457) throw new InvalidDataException();
            int width=BitConverter.ToInt32(header,4),height=BitConverter.ToInt32(header,8);
            using(var canvas=new LanCanvas(width,height))
            {
                byte[] buffer=new byte[256*1024];
                for(int seq=1;!stop();seq++)
                {
                    ReadInto(stream,header,8);
                    int count=BitConverter.ToInt32(header,4);
                    if(seq!=BitConverter.ToInt32(header,0) || count< -1 || count>LanFrames.MaxBytes)
                        throw new InvalidDataException("串流帧长度或顺序错误");
                    if(count==-1) {canvas.Blank();clear();}
                    if(count>0)
                    {
                        if(buffer.Length<count) buffer=new byte[Math.Min(LanFrames.MaxBytes,count+65536)];
                        ReadInto(stream,buffer,count);
                        canvas.Apply(buffer,count);
                        if(stop()) return;
                        publish(canvas);
                    }
                    stream.Write(header,0,4);
                    Count(width,height,count,0,false);
                }
            }
        }
    }
}
