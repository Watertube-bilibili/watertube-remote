using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace WaterTubeDesktop
{
    // One instance per approved streaming connection. All auxiliary records share
    // the authenticated stream. No secondary ports or raw input channel.
    internal sealed class LanMedia : IDisposable
    {
        internal const int Audio=1,Input=2,Runs=4,Pad=8,Supported=Audio|Input|Runs;
        internal const int AudioBytes=1920;
        readonly object gate=new object();
        public readonly object Output=new object();
        readonly Queue<byte[]> queue=new Queue<byte[]>();
        readonly bool hosting;
        readonly Stream stream;
        readonly LanStream owner;
        volatile int flags;
        volatile bool closed,paused,muted;
        bool sending,ready,notify;
        int generation,permitAfter;
        public int Flags {get{return flags;}}
        public bool Muted
        {
            get {return muted;}
            set
            {
                lock(gate)
                {
                    muted=value;
#if !LAN_CHECKS
                    if(value && player!=null) player.Clear();
                    if(!value && outputFailed)
                    {
                        if(player!=null) {player.Dispose();player=null;}
                        outputFailed=false;
                    }
#endif
                }
            }
        }

#if !LAN_CHECKS
        LanAudioSource audio;
        LanAudioPlayer player;
        volatile bool outputFailed;
        LanGameReceiver receiver;
        LanVirtualPad pad;
#endif
        public LanMedia(LanStream link,Stream transport,bool host,int permissions,Rectangle bounds)
        {
            owner=link;stream=transport;hosting=host;flags=permissions;
#if !LAN_CHECKS
            if(host && (flags&Input)!=0) receiver=new LanGameReceiver(bounds);
#endif
        }

        // Input is accepted only after the receiver has decoded an approved
        // frame, including a fresh key frame on every resume.
        internal void SentFrame(int sequence,LanWire wire,int epoch)
        {
            lock(gate) if(!ready && !paused && !closed && permitAfter==0 && wire.Version==epoch) permitAfter=sequence;
        }
        internal void Ack(int sequence)
        {
            lock(gate) if(!closed && !paused && permitAfter==sequence) ready=true;
        }

        void ReleaseInput(bool finish)
        {
#if LAN_CHECKS
            if(owner.TestInput!=null)
            {
                var release=new byte[16];Put(release,0,-2);Put(release,4,6);
                owner.TestInput(release);
            }
#else
            if(receiver==null) return;
            if(finish) {receiver.Dispose();receiver=null;}
            else receiver.ReleaseAll();
#endif
        }
        // A full controller report is independent of keyboard focus and reset.
        internal static int RecordType(byte[] b)
        {
            if(b==null || b.Length!=16) return 0;
            int tag=BitConverter.ToInt32(b,0);
            return tag==-2?Input:tag==-3?Pad:0;
        }
        internal static readonly byte[] Neutral={253,255,255,255,0,0,0,0,0,0,0,0,0,0,0,0};
        Timer padTimer;
        int padTick;
        bool padHeld;
        internal void StartPad()
        {
            if((flags&Pad)==0) return;
#if !LAN_CHECKS
            LanVirtualPad device;
            try {device=LanVirtualPad.Open();}
            catch(Exception) {PadFailed();return;}
#endif
            lock(gate)
            {
                bool active=!closed && (flags&Pad)!=0;
#if !LAN_CHECKS
                if(active) pad=device;
                else device.Dispose();
#endif
                if(active) padTimer=new Timer(PadTimeout,null,Timeout.Infinite,Timeout.Infinite);
            }
        }
        void PadFailed()
        {
            Revoke(Pad);
            owner.Problem("手柄连接失败，请检查 ViGEmBus 和可用手柄槽位。画面与其他权限不受影响。");
        }
        void ApplyPad(byte[] report)
        {
            if(padTimer==null || (report[5]&12)!=0) return;
#if LAN_CHECKS
            if(owner.TestInput!=null) owner.TestInput((byte[])report.Clone());
#else
            try {pad.Send(report);}
            catch(Exception) {PadFailed();return;}
#endif
            padHeld=BitConverter.ToInt32(report,4)!=0 || BitConverter.ToInt64(report,8)!=0;
            padTick=Environment.TickCount;
            padTimer.Change(padHeld?750:Timeout.Infinite,Timeout.Infinite);
        }
        void PadTimeout(object unused)
        {
            lock(gate)
            {
                if(padTimer==null || !padHeld) return;
                int left=750-unchecked(Environment.TickCount-padTick);
                if(left>0) padTimer.Change(left,Timeout.Infinite);
                else ApplyPad(Neutral);
            }
        }
        void ClosePad()
        {
            if(padTimer==null) return;
            padTimer.Dispose();padTimer=null;
#if LAN_CHECKS
            if(padHeld && owner.TestInput!=null) owner.TestInput((byte[])Neutral.Clone());
#else
            pad.Dispose();pad=null;
#endif
            padHeld=false;
        }
        internal void Pause(bool value)
        {
            lock(gate)
            {
                if(closed || paused==value) return;
                paused=value;ready=false;permitAfter=0;generation++;
                queue.Clear();
                if(value && hosting && (flags&Input)!=0) ReleaseInput(false);
                if(value && padHeld) ApplyPad(Neutral);
#if !LAN_CHECKS
                if(value && player!=null) player.Clear();
#endif
                if(hosting && value) StopSource();
            }
            if(hosting && !value) StartSound();
        }

        public void StartSound()
        {
#if !LAN_CHECKS
            lock(gate)
            {
                if(!hosting || closed || paused || (flags&Audio)==0 || audio!=null) return;
                int epoch=generation;
                try
                {
                    audio=new LanAudioSource(bytes=>EmitSound(bytes,epoch),error=>{
                        ThreadPool.QueueUserWorkItem(_=>SourceFailed(error,epoch));
                    });
                    audio.Start();
                }
                catch(Exception) {ThreadPool.QueueUserWorkItem(_=>SourceFailed("无法打开播放设备",epoch));}
            }
#endif
        }

        void SourceFailed(string error,int epoch)
        {
            lock(gate) if(closed || paused || epoch!=generation) return;
            Revoke(Audio);
            owner.Problem("系统声音已关闭  "+error);
        }
        void StopSource()
        {
#if !LAN_CHECKS
            var previous=audio;audio=null;
            if(previous!=null) ThreadPool.QueueUserWorkItem(_=>{try{previous.Dispose();}catch{}});
#endif
        }

        public void Revoke(int mask)
        {
            lock(gate)
            {
                mask&=flags&(Audio|Input|Pad);
                if(closed || !hosting || (flags&mask)==0) return;
                flags&=~mask;
                if((mask&Audio)!=0)
                {
                    generation++;queue.Clear();StopSource();
                }
                if((mask&Input)!=0) ReleaseInput(true);
                if((mask&Pad)!=0) ClosePad();
                // Priority notification contains the latest grant at write time.
                notify=true;Schedule();
            }
            owner.Changed(flags);
        }

        void EmitSound(byte[] data,int epoch)
        {
            if(data==null || data.Length!=AudioBytes) return;
            lock(gate)
            {
                if(closed || paused || !hosting || epoch!=generation || (flags&Audio)==0) return;
                // A congested link must not accumulate a second of stale audio.
                if(queue.Count>=4)
                {
                    queue.Dequeue();
                }
                queue.Enqueue(data);Schedule();
            }
        }
#if LAN_CHECKS
        public void TestAudio(byte[] data) {EmitSound(data,generation);}
#endif
        internal void InputFromPeer(byte[] record)
        {
            lock(gate)
            {
                int type=RecordType(record);
                if(closed || paused || !hosting || !ready || (flags&type)==0) return;
                if(type==Pad) {ApplyPad(record);return;}
#if LAN_CHECKS
                if(owner.TestInput!=null) owner.TestInput((byte[])record.Clone());
#else
                if(receiver!=null) receiver.Apply(record);
#endif
            }
        }
        internal void SendInput(byte[] record,bool resetPad=false)
        {
            int type=RecordType(record);
            lock(gate)
            {
                if(closed || paused || hosting || (flags&type)==0) return;
                if(type==Pad?resetPad:BitConverter.ToInt32(record,4)==6)
                {
                    for(int n=queue.Count;n>0;n--)
                    {
                        var pending=queue.Dequeue();
                        if(RecordType(pending)!=type) queue.Enqueue(pending);
                    }
                }
                if(queue.Count>=128)
                {
                    // If the connection cannot keep up, drop stale commands
                    // and release everything instead of losing a key-up.
                    queue.Clear();generation++;
                    if((flags&Pad)!=0) queue.Enqueue(Neutral);
                    if((flags&Input)!=0)
                    {
                        var reset=new byte[16];Put(reset,0,-2);Put(reset,4,6);
                        queue.Enqueue(reset);
                    }
                    Schedule();return;
                }
                queue.Enqueue((byte[])record.Clone());Schedule();
            }
        }
        void Schedule()
        {
            if(sending) return;
            sending=true;ThreadPool.QueueUserWorkItem(_=>Drain());
        }
        static void Put(byte[] bytes,int at,int value)
        {
            for(int i=0;i<4;i++) bytes[at+i]=(byte)(value>>(8*i));
        }
        void Drain()
        {
            try
            {
                var packet=new byte[8+AudioBytes];
                for(;;)
                {
                    lock(Output)
                    {
                        // Take the next record only when the writer is available.
                        // Focus loss can then discard stale reports waiting behind an ACK.
                        byte[] item;
                        int epoch;
                        lock(gate)
                        {
                            if(closed || (!notify && queue.Count==0)) {sending=false;return;}
                            item=notify?null:queue.Dequeue();notify=false;epoch=generation;
                        }
                        if(closed) return;
                        if(hosting && item==null)
                        {
                            Put(packet,4,-2);Put(packet,8,flags);
                            stream.Write(packet,0,12);
                        }
                        else if(!paused && epoch==Volatile.Read(ref generation))
                        {
                            if(hosting && (flags&Audio)!=0)
                            {
                                Put(packet,4,AudioBytes);
                                Buffer.BlockCopy(item,0,packet,8,AudioBytes);
                                stream.Write(packet,0,packet.Length);
                            }
                            if(!hosting && (flags&RecordType(item))!=0) stream.Write(item,0,16);
                        }
                    }
                }
            }
            catch(Exception) {if(!closed) owner.Dispose();}
        }
        public void Auxiliary(int count)
        {
            if(hosting) throw new InvalidDataException();
            if(count==-2)
            {
                int next=BitConverter.ToInt32(LanWire.Read(stream,4),0);
                if((next&~flags)!=0 || (next&Runs)!=(flags&Runs)) throw new InvalidDataException("串流权限异常");
                lock(gate)
                {
                    flags=next;
                    if((flags&(Input|Pad))==0) queue.Clear();
#if !LAN_CHECKS
                    if((flags&Audio)==0 && player!=null) player.Clear();
#endif
                }
                owner.Changed(flags);
                return;
            }
            if(count!=AudioBytes || (flags&Audio)==0) throw new InvalidDataException("串流声音格式异常");
            var sound=LanWire.Read(stream,count);
            lock(gate)
            {
                if(closed || paused || muted) return;
#if LAN_CHECKS
                if(owner.TestSound!=null) owner.TestSound(sound);
#else
                try
                {
                    if(player==null) player=new LanAudioPlayer(message=>{outputFailed=true;muted=true;owner.Problem("播放失败  "+message);});
                    player.Push(sound);
                }
                catch(Exception) {outputFailed=true;muted=true;owner.Problem("无法播放系统声音");}
#endif
            }
        }
        public void Dispose()
        {
            lock(gate)
            {
                if(closed) return;
                closed=true;generation++;queue.Clear();
                StopSource();
                if(hosting && (flags&Input)!=0) ReleaseInput(true);
                ClosePad();
#if !LAN_CHECKS
                if(player!=null) {player.Dispose();player=null;}
#endif
            }
        }
    }
}
