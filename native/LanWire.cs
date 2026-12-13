using System;
using System.Diagnostics;
using System.Collections.Concurrent;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;

namespace WaterTubeDesktop
{
    // WTL2 multiplexes separately approved sound and bounded input records.
    // A WTL1 host is still viewable, without sending any new records.
    internal sealed class LanWire
    {
        const int Window=3;
        readonly LanStream link;
        readonly bool legacy;
        LanMedia media;
        readonly object legacyOutput=new object();
        object Output {get{return media==null?legacyOutput:media.Output;}}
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
        internal int Version {get{return Volatile.Read(ref pauseVersion);}}
        public bool Paused
        {
            get {return (Version&1)!=0;}
            set
            {
                if(Paused==value) return;
                Interlocked.Increment(ref pauseVersion);
                var active=media;
                if(active!=null) active.Pause(value);
            }
        }
        public LanWire(Action<string> stats,LanStream session=null,bool oldProtocol=false)
        {
            report=stats;link=session;legacy=link==null || oldProtocol;
        }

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
                    while(media!=null && BitConverter.ToInt32(ack,0)==-2)
                    {
                        var command=new byte[16];
                        Buffer.BlockCopy(ack,0,command,0,4);
                        for(int offset=4;offset<16;)
                        {
                            int got=stream.Read(command,offset,16-offset);
                            if(got<1) throw new EndOfStreamException();
                            offset+=got;
                        }
                        media.InputFromPeer(command);
                        ReadInto(stream,ack,4);
                    }
                    int slot=n%Window;
                    lock(timing)
                    {
                        long stamp=sentAt[slot];
                        if(stamp==0 || BitConverter.ToInt32(ack,0)!=n) throw new InvalidDataException();
                        sentAt[slot]=0;
                        int ms=(int)((Stopwatch.GetTimestamp()-stamp)*1000/Stopwatch.Frequency);
                        latency=latency==0?ms:(latency*3+ms+2)/4;
                    }
                    if(media!=null) media.Ack(n);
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

        // Cap the number of outstanding frames, including those still being
        // written. Slots are reused only after ordered decode acknowledgments.
        sealed class Packet
        {
            public byte[] Data=new byte[65536];
            public int Sequence,Length,Epoch;
            public void Prepare(int seq,int length,int version)
            {
                Sequence=seq;Length=length;Epoch=version;
                int required=8+Math.Max(0,length);
                if(Data.Length<required) Data=new byte[required+65536];
                Set(Data,0,seq);Set(Data,4,length);
            }
        }

        void WriteFrames(Stream stream,BlockingCollection<Packet> pending)
        {
            try
            {
                foreach(var packet in pending.GetConsumingEnumerable())
                {
                    if(failed) break;
                    int seq=packet.Sequence;
                    lock(Output)
                    {
                        // A pause can arrive between encode and send. Keep the
                        // record sequence continuous without leaking the image.
                        bool stale=packet.Length>0 && packet.Epoch!=Version;
                        if(stale) Set(packet.Data,4,0);
                        lock(timing) sentAt[seq%Window]=Stopwatch.GetTimestamp();
                        if(!stale && packet.Length>0 && media!=null) media.SentFrame(seq,this,packet.Epoch);
                        stream.Write(packet.Data,0,8+(stale?0:Math.Max(0,packet.Length)));
                    }
                }
            }
            catch(Exception)
            {
                failed=true;
                try{stream.Close();}catch{}
            }
        }

        void ReadFrames(Stream stream,BlockingCollection<Packet> pending,BlockingCollection<Packet> spare)
        {
            var header=new byte[8];
            try
            {
                for(int sequence=1;!failed;)
                {
                    ReadInto(stream,header,8);
                    int seq=BitConverter.ToInt32(header,0),size=BitConverter.ToInt32(header,4);
                    if(seq==0) {media.Auxiliary(size);continue;}
                    if(seq!=sequence++ || size< -1 || size>LanFrames.MaxBytes) throw new InvalidDataException();
                    Packet slot;
                    if(!spare.TryTake(out slot,Deadline)) throw new TimeoutException();
                    slot.Prepare(seq,size,0);
                    if(size>0) ReadInto(stream,slot.Data,size);
                    pending.Add(slot);
                }
            }
            catch(Exception) {}
            finally {pending.CompleteAdding();}
        }

        void Pipeline(Stream stream,LanCanvas canvas,Action<LanCanvas> publish,Action clear,Func<bool> stop)
        {
            var spare=new BlockingCollection<Packet>(Window);
            var pending=new BlockingCollection<Packet>(Window);
            for(int i=0;i<Window;i++) spare.Add(new Packet());
            var read=new Thread(()=>ReadFrames(stream,pending,spare)) {IsBackground=true,Name="WaterTube LAN video reader"};
            read.Start();
            var ack=new byte[4];
            try
            {
                foreach(var packet in pending.GetConsumingEnumerable())
                {
                    if(stop()) return;
                    var count=packet.Length;
                    if(count==-1)
                    {
                        media.Pause(true);canvas.Blank();clear();
                    }
                    if(count>0)
                    {
                        canvas.Apply(packet.Data,count);
#if LAN_CHECKS
                        if(link.TestDecoded!=null) link.TestDecoded(packet.Data,count);
#endif
                        if(stop()) return;
                        media.Pause(false);
                        publish(canvas);
                    }
                    Set(ack,0,packet.Sequence);
                    spare.Add(packet);
                    lock(Output) stream.Write(ack,0,4);
                    Count(canvas.Width,canvas.Height,count,0,false);
                }
                if(!stop()) throw new EndOfStreamException();
            }
            finally
            {
                failed=true;
                spare.CompleteAdding();
                try{stream.Close();}catch{}
                if(read.Join(1000)) {spare.Dispose();pending.Dispose();}
            }
        }

