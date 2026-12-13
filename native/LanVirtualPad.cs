using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace WaterTubeDesktop
{
    // One approved stream owns one Xbox 360 target. No driver or client DLL
    // is distributed. Only the installed, signed system bus may be opened.
    internal sealed class LanVirtualPad : IDisposable
    {
        // Public device interface and request identifiers from the ViGEmBus
        // protocol (ViGEm/km/BusShared.h). Each buffer starts with its size.
        const int Attach=0x2AA004,Detach=0x2AA008,Version=0x2AA00C;
        const int Update=0x2AA808;
        readonly SafeFileHandle bus;
        readonly int[] report={20,0,0,0,0};
        LanVirtualPad(SafeFileHandle handle) {bus=handle;}

        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid id,string instance,
            [Out] char[] list,int count,int flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateFileW(string path,uint access,int share,
            IntPtr security,int mode,int flags,IntPtr template);
        [DllImport("kernel32.dll")]
        static extern bool DeviceIoControl(SafeFileHandle file,int op,int[] data,int size,
            IntPtr result,int capacity,out int count,IntPtr overlapped);
        [DllImport("xinput1_4.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int XInputGetCapabilities(int index,int flags,[Out] byte[] caps);

        internal static int Connected()
        {
            int mask=0;
            var caps=new byte[20];
            for(int index=0;index<4;index++)
                if(XInputGetCapabilities(index,0,caps)==0) mask|=1<<index;
            return mask;
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        sealed class TrustFile
        {
            public int Size=Marshal.SizeOf(typeof(TrustFile));
            public string Path;
            public IntPtr Handle,Subject;
        }
        [StructLayout(LayoutKind.Sequential)]
        sealed class TrustData
        {
            public int Size=Marshal.SizeOf(typeof(TrustData));
            public IntPtr Callback,Client;
            public int NoUi=2,Revocation,FileChoice=1;
            public IntPtr File;
            public int Action;
            public IntPtr State,Url;
            public int CacheOnly=0x1000,Context;
            public IntPtr Signature;
        }
        [DllImport("wintrust.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int WinVerifyTrust(IntPtr window,ref Guid action,[In] TrustData data);

        static string Device()
        {
            const string service=@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\ViGEmBus";
            string instance=Registry.GetValue(service+@"\Enum","0",null) as string;
            string driver=Registry.GetValue(service,"ImagePath",null) as string;
            if(String.IsNullOrEmpty(instance) || !String.Equals(driver,@"\SystemRoot\System32\drivers\ViGEmBus.sys",
                StringComparison.OrdinalIgnoreCase)) return null;
            var id=new Guid("96E42B22-F5E9-42F8-B043-ED0F932F014F");
            var list=new char[1024];
            if(CM_Get_Device_Interface_ListW(ref id,instance,list,list.Length,0)!=0 || list[0]==0) return null;
            var file=new TrustFile {Path=Path.Combine(Environment.SystemDirectory,@"drivers\ViGEmBus.sys")};
            var verify=new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var trust=new TrustData {File=Marshal.AllocHGlobal(file.Size)};
            try
            {
                Marshal.StructureToPtr(file,trust.File,false);
                try {if(WinVerifyTrust(new IntPtr(-1),ref verify,trust)!=0) return null;}
                finally {Marshal.DestroyStructure(trust.File,typeof(TrustFile));}
            }
            finally {Marshal.FreeHGlobal(trust.File);}
            return new string(list,0,Array.IndexOf(list,'\0'));
        }
        internal static bool Available
        {
            get {try {return Device()!=null;} catch(Exception) {return false;}}
        }

        bool Request(int op,int[] data)
        {
            int bytes;
            return DeviceIoControl(bus,op,data,data.Length*4,IntPtr.Zero,0,out bytes,IntPtr.Zero);
        }

        internal static LanVirtualPad Open()
        {
            string path=Device();
            if(path==null) throw new IOException("未检测到受信任的 ViGEmBus 驱动");
            var pad=new LanVirtualPad(CreateFileW(path,0xC0000000,3,IntPtr.Zero,3,0,IntPtr.Zero));
            try
            {
                if(pad.bus.IsInvalid || !pad.Request(Version,new[]{8,1}))
                    throw new IOException("无法访问兼容的 ViGEmBus 驱动");
                int existing=Connected();
                for(int slot=1;slot<=4 && existing!=15;slot++)
                {
                    if(!pad.Request(Attach,new[]{16,slot,0,0})) continue;
                    pad.report[1]=slot;
                    // Plug-and-play finishes asynchronously. Poll for a real
                    // XInput slot instead of an unbounded device-ready wait.
                    var timer=Stopwatch.StartNew();
                    do
                    {
                        if((Connected()&~existing)!=0 && pad.Request(Update,pad.report)) return pad;
                        Thread.Sleep(25);
                    } while(timer.ElapsedMilliseconds<2500);
                    throw new IOException("虚拟手柄未就绪，请检查 XInput 槽位");
                }
                throw new IOException("没有可用的虚拟手柄槽位");
            }
            catch {pad.Dispose();throw;}
        }

        internal static void Pack(byte[] packet,int[] target)
        {
            if(packet==null || packet.Length!=16 || BitConverter.ToInt32(packet,0)!=-3)
                throw new InvalidDataException("手柄数据格式异常");
            target[2]=BitConverter.ToInt32(packet,4)&~0x0c00; // no Guide/reserved flags
            target[3]=BitConverter.ToInt32(packet,8);
            target[4]=BitConverter.ToInt32(packet,12);
        }
        internal void Send(byte[] packet)
        {
            lock(report)
            {
                if(bus.IsClosed) return;
                Pack(packet,report);
                if(!Request(Update,report)) throw new IOException("虚拟手柄连接已断开");
            }
        }
        public void Dispose()
        {
            lock(report)
            {
                if(bus.IsClosed) return;
                try
                {
                    if(report[1]==0) return;
                    Array.Clear(report,2,3);
                    Request(Update,report);
                    Request(Detach,new[]{8,report[1]});
                }
                finally {bus.Dispose();}
            }
        }
    }
}
