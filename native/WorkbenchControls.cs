using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    // Closed runs before WinForms finishes reparenting the dropdown and
    // dispatching the item click. Keep its handle alive for that entire call.
    sealed class PopupMenu : ContextMenuStrip
    {
        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            base.OnClosed(e);
            if (IsHandleCreated && !Disposing && !IsDisposed)
                BeginInvoke(new MethodInvoker(Dispose));
        }
    }

    class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer, true);
        }
    }

    static class Ink
    {
        public static bool Night;
        public static float Scale=1;
        public static int Px(int units) { return (int)Math.Round(units*Scale); }
        public static Font Face(int size,bool strong=false,string family="Microsoft YaHei UI")
        { return new Font(family,Px(size),strong?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel); }
        public static Color Pick(int light,int dark) { return Color.FromArgb((Night?dark:light)|unchecked((int)0xff000000)); }
        public static Color Canvas {get{return Pick(0xf3f6fb,0x101621);}}
        public static Color Sheet {get{return Pick(0xffffff,0x1c2536);}}
        public static Color Text {get{return Pick(0x182744,0xf1f5ff);}}
        public static Color Muted {get{return Pick(0x596b86,0xb2bfd6);}}
        public static Color Line {get{return Pick(0xdce4f1,0x34425b);}}
        public static Color Soft {get{return Pick(0xe6efff,0x263e68);}}
        public static Color Blue {get{return Pick(0x1359cf,0x87b6ff);}}
        public static void Round(Graphics g, Rectangle box, int radius, Color color, Color stroke)
        {
            if (box.Width < 3 || box.Height < 3) return;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using (var p=GlassGfx.RoundRectPath(box.X,box.Y,box.Width-1,box.Height-1,Px(radius)))
            {
                using (var b=new SolidBrush(color)) g.FillPath(b,p);
                if (stroke!=Color.Empty) using (var pen=new Pen(stroke)) g.DrawPath(pen,p);
            }
        }
    }

    class ActionButton : Control
    {
        public string Glyph="";
        public string Mode="";
        public bool Selected;
        bool hover,pressed;
        public ActionButton()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.SupportsTransparentBackColor|
                ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            AccessibleRole=AccessibleRole.PushButton;
            BackColor=Color.Transparent;
            TabStop=true;
            Cursor=Cursors.Hand;
            Font=Ink.Face(14,true);
            MouseEnter+=(s,e)=>{hover=true; Invalidate();};
            MouseLeave+=(s,e)=>{hover=pressed=false; Invalidate();};
            MouseDown+=(s,e)=>{pressed=true; Invalidate();};
            MouseUp+=(s,e)=>{pressed=false; Invalidate();};
            GotFocus+=(s,e)=>Invalidate();
            LostFocus+=(s,e)=>Invalidate();
            TextChanged+=(s,e)=>Invalidate();
        }

        protected override bool ProcessDialogKey(Keys key)
        {
            if (key==Keys.Enter || key==Keys.Space) { OnClick(EventArgs.Empty); return true; }
            return base.ProcessDialogKey(key);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            bool solid=Mode=="primary", danger=Mode=="danger", nav=Mode=="nav";
            Color fg=solid||danger?Color.White:nav&&!Selected?Ink.Muted:Ink.Blue;
            Color bg=danger?Color.FromArgb(190,46,75):solid?Color.FromArgb(30,97,230):
                Selected || hover ? Ink.Soft : Mode=="subtle"?Ink.Sheet:Color.Transparent;
            if ((solid||danger) && hover) bg=ControlPaint.Dark(bg,.07f);
            if (!Enabled) {bg=Ink.Canvas;fg=Ink.Muted;}
            if (pressed && Enabled) bg=Ink.Line;
            var g=e.Graphics;
            Ink.Round(g,ClientRectangle,10,bg,Focused && ShowFocusCues ? Ink.Blue : Mode=="subtle"?Ink.Line:Color.Empty);
            var flags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
            var rect=ClientRectangle;
            if (Glyph.Length>0)
            {
                int gap=Text.Length==0?0:Ink.Px(10);
                int size=Ink.Px(21);
                int x=nav?Ink.Px(16):(Width-size-gap-(Text.Length==0?0:TextRenderer.MeasureText(Text,Font).Width))/2;
                using (var font=Ink.Face(nav?18:16,false,"Segoe MDL2 Assets"))
                    TextRenderer.DrawText(g,Glyph,font,new Rectangle(x,0,size,Height),fg,flags|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPadding);
                rect.X=x+size+gap; rect.Width=Width-rect.X;
            }
            if (Text.Length>0) TextRenderer.DrawText(g,Text,Font,rect,fg,flags|(Glyph==""?TextFormatFlags.HorizontalCenter:TextFormatFlags.Left));
        }
    }

    class Entry : BufferedPanel
    {
        readonly TextBox input;
        public string Value {get{return input.Text;} set{input.Text=value;}}
        public void FocusField() { input.Focus(); input.SelectAll(); }
        public Entry(string title,int limit,bool password,Action submit)
        {
            SetStyle(ControlStyles.ResizeRedraw,true);
            input=new TextBox {BorderStyle=BorderStyle.None,Font=Ink.Face(17,false,"Segoe UI"),MaxLength=limit,
                UseSystemPasswordChar=password,AccessibleName=title};
            input.GotFocus+=(s,e)=>Invalidate();
            input.LostFocus+=(s,e)=>Invalidate();
            input.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;submit();}};
            Controls.Add(input);
            Click+=(s,e)=>FocusField();
            Resize+=(s,e)=>input.SetBounds(Ink.Px(14),(Height-input.PreferredHeight)/2,Width-Ink.Px(28),input.PreferredHeight);
            Apply();
        }
        public void Apply()
        {
            BackColor=Ink.Sheet;
            input.BackColor=Ink.Pick(0xf9fbff,0x121c2d);
            input.ForeColor=Ink.Text;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        { Ink.Round(e.Graphics,ClientRectangle,10,input.BackColor,input.Focused?Ink.Blue:Ink.Line); }
    }

    class Surface : BufferedPanel
    {
        public bool Identity;
        public Surface()
        {
            SetStyle(ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);
            BackColor=Color.Transparent;
        }
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(Ink.Canvas);
            Ink.Round(g,ClientRectangle,18,Identity?Ink.Pick(0xe7f0ff,0x172e53):Ink.Sheet,Identity?Ink.Pick(0xd0e1ff,0x2a4974):Ink.Line);
            if (!Identity || Width<80 || Height<80) return;
            var saved=g.Save();
            using (var path=GlassGfx.RoundRectPath(1,1,Width-2,Height-2,Ink.Px(18)))
                g.SetClip(path,CombineMode.Intersect);
            // Fine wave lines along the lower edge of the local device panel.
            g.TranslateTransform(0,Height);
            g.ScaleTransform(Width/400f,Ink.Scale);
            for (int i=0;i<22;i++)
            {
                using (var pen=new Pen(Color.FromArgb(65-i*2,74,143,255),1.15f))
                    g.DrawBezier(pen,-10,-26-i*2,130,-135+i*3,258,52-i*2,420,-90-i*4);
            }
            g.Restore(saved);
            // Display and pointer, constructed at native resolution at every DPI.
            saved=g.Save();
            g.TranslateTransform(Width-Ink.Px(107),Ink.Px(23));
            g.ScaleTransform(Ink.Scale,Ink.Scale);
            g.RotateTransform(-8);
            using (var outline=GlassGfx.RoundRectPath(3,5,69,46,7))
            using (var shell=new LinearGradientBrush(new Rectangle(0,0,76,60),Color.FromArgb(165,203,255),Color.FromArgb(60,115,230),45))
            using (var panel=GlassGfx.RoundRectPath(7,9,61,37,4))
            using (var fill=new LinearGradientBrush(new Rectangle(6,6,66,41),Color.FromArgb(228,241,255),Color.FromArgb(120,177,255),50))
            using (var stand=new Pen(Color.FromArgb(89,145,242),4))
            {
                stand.StartCap=stand.EndCap=LineCap.Round;
                g.DrawLine(stand,37,49,37,59);g.DrawLine(stand,25,59,49,59);
                g.FillPath(shell,outline);g.FillPath(fill,panel);
                g.FillPolygon(shell,new Point[]{new Point(43,27),new Point(82,44),new Point(65,49),new Point(59,65)});
                g.DrawPolygon(Pens.White,new Point[]{new Point(43,27),new Point(82,44),new Point(65,49),new Point(59,65)});
            }
            g.Restore(saved);
        }
    }
}
