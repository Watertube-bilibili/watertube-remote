using System;
using System.IO;
using System.Runtime.InteropServices;

namespace WaterTubeDesktop
{
    // Lossless BGR runs for low-complexity strips. If the run budget is
    // exceeded we immediately fall back to the platform JPEG encoder.
    internal sealed class LanRuns
    {
        int[] line;
        byte[] encoded;
        [DllImport("msvcrt.dll",CallingConvention=CallingConvention.Cdecl)]
        static extern int memcmp(IntPtr left,IntPtr right,UIntPtr count);
        [DllImport("kernel32.dll",EntryPoint="RtlMoveMemory")]
        static extern void Copy(IntPtr destination,IntPtr source,UIntPtr count);

        public bool TryEncode(IntPtr source,int width,int rows,MemoryStream output)
        {
            if(line==null || line.Length<width) line=new int[width];
            int stride=width*4,limit=Math.Max(1024,width*rows/10);
            if(encoded==null || encoded.Length<limit) encoded=new byte[limit];
            int at=0,repeat=-1;
            for(int y=0;y<rows;y++)
            {
                IntPtr row=IntPtr.Add(source,y*stride);
                if(y>0 && memcmp(row,IntPtr.Add(row,-stride),(UIntPtr)(uint)stride)==0)
                {
                    if(repeat<0)
                    {
                        if(at>limit-4) return false;
                        encoded[at++]=0;encoded[at++]=0;
                        repeat=at;encoded[at++]=1;encoded[at++]=0;
                    }
                    else if(++encoded[repeat]==0) encoded[repeat+1]++;
                    continue;
                }
                repeat=-1;
                if(at>limit-7) return false;
                Marshal.Copy(row,line,0,width);
                int start=at,n=0;at+=2;
                for(int x=0;x<width;)
                {
                    int begin=x,color=line[x++];
                    while(x<width && line[x]==color) x++;
                    if(++n>width/4 || at>limit-5) return false;
                    int run=x-begin;
                    encoded[at++]=(byte)run;encoded[at++]=(byte)(run>>8);
                    encoded[at++]=(byte)color;encoded[at++]=(byte)(color>>8);encoded[at++]=(byte)(color>>16);
                }
                encoded[start]=(byte)n;encoded[start+1]=(byte)(n>>8);
            }
            output.Write(encoded,0,at);return true;
        }

        public void Decode(byte[] source,int offset,int size,IntPtr dest,int width,int rows)
        {
            if(line==null || line.Length<width) line=new int[width];
            int end=offset+size,stride=width*4;
            for(int y=0;y<rows;)
            {
                if(end-offset<2) throw new InvalidDataException();
                int count=source[offset]|source[offset+1]<<8;offset+=2;
                if(count==0)
                {
                    if(y==0 || end-offset<2) throw new InvalidDataException();
                    int repeat=source[offset]|source[offset+1]<<8;offset+=2;
                    if(repeat<1 || repeat>rows-y) throw new InvalidDataException();
                    IntPtr prior=IntPtr.Add(dest,(y-1)*stride);
                    for(int j=0;j<repeat;j++,y++)
                        Copy(IntPtr.Add(dest,y*stride),prior,(UIntPtr)(uint)stride);
                    continue;
                }
                if(count>width || count*5>end-offset) throw new InvalidDataException();
                int x=0;
                for(int i=0;i<count;i++)
                {
                    int length=source[offset]|source[offset+1]<<8;
                    if(length==0 || length>width-x) throw new InvalidDataException();
                    int color=source[offset+2]|source[offset+3]<<8|source[offset+4]<<16|unchecked((int)0xff000000);
                    offset+=5;
                    int to=x+length;
                    while(x<to) line[x++]=color;
                }
                if(x!=width) throw new InvalidDataException();
                Marshal.Copy(line,0,IntPtr.Add(dest,y*stride),width);y++;
            }
            if(offset!=end) throw new InvalidDataException();
        }
    }
}
