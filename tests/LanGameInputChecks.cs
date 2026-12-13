#if !LAN_CHECKS
#error Use the synthetic input implementation only.
#endif
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using WaterTubeDesktop;
using Input=WaterTubeDesktop.LanGameReceiver.Input;

internal static class LanGameInputChecks
{
    static void Check(bool result,string message)
    {
        if(!result) throw new Exception(message);
    }

    // No handle, child window, local hooks, actual keyboard or pointer.
    sealed class Picture : Control
    {
        public bool Active=true;
        public override bool Focused {get{return Active;}}
        public void Lose() {Active=false;OnLostFocus(EventArgs.Empty);}
        public void Reenter() {OnMouseLeave(EventArgs.Empty);}
        public void DragLost() {OnMouseCaptureChanged(EventArgs.Empty);}
        public void PointAt(int x,int y) {OnMouseMove(new MouseEventArgs(MouseButtons.None,0,x,y,0));}
        public void Press(int x,int y,MouseButtons button) {OnMouseDown(new MouseEventArgs(button,1,x,y,0));}
        public void Lift(int x,int y,MouseButtons button) {OnMouseUp(new MouseEventArgs(button,1,x,y,0));}
        public void Roll(int delta) {OnMouseWheel(new MouseEventArgs(MouseButtons.None,0,300,300,delta));}
        public void Down(Keys key) {OnKeyDown(new KeyEventArgs(key));}
        public void Up(Keys key) {OnKeyUp(new KeyEventArgs(key));}
        public bool InputKey(Keys key)
        {
            var e=new PreviewKeyDownEventArgs(key);
            OnPreviewKeyDown(e);
            return e.IsInputKey;
        }
    }

    static void Expect(List<byte[]> packets,int op,int a,int b)
    {
        Check(packets.Count>0,"Missing packet "+op);
        byte[] p=packets[0];packets.RemoveAt(0);
        Check(p.Length==16 && BitConverter.ToInt32(p,0)==-2 && BitConverter.ToInt32(p,4)==op &&
              BitConverter.ToInt32(p,8)==a && BitConverter.ToInt32(p,12)==b,"Unexpected packet "+op);
    }

    static void Sender()
    {
        var packets=new List<byte[]>();
        using(var view=new Picture {ClientSize=new Size(800,800)})
        using(var sender=new LanGameSender(view,packets.Add))
        {
            view.Down(Keys.W);view.Press(300,300,MouseButtons.Left);
            sender.Enabled=true;
            view.Down(Keys.W);view.Press(300,300,MouseButtons.Left);
            sender.SetSize(1920,1080);
            view.Press(150,174,MouseButtons.Left);view.Lift(150,174,MouseButtons.Left);
            view.Press(150,625,MouseButtons.Left);view.Lift(150,625,MouseButtons.Left);
            Check(packets.Count==0,"Sent while disabled, before a frame or over letterboxing");
            view.Press(0,175,MouseButtons.Left);view.Lift(-50,200,MouseButtons.Left);
            Expect(packets,2,0,0);Expect(packets,4,1,1);Expect(packets,4,1,0);
            view.PointAt(799,624);Expect(packets,2,65535,65535);
            view.PointAt(799,624);Check(packets.Count==0,"Duplicated stationary mouse");
            view.Press(799,624,MouseButtons.Left);view.Lift(799,624,MouseButtons.Left);
            Expect(packets,2,65535,65535);Expect(packets,4,1,1);Expect(packets,4,1,0);
            Check(view.InputKey(Keys.Up) && view.InputKey(Keys.Tab) && !view.InputKey(Keys.F11) &&
                  !view.InputKey(Keys.Escape) && !view.InputKey(Keys.Alt|Keys.Tab),"Shortcut precedence");
            view.Down(Keys.F11);view.Up(Keys.F11);view.Down(Keys.LWin);
            view.Down(Keys.W);view.Down(Keys.W);view.Down(Keys.ShiftKey);
            view.Up(Keys.W);view.Up(Keys.W);view.Lose();
            Expect(packets,1,87,1);Expect(packets,1,16,1);Expect(packets,1,87,0);Expect(packets,6,0,0);
            view.Roll(120);view.Down(Keys.W);view.PointAt(550,550);
            Check(packets.Count==0,"Unfocused input");
            view.Active=true;sender.Relative=true;
            view.PointAt(200,300);view.PointAt(223,289);Expect(packets,3,23,-11);
            view.Reenter();view.PointAt(300,300);view.Roll(35);view.Roll(85);
            Expect(packets,5,120,0);view.Roll(-240);Expect(packets,5,-240,0);
            view.Down(Keys.W);view.Press(300,300,MouseButtons.Right);view.DragLost();
            Expect(packets,1,87,1);Expect(packets,4,2,1);Expect(packets,6,0,0);
            view.Down(Keys.W);view.Press(300,300,MouseButtons.Left);
            view.Lift(300,300,MouseButtons.Left);view.DragLost();view.Up(Keys.W);
            Expect(packets,1,87,1);Expect(packets,4,1,1);Expect(packets,4,1,0);Expect(packets,1,87,0);
            view.Press(300,300,MouseButtons.XButton2);sender.Enabled=false;
            Expect(packets,4,5,1);Expect(packets,6,0,0);
            sender.Enabled=true;view.Down(Keys.Up);sender.SetSize(1440,1080);
            Expect(packets,1,38,1);Expect(packets,6,0,0);
            view.Down(Keys.D);sender.Dispose();view.Down(Keys.W);view.Lose();
            Expect(packets,1,68,1);Expect(packets,6,0,0);
            Check(packets.Count==0 && !view.IsHandleCreated,"Unexpected input, disposal or native window");
        }
        using(var view=new Picture())
        using(var sender=new LanGameSender(view,packet=>{throw new ObjectDisposedException("test");}))
        {
            sender.SetSize(1280,720);sender.Enabled=true;view.Down(Keys.W);
            Check(!sender.Enabled,"Sending continued after a transport failure");
        }
    }

