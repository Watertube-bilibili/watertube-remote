#if !LAN_CHECKS
#error Requires loopback-only, synthetic build.
#endif
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Threading;
using WaterTubeDesktop;

// This fixture links neither the desktop capture engine nor the input/loopback drivers.
internal static class AndroidStreamHost
{
    static void Wait(ManualResetEventSlim ev,string name)
    {
        if(!ev.Wait(25000)) throw new TimeoutException(name);
    }

    static int Main(string[] args)
    {
        try
        {
            var adapters=LanInterface.Available();
            if(adapters.Count!=1 || !adapters[0].Address.Equals(IPAddress.Loopback)) return 2;
            using(var link=new LanStream())
            using(var solid=new Bitmap(320,240,PixelFormat.Format32bppRgb))
            using(var busy=new Bitmap(320,240,PixelFormat.Format32bppRgb))
            {
                using(var g=Graphics.FromImage(solid)) g.Clear(Color.FromArgb(240,63,25));
                using(var g=Graphics.FromImage(busy))
                {
                    g.Clear(Color.MidnightBlue);
                    for(int x=0;x<320;x+=2) g.DrawLine(Pens.Yellow,x,0,x,239);
                }
                bool pad=args.Length==1 && args[0]=="3";
                int captures=0,mask=0;
                var controls=new ManualResetEventSlim();
                var resume=new ManualResetEventSlim();
                var end=new ManualResetEventSlim();
                link.OnInvite=code=>{ Console.WriteLine(code);Console.Out.Flush(); };
                link.OnRequest=address=>link.Decide(address=="127.0.0.1" && captures==0 && link.Requested==(pad?15:7),true,true,pad);
                link.OnEnd=_=>end.Set();
                link.OnFrame=_=>{};link.OnBlank=()=>{};link.OnStreaming=()=>{};
                link.OnNote=_=>{};link.OnStats=_=>{};
                link.Synthetic=()=>Interlocked.Increment(ref captures)%2==1?solid:busy;
                link.TestInput=bytes=>{
                    int op=BitConverter.ToInt32(bytes,4),a=BitConverter.ToInt32(bytes,8),b=BitConverter.ToInt32(bytes,12);
                    if(BitConverter.ToInt32(bytes,0)==-3)
                    {
                        if(!pad) throw new Exception("Unexpected controller");
                        if(op==0x40801000 && a==unchecked((int)0x80007fff) && b==-1) mask|=128;
                        if(op==unchecked((int)0xff000000) && (mask&128)!=0) mask|=256;
                        if((op|a|b)==0 && (mask&256)!=0) mask|=512;
                    }
                    else
                    {
                        if(op==1 && a=='W') mask|=b==1?1:2;
                        if(op==2 && a==32768 && b==40960) mask|=4;
                        if(op==3 && a==10 && b==-7) mask|=8;
                        if(op==4 && a==1) mask|=b==1?16:32;
                        if(op==5 && a==-120 && b==0) mask|=64;
                        if(op==1 && a=='S' && b==1) resume.Set();
                    }
                    if(mask==(pad?1023:127)) controls.Set();
                };
                link.Host(adapters[0],new LanOptions(new Rectangle(0,0,320,240),0,30,80),pad);
                int attempts=0;
                while(!controls.Wait(25))
                {
                    if(attempts++>1200 || end.IsSet) throw new Exception("No approved input");
                    var packet=new byte[1920];
                    packet[0]=77;packet[1919]=99;
                    link.SendTestAudio(packet);
                }
                link.SetPaused(true);
                Thread.Sleep(350);
                link.SetPaused(false);
                Wait(resume,"resume");
                link.Revoke(3|LanMedia.Pad);
                Wait(end,"finish");
            }
            return 0;
        }
        catch(Exception e) {Console.Error.WriteLine(e.Message);return 1;}
    }
}
