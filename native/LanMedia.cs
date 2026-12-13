using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;

namespace WaterTubeDesktop
{
    // One instance per approved WTL2 connection. All auxiliary records share
    // the authenticated stream. No secondary ports or raw input channel.
    internal sealed class LanMedia : IDisposable
    {
        internal const int Audio=1,Input=2,Runs=4,Supported=7;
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
        internal void Pause(bool value)
        {
            lock(gate)
            {
                if(closed || paused==value) return;
                paused=value;ready=false;permitAfter=0;generation++;
                queue.Clear();
                if(value && hosting && (flags&Input)!=0) ReleaseInput(false);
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
                mask&=flags&(Audio|Input);
                if(closed || !hosting || (flags&mask)==0) return;
                flags&=~mask;
                if((mask&Audio)!=0)
                {
                    generation++;queue.Clear();StopSource();
                }
                if((mask&Input)!=0) ReleaseInput(true);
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
                if(closed || paused || !hosting || !ready || (flags&Input)==0) return;
#if LAN_CHECKS
                if(owner.TestInput!=null) owner.TestInput((byte[])record.Clone());
#else
                if(receiver!=null) receiver.Apply(record);
#endif
            }
        }
        internal void SendInput(byte[] record)
        {
            if(record==null || record.Length!=16 || BitConverter.ToInt32(record,0)!=-2) return;
            lock(gate)
            {
                if(closed || paused || hosting || (flags&Input)==0) return;
                if(BitConverter.ToInt32(record,4)==6)
                {
                    queue.Clear();generation++;
                }
                if(queue.Count>=128)
                {
                    // If the connection cannot keep up, drop stale commands
                    // and release everything instead of losing a key-up.
                    queue.Clear();generation++;
                    record=new byte[16];Put(record,0,-2);Put(record,4,6);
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
                    byte[] item;
                    int epoch;
                    lock(gate)
                    {
                        if(closed || (!notify && queue.Count==0)) {sending=false;return;}
                        item=notify?null:queue.Dequeue();notify=false;epoch=generation;
                    }
                    lock(Output)
                    {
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
                            if(!hosting && (flags&Input)!=0) stream.Write(item,0,16);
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
                    if((flags&Input)==0) queue.Clear();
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
#if !LAN_CHECKS
                if(player!=null) {player.Dispose();player=null;}
#endif
            }
        }
    }
}