        public void Send(Stream stream,LanOptions options,Func<Bitmap> grab,Func<bool> stop)
        {
            int w=options.Width,h=options.Height,quality=options.Quality;
            var header=new byte[legacy?12:16];
            Set(header,0,legacy?0x314c5457:0x324c5457);Set(header,4,w);Set(header,8,h);
            if(!legacy) Set(header,12,link.Granted);
            stream.Write(header,0,header.Length);
            if(!legacy)
            {
                media=new LanMedia(link,stream,true,link.Granted,options.Bounds);
                link.Media=media;
                if(stop()) {media.Dispose();return;}
                link.Streaming();media.StartSound();
            }
            var reader=new Thread(()=>WatchAcks(stream)) { IsBackground=true,Name="WaterTube LAN acknowledgments" };
            var slots=new Packet[Window];
            for(int i=0;i<Window;i++) slots[i]=new Packet();
            var pending=new BlockingCollection<Packet>(Window);
            var writer=new Thread(()=>WriteFrames(stream,pending)) {IsBackground=true,Name="WaterTube LAN video writer"};
            reader.Start();writer.Start();
            long step=Stopwatch.Frequency/options.Fps;
            int seq=0,unchanged=0,priorPause=0,pressure=0,headroom=0;
            long next=Stopwatch.GetTimestamp(),last=0;
            bool precise=timeBeginPeriod(1)==0;
            try
            {
                using(var codec=new LanFrames(w,h,media!=null && (media.Flags&LanMedia.Runs)!=0))
                {
                    while(!stop() && !failed)
                    {
                        Pace(next);
                        long waitStart=Stopwatch.GetTimestamp();
                        if(!credit.Wait(Deadline)) throw new TimeoutException();
                        if(stop() || failed) break;
                        long now=Stopwatch.GetTimestamp();
                        long late=now-next;
                        next=Math.Max(next+step,now-step/2);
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
                        var outgoing=slots[seq%Window];
                        outgoing.Prepare(seq,length,version);
                        if(length>0) Buffer.BlockCopy(frame.GetBuffer(),0,outgoing.Data,8,length);
                        pending.Add(outgoing);
                        Count(w,h,length,quality,true);
                        // Respond to sustained ACK delay instead of a single slow
                        // frame. At most three images can be pending across all stages.
                        if(length>0)
                        {
                            // Keep one slot free for a motion burst. A short
                            // overload reduces JPEG quality, never resolution.
                            double budget=2000.0/options.Fps;
                            bool behind=latency>budget || now-waitStart>step/4 ||
                                late>step/2 || Stopwatch.GetTimestamp()-now>step;
                            if(behind)
                            {
                                pressure+=3;headroom=0;
                                if(pressure>=6)
                                {
                                    quality=Math.Max(Math.Min(50,options.Quality),quality-5);
                                    pressure=0;
                                }
                            }
                            else
                            {
                                pressure=Math.Max(0,pressure-1);
                                if(latency<budget*.7 && ++headroom>=options.Fps)
                                {
                                    quality=Math.Min(options.Quality,quality+2);
                                    headroom=0;
                                }
                            }
                        }
                    }
                }
                if(failed && !stop()) throw new EndOfStreamException();
            }
            finally
            {
                failed=true;
                pending.CompleteAdding();
                if(precise) timeEndPeriod(1);
                if(media!=null) media.Dispose();
                // Terminate the read before releasing the capacity semaphore.
                try {stream.Close();} catch(IOException) {}
                if(reader.Join(1000)) credit.Dispose();
                if(writer.Join(1000)) pending.Dispose();
            }
        }

        public void Receive(Stream stream,Action<LanCanvas> publish,Action clear,Func<bool> stop)
        {
            var header=Read(stream,12);
            if(BitConverter.ToInt32(header,0)!=(legacy?0x314c5457:0x324c5457)) throw new InvalidDataException();
            int width=BitConverter.ToInt32(header,4),height=BitConverter.ToInt32(header,8);
            int flags=legacy?0:BitConverter.ToInt32(Read(stream,4),0);
            if((flags&~LanMedia.Supported)!=0) throw new InvalidDataException();
            using(var canvas=new LanCanvas(width,height,(flags&LanMedia.Runs)!=0))
            {
                if(!legacy)
                {
                    media=new LanMedia(link,stream,false,flags,Rectangle.Empty);
                    link.Media=media;
                    if(stop()) {media.Dispose();return;}
                }
                if(link!=null) {link.Changed(flags);link.Streaming();}
                if(!legacy)
                {
                    Pipeline(stream,canvas,publish,clear,stop);
                    return;
                }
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
#if LAN_CHECKS
                        if(link!=null && link.TestDecoded!=null) link.TestDecoded(buffer,count);
#endif
                        if(stop()) return;
                        publish(canvas);
                    }
                    lock(Output) stream.Write(header,0,4);
                    Count(width,height,count,0,false);
                }
            }
        }
    }
}
