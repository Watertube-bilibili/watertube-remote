#if !AUDIO_CHECKS
#error Audio checks require a synthetic-only build.
#endif
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using WaterTubeDesktop;

internal static class LanAudioChecks
{
    static void Check(bool ok,string why)
    {
        if(!ok) throw new InvalidOperationException(why);
    }

    static void Reject<T>(Action test) where T:Exception
    {
        try {test();} catch(T) {return;}
        throw new Exception("Missing "+typeof(T).Name);
    }

    static LanPcm Format(Action<byte[]> receive,int rate,int channels,int bits,int tag=1,uint mask=0)
    {
        var f=Marshal.AllocCoTaskMem(40);
        try
        {
            Marshal.WriteInt16(f,0,mask==0?(short)tag:unchecked((short)0xfffe));
            Marshal.WriteInt16(f,2,(short)channels);Marshal.WriteInt32(f,4,rate);
            Marshal.WriteInt32(f,8,rate*channels*bits/8);
            Marshal.WriteInt16(f,12,(short)(channels*bits/8));
            Marshal.WriteInt16(f,14,(short)bits);Marshal.WriteInt16(f,16,(short)(mask==0?0:22));
            Marshal.WriteInt16(f,18,(short)bits);Marshal.WriteInt32(f,20,(int)mask);
            var sub=new Guid(tag.ToString("X8")+"-0000-0010-8000-00aa00389b71");
            Marshal.StructureToPtr(sub,IntPtr.Add(f,24),false);
            return new LanPcm(f,receive);
        }
        finally {Marshal.FreeCoTaskMem(f);}
    }

    static void TestWire()
    {
        var packets=new List<byte[]>();
        IntPtr fmt=LanPcm.PlaybackFormat();
        LanPcm source;
        try
        {
            Check(Marshal.ReadInt16(fmt,0)==1 && Marshal.ReadInt16(fmt,2)==2 &&
                Marshal.ReadInt32(fmt,4)==48000 && Marshal.ReadInt32(fmt,8)==192000 &&
                Marshal.ReadInt16(fmt,12)==4 && Marshal.ReadInt16(fmt,14)==16 &&
                Marshal.ReadInt16(fmt,16)==0,"Playback format");
            source=new LanPcm(fmt,packets.Add);
        }
        finally {Marshal.FreeCoTaskMem(fmt);}
        var stereo=new byte[1920];
        for(int i=0;i<stereo.Length;i++) stereo[i]=(byte)(i*113);
        source.Feed(stereo,480,false);
        source.Feed(stereo,127,false);
        Check(packets.Count==1 && packets[0].Length==1920,"Packet boundary");
        source.Reset();
        source.Feed(null,480,true);
        Check(packets.Count==2 && !Object.ReferenceEquals(packets[0],packets[1]),"Packet ownership");
        for(int i=0;i<stereo.Length;i++)
            Check(packets[0][i]==stereo[i] && packets[1][i]==0,"PCM identity or stale samples after reset");
        Reject<ArgumentException>(()=>source.Feed(new byte[1],1,false));
        Reject<NotSupportedException>(()=>Format(packets.Add,48000,2,64,3));
        Reject<NotSupportedException>(()=>Format(packets.Add,48000,0,16));
        Reject<NotSupportedException>(()=>Format(packets.Add,48000,2,16,9,3));
        Reject<NotSupportedException>(()=>Format(packets.Add,0,2,16));
    }

    static void TestFormats()
    {
        byte[] converted=null;
        foreach(int bits in new[]{8,16,24,32})
        {
            var input=Format(b=>converted=b,48000,2,bits,1,3);
            var data=new byte[480*input.FrameBytes];
            int step=bits/8;
            data[step-1]=(byte)(bits==8?192:64);
            data[2*step-1]=(byte)(bits==8?64:192);
            input.Feed(data,480,false);
            Check(BitConverter.ToInt16(converted,0)==16384 && BitConverter.ToInt16(converted,2)==-16384,
                "PCM conversion "+bits);
        }
        var surround=Format(b=>converted=b,48000,6,32,3,63);
        var mix=new float[480*6];
        mix[2]=.5f;mix[6+4]=1;mix[12+5]=-1;
        mix[18]=3;mix[19]=-3;mix[24]=Single.NaN;mix[25]=Single.PositiveInfinity;
        var packed=new byte[mix.Length*4];
        Buffer.BlockCopy(mix,0,packed,0,packed.Length);
        surround.Feed(packed,480,false);
        var s=new short[960];Buffer.BlockCopy(converted,0,s,0,1920);
        Check(s[0]==s[1] && Math.Abs(s[0]-11585)<2,"Dialogue not centered");
        Check(s[2]==16384 && s[3]==0 && s[4]==0 && s[5]==-16384,"Surround orientation");
        Check(s[6]==32767 && s[7]==-32768 && s[8]==0 && s[9]==0,"Float saturation");
    }

