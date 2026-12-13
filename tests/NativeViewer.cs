using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;
using Packet=System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class WaterTubeMainForm
    {
        // This transport only records messages. No network, host input or operating
        // system keystrokes are allowed anywhere in the viewer regression fixture.
        sealed class ViewerRecorder : ISessionTransport
        {
            public readonly List<Packet> Messages=new List<Packet>();
            public bool IsOpen { get {return true;} }
            public bool CanSendFrame { get {return false;} }
            public bool TrySend(Packet msg)
            {
                if(Field(msg,"type")=="native-input") Messages.Add(Body(msg));
                return true;
            }
            public void HandleSignal(Packet msg) {throw new NotSupportedException();}
            public bool TrySendFrame(byte[] jpeg,int width,int height,string id,int revision=0) {throw new NotSupportedException();}
            public void Dispose() { }
        }

        sealed class HiddenViewer : RemoteViewerForm
        {
            public HiddenViewer(WaterTubeMainForm app) : base(app,"synthetic","测试端",
                new List<Packet>{new Packet(), new Packet()},null,false) {}
            protected override void SetVisibleCore(bool value)
            {
                if(value) throw new InvalidOperationException("Viewer test must stay offscreen");
                base.SetVisibleCore(false);
            }
            public void Down(Keys key) {OnKeyDown(new KeyEventArgs(key));}
            public void Up(Keys key) {OnKeyUp(new KeyEventArgs(key));}
            public void Press(MouseButtons button,int x,int y) {OnMouseDown(new MouseEventArgs(button,1,x,y,0));}
            public void Release(MouseButtons button,int x,int y) {OnMouseUp(new MouseEventArgs(button,1,x,y,0));}
            public void MoveTo(int x,int y) {OnMouseMove(new MouseEventArgs(MouseButtons.None,0,x,y,0));}
            public void Blur() {OnDeactivate(EventArgs.Empty);}
            public void Frame(int revision=0)
            {
                using(var image=new Bitmap(320,160))
                using(var stream=new MemoryStream())
                {
                    image.Save(stream,ImageFormat.Jpeg);
                    PushFrame(stream.ToArray(),revision);
                }
            }
        }

        static void RegressionViewer()
        {
            using(var app=new WaterTubeMainForm(AppDomain.CurrentDomain.BaseDirectory,true))
            using(var viewer=new HiddenViewer(app))
            {
                var log=new ViewerRecorder();
                app.active=new Session {Id="synthetic",Approved=true,Peer=log,Viewer=viewer};
                viewer.SupportsMonitorRevision=true;
                viewer.SetViewOnly(false);
                viewer.ClientSize=new Size(800,600);
                var messages=log.Messages;
                viewer.Down(Keys.A);viewer.Up(Keys.A);
                Require(messages.Count==0,"Keyboard forwarded before the first frame");
                viewer.Frame();
                viewer.Press(MouseButtons.Left,20,20);
                viewer.Release(MouseButtons.Left,20,20);
                Require(messages.Count==0,"Black bar click was forwarded to the desktop");
                viewer.Release(MouseButtons.Left,120,140);
                viewer.Press(MouseButtons.XButton1,400,300);
                viewer.Release(MouseButtons.XButton1,400,300);
                Require(messages.Count==0,"Unsupported button or unmatched release forwarded");
                viewer.Press(MouseButtons.Left,799,499);
                viewer.Release(MouseButtons.Left,850,590);
                Require(messages.Count==2 && Field(messages[1],"action")=="up" &&
                    JsonHelper.Dbl(messages[0],"x",0)==1 && JsonHelper.Dbl(messages[0],"y",0)==1 &&
                    JsonHelper.Dbl(messages[1],"y",0)==1,"Last pixel or release beyond frame incorrect");
                messages.Clear();
                viewer.Press(MouseButtons.Right,400,300);
                viewer.Blur();
                viewer.Release(MouseButtons.Right,400,300);
                Require(messages.Count==2 && Field(messages[1],"type")=="releaseAll",
                    "Focus loss did not release exactly once");

                messages.Clear();
                viewer.RunViewerCommand(new[]{"zoom","200"});
                viewer.Press(MouseButtons.Middle,200,200);
                viewer.MoveTo(7000,200);
                viewer.MoveTo(6900,200);
                viewer.Release(MouseButtons.Middle,6900,200);
                Require(messages.Count==0,"Local pan reached peer");
                viewer.Press(MouseButtons.Left,0,300);
                viewer.Release(MouseButtons.Left,0,300);
                double left=JsonHelper.Dbl(messages[0],"x",-1);
                Require(left>0.06 && left<0.07,"Pan stuck after reversing at a clamped edge");

                messages.Clear();
                viewer.Press(MouseButtons.Left,200,300);
                viewer.RunViewerCommand(new[]{"screen","2"});
                viewer.Release(MouseButtons.Left,300,300);
                viewer.Press(MouseButtons.Left,300,300);
                Require(messages.Count==3 && Field(messages[1],"type")=="releaseAll" &&
                    Field(messages[2],"type")=="monitor","Stale input during screen change");
                Require(JsonHelper.Int(messages[2],"revision",0)==1,"Missing monitor revision");
                viewer.Frame(0);
                viewer.Press(MouseButtons.Left,0,100);
                Require(messages.Count==3,"A delayed frame re-enabled clicks");
                viewer.RunViewerCommand(new[]{"screen","1"});
                viewer.RunViewerCommand(new[]{"screen","2"});
                Require(messages.Count==7 && JsonHelper.Int(messages[4],"revision",0)==2 &&
                    JsonHelper.Int(messages[6],"revision",0)==3,"Missing revision after rapid switch");
                messages.Clear();
                viewer.Frame(1);
                viewer.Frame(2);
                viewer.Press(MouseButtons.Left,0,100);
                viewer.Down(Keys.A);viewer.Up(Keys.A);
                foreach(string type in new[]{"combo","text","wheel","move"})
                    app.SendSessionInput("synthetic",new Packet{{"type",type}});
                Require(messages.Count==0,"Wrong-screen input after rapid switch");
                app.SendSessionInput("synthetic",new Packet{{"type","stream-config"}});
                Require(messages.Count==1,"Quality changes blocked during screen switch");
                messages.Clear();
                viewer.Frame(3);
                viewer.Press(MouseButtons.Left,0,100);
                viewer.Release(MouseButtons.Left,0,100);
                Require(messages.Count==2 && JsonHelper.Int(messages[0],"monitor",-1)==1 &&
                    JsonHelper.Dbl(messages[0],"x",-1)==0,"Screen change did not restore fit");
                viewer.Down(Keys.A);viewer.Up(Keys.A);
                Require(messages.Count==4 && Field(messages[3],"action")=="up","New frame did not restore keyboard");

                messages.Clear();
                const Keys view=Keys.Control|Keys.Shift|Keys.V;
                for(int i=0;i<10;i++) viewer.Down(view);
                viewer.Up(Keys.V);
                Require(viewer.Text.Contains("仅查看") && viewer.RunViewerCommand(new[]{"stats"}).Contains("仅查看"),
                    "Held local toggle re-enabled control");
                viewer.Press(MouseButtons.Left,400,300);
                viewer.Down(Keys.A);
                viewer.Up(Keys.A);
                app.SendSessionInput("synthetic",new Packet{{"type","combo"}});
                Require(messages.Count==1 && Field(messages[0],"type")=="releaseAll","View-only leaked input");
                viewer.Down(view);
                viewer.Up(Keys.V);
                Require(!viewer.Text.Contains("仅查看") && messages.Count==1,"View toggle sent a stray key to peer");
                viewer.SetViewOnly(true);
                viewer.SetViewOnly(true);
                viewer.Down(view);
                viewer.Up(Keys.V);
                Require(viewer.Text.IndexOf("仅查看")==viewer.Text.LastIndexOf("仅查看") &&
                    viewer.RunViewerCommand(new[]{"view","off"}).Contains("仅允许查看"),"Lost enforced view-only");
                var initial=viewer.Bounds;
                for(int i=0;i<10;i++) viewer.Down(Keys.F11);
                viewer.Up(Keys.F11);
                Require(viewer.FormBorderStyle==FormBorderStyle.None,"Holding F11 changed the window more than once");
                viewer.Down(Keys.F11);
                viewer.Up(Keys.F11);
                Require(viewer.Bounds==initial && !viewer.Visible,"Fullscreen did not restore bounds");
                VerifyToolbar(viewer);
                app.CheckViewerRelay(viewer);
                viewer.Close();
                Require(viewer.IsDisposed && app.active==null,"Closed viewer kept a session");
                viewer.PushFrame(new byte[]{1,2,3});
            }
            Console.WriteLine("[native-viewer] letterbox, edge releases, blur, pan, screen switch, input gate, relay receipts, local shortcuts, view-only, HUD and dispose passed");
        }

        void CheckViewerRelay(RemoteViewerForm viewer)
        {
            const string targetId="123456789";
            authenticated=true;
            lastPing=lastPong=DateTime.UtcNow;
            string status="",baton="";
            viewer.RelayStatus=(message,code)=>{status=message;baton=code;};
            Require(RequestRelay(viewer,"1234")!=null && RequestRelay(viewer,"12345678x")!=null &&
                active.RelayTarget==null,"Invalid relay destination accepted");
            var sent=new Packet{{"type","relay-sent"},{"targetDeviceId",targetId},{"batonCode","ABCD23"}};
            Require(RequestRelay(viewer,targetId)==null && RequestRelay(viewer,null)!=null,"Overlapping relay invites");
            HandleSignalMessage(new Packet{{"type","relay-sent"},{"targetDeviceId","123456788"},{"batonCode","ABCD23"}});
            Require(status=="" && active.RelayTarget==targetId,"Wrong relay invitation confirmed");
            HandleSignalMessage(sent);
            Require(status.Contains("邀请已发给") && active.RelayTarget==null,"Actual relay receipt missed");
            HandleSignalMessage(new Packet{{"type","relay-declined"},{"batonCode","ABCD23"}});
            Require(status.Contains("拒绝"),"Decline did not reach invite dialog");
            RequestRelay(viewer,targetId);
            HandleSignalMessage(new Packet{{"type","relay-error"},{"error","目标设备未在线"}});
            Require(status=="目标设备未在线" && active.RelayTarget==null,"Missing relay error");
            RequestRelay(viewer,targetId);
            MaintainConnections(active.RelayDeadline);
            Require(status.Contains("未收到") && active.RelayTarget==null,"Missing relay timeout");
            RequestRelay(viewer,targetId);
            HandleSignalMessage(sent);
            Require(status.Contains("未收到") && active.RelayTarget==targetId,"Late relay receipt confirmed retry");
            HandleSignalMessage(sent);
            Require(status.Contains("邀请已发给") && active.RelayTarget==null,"Retry receipt lost");
            RequestRelay(viewer,null);
            HandleSignalMessage(new Packet{{"type","relay-baton-created"},{"batonCode","EFGH45"}});
            Require(baton=="EFGH45" && active.RelayTarget==null,"Baton code missing");
            viewer.RelayStatus=null;
            authenticated=false;
        }

        static void VerifyToolbar(RemoteViewerForm viewer)
        {
            float previous=Ink.Scale;
            bool night=Ink.Night;
            try
            {
                using(var bar=new FloatingHudForm(viewer))
                {
                    SimulateOpen(bar);
                    bar.SetFilePermission(true);
                    bar.ShowUpload(99);
                    bar.SetRoute("TCP 中转");
                    bar.UpdateStats("38ms · 60 FPS · 18.5 Mbps",2);
                    Require(bar.ChooseQuality("unlimited"),"Missing unrestricted quality");
                    using(var readOnly=viewer.BuildKeyboardMenu())
                        Require(!readOnly.Items[0].Enabled && readOnly.Items.Count==3,"View-only keyboard exposed input");
                    viewer.SetViewOnly(false);
                    foreach(float scale in new[]{.875f,1f,1.25f,1.5f,1.75f,2f})
                    {
                        Ink.Scale=scale;Ink.Night=!Ink.Night;
                        foreach(var panel in new[]{viewer.BuildTextEditor(),viewer.BuildShortcutPanel(),viewer.BuildRelayDialog()})
                        using(panel)
                        {
                            SimulateOpen(panel);
                            VerifyControlBounds(panel);
                            Require(panel.Region!=null && panel.Body.BackColor==Ink.Sheet,"Viewer sheet styling missing");
                        }
                        using(var keyboard=viewer.BuildKeyboardMenu())
                        using(var controls=viewer.BuildControlMenu())
                        using(var quality=bar.BuildQualityMenu())
                        {
                            VerifyViewerMenu(keyboard);
                            VerifyViewerMenu(controls);
                            VerifyViewerMenu(quality);
                            Require(((ToolStripMenuItem)quality.Items[1]).Checked,"Quality mark out of sync");
                        }
                        foreach(int width in new[]{640,800,1280,1920,640})
                        {
                            bar.FitToDisplay(width);
                            VerifyControlBounds(bar);
                            var screen=new Rectangle(-width,-80,width,600);
                            var origin=FloatingHudForm.Constrain(new Point(9999,9999),bar.Size,screen);
                            Require(screen.Contains(new Rectangle(origin,bar.Size)),"Toolbar offscreen");
                            int edge=0;
                            foreach(Control item in bar.Controls)
                            {
                                Require(bar.ClientRectangle.Contains(item.Bounds) && item.Left>=edge,
                                    "Toolbar item overlaps or clips at "+scale+"x / "+width+": "+item.Bounds+", prior edge "+edge+" client "+bar.ClientRectangle);
                                edge=item.Right;
                            }
                        }
                    }
                }
            }
            finally {Ink.Scale=previous;Ink.Night=night;}
        }

        static void VerifyViewerMenu(PopupMenu menu)
        {
            SimulateOpen(menu);
            menu.Arrange();
            Require(menu.Region!=null && menu.BackColor==Ink.Sheet,"Missing menu shape or theme");
            foreach(ToolStripItem item in menu.Items)
            {
                var row=item as ToolStripMenuItem;
                if(row==null) continue;
                Require(item.Width<=menu.Width && item.Height>=Ink.Px(30),"Clipped viewer menu row");
                if(row.HasDropDownItems) VerifyViewerMenu((PopupMenu)row.DropDown);
            }
        }
    }
}
