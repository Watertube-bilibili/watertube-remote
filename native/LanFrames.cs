using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace WaterTubeDesktop
{
    // A WTL frame describes only the horizontal bands that changed. Positions
    // are absolute; patches never reference another monitor or a previous call.
    internal sealed class LanFrames : IDisposable
    {
        internal const int MaxBytes=20*1024*1024;
        internal const int MaxBands=8;
        const int RowGroup=16;
        readonly int width,height,bandHeight;
        readonly Band[] bands;
        readonly MemoryStream packet=new MemoryStream(256*1024);
        readonly BinaryWriter writer;
        readonly ImageCodecInfo jpeg;
        readonly bool allowRuns;
        IntPtr previous;
        bool first=true;
        int quality;
        BitmapData input;
        readonly Action<int> process;

        [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int memcmp(IntPtr left,IntPtr right,UIntPtr count);
        [DllImport("kernel32.dll",EntryPoint="RtlMoveMemory")]
        static extern void Copy(IntPtr destination,IntPtr source,UIntPtr count);

        internal static bool ValidSize(int w,int h)
        {
            return w>=64 && h>=64 && w<=5120 && h<=4320 && (long)w*h<=4096*2160;
        }

        sealed class Band : IDisposable
        {
            public int Y,Rows;
            public readonly LanRuns Runs=new LanRuns();
            public bool Packed;
            public readonly MemoryStream Bytes=new MemoryStream(65536);
            public readonly EncoderParameters Options=new EncoderParameters(1);
            int quality;
            public void SetQuality(int q)
            {
                if(q==quality) return;
                if(Options.Param[0]!=null) Options.Param[0].Dispose();
                Options.Param[0]=new EncoderParameter(Encoder.Quality,(long)q);
                quality=q;
            }
            public void Dispose() { Options.Dispose();Bytes.Dispose(); }
        }

        public LanFrames(int w,int h,bool fast=false)
        {
            allowRuns=fast;
            if(!ValidSize(w,h)) throw new ArgumentOutOfRangeException("size");
            width=w;height=h;
            jpeg=Array.Find(ImageCodecInfo.GetImageEncoders(),codec=>codec.FormatID==ImageFormat.Jpeg.Guid);
            if(jpeg==null) throw new InvalidOperationException("Windows 图像编码组件不可用");
            int count=Math.Min(MaxBands,Math.Min(Math.Max(1,h/128),Math.Max(1,Environment.ProcessorCount-1)));
            bandHeight=((h+count*RowGroup-1)/(count*RowGroup))*RowGroup;
            bands=new Band[(h+bandHeight-1)/bandHeight];
            for(int i=0;i<bands.Length;i++) bands[i]=new Band();
            writer=new BinaryWriter(packet);
            process=Compress;
            previous=Marshal.AllocHGlobal(checked(w*h*4));
        }

        bool Equal(int y,int rows)
        {
            int offset=y*width*4;
            return memcmp(IntPtr.Add(input.Scan0,offset),IntPtr.Add(previous,offset),(UIntPtr)(uint)(rows*width*4))==0;
        }

        void Compress(int i)
        {
            var b=bands[i];
            int top=i*bandHeight,end=Math.Min(top+bandHeight,height);
            b.Rows=0;
            if(!first)
            {
                if(Equal(top,end-top)) return;
                // Keep patch boundaries on JPEG block rows. Trimming an idle
                // top and bottom reduces cursor traffic even on wide screens.
                while(top+RowGroup<end && Equal(top,RowGroup)) top+=RowGroup;
                while(end-RowGroup>top && Equal(end-RowGroup,RowGroup)) end-=RowGroup;
            }
            int offset=top*width*4,rows=end-top;
            IntPtr source=IntPtr.Add(input.Scan0,offset);
            b.Bytes.SetLength(0);
            b.Packed=allowRuns && b.Runs.TryEncode(source,width,rows,b.Bytes);
            if(!b.Packed)
            {
                b.SetQuality(quality);
                using(var strip=new Bitmap(width,rows,width*4,PixelFormat.Format32bppRgb,source))
                    strip.Save(b.Bytes,jpeg,b.Options);
            }
            Copy(IntPtr.Add(previous,offset),source,(UIntPtr)(uint)(rows*width*4));
            b.Y=top;b.Rows=rows;
        }

        public void Reset() {first=true;}

        // The returned packet is borrowed until the next Encode. A null packet
        // means the desktop is unchanged and consumes no frame or ACK credit.
        public MemoryStream Encode(Bitmap source,int q)
        {
            if(previous==IntPtr.Zero) throw new ObjectDisposedException("LanFrames");
            if(source.Width!=width || source.Height!=height) throw new InvalidDataException("采集尺寸已改变");
            quality=Math.Max(35,Math.Min(96,q));
            input=source.LockBits(new Rectangle(0,0,width,height),ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
            try
            {
                if(input.Stride!=width*4) throw new InvalidDataException("无法读取图像行");
                if(bands.Length==1) Compress(0); else Parallel.For(0,bands.Length,process);
            }
            finally {source.UnlockBits(input);input=null;}
            first=false;
            int n=0;
            foreach(var b in bands) if(b.Rows>0) n++;
            if(n==0) return null;
            packet.SetLength(0);
            writer.Write((byte)n);
            foreach(var b in bands)
            {
                if(b.Rows==0) continue;
                writer.Write((ushort)b.Y);writer.Write((ushort)b.Rows);
                writer.Write((int)b.Bytes.Length*(b.Packed?-1:1));
                writer.Write(b.Bytes.GetBuffer(),0,(int)b.Bytes.Length);
            }
            if(packet.Length>MaxBytes) throw new InvalidDataException("单帧过大，请降低分辨率");
            return packet;
        }

        // Only the baseline JPEG layout emitted by the Windows encoder is
        // accepted. Inspect its dimensions before asking GDI+ to allocate.
        internal static bool CheckJpeg(byte[] bytes,int start,int size,int width,int height)
        {
            if(size<16 || start<0 || size>bytes.Length-start) return false;
            int stop=start+size;
            if(bytes[start]!=255 || bytes[start+1]!=216 || bytes[stop-2]!=255 || bytes[stop-1]!=217) return false;
            bool dimensions=false;
            for(int at=start+2;at<=stop-4;)
            {
                if(bytes[at]!=255) return false;
                int marker=bytes[at+1],length=(bytes[at+2]<<8)|bytes[at+3];
                if(length<2 || length>stop-at-2) return false;
                if(marker==0xda) return dimensions;
                if(marker==0xc0)
                {
                    if(dimensions || length<11 || bytes[at+4]!=8 || ((bytes[at+5]<<8)|bytes[at+6])!=height ||
                        ((bytes[at+7]<<8)|bytes[at+8])!=width) return false;
                    dimensions=true;
                }
                else if(marker!=0xdb && marker!=0xc4 && marker!=0xdd && !(marker>=0xe0 && marker<=0xef)) return false;
                at+=length+2;
            }
            return false;
        }

        public void Dispose()
        {
            if(previous==IntPtr.Zero) return;
            Marshal.FreeHGlobal(previous);previous=IntPtr.Zero;
            foreach(var b in bands) b.Dispose();
            writer.Dispose();
        }
    }

    // A single persistent canvas keeps partial updates valid. Decode outside
    // the paint lock, then publish the entire frame as one unit.
    internal sealed class LanCanvas : IDisposable
    {
        sealed class Patch
        {
            public int Offset,Size,Y,H;
            public bool Packed;
            public readonly LanRuns Runs=new LanRuns();
            public Bitmap Decoded;
            public MemoryStream Bytes;
            public void Release()
            {
                if(Decoded!=null) Decoded.Dispose();
                if(Bytes!=null) Bytes.Dispose();
                Decoded=null;Bytes=null;
            }
        }

        Bitmap staging;
        readonly object decoding=new object();
        IntPtr scratchAddress;
        [DllImport("kernel32.dll",EntryPoint="RtlMoveMemory")]
        static extern void Copy(IntPtr destination,IntPtr source,UIntPtr count);
        readonly Patch[] patches=new Patch[LanFrames.MaxBands];
        readonly Action<int> decode;
        readonly object gate=new object();
        Bitmap surface;
        readonly int width,height;
        byte[] source;
        bool ready,closed;

        readonly bool allowRuns;
        public int Width {get{return width;}}
        public int Height {get{return height;}}
        public LanCanvas(int w,int h,bool fast=false)
        {
            allowRuns=fast;
            if(!LanFrames.ValidSize(w,h)) throw new InvalidDataException("无效画面尺寸");
            width=w;height=h;
            surface=new Bitmap(w,h,PixelFormat.Format32bppRgb);
            for(int i=0;i<patches.Length;i++) patches[i]=new Patch();
            decode=Decode;
            staging=new Bitmap(w,h,PixelFormat.Format32bppRgb);
        }

        // Use the Windows inbox JPEG component directly after validating
        // the baseline header. Decode to the final rows of the staging buffer.
        static class Wic
        {
            [ComImport,Guid("9EDDE9E7-8DEE-47EA-99DF-E6FAF2ED44BF"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface IDecoder
            {
                void QueryCapability(IntPtr stream,out uint capabilities);
                void Initialize(IntPtr stream,uint cache);
                void GetContainerFormat(out Guid format);
                void GetDecoderInfo(out IntPtr info);
                void CopyPalette(IntPtr palette);
                void GetMetadataQueryReader(out IntPtr reader);
                void GetPreview(out IntPtr source);
                void GetColorContexts(uint count,IntPtr contexts,out uint actual);
                void GetThumbnail(out IntPtr source);
                void GetFrameCount(out uint count);
                void GetFrame(uint index,out IntPtr frame);
            }

            [ComImport,Guid("00000120-A8F2-4877-BA0A-FD2B6645FB94"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
            interface ISource
            {
                void GetSize(out int width,out int height);
                void GetPixelFormat(out Guid format);
                void GetResolution(out double x,out double y);
                void CopyPalette(IntPtr palette);
                void CopyPixels(IntPtr rect,int stride,int size,IntPtr dest);
            }

            static readonly Type decoder=Type.GetTypeFromCLSID(new Guid("9456A480-E88B-43EA-9E73-0B2D9B71B1CA"),true);
            static readonly Guid bgr=new Guid("6fddc324-4e03-4bfe-b185-3d77768dc90e");
            [DllImport("shlwapi.dll",ExactSpelling=true)]
            static extern IntPtr SHCreateMemStream(IntPtr data,int length);
            [DllImport("windowscodecs.dll",ExactSpelling=true,PreserveSig=false)]
            static extern void WICConvertBitmapSource(ref Guid format,IntPtr source,out ISource result);

            public static void Read(byte[] input,int offset,int size,IntPtr output,int width,int height)
            {
                var pin=GCHandle.Alloc(input,GCHandleType.Pinned);
                IntPtr stream=IntPtr.Zero,frame=IntPtr.Zero;
                IDecoder codec=null;
                ISource converted=null;
                try
                {
                    stream=SHCreateMemStream(IntPtr.Add(pin.AddrOfPinnedObject(),offset),size);
                    if(stream==IntPtr.Zero) throw new OutOfMemoryException();
                    codec=(IDecoder)Activator.CreateInstance(decoder);
                    codec.Initialize(stream,0);
                    codec.GetFrame(0,out frame);
                    var fmt=bgr;
                    WICConvertBitmapSource(ref fmt,frame,out converted);
                    int w,h;
                    converted.GetSize(out w,out h);
                    if(w!=width || h!=height) throw new InvalidDataException("图像尺寸不符");
                    converted.CopyPixels(IntPtr.Zero,4*w,4*w*h,output);
                }
                finally
                {
                    if(converted!=null) Marshal.ReleaseComObject(converted);
                    if(frame!=IntPtr.Zero) Marshal.Release(frame);
                    if(codec!=null) Marshal.ReleaseComObject(codec);
                    if(stream!=IntPtr.Zero) Marshal.Release(stream);
                    pin.Free();
                }
            }
        }

        volatile bool useGdi;
        void Decode(int i)
        {
            var p=patches[i];
            var dest=IntPtr.Add(scratchAddress,p.Y*width*4);
            if(p.Packed)
            {
                p.Runs.Decode(source,p.Offset,p.Size,dest,width,p.H);
                return;
            }
            if(!useGdi)
            {
                try
                {
                    Wic.Read(source,p.Offset,p.Size,dest,width,p.H);
                    return;
                }
                catch(COMException) {useGdi=true;}
                catch(DllNotFoundException) {useGdi=true;}
                catch(EntryPointNotFoundException) {useGdi=true;}
                catch(InvalidCastException) {useGdi=true;}
            }
            p.Bytes=new MemoryStream(source,p.Offset,p.Size,false);
            p.Decoded=new Bitmap(p.Bytes,false);
            if(p.Decoded.Width!=width || p.Decoded.Height!=p.H) throw new InvalidDataException("图像尺寸不符");
            var block=new BitmapData {Width=width,Height=p.H,Stride=width*4,PixelFormat=PixelFormat.Format32bppRgb,Scan0=dest};
            p.Decoded.LockBits(new Rectangle(0,0,width,p.H),ImageLockMode.ReadOnly|ImageLockMode.UserInputBuffer,
                PixelFormat.Format32bppRgb,block);
            bool correct=block.Scan0==dest && block.Stride==width*4;
            p.Decoded.UnlockBits(block);
            if(!correct) throw new InvalidDataException("像素缓冲区异常");
        }

        public void Apply(byte[] payload,int size)
        {
            lock(decoding) {if(!closed) ApplyCore(payload,size);}
        }

        void ApplyCore(byte[] payload,int size)
        {
            if(size<1 || size>LanFrames.MaxBytes || size>payload.Length || payload[0]==0 || payload[0]>patches.Length)
                throw new InvalidDataException("无效画面");
            int count=payload[0],next=0,offset=1,totalRows=0;
            for(int i=0;i<count;i++)
            {
                var p=patches[i];
                if(size-offset<8) throw new InvalidDataException("画面分区不完整");
                p.Y=BitConverter.ToUInt16(payload,offset);p.H=BitConverter.ToUInt16(payload,offset+2);
                p.Size=BitConverter.ToInt32(payload,offset+4);p.Offset=offset+=8;
                p.Packed=allowRuns && p.Size<0;
                if(p.Packed)
                {
                    if(p.Size==int.MinValue) throw new InvalidDataException();
                    p.Size=-p.Size;
                }
                if(p.Y<next || (!ready && p.Y!=next) || p.H<1 || p.Y+p.H>height || p.Size<1 ||
                    p.Size>size-offset || (!p.Packed && !LanFrames.CheckJpeg(payload,offset,p.Size,width,p.H)))
                    throw new InvalidDataException("画面分区无效");
                offset+=p.Size;next=p.Y+p.H;totalRows+=p.H;
            }
            if(offset!=size || (!ready && next!=height)) throw new InvalidDataException("首帧或帧长不完整");
            // Each validated, non-overlapping patch decodes into its own
            // rows. Publish only once all rows have decoded successfully.
            source=payload;
            var bounds=new Rectangle(0,0,width,height);
            var target=staging.LockBits(bounds,ImageLockMode.ReadWrite,PixelFormat.Format32bppRgb);
            try
            {
                if(target.Stride!=width*4) throw new InvalidDataException("暂存画布宽度异常");
                scratchAddress=target.Scan0;
                if(count==1) Decode(0);
                else try {Parallel.For(0,count,decode);}
                catch(AggregateException e) {throw new InvalidDataException("画面解码失败",e);}
                if(totalRows!=height)
                {
                    lock(gate)
                    {
                        var data=surface.LockBits(bounds,ImageLockMode.ReadWrite,PixelFormat.Format32bppRgb);
                        try
                        {
                            if(data.Stride!=width*4) throw new InvalidDataException("画布宽度异常");
                            for(int i=0;i<count;i++)
                            {
                                var p=patches[i];
                                int at=p.Y*width*4;
                                Copy(IntPtr.Add(data.Scan0,at),IntPtr.Add(scratchAddress,at),(UIntPtr)(uint)(p.H*width*4));
                            }
                        }
                        finally {surface.UnlockBits(data);}
                    }
                }
            }
            finally
            {
                scratchAddress=IntPtr.Zero;
                staging.UnlockBits(target);
                source=null;
                for(int i=0;i<count;i++) patches[i].Release();
            }
            // A complete frame is ready to display, no second 8 MiB copy.
            if(totalRows==height) lock(gate)
            {
                var old=surface;surface=staging;staging=old;ready=true;
            }
        }

        public void Blank()
        {
            lock(decoding) lock(gate)
            {
                ready=false;
                if(!closed) using(var g=Graphics.FromImage(surface)) g.Clear(Color.Black);
            }
        }

        public void Draw(Graphics g,Rectangle area)
        {
            lock(gate)
            {
                if(!ready || closed || area.Width<1 || area.Height<1) return;
                double fit=Math.Min((double)area.Width/width,(double)area.Height/height);
                int w=Math.Max(1,(int)(width*fit)),h=Math.Max(1,(int)(height*fit));
                int left=area.X+(area.Width-w)/2,top=area.Y+(area.Height-h)/2;
                if(w==width && h==height) g.DrawImageUnscaled(surface,left,top);
                else g.DrawImage(surface,new Rectangle(left,top,w,h));
            }
        }

        public void Dispose() {lock(decoding) lock(gate) {if(!closed) {surface.Dispose();staging.Dispose();} closed=true;}}
    }
}