    static void Receiver()
    {
        Check(typeof(LanGameReceiver).GetMethod("SendInput",BindingFlags.NonPublic|BindingFlags.Static)==null,
              "Test linked a real input dispatcher");
        Check(Marshal.SizeOf(typeof(Input))==40,"Unexpected x64 input layout");
        var log=new List<Input>();
        using(var receiver=new LanGameReceiver(new Rectangle(-1920,0,1920,1080)))
        {
            receiver.Desktop=new Rectangle(-1920,0,3840,1080);
            receiver.Record=entry=>{log.Add(entry);return true;};
            Action<int,int,int> apply=(op,a,b)=>receiver.Apply(GamePacket.Create(op,a,b));
            receiver.Apply(null);receiver.Apply(new byte[15]);receiver.Apply(new byte[17]);
            byte[] malformed=GamePacket.Create(1,65,1);malformed[0]=0;receiver.Apply(malformed);
            apply(1,0x5b,1);apply(1,0x5c,1);apply(1,0x5d,1);apply(1,0xe7,1);
            apply(1,87,2);apply(1,87,0);apply(2,-1,0);apply(2,65536,65535);
            apply(3,Int32.MinValue,0);apply(3,0,4097);apply(3,0,0);apply(4,6,1);apply(4,2,0);
            apply(5,1,0);apply(5,-1560,0);apply(5,120,1);apply(6,1,1);apply(7,0,0);
            Check(log.Count==0,"Malformed input reached dispatch");
            apply(2,0,0);apply(2,65535,65535);
            Check(log.Count==2 && log[0].MouseFlags==0xc001 && log[0].X*3840/65536==0 &&
                  log[1].X*3840/65536==1919 && log[1].Y*1080/65536==1079,"Virtual monitor coordinates");
            log.Clear();
            receiver.Pointer=new Point(1,500);
            apply(3,10,-5);apply(4,1,1);apply(5,120,0);
            Check(log.Count==0,"Allowed interaction outside selected monitor");
            receiver.Pointer=new Point(-300,200);
            apply(3,-5,7);apply(5,-120,0);apply(4,4,1);apply(4,4,1);apply(4,4,0);
            Check(log.Count==4 && log[0].MouseFlags==1 && log[0].X==-5 && log[0].Y==7 &&
                  log[1].MouseFlags==0x800 && (int)log[1].Data==-120 &&
                  log[2].MouseFlags==0x80 && log[2].Data==1 && log[3].MouseFlags==0x100,"Pointer flags");
            log.Clear();
            apply(1,0xa4,1);apply(1,9,1);apply(1,0x73,1);apply(1,32,1);apply(1,27,1);
            apply(1,17,1);apply(1,46,1);apply(6,0,0);
            Check(log.Count==4,"System shortcut filter");
            log.Clear();
            apply(1,9,1);apply(1,18,1);apply(1,9,0);
            apply(1,17,1);apply(1,27,1);apply(1,17,0);
            Check(log.Count==4,"Reverse shortcut or Ctrl+Esc filter");
            log.Clear();
            apply(1,87,1);apply(1,87,1);apply(1,38,1);apply(4,1,1);apply(6,1,0);
            Check(log.Count==3 && log[0].Type==1 && log[0].Scan!=0 && log[0].KeyFlags==8 &&
                  log[1].KeyFlags==9 && log[2].MouseFlags==2,"Unexpected game key/mouse down");
            receiver.Pointer=new Point(200,300);
            receiver.ReleaseAll();receiver.ReleaseAll();
            Check(log.Count==6 && log[3].MouseFlags==4 && (log[4].KeyFlags&2)!=0 && (log[5].KeyFlags&2)!=0,
                  "Did not release all session keys/buttons");
            log.Clear();
            receiver.Record=entry=>false;
            apply(1,87,1);receiver.Record=entry=>{log.Add(entry);return true;};
            apply(1,87,0);Check(log.Count==0,"Released a key whose press failed");
            apply(1,65,1);receiver.Dispose();apply(1,68,1);
            Check(log.Count==2 && log[1].KeyFlags==10 && log[0].Scan==log[1].Scan,
                  "Disposal did not clean up held input");
        }
    }

