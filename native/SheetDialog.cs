using System;
using System.Drawing;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace WaterTubeDesktop
{
    // The content panel uses logical coordinates independent of the caption.
    internal sealed class SheetDialog : Form
    {
        internal readonly Panel Body=new BufferedPanel();
        readonly string glyph;
        readonly ActionButton close;
        static int P(int n) {return Ink.Px(n);}
        internal SheetDialog(string title,int width,int bodyHeight,string icon="")
        {
            glyph=icon;
            Text=AccessibleName=title;
            AutoScaleMode=AutoScaleMode.None;
            ShowInTaskbar=false;
            StartPosition=FormStartPosition.CenterParent;
            FormBorderStyle=FormBorderStyle.None;
            MinimizeBox=MaximizeBox=false;
            DoubleBuffered=true;
            Font=Ink.Face(14);
            BackColor=Ink.Sheet; ForeColor=Ink.Text;
            ClientSize=new Size(P(width)+2,P(bodyHeight)+P(62));
            Body.Bounds=new Rectangle(1,P(56),P(width),P(bodyHeight));
            Body.BackColor=Ink.Sheet;
            close=new ActionButton {Glyph="\uE711",AccessibleName="关闭",TabIndex=1,
                Bounds=new Rectangle(ClientSize.Width-P(49),P(12),P(32),P(32))};
            close.Click+=(s,e)=>Close();
            Controls.AddRange(new Control[]{Body,close});
            WindowStyle.RoundClip(this,16);
        }
        // A window can move from a high-DPI primary screen to a smaller display.
        // Keep the caption reachable and allow access to the entire content area.
        internal void FitTo(Rectangle work)
        {
            int w=Math.Min(Width,Math.Max(P(160),work.Width-12));
            int h=Math.Min(Height,Math.Max(P(110),work.Height-12));
            if(w==Width && h==Height) return;
            Body.AutoScrollMinSize=Body.Size;
            Body.AutoScroll=true;
            ClientSize=new Size(w,h);
            close.Left=w-P(49);
            Body.Size=new Size(w-2,h-P(62));
            Location=new Point(work.Left+(work.Width-w)/2,work.Top+(work.Height-h)/2);
            WindowStyle.RoundClip(this,16);
        }
        protected override void OnLoad(EventArgs e)
        {
            if(TopLevel) FitTo(Screen.FromControl(Owner??this).WorkingArea);
            base.OnLoad(e);
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g=e.Graphics;
            Ink.Round(g,ClientRectangle,16,Ink.Sheet,Ink.Line);
            int left=P(22);
            if(glyph!="")
            {
                var box=new Rectangle(left,P(13),P(31),P(31));
                Ink.Round(g,box,10,Ink.Soft,Color.Empty);
                using(var f=WindowStyle.Symbol(16))
                    TextRenderer.DrawText(g,glyph,f,box,Ink.Blue,
                        TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding);
                left+=P(41);
            }
            using(var f=Ink.Face(17,true))
                TextRenderer.DrawText(g,Text,f,new Rectangle(left,P(1),Width-left-P(57),P(55)),Ink.Text,
                    TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|
                    TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            if(key==Keys.Escape) {Close();return true;}
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if(m.Msg==0x84 && m.Result==(IntPtr)1 && PointToClient(new Point(unchecked((int)m.LParam.ToInt64()))).Y<P(55))
                m.Result=(IntPtr)2; // Leave dragging to the system's caption behavior.
        }

        internal static bool Confirm(IWin32Window owner,string title,string message,string accept,bool cancel=true)
        {
            using(var dlg=new SheetDialog(title,400,143,"\uE8F2"))
            {
                var note=new Label {Text=message,UseMnemonic=false,AutoEllipsis=true,ForeColor=Ink.Text,
                    Bounds=new Rectangle(P(23),P(6),P(354),P(60))};
                var no=new ActionButton {Text="取消",Mode="subtle",TabIndex=0,
                    Bounds=new Rectangle(P(151),P(82),P(100),P(38))};
                var yes=new ActionButton {Text=accept,Mode="primary",TabIndex=1,
                    Bounds=new Rectangle(P(263),P(82),P(114),P(38))};
                no.Click+=(s,e)=>dlg.DialogResult=DialogResult.Cancel;
                yes.Click+=(s,e)=>dlg.DialogResult=DialogResult.Yes;
                dlg.Body.Controls.AddRange(new Control[]{note,no,yes});
                no.Visible=cancel;
                dlg.Shown+=(s,e)=>{if(cancel) no.Focus();else yes.Focus();};
                return dlg.ShowDialog(owner)==DialogResult.Yes;
            }
        }
    }

    internal sealed class MemoBox : BufferedPanel
    {
        internal readonly TextBox Editor;
        public string Value {get{return Editor.Text;} set{Editor.Text=value;}}
        readonly bool single;
        int grab=-1;
        const int GetLineCount=0x00ba,FirstVisibleLine=0x00ce,ScrollLines=0x00b6;
        [DllImport("user32.dll",EntryPoint="SendMessageW")]
        static extern IntPtr EditMessage(IntPtr hwnd,int message,IntPtr w,int value);
        int Lines(int command) {return (int)EditMessage(Editor.Handle,command,IntPtr.Zero,0);}
        void ScrollRows(int rows)
        {
            if(rows!=0) EditMessage(Editor.Handle,ScrollLines,IntPtr.Zero,rows);
            Invalidate();
        }
        Rectangle Thumb(out int range)
        {
            range=0;
            if(single || !Editor.IsHandleCreated || Editor.Height<Ink.Px(24)) return Rectangle.Empty;
            int count=Lines(GetLineCount),visible=Math.Max(1,Editor.Height/Editor.Font.Height);
            if(count<=visible) return Rectangle.Empty;
            range=count-visible;
            int size=Math.Max(Ink.Px(22),(int)((long)Editor.Height*visible/count));
            int y=Editor.Top+(int)((long)Math.Min(range,Lines(FirstVisibleLine))*(Editor.Height-size)/range);
            return new Rectangle(Width-Ink.Px(9),y,Ink.Px(4),size);
        }
        void Drag(int position)
        {
            int range;var thumb=Thumb(out range);
            if(thumb.IsEmpty) return;
            int travel=Math.Max(1,Editor.Height-thumb.Height);
            double portion=Math.Max(0,Math.Min(1,(position-grab-Editor.Top)/(double)travel));
            ScrollRows((int)Math.Round(range*portion)-Lines(FirstVisibleLine));
        }
        public MemoBox(int limit,bool singleLine=false)
        {
            single=singleLine;
            SetStyle(ControlStyles.ResizeRedraw,true);
            BackColor=Ink.Sheet;
            Editor=new TextBox {BorderStyle=BorderStyle.None,Multiline=!singleLine,AcceptsReturn=!singleLine,
                MaxLength=limit,Font=Ink.Face(14),BackColor=Ink.Pick(0xf7f9fd,0x121c2d),ForeColor=Ink.Text};
            EditMenu.Attach(Editor);
            Controls.Add(Editor);
            Editor.GotFocus+=(s,e)=>Invalidate();
            Editor.LostFocus+=(s,e)=>Invalidate();
            Click+=(s,e)=>Editor.Focus();
            Resize+=(s,e)=>Arrange();
            if(!single)
            {
                Editor.TextChanged+=(s,e)=>Invalidate();
                Editor.KeyUp+=(s,e)=>Invalidate();
                Editor.MouseMove+=(s,e)=>{if(e.Button==MouseButtons.Left) Invalidate();};
                Editor.MouseWheel+=(s,e)=>{
                    var wheel=e as HandledMouseEventArgs;
                    if(wheel!=null) wheel.Handled=true;
                    int n=SystemInformation.MouseWheelScrollLines;
                    ScrollRows(-Math.Sign(e.Delta)*(n<0?Editor.Height/Editor.Font.Height:n));
                };
                MouseDown+=(s,e)=>{
                    int range;var t=Thumb(out range);
                    if(t.IsEmpty || e.Button!=MouseButtons.Left || e.X<Editor.Right) return;
                    grab=e.Y>=t.Top && e.Y<t.Bottom?e.Y-t.Top:t.Height/2;
                    Capture=true;Drag(e.Y);
                };
                MouseMove+=(s,e)=>{if(grab>=0 && Capture) Drag(e.Y);};
                MouseCaptureChanged+=(s,e)=>grab=-1;
            }
            Arrange();
        }
        void Arrange()
        {
            int x=Ink.Px(12), y=single?(Height-Editor.PreferredHeight)/2:Ink.Px(10);
            Editor.SetBounds(x,y,Math.Max(1,Width-2*x),Math.Max(1,Height-2*y));
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            Ink.Round(e.Graphics,ClientRectangle,10,Editor.BackColor,Editor.Focused?Ink.Blue:Ink.Line);
            int range;var thumb=Thumb(out range);
            if(!thumb.IsEmpty) Ink.Round(e.Graphics,thumb,2,
                grab>=0?Ink.Blue:Ink.Pick(0xb4c2d9,0x536886),Color.Empty);
        }
    }
}
