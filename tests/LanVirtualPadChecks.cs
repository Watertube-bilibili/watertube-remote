using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace WaterTubeDesktop
{
    class LanVirtualPadChecks
    {
        static void Check(bool ok,string message) {if(!ok) throw new Exception(message);}
        static void Invalid(byte[] data,int[] report)
        {
            try {LanVirtualPad.Pack(data,report);}
            catch(InvalidDataException) {return;}
            throw new Exception("Expected invalid packet to be rejected");
        }

        [DllImport("xinput1_4.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int XInputGetState(int index,[Out] int[] state);
        static bool Centered(int xy,int radius)
        {
            long x=(short)xy,y=xy>>16;
            return x*x+y*y<radius*radius;
        }
        // Explicit opt-in only. Never send a button, trigger or axis value.
        static void NeutralProbe()
        {
            int before=LanVirtualPad.Connected();
            using(var pad=LanVirtualPad.Open())
            {
                var neutral=new byte[16] {253,255,255,255,0,0,0,0,0,0,0,0,0,0,0,0};
                pad.Send(neutral);
                int added=LanVirtualPad.Connected()&~before;
                Check(added!=0 && (added&(added-1))==0,"Expected one new XInput device");
                var state=new int[4];
                for(int i=0;i<4;i++)
                    if((added&(1<<i))!=0)
                        // ViGEm starts with small stick offsets. Require both
                        // within XInput's dead zones, all buttons and LT/RT zero.
                        Check(XInputGetState(i,state)==0 && state[1]==0 &&
                            Centered(state[2],7849) && Centered(state[3],8689),"Not neutral");
            }
            for(int i=0;i<80 && LanVirtualPad.Connected()!=before;i++) Thread.Sleep(25);
            Check(LanVirtualPad.Connected()==before,"XInput device was not detached");
            Console.WriteLine("PASS: XInput attach, buttons/LT/RT zero, sticks within dead zones, detach");
        }

        static int Main(string[] args)
        {
            try
            {
                var report=new[]{20,3,0,0,0};
                var packet=new byte[] {253,255,255,255,255,255,0,0,0,128,255,127,255,255,1,0};
                for(int i=0;i<256;i++)
                {
                    packet[6]=(byte)i;packet[7]=(byte)(255-i);
                    LanVirtualPad.Pack(packet,report);
                    Check(report[0]==20 && report[1]==3 && (report[2]&65535)==0xf3ff &&
                        ((report[2]>>16)&255)==i && (uint)report[2]>>24==255-i &&
                        report[3]==0x7fff8000 && report[4]==0x1ffff,"XUSB report mismatch");
                }
                Invalid(null,report);Invalid(new byte[15],report);
                packet[0]=254;Invalid(packet,report);
                Console.WriteLine("PASS: 256 trigger values, four signed axes, reserved bits, malformed packets");
                if(args.Length==1 && args[0]=="--probe-neutral") NeutralProbe();
                else if(args.Length==1 && args[0]=="--detect") Console.WriteLine("Available "+LanVirtualPad.Available);
                return 0;
            }
            catch(Exception e) {Console.Error.WriteLine(e);return 1;}
        }
    }
}