    static void ResetBoundaries()
    {
        var packets=new List<byte[]>();
        using(var view=new Picture {ClientSize=new Size(800,450)})
        using(var sender=new LanGameSender(view,packets.Add))
        {
            sender.SetSize(1920,1080);sender.Enabled=true;
            view.Down(Keys.W);view.Up(Keys.W);view.Lose();view.Lose();
            Expect(packets,1,87,1);Expect(packets,1,87,0);Expect(packets,6,0,0);
            view.Active=true;view.Down(Keys.D);view.Up(Keys.D);sender.Enabled=false;
            Expect(packets,1,68,1);Expect(packets,1,68,0);Expect(packets,6,0,0);
            sender.Enabled=true;sender.Relative=true;
            view.Press(200,160,MouseButtons.Middle);view.Lift(200,160,MouseButtons.Middle);
            view.DragLost();
            Expect(packets,4,3,1);Expect(packets,4,3,0);
            Check(packets.Count==0,"Ordinary mouse-up must not release other input");
            sender.Relative=false;
            Expect(packets,6,0,0);
            view.Down(Keys.S);view.Up(Keys.S);sender.Dispose();
            Expect(packets,1,83,1);Expect(packets,1,83,0);Expect(packets,6,0,0);
            Check(packets.Count==0,"Redundant focus cleanup");
        }
    }

    static void ReleaseRetry()
    {
        int keyUps=0,buttonUps=0;
        using(var receiver=new LanGameReceiver(new Rectangle(0,0,1920,1080)))
        {
            receiver.Record=entry=>{
                if(entry.Type==1 && (entry.KeyFlags&2)!=0) return ++keyUps>1;
                if(entry.Type==0 && entry.MouseFlags==4) return ++buttonUps>1;
                return true;
            };
            receiver.Apply(GamePacket.Create(1,87,1));
            receiver.Apply(GamePacket.Create(1,65,1));
            receiver.Apply(GamePacket.Create(4,1,1));
            receiver.ReleaseAll();
            Check(keyUps==2 && buttonUps==1,"Initial release attempts");
            receiver.Apply(GamePacket.Create(6,0,0));
            receiver.ReleaseAll();
            Check(keyUps==3 && buttonUps==2,"Failed releases were lost or successful releases repeated");
        }
        keyUps=buttonUps=0;
        using(var receiver=new LanGameReceiver(new Rectangle(0,0,1920,1080)))
        {
            receiver.Record=entry=>{
                if(entry.Type==1 && (entry.KeyFlags&2)!=0) {keyUps++;return false;}
                if(entry.Type==0 && entry.MouseFlags==4) {buttonUps++;return true;}
                return true;
            };
            receiver.Apply(GamePacket.Create(1,87,1));
            receiver.Apply(GamePacket.Create(1,87,0));
            receiver.Apply(GamePacket.Create(4,1,1));
            receiver.Dispose();receiver.Dispose();receiver.ReleaseAll();
            Check(keyUps==3 && buttonUps==1,"Disposal must retry only blocked keys once");
        }
    }

    [STAThread]
    public static int Main()
    {
        try
        {
            Receiver();Sender();ResetBoundaries();ReleaseRetry();
            Console.WriteLine("[lan-input] Synthetic keyboard, virtual monitor, relative motion, wheel, focus, validation and teardown passed.");
            return 0;
        }
        catch(Exception error) {Console.Error.WriteLine(error);return 1;}
    }
}
