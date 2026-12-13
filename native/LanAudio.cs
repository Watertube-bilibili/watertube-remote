using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace WaterTubeDesktop
{
    // The wire format is independent of the current Windows endpoint.
    // One packet holds 10 ms of 48 kHz stereo signed PCM, little endian.
    internal sealed class LanPcm
    {
        internal const int Rate=48000, Frames=480, Bytes=Frames*4;
        readonly Action<byte[]> emit;
        readonly int channels, sampleBytes, rate;
        readonly bool floating;
        readonly float[] leftWeight,rightWeight;
        internal readonly int FrameBytes;
        byte[] packet=new byte[Bytes];
        int at,phase;
        bool primed;
        float left,right;

        internal static IntPtr PlaybackFormat()
        {
            IntPtr format=Marshal.AllocCoTaskMem(18);
            Marshal.WriteInt16(format,0,1); // WAVE_FORMAT_PCM
            Marshal.WriteInt16(format,2,2);
            Marshal.WriteInt32(format,4,Rate);
            Marshal.WriteInt32(format,8,Rate*4);
            Marshal.WriteInt16(format,12,4);
            Marshal.WriteInt16(format,14,16);
            Marshal.WriteInt16(format,16,0);
            return format;
        }

        internal LanPcm(IntPtr format,Action<byte[]> write)
        {
            if(format==IntPtr.Zero || write==null) throw new ArgumentException();
            emit=write;
            ushort tag=(ushort)Marshal.ReadInt16(format);
            channels=Marshal.ReadInt16(format,2);
            rate=Marshal.ReadInt32(format,4);
            FrameBytes=Marshal.ReadInt16(format,12);
            int bits=Marshal.ReadInt16(format,14);
            sampleBytes=bits/8;
            uint mask=0;
            if(tag==0xfffe)
            {
                if(Marshal.ReadInt16(format,16)<22) throw new NotSupportedException();
                mask=(uint)Marshal.ReadInt32(format,20);
                var sub=(Guid)Marshal.PtrToStructure(IntPtr.Add(format,24),typeof(Guid));
                if(sub==new Guid("00000001-0000-0010-8000-00aa00389b71")) tag=1;
                else if(sub==new Guid("00000003-0000-0010-8000-00aa00389b71")) tag=3;
            }
            floating=tag==3;
            if(channels<1 || channels>32 || rate<8000 || rate>384000 || FrameBytes!=channels*sampleBytes ||
                !(floating && bits==32 || tag==1 && (bits==8 || bits==16 || bits==24 || bits==32)))
                throw new NotSupportedException();
            if(channels<=2) return;

            // WAVEFORMATEXTENSIBLE samples follow the set speaker bits in order.
            // Preserve the front pair, mix dialogue into both ears and keep
            // surround channels on their respective sides.
            leftWeight=new float[channels];rightWeight=new float[channels];
            if(mask==0) mask=channels==4?0x33u:(channels==5?0x37u:0x63fu);
            for(int i=0;i<channels;i++)
            {
                uint bit=mask & unchecked(0u-mask);
                mask^=bit;
                switch(bit)
                {
                    case 1: leftWeight[i]=1;break;
                    case 2: rightWeight[i]=1;break;
                    case 4: leftWeight[i]=rightWeight[i]=.7071f;break;
                    case 8: leftWeight[i]=rightWeight[i]=.25f;break;
                    case 16: case 64: case 512: case 4096: case 32768:
                        leftWeight[i]=.5f;break;
                    case 32: case 128: case 1024: case 16384: case 131072:
                        rightWeight[i]=.5f;break;
                    default: leftWeight[i]=rightWeight[i]=.35f;break;
                }
            }
        }

        internal void Reset()
        {
            at=phase=0;left=right=0;primed=false;
        }

        float Sample(byte[] b,int p)
        {
            if(floating)
            {
                float x=BitConverter.ToSingle(b,p);
                return Single.IsNaN(x) || Single.IsInfinity(x)?0:x;
            }
            switch(sampleBytes)
            {
                case 1: return (b[p]-128)/128f;
                case 2: return BitConverter.ToInt16(b,p)/32768f;
                case 3: return (b[p]<<8 | b[p+1]<<16 | b[p+2]<<24)/2147483648f;
                default: return BitConverter.ToInt32(b,p)/2147483648f;
            }
        }

        void Write(float x)
        {
            int v=x>=1?32767:x<=-1?-32768:(int)(x*32768);
            packet[at++]=(byte)v;packet[at++]=(byte)(v>>8);
        }

        void Frame(float l,float r)
        {
            Write(l);Write(r);
            if(at!=Bytes) return;
            var ready=packet;
            packet=new byte[Bytes];at=0;
            emit(ready);
        }

        // Carry integer phase across WASAPI buffers, even for 44.1 kHz. For
        // high-rate endpoints integrate each output interval before decimating.
        void Resample(float l,float r)
        {
            if(rate==Rate) {Frame(l,r);return;}
            if(rate<Rate)
            {
                if(!primed) {left=l;right=r;primed=true;}
                while(phase<Rate)
                {
                    float f=phase/(float)Rate;
                    Frame(left+(l-left)*f,right+(r-right)*f);
                    phase+=rate;
                }
                phase-=Rate;left=l;right=r;
                return;
            }
            int remaining=Rate;
            while(remaining>0)
            {
                int take=Math.Min(remaining,rate-phase);
                left+=take*l;right+=take*r;
                remaining-=take;phase+=take;
                if(phase==rate)
                {
                    Frame(left/rate,right/rate);
                    phase=0;left=right=0;
                }
            }
        }

        internal void Feed(byte[] data,int frames,bool silence)
        {
            if(frames<0 || frames>rate || !silence && (data==null || frames>data.Length/FrameBytes))
                throw new ArgumentException();
            for(int p=0;frames>0;frames--,p+=FrameBytes)
            {
                float l=0,r=0;
                if(!silence)
                {
                    if(channels<=2)
                    {
                        l=Sample(data,p);
                        r=channels==1?l:Sample(data,p+sampleBytes);
                    }
                    else for(int j=0;j<channels;j++)
                    {
                        float v=Sample(data,p+j*sampleBytes);
                        l+=v*leftWeight[j];r+=v*rightWeight[j];
                    }
                }
                Resample(l,r);
            }
        }
    }

    // The reader and the audio device can have slightly different clocks.
    // Retain only the most recent 40 ms when the receiver gets behind.
    internal sealed class LanAudioQueue
    {
        const int Capacity=LanPcm.Bytes*4;
        readonly byte[] ring=new byte[Capacity];
        int head,count;
        internal void Push(byte[] block)
        {
            if(block==null || block.Length!=LanPcm.Bytes) throw new ArgumentException("音频包大小无效");
            lock(ring)
            {
                int overflow=count+block.Length-Capacity;
                if(overflow>0) {head=(head+overflow)%Capacity;count-=overflow;}
                int start=(head+count)%Capacity;
                int part=Math.Min(block.Length,Capacity-start);
                Buffer.BlockCopy(block,0,ring,start,part);
                Buffer.BlockCopy(block,part,ring,0,block.Length-part);
                count+=block.Length;
            }
        }
        internal int Read(byte[] destination,int frames)
        {
            if(frames<0 || frames>destination.Length/4) throw new ArgumentOutOfRangeException();
            lock(ring)
            {
                int size=Math.Min(count,frames*4);
                int part=Math.Min(size,Capacity-head);
                Buffer.BlockCopy(ring,head,destination,0,part);
                Buffer.BlockCopy(ring,0,destination,part,size-part);
                head=(head+size)%Capacity;count-=size;
                return size/4;
            }
        }
        internal void Clear() {lock(ring) {head=count=0;Array.Clear(ring,0,Capacity);}}
    }

    // All COM operations (including releases) stay on one audio thread.
    internal abstract class LanAudioWorker : IDisposable
    {
        readonly object lifecycle=new object();
        readonly Action<string> error;
        readonly string failure;
        Thread thread;
        protected readonly AutoResetEvent Wake=new AutoResetEvent(false);
        protected volatile bool Stopped;

        protected LanAudioWorker(Action<string> notify,string failureText)
        {
            error=notify;failure=failureText;
        }
        protected abstract void Pump();
        protected void Begin()
        {
            lock(lifecycle)
            {
                if(Stopped || thread!=null) return;
                thread=new Thread(Run) { IsBackground=true,Name="WaterTube LAN sound" };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
            }
        }
        protected void Signal() {lock(lifecycle) {if(!Stopped) Wake.Set();}}
        void Run()
        {
            try {if(!Stopped) Pump();}
            catch(Exception)
            {
                if(!Stopped && error!=null) try {error(failure);} catch(Exception) { }
            }
            finally {lock(lifecycle) {Stopped=true;Wake.Dispose();}}
        }
        public void Dispose()
        {
            Thread running;
            lock(lifecycle)
            {
                if(Stopped) return;
                Stopped=true;running=thread;
                if(running==null) {Wake.Dispose();return;}
                Wake.Set();
            }
            // Never abort a COM call or deadlock on a callback that stops us.
            if(Thread.CurrentThread!=running) running.Join(1500);
        }
    }

    internal sealed class LanAudioSource : LanAudioWorker
    {
        readonly Action<byte[]> emit;
        public LanAudioSource(Action<byte[]> send,Action<string> error)
            : base(error,"无法读取系统声音，请检查默认播放设备。画面串流仍可使用。")
        {
            if(send==null) throw new ArgumentNullException("send");
            emit=send;
        }
        public void Start() {Begin();}
        protected override void Pump()
        {
            using(var device=new LanSoundDevice())
            {
                device.Open(Wake,true);
                var pcm=new LanPcm(device.Format,b=>{if(!Stopped) emit(b);});
                byte[] samples=new byte[checked(device.Capacity*pcm.FrameBytes)];
                if(Stopped) return;
                device.Start();
                while(!Stopped)
                {
                    // Short timeout also supports pre-1703 loopback endpoints
                    // that do not signal the buffer-ready event.
                    Wake.WaitOne(12);
                    while(!Stopped)
                    {
                        int frames,flags;
                        if(!device.Capture(samples,pcm.FrameBytes,out frames,out flags)) break;
                        if((flags&1)!=0) pcm.Reset();
                        if(!Stopped) pcm.Feed(samples,frames,(flags&2)!=0);
                    }
                }
            }
        }
    }

    internal sealed class LanAudioPlayer : LanAudioWorker
    {
        readonly LanAudioQueue queue=new LanAudioQueue();
        readonly object gate=new object();
        bool flush;
        public LanAudioPlayer(Action<string> error)
            : base(error,"无法播放串流声音，请检查默认播放设备。画面串流仍可使用。") { }
        public void Push(byte[] pcm)
        {
            if(Stopped) return;
            queue.Push(pcm);
            Begin();Signal();
        }
        public void Clear()
        {
            lock(gate) {queue.Clear();flush=true;}
            Signal();
        }
        protected override void Pump()
        {
            using(var device=new LanSoundDevice())
            {
                device.Open(Wake,false);
                var block=new byte[LanPcm.Bytes*2];
                bool playing=false;
                while(!Stopped)
                {
                    bool reset;
                    lock(gate) {reset=flush;flush=false;}
                    if(reset && playing) {device.StopAndReset();playing=false;}
                    int free=device.FreeFrames();
                    int room=Math.Min(free,2*LanPcm.Frames-(device.Capacity-free));
                    if(room>0 && !Stopped)
                    {
                        int frames;
                        lock(gate) frames=flush?0:queue.Read(block,room);
                        if(frames>0 && !Stopped)
                        {
                            device.Render(block,frames);
                            if(!playing) {device.Start();playing=true;}
                        }
                    }
                    if(!Stopped) Wake.WaitOne(playing?25:Timeout.Infinite);
                }
            }
        }
    }

    // WASAPI shared mode. Both directions explicitly open eRender (0) on
    // the default console device. No capture/microphone endpoint is opened.
    internal sealed class LanSoundDevice : IDisposable
    {
        [ComImport,Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevices
        {
            [PreserveSig] int EnumAudioEndpoints(int flow,uint state,out IntPtr endpoints);
            [PreserveSig] int GetDefaultAudioEndpoint(int flow,int role,out IDevice device);
        }

        [ComImport,Guid("D666063F-1587-4E43-81F1-B948E807363F"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice
        {
            [PreserveSig] int Activate(ref Guid iid,uint context,IntPtr parameters,
                [MarshalAs(UnmanagedType.IUnknown)] out object instance);
        }

        [ComImport,Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IClient
        {
            [PreserveSig] int Initialize(int share,uint flags,long duration,long period,IntPtr format,IntPtr session);
            [PreserveSig] int GetBufferSize(out int size);
            [PreserveSig] int GetStreamLatency(out long delay);
            [PreserveSig] int GetCurrentPadding(out int frames);
            [PreserveSig] int IsFormatSupported(int share,IntPtr format,out IntPtr closest);
            [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long normal,out long minimum);
            [PreserveSig] int Start();
            [PreserveSig] int Stop();
            [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr signal);
            [PreserveSig] int GetService(ref Guid iid,[MarshalAs(UnmanagedType.IUnknown)] out object service);
        }

        [ComImport,Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ILoopback
        {
            [PreserveSig] int GetBuffer(out IntPtr data,out int frames,out int flags,IntPtr position,IntPtr timestamp);
            [PreserveSig] int ReleaseBuffer(int frames);
            [PreserveSig] int GetNextPacketSize(out int frames);
        }

        [ComImport,Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IOutput
        {
            [PreserveSig] int GetBuffer(int frames,out IntPtr data);
            [PreserveSig] int ReleaseBuffer(int frames,int flags);
        }

        const uint Loopback=0x20000,EventCallback=0x40000,AutoConvertPcm=0x80000000,SampleRateQuality=0x08000000;
        IClient client;
        ILoopback capture;
        IOutput output;
        bool started;
        internal IntPtr Format;
        internal int Capacity;

        static void Check(int hr) {if(hr<0) Marshal.ThrowExceptionForHR(hr);}
        static void Release(object value) {if(value!=null) Marshal.ReleaseComObject(value);}

        static IClient DefaultOutput()
        {
#if LAN_CHECKS || AUDIO_CHECKS
            // Never touch an endpoint in the loopback or synthetic fixtures.
            throw new NotSupportedException("Synthetic audio only");
#else
            var id=new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E");
            var devices=(IDevices)Activator.CreateInstance(Type.GetTypeFromCLSID(id,true));
            IDevice endpoint=null;
            try
            {
                Check(devices.GetDefaultAudioEndpoint(0,0,out endpoint));
                object instance;
                var service=typeof(IClient).GUID;
                Check(endpoint.Activate(ref service,23,IntPtr.Zero,out instance));
                return (IClient)instance;
            }
            finally {Release(endpoint);Release(devices);}
#endif
        }

        internal void Open(AutoResetEvent ready,bool source)
        {
            client=DefaultOutput();
            if(source) Check(client.GetMixFormat(out Format));
            else Format=LanPcm.PlaybackFormat();
            uint flags=EventCallback | (source?Loopback:AutoConvertPcm|SampleRateQuality);
            Check(client.Initialize(0,flags,0,0,Format,IntPtr.Zero));
            Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
            Check(client.GetBufferSize(out Capacity));
            if(Capacity<=0 || Capacity>384000) throw new NotSupportedException();
            Guid iid=source?typeof(ILoopback).GUID:typeof(IOutput).GUID;
            object service;
            Check(client.GetService(ref iid,out service));
            if(source) capture=(ILoopback)service;
            else output=(IOutput)service;
        }
        internal void Start() {Check(client.Start());started=true;}
        internal void StopAndReset()
        {
            if(started) {Check(client.Stop());started=false;}
            Check(client.Reset());
        }
        internal int FreeFrames()
        {
            int used;
            Check(client.GetCurrentPadding(out used));
            if(used<0 || used>Capacity) throw new InvalidOperationException();
            return Capacity-used;
        }
        internal bool Capture(byte[] target,int step,out int frames,out int flags)
        {
            flags=0;
            Check(capture.GetNextPacketSize(out frames));
            if(frames==0) return false;
            IntPtr data;
            Check(capture.GetBuffer(out data,out frames,out flags,IntPtr.Zero,IntPtr.Zero));
            if(frames==0) return false;
            try
            {
                if(frames<0 || frames>target.Length/step) throw new InvalidOperationException();
                if((flags&2)==0)
                {
                    if(data==IntPtr.Zero) throw new InvalidOperationException();
                    Marshal.Copy(data,target,0,frames*step);
                }
            }
            finally {Check(capture.ReleaseBuffer(frames));}
            return true;
        }
        internal void Render(byte[] pcm,int frames)
        {
            IntPtr data;
            Check(output.GetBuffer(frames,out data));
            bool copied=false;
            try {Marshal.Copy(pcm,0,data,frames*4);copied=true;}
            finally {Check(output.ReleaseBuffer(frames,copied?0:2));}
        }
        public void Dispose()
        {
            if(started) {client.Stop();started=false;}
            Release(capture);capture=null;
            Release(output);output=null;
            Release(client);client=null;
            if(Format!=IntPtr.Zero) {Marshal.FreeCoTaskMem(Format);Format=IntPtr.Zero;}
        }
    }
}