    static void TestClock(int rate)
    {
        const int hz=997;
        var packets=new List<byte[]>();
        var stream=Format(packets.Add,rate,1,32,3);
        var tone=new float[rate];
        for(int i=0;i<tone.Length;i++) tone[i]=(float)(Math.Sin(2*Math.PI*hz*i/rate)*.5);
        var chunk=new byte[4*511];
        var random=new Random(rate);
        for(int i=0;i<rate;)
        {
            int amount=Math.Min(rate-i,random.Next(1,512));
            Buffer.BlockCopy(tone,i*4,chunk,0,amount*4);
            stream.Feed(chunk,amount,false);
            i+=amount;
        }
        Check(packets.Count==100,"Clock drift at "+rate);
        int cycles=0,peak=0,last=0;
        foreach(var block in packets)
        {
            Check(block.Length==1920,"Unexpected packet length");
            for(int i=0;i<1920;i+=4)
            {
                int v=BitConverter.ToInt16(block,i);
                Check(v==BitConverter.ToInt16(block,i+2),"Mono not mirrored");
                if(last<=0 && v>0) cycles++;
                last=v;peak=Math.Max(peak,Math.Abs(v));
            }
        }
        Check(Math.Abs(cycles-hz)<=1 && peak>15000 && peak<=16385,"Tone mismatch at "+rate);
    }

    static void TestQueue()
    {
        var queue=new LanAudioQueue();
        byte[] packet=new byte[1920],read=new byte[1920*4];
        Reject<ArgumentException>(()=>queue.Push(null));
        Reject<ArgumentException>(()=>queue.Push(new byte[1919]));
        for(int n=1;n<=10;n++)
        {
            for(int i=0;i<packet.Length;i++) packet[i]=(byte)n;
            queue.Push(packet);
        }
        Array.Clear(packet,0,packet.Length);
        Check(queue.Read(read,117)==117 && read[0]==7,"Backpressure");
        Check(queue.Read(read,1920)==1803 && read[0]==7 && read[363*4]==8 && read[1803*4-1]==10,
            "Partial frame reads or wraparound");
        Check(queue.Read(read,480)==0,"Underrun repeated stale samples");
        queue.Push(packet);queue.Clear();
        Check(queue.Read(read,480)==0,"Clear did not discard queued audio");
    }

    sealed class Probe : LanAudioWorker
    {
        internal volatile bool Started,Ended;
        internal Probe() : base(null,"") {}
        internal void Start() {Begin();}
        protected override void Pump()
        {
            Started=true;
            while(!Stopped) Wake.WaitOne();
            Ended=true;
        }
    }

    static void Lifecycle()
    {
        for(int i=0;i<12;i++)
        {
            var probe=new Probe();
            probe.Start();probe.Start();
            Check(SpinWait.SpinUntil(()=>probe.Started,2500),"Audio thread did not start");
            probe.Dispose();probe.Dispose();probe.Start();
            Check(probe.Ended,"Blocked audio thread survived shutdown");
        }
        int delivered=0;
        using(var failed=new ManualResetEventSlim())
        using(var sender=new LanAudioSource(_=>Interlocked.Increment(ref delivered),_=>failed.Set()))
        {
            sender.Start();
            Check(failed.Wait(2500) && delivered==0,"Synthetic capture failure");
        }
        using(var failed=new ManualResetEventSlim())
        using(var player=new LanAudioPlayer(_=>failed.Set()))
        {
            player.Clear();
            Check(!failed.IsSet,"Opened device without audio");
            player.Push(new byte[1920]);
            Check(failed.Wait(2500),"Synthetic playback failure");
            player.Clear();
        }
    }

    public static void Main()
    {
        TestWire();TestFormats();
        foreach(int rate in new[]{8000,22050,44100,48000,88200,96000,192000}) TestClock(rate);
        TestQueue();Lifecycle();
        Console.WriteLine("[lan-audio] 7 rates, 997 Hz, 48 kHz/16-bit stereo, 10 ms packets, 5.1 mix, bounded queue, stop and error handling passed. Synthetic only.");
    }
}
