using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    // The only viewer-to-host input messages accepted by WTL2. No text,
    // scripts, key sequences or commands are supplied by the network.
    internal static class GamePacket
    {
        public const int Tag=-2, Key=1, Absolute=2, Relative=3, Button=4, Wheel=5, Reset=6;
        public const int MaxMotion=4096, MaxWheel=12*120;

        public static byte[] Create(int operation,int a,int b)
        {
            var bytes=new byte[16];
            Write(bytes,0,Tag);Write(bytes,4,operation);
            Write(bytes,8,a);Write(bytes,12,b);
            return bytes;
        }
        static void Write(byte[] data,int offset,int value)
        {
            for(int i=0;i<4;i++) data[offset+i]=(byte)(value>>(8*i));
        }

        // WinForms normally reports the generic modifier. Android keyboards
        // can also send the sided VK codes. Fold them to one held state.
        public static int Canonical(int vk)
        {
            return vk>=0xa0 && vk<=0xa5 ? 0x10+(vk-0xa0)/2 : vk;
        }
        public static bool Allowed(int vk)
        {
            return (vk>=0x30 && vk<=0x39) || (vk>=0x41 && vk<=0x5a) ||
                   (vk>=0x60 && vk<=0x7b && vk!=0x6c) || // number pad, F1-F12
                   (vk>=0x10 && vk<=0x12) || (vk>=0x20 && vk<=0x28) ||
                   vk==8 || vk==9 || vk==13 || vk==27 || vk==45 || vk==46 ||
                   (vk>=0xba && vk<=0xc0) || (vk>=0xdb && vk<=0xde) || vk==0xe2;
        }
        public static bool SafeDown(HashSet<int> keys,int vk)
        {
            bool alt=vk==18 || keys.Contains(18);
            bool ctrl=vk==17 || keys.Contains(17);
            // Check both orders, including a modifier pressed after the key.
            if(alt && (vk==9 || keys.Contains(9) || vk==0x73 || keys.Contains(0x73) ||
                vk==32 || keys.Contains(32))) return false;
            if((alt || ctrl) && (vk==27 || keys.Contains(27))) return false;
            return !(alt && ctrl && (vk==46 || keys.Contains(46)));
        }
    }

    // All sender events run on the viewer UI thread and are scoped to the
    // picture control. There is no hook, cursor warp or background polling.
    internal sealed class LanGameSender : IDisposable
    {
        readonly Control view;
        readonly Action<byte[]> send;
        readonly HashSet<int> keys=new HashSet<int>(), buttons=new HashSet<int>();
        Form owner;
        int width,height,wheel;
        bool enabled,relative,closed,inactive,anchored,inputSinceReset;
        Point anchor;

        public LanGameSender(Control view,Action<byte[]> send)
        {
            if(view==null || send==null) throw new ArgumentNullException();
            this.view=view;this.send=send;
            view.PreviewKeyDown+=Preview;
            view.KeyDown+=Down;view.KeyUp+=Up;
            view.MouseMove+=Move;view.MouseDown+=Press;view.MouseUp+=Lift;
            view.MouseWheel+=Wheel;view.MouseLeave+=Leave;
            view.MouseCaptureChanged+=CaptureChanged;
            view.LostFocus+=Blur;view.HandleDestroyed+=Blur;
            view.VisibleChanged+=Availability;view.EnabledChanged+=Availability;
            view.Resize+=Resized;
            view.HandleCreated+=Attach;view.ParentChanged+=Attach;
            view.Disposed+=Disposed;
            Attach(null,EventArgs.Empty);
        }
        public bool Enabled
        {
            get {return enabled;}
            set {if(closed || value==enabled) return;if(!value) ReleaseAll();enabled=value;}
        }
        public bool Relative
        {
            get {return relative;}
            set {if(closed || value==relative) return;ReleaseAll();relative=value;}
        }
        public void SetSize(int width,int height)
        {
            if(closed || (width==this.width && height==this.height)) return;
            ReleaseAll();
            this.width=width;this.height=height;
        }
        bool Active
        {
            get {return !closed && enabled && !inactive && width>0 && height>0 &&
                !view.IsDisposed && view.Visible && view.Enabled && view.Focused;}
        }
        void Attach(object o,EventArgs e)
        {
            Form next=view.FindForm();
            if(owner==next) return;
            ReleaseAll();Detach();
            owner=next;inactive=false;
            if(owner!=null) {owner.Activated+=Activated;owner.Deactivate+=Deactivated;}
        }
        void Detach()
        {
            if(owner!=null) {owner.Activated-=Activated;owner.Deactivate-=Deactivated;owner=null;}
        }
        void Activated(object o,EventArgs e) {inactive=false;}
        void Deactivated(object o,EventArgs e) {inactive=true;ReleaseAll();}
        void Availability(object o,EventArgs e) {if(!Active) ReleaseAll();}
        void Blur(object o,EventArgs e) {ReleaseAll();}
        void Resized(object o,EventArgs e) {anchored=false;}
        void Disposed(object o,EventArgs e) {Dispose();}
        void Leave(object o,EventArgs e) {anchored=false;wheel=0;}
        void CaptureChanged(object o,EventArgs e)
        {
            // WinForms normally releases capture on mouse up. Do not cancel
            // a simultaneous long WASD press in that case.
            if(!view.Capture && buttons.Count>0) ReleaseAll();
        }
        void Emit(int op,int a,int b)
        {
            // Even a completed click/key stroke can leave the host waiting
            // for a release if its foreground application changed on key-up.
            if(op==GamePacket.Key || op==GamePacket.Button) inputSinceReset=true;
            try
            {
                send(GamePacket.Create(op,a,b));
                if(op==GamePacket.Reset) inputSinceReset=false;
            }
            catch(System.IO.IOException) {Disable();}
            catch(System.Net.Sockets.SocketException) {Disable();}
            catch(InvalidOperationException) {Disable();}
        }
        void Disable()
        {
            enabled=false;keys.Clear();buttons.Clear();anchored=false;wheel=0;
        }
        void Preview(object o,PreviewKeyDownEventArgs e)
        {
            if(!Active || e.Alt) return;
            switch(e.KeyCode)
            {
                case Keys.Right: case Keys.Left: case Keys.Up: case Keys.Down:
                case Keys.Tab: case Keys.Enter: case Keys.Home: case Keys.End:
                case Keys.PageUp: case Keys.PageDown:
                    e.IsInputKey=true;
                    break;
            }
        }
        void Down(object o,KeyEventArgs e)
        {
            if(!Active || e.KeyCode==Keys.F11) return;
            int key=GamePacket.Canonical((int)e.KeyCode);
            if(!GamePacket.Allowed(key) || !GamePacket.SafeDown(keys,key)) return;
            // The window owns F11 and fullscreen Esc via ProcessCmdKey.
            if(keys.Add(key)) Emit(GamePacket.Key,key,1);
            e.Handled=true;
        }
        void Up(object o,KeyEventArgs e)
        {
            int key=GamePacket.Canonical((int)e.KeyCode);
            if(!keys.Remove(key)) return;
            Emit(GamePacket.Key,key,0);e.Handled=true;
        }

        static int Normalize(int n,int size)
        {
            return (int)((65535L*n+(size-1)/2)/Math.Max(1,size-1));
        }
        static int LimitMotion(int n)
        {
            return Math.Max(-GamePacket.MaxMotion,Math.Min(n,GamePacket.MaxMotion));
        }
        bool PointAt(Point p,bool align=false)
        {
            if(!Active) return false;
            Size client=view.ClientSize;
            double scale=Math.Min((double)client.Width/width,(double)client.Height/height);
            int w=Math.Max(1,(int)(width*scale)),h=Math.Max(1,(int)(height*scale));
            int x=p.X-(client.Width-w)/2,y=p.Y-(client.Height-h)/2;
            if(client.Width<1 || client.Height<1 || x<0 || y<0 || x>=w || y>=h)
            {anchored=false;return false;}
            if(relative)
            {
                if(anchored && p!=anchor)
                    Emit(GamePacket.Relative,LimitMotion(p.X-anchor.X),LimitMotion(p.Y-anchor.Y));
            }
            else if(align || !anchored || p!=anchor)
                Emit(GamePacket.Absolute,Normalize(x,w),Normalize(y,h));
            anchor=p;anchored=enabled;
            return enabled;
        }
        static int MouseCode(MouseButtons which)
        {
            switch(which)
            {
                case MouseButtons.Left: return 1;
                case MouseButtons.Right: return 2;
                case MouseButtons.Middle: return 3;
                case MouseButtons.XButton1: return 4;
                case MouseButtons.XButton2: return 5;
                default: return 0;
            }
        }
        void Move(object o,MouseEventArgs e) {PointAt(e.Location);}
        void Press(object o,MouseEventArgs e)
        {
            int button=MouseCode(e.Button);
            // The host may have moved its own pointer between two clicks.
            if(button!=0 && PointAt(e.Location,true) && buttons.Add(button)) Emit(GamePacket.Button,button,1);
        }
        void Lift(object o,MouseEventArgs e)
        {
            int button=MouseCode(e.Button);
            if(!buttons.Remove(button)) return;
            PointAt(e.Location); // always release a drag, including outside the image
            Emit(GamePacket.Button,button,0);
        }
        void Wheel(object o,MouseEventArgs e)
        {
            if(e.Delta==0 || !PointAt(e.Location)) return;
            wheel+=Math.Max(-GamePacket.MaxWheel,Math.Min(e.Delta,GamePacket.MaxWheel));
            int whole=wheel/120*120;
            wheel-=whole;
            if(whole!=0) Emit(GamePacket.Wheel,whole,0);
        }
        public void ReleaseAll()
        {
            keys.Clear();buttons.Clear();wheel=0;anchored=false;
            if(inputSinceReset && !closed) Emit(GamePacket.Reset,0,0);
        }
        public void Dispose()
        {
            if(closed) return;
            ReleaseAll();closed=true;enabled=false;
            Detach();
            view.PreviewKeyDown-=Preview;
            view.KeyDown-=Down;view.KeyUp-=Up;
            view.MouseMove-=Move;view.MouseDown-=Press;view.MouseUp-=Lift;
            view.MouseWheel-=Wheel;view.MouseLeave-=Leave;
            view.MouseCaptureChanged-=CaptureChanged;
            view.LostFocus-=Blur;view.HandleDestroyed-=Blur;
            view.VisibleChanged-=Availability;view.EnabledChanged-=Availability;
            view.Resize-=Resized;
            view.HandleCreated-=Attach;view.ParentChanged-=Attach;
            view.Disposed-=Disposed;
        }
    }

    // Created only after the Windows host approves input for this session.
    // All transitions, including pause/disconnect, serialize against Apply.
    internal sealed class LanGameReceiver : IDisposable
    {
        readonly object gate=new object();
        readonly Rectangle screen;
        readonly HashSet<int> keys=new HashSet<int>(), buttons=new HashSet<int>();
        readonly Input[] pressed=new Input[256];
        bool closed;

        // Windows x64 INPUT is a DWORD and padding followed by the
        // MOUSEINPUT / KEYBDINPUT union. Time and extra info stay zero.
        [StructLayout(LayoutKind.Explicit,Size=40)]
        internal struct Input
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public int X;
            [FieldOffset(12)] public int Y;
            [FieldOffset(16)] public uint Data;
            [FieldOffset(20)] public uint MouseFlags;
            [FieldOffset(10)] public ushort Scan;
            [FieldOffset(12)] public uint KeyFlags;
        }
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern uint MapVirtualKeyW(uint code,uint kind);
#if LAN_CHECKS
        // Synthetic builds have no native input entry point.
        internal Func<Input,bool> Record { get; set; }
        internal Rectangle Desktop;
        internal Point Pointer;
        bool Dispatch(Input entry) {return Record!=null && Record(entry);}
