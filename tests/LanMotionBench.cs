#if !LAN_CHECKS
#error The motion benchmark must use the synthetic loopback transport.
#endif
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Threading;
using WaterTubeDesktop;

internal sealed class LanMotionBench
{
    const int Phases=8;
    static readonly long Hertz=Stopwatch.Frequency;
    readonly LanOptions options;
    readonly int warmup,seconds;
    readonly int[] perSecond;
    readonly List<long> gaps;
    readonly string name;
    long origin,previous,bytes;
    int jpeg,runs,full,frames;
    volatile bool done;

    static int Setting(string key,int fallback,int minimum,int maximum)
    {
        string value=Environment.GetEnvironmentVariable("WT_LAN_BENCH_"+key);
        if(String.IsNullOrWhiteSpace(value)) return fallback;
        int result;
        if(!Int32.TryParse(value,out result) || result<minimum || result>maximum)
            throw new ArgumentException("WT_LAN_BENCH_"+key+" must be in "+minimum+".."+maximum);
        return result;
    }
    LanMotionBench(string scene)
    {
        name=scene;
        int h=Setting("HEIGHT",1080,720,2160);
        if(h!=720 && h!=1080 && h!=1440 && h!=2160)
            throw new ArgumentException("Select 720, 1080, 1440 or 2160 for WT_LAN_BENCH_HEIGHT");
        int fps=Setting("FPS",120,15,240),quality=Setting("QUALITY",80,40,96);
        options=new LanOptions(new Rectangle(0,0,h*16/9,h),0,fps,quality);
        warmup=Setting("WARMUP",2,1,30);
        seconds=Setting("SECONDS",10,1,300);
        perSecond=new int[seconds];
        gaps=new List<long>(fps*seconds+128);
    }

    // Scrolling layers of flat sky, city, platforms and foreground. Fixed
    // integer spacing makes the wrap from the last phase seamless.
    static void Scroll(Bitmap picture,int phase)
    {
        int w=picture.Width,h=picture.Height,span=w/8;
        using(var g=Graphics.FromImage(picture))
        {
            g.Clear(Color.LightSkyBlue);
            for(int x=-phase*span/8;x<w;x+=span)
            {
                g.FillRectangle(Brushes.AliceBlue,x,h/16,span/2,h/12);
                g.FillRectangle(Brushes.AliceBlue,x+span/8,h/32,span/4,h/16);
                g.FillRectangle(Brushes.SteelBlue,x,h/5,span*3/4,h*3/5);
                g.FillRectangle(Brushes.CadetBlue,x+span*3/4,h/3,span/4,h/2);
                for(int y=h/4;y<h/2;y+=h/12)
                    g.FillRectangle(Brushes.LightBlue,x+span/8,y,span/4,h/24);
            }
            for(int x=-phase*span/4;x<w;x+=span)
            {
                g.FillRectangle(Brushes.MidnightBlue,x,h/2,span*2/3,h/2);
                g.FillRectangle(Brushes.DarkSlateBlue,x+span*2/3,h*5/8,span,h/2);
                g.FillRectangle(Brushes.Gold,x+span/8,h*9/16,span/4,h/8);
                g.FillRectangle(Brushes.SeaGreen,x,h*3/4,span,h/4+1);
                g.FillRectangle(Brushes.PaleGreen,x,h*3/4,span*7/8,h/24);
                g.FillRectangle(Brushes.DarkGreen,x+span/3,h*5/6,span/4,h/6+1);
            }
            g.FillRectangle(Brushes.OrangeRed,w/4,h*3/4-h/8,h/14,h/8);
        }
    }

    // A perspective tunnel with textured floor and ceiling. Shift texture
    // depth for every phase, using a reproducible grain pattern rather than
    // generating random pixels on the timed path.
    static void Texture(Bitmap picture,int phase)
    {
        int w=picture.Width,h=picture.Height;
        int[] tile=new int[256*256],line=new int[w];
        uint seed=0x186a11u;
        for(int i=0;i<tile.Length;i++)
        {
            seed^=seed<<13;seed^=seed>>17;seed^=seed<<5;
            int u=i&255,v=i>>8;
            int tone=((u^v)&64)==0 ? 32 : 68;
            tile[i]=tone+(int)(seed&31)+(u%64<3 || v%64<3 ? 44 : 0);
        }
        var rect=new Rectangle(0,0,w,h);
        var pixels=picture.LockBits(rect,ImageLockMode.WriteOnly,PixelFormat.Format32bppRgb);
        try
        {
            for(int y=0;y<h;y++)
            {
                int d=Math.Abs(y-h/2)+1,scale=Math.Min(1941,h*128/d);
                int v=(h*193/d+phase*32)&255;
                int tint=y<h/2 ? 0x101d46 : 0x3d2010;
                int light=d*48/h;
                for(int x=0;x<w;x++)
                {
                    int u=((x-w/2)*scale>>8)&255;
                    int value=tile[(v<<8)+u]+light;
                    line[x]=unchecked((int)0xff000000)+tint+value*0x010101;
                }
                Marshal.Copy(line,0,IntPtr.Add(pixels.Scan0,y*pixels.Stride),w);
            }
        }
        finally {picture.UnlockBits(pixels);}
    }

