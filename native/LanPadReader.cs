using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace WaterTubeDesktop
{
    // A receiver can forward one local XInput controller while the picture has focus.
    internal sealed class LanPadReader : IDisposable
    {
        readonly Action<byte[]> send;
        readonly Action reset;
        readonly object gate=new object();
        readonly byte[] sample=new byte[16];
        readonly Timer poll;
        bool active,held;
        int slot=-1,lastPacket,lastSent;

        internal LanPadReader(Action<byte[]> send,Action reset)
        {
            this.send=send;this.reset=reset;
            poll=new Timer(Tick,null,Timeout.Infinite,Timeout.Infinite);
        }
        internal void Enable(bool value)
        {
            lock(gate)
            {
                if(active==value) return;
                active=value;
                poll.Change(active?0:Timeout.Infinite,Timeout.Infinite);
                if(!active) Reset();
            }
        }
        void Reset()
        {
            if(slot>=0) reset();
            held=false;slot=-1;
        }

#if LAN_CHECKS
        internal Func<int,byte[],int> Read=(index,buffer)=>1;
#else
        [DllImport("xinput1_4.dll",EntryPoint="XInputGetState")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int Read(int index,[Out] byte[] buffer);
#endif
        // Ignore small resting stick offsets. Leave both trigger bytes untouched.
        static void Center(byte[] data,int offset)
        {
            long x=BitConverter.ToInt16(data,offset),y=BitConverter.ToInt16(data,offset+2);
            if(x*x+y*y<4096*4096) Array.Clear(data,offset,4);
        }
        void Tick(object unused)
        {
            lock(gate)
            {
                if(!active) return;
                try
                {
                    if(slot>=0)
                    {
                        if(Read(slot,sample)!=0) {Reset();return;}
                    }
                    else
                    {
                        for(int i=0;i<4;i++)
                            if(Read(i,sample)==0) {slot=i;break;}
                        if(slot<0) return;
                    }
                    int packet=BitConverter.ToInt32(sample,0),now=Environment.TickCount;
                    if(held && packet==lastPacket && unchecked(now-lastSent)<150) return;
                    sample[5]&=0xf3; // skip undefined button bits
                    Center(sample,8);Center(sample,12);
                    bool pressed=BitConverter.ToInt32(sample,4)!=0 || BitConverter.ToInt64(sample,8)!=0;
                    if(pressed || held)
                    {
                        Buffer.BlockCopy(LanMedia.Neutral,0,sample,0,4);
                        send(sample);
                        lastSent=now;lastPacket=packet;
                    }
                    held=pressed;
                }
                catch(DllNotFoundException) {Reset();}
                catch(EntryPointNotFoundException) {Reset();}
                finally {poll.Change(slot<0?650:8,Timeout.Infinite);}
            }
        }
        public void Dispose()
        {
            Enable(false);
            poll.Dispose();
        }
    }
}