#else
        [DllImport("user32.dll",ExactSpelling=true)]
        static extern uint SendInput(uint count,ref Input entry,int size);
        Rectangle Desktop {get{return SystemInformation.VirtualScreen;}}
        Point Pointer {get{return Cursor.Position;}}
        bool Dispatch(Input entry) {return IntPtr.Size==8 && SendInput(1,ref entry,40)==1;}
#endif
        public LanGameReceiver(Rectangle screen)
        {
            this.screen=screen;
#if LAN_CHECKS
            Desktop=screen;Pointer=screen.Location;
#endif
        }
        bool Key(int vk,bool down)
        {
            if(!down)
            {
                // A layout or IME switch must not change which physical key
                // is released. Use the same scan code as the successful press.
                var release=pressed[vk];
                release.KeyFlags|=2;
                return Dispatch(release);
            }
            uint scan=MapVirtualKeyW((uint)vk,4);
            if((scan&255)==0 || (scan>255 && (scan>>8)!=0xe0)) return false;
            // Some layouts report the bare keypad scan code even for the
            // dedicated navigation keys. Preserve their E0 distinction.
            bool extended=scan>255 || (vk>=0x21 && vk<=0x28) || vk==45 || vk==46 || vk==0x6f;
            var entry=new Input {Type=1,Scan=(ushort)(scan&255),KeyFlags=extended?9u:8u};
            if(!Dispatch(entry)) return false;
            pressed[vk]=entry;
            return true;
        }
        bool Button(int button,bool down)
        {
            uint mask=button<=3 ? 2u<<((button-1)*2) : 0x80u;
            return Dispatch(new Input {MouseFlags=down?mask:mask<<1,Data=button<=3?0u:(uint)(button-3)});
        }
        static int Position(int value,int start,int length,int span)
        {
            long pixel=start+(value*(length-1L)+32767)/65535;
            // Target the center of the pixel on the complete virtual desktop.
            return (int)((pixel*65536+32768)/span);
        }
        public void Apply(byte[] data)
        {
            if(data==null || data.Length!=16 || BitConverter.ToInt32(data,0)!=GamePacket.Tag) return;
            int op=BitConverter.ToInt32(data,4),a=BitConverter.ToInt32(data,8),b=BitConverter.ToInt32(data,12);
            if(op<GamePacket.Key || op>GamePacket.Reset) return;
            lock(gate)
            {
                if(closed) return;
                if(op==GamePacket.Reset)
                {
                    if(a==0 && b==0) ReleaseHeld();
                    return;
                }
                if(op==GamePacket.Key)
                {
                    int vk=GamePacket.Canonical(a);
                    if(!GamePacket.Allowed(vk)) return;
                    if(b==1 && !keys.Contains(vk) && GamePacket.SafeDown(keys,vk) && Key(vk,true)) keys.Add(vk);
                    else if(b==0 && keys.Contains(vk) && Key(vk,false)) keys.Remove(vk);
                    return;
                }
                if(op==GamePacket.Button && b==0)
                {
                    if(buttons.Contains(a) && Button(a,false)) buttons.Remove(a);
                    return;
                }
                Rectangle desk=Desktop;
                if(screen.Width<1 || screen.Height<1 || desk.Width<1 || desk.Height<1 || !desk.Contains(screen)) return;
                if(op==GamePacket.Absolute)
                {
                    if(a<0 || b<0 || a>65535 || b>65535) return;
                    Dispatch(new Input {MouseFlags=0xc001,
                        X=Position(a,screen.X-desk.X,screen.Width,desk.Width),
                        Y=Position(b,screen.Y-desk.Y,screen.Height,desk.Height)});
                    return;
                }
                if(desk!=screen && !screen.Contains(Pointer)) return;
                if(op==GamePacket.Relative && (a!=0 || b!=0) &&
                    a>=-GamePacket.MaxMotion && a<=GamePacket.MaxMotion &&
                    b>=-GamePacket.MaxMotion && b<=GamePacket.MaxMotion)
                    Dispatch(new Input {MouseFlags=1,X=a,Y=b});
                if(op==GamePacket.Button && a>=1 && a<=5 && b==1 && !buttons.Contains(a) && Button(a,true))
                    buttons.Add(a);
                if(op==GamePacket.Wheel && b==0 && a!=0 && a%120==0 && a>=-GamePacket.MaxWheel && a<=GamePacket.MaxWheel)
                    Dispatch(new Input {MouseFlags=0x800,Data=unchecked((uint)a)});
            }
        }
        void ReleaseHeld()
        {
            // The next explicit reset retries only failed releases. Never
            // synthesize an up event for a press this session did not own.
            buttons.RemoveWhere(button=>Button(button,false));
            keys.RemoveWhere(vk=>Key(vk,false));
        }
        public void ReleaseAll() {lock(gate) if(!closed) ReleaseHeld();}
        public void Dispose()
        {
            lock(gate)
            {
                if(closed) return;
                closed=true;
                ReleaseHeld();
                if(keys.Count+buttons.Count!=0) ReleaseHeld();
            }
        }
    }
}