    // Called only by the receiver, after a successful full decode. Keep this
    // callback free from console IO, locks and per-frame allocations.
    void Decoded(byte[] data,int length)
    {
        long stamp=Stopwatch.GetTimestamp();
        if(done) return;
        if(origin==0) origin=stamp+warmup*Hertz;
        if(stamp<origin) return;
        int second=(int)((stamp-origin)/Hertz);
        if(second>=seconds) {done=true;return;}
        if(previous!=0) gaps.Add(stamp-previous);
        previous=stamp;
        perSecond[second]++;frames++;bytes+=length;
        int offset=1,rows=0;
        for(int i=0;i<data[0];i++)
        {
            rows+=BitConverter.ToUInt16(data,offset+2);
            int size=BitConverter.ToInt32(data,offset+4);
            if(size<0) runs++;else jpeg++;
            offset+=8+Math.Abs(size);
        }
        if(rows==options.Height) full++;
        if(offset!=length) throw new InvalidOperationException("Unexpected patch layout");
    }
    void Report()
    {
        if(gaps.Count==0 || (name=="scroll" && runs==0) ||
            (name=="texture" && (jpeg==0 || runs!=0 || full!=frames)))
            throw new InvalidOperationException("Insufficient samples or unexpected encoding path for "+name);
        var sorted=(int[])perSecond.Clone();
        Array.Sort(sorted);gaps.Sort();
        double median=(sorted[(seconds-1)/2]+sorted[seconds/2])*.5;
        double p95=gaps[(int)Math.Ceiling(gaps.Count*.95)-1]*1000.0/Hertz;
        double longest=gaps[gaps.Count-1]*1000.0/Hertz;
        Console.WriteLine("[{0}] decoded per second = [{1}]",name,String.Join(",",perSecond));
        Console.WriteLine("[{0}] frames={1}, min={2}, median={3:F1}, mean={4:F2} FPS, p95 gap={5:F2} ms, max gap={6:F2} ms",
            name,frames,sorted[0],median,(double)frames/seconds,p95,longest);
        Console.WriteLine("[{0}] video={1:F2} Mbps ({2} bytes), full frames={3}, JPEG strips={4}, run strips={5}",
            name,bytes*8e-6/seconds,bytes,full,jpeg,runs);
    }

    void Run()
    {
        var adapters=LanInterface.Available();
        if(adapters.Count!=1 || !IPAddress.Loopback.Equals(adapters[0].Address))
            throw new InvalidOperationException("IPv4 loopback is required");
        Console.WriteLine("[{0}] {1}x{2}, target {3} FPS, initial Q{4}, warmup {5}s, measure {6}s",
            name,options.Width,options.Height,options.Fps,options.Quality,warmup,seconds);
        var images=new Bitmap[Phases];
        int index=0;
        string hostEnd=null,viewerEnd=null;
        var host=new LanStream();
        var viewer=new LanStream();
        bool started=false;
        try
        {
            for(int i=0;i<images.Length;i++)
            {
                images[i]=new Bitmap(options.Width,options.Height,PixelFormat.Format32bppRgb);
                if(name=="scroll") Scroll(images[i],i);else Texture(images[i],i);
            }
            host.Synthetic=()=>images[index++%images.Length];
            host.OnInvite=code=>{
                var invite=new LanInvite(code);
                if(invite.Legacy || !IPAddress.Loopback.Equals(invite.EndPoint.Address))
                    throw new InvalidOperationException("Invalid WTL2 fixture");
                viewer.Join(code);
            };
            host.OnRequest=peer=>host.Decide(peer==IPAddress.Loopback.ToString(),false,false);
            host.OnStreaming=()=>{
                if(host.Granted!=LanMedia.Runs) throw new InvalidOperationException("Unexpected host permissions");
            };
            host.OnStats=viewer.OnStats=message=>{};
            host.OnEnd=message=>Volatile.Write(ref hostEnd,message);
            viewer.OnEnd=message=>Volatile.Write(ref viewerEnd,message);
            viewer.OnNote=note=>{};
            viewer.OnFrame=frame=>{};
            viewer.OnBlank=()=>{throw new InvalidOperationException("Unexpected pause");};
            viewer.TestDecoded=Decoded;
            host.Host(adapters[0],options);
            started=true;
            var timeout=Stopwatch.StartNew();
            while(!done)
            {
                if(Volatile.Read(ref hostEnd)!=null || Volatile.Read(ref viewerEnd)!=null)
                    throw new InvalidOperationException("Stream ended early. "+hostEnd+" "+viewerEnd);
                if(timeout.Elapsed.TotalSeconds>seconds+warmup+45) throw new TimeoutException(name);
                Thread.Sleep(15);
            }
            if(viewer.Granted!=LanMedia.Runs) throw new InvalidOperationException("Unexpected permissions");
        }
        finally
        {
            viewer.Dispose();host.Dispose();
            // No bitmap can be disposed until the encoder has stopped.
            if(!started || SpinWait.SpinUntil(()=>Volatile.Read(ref hostEnd)!=null,10000))
                foreach(var image in images) if(image!=null) image.Dispose();
            else throw new TimeoutException("Encoder did not stop");
        }
        Report();
    }

    public static int Main()
    {
        Thread.CurrentThread.CurrentCulture=CultureInfo.InvariantCulture;
        try
        {
            string scene=(Environment.GetEnvironmentVariable("WT_LAN_BENCH_SCENE")??"all").ToLowerInvariant();
            if(scene!="all" && scene!="scroll" && scene!="texture")
                throw new ArgumentException("WT_LAN_BENCH_SCENE must be all, scroll or texture");
            Console.WriteLine("Synthetic WTL2 encode + TLS loopback + decode. Excludes physical capture, network, presentation, audio and input.");
            if(scene!="texture") new LanMotionBench("scroll").Run();
            if(scene!="scroll") new LanMotionBench("texture").Run();
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
