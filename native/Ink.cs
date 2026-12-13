using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    static class Ink
    {
        public static GraphicsPath RoundRectPath(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            float d = Math.Min(Math.Max(2f, r * 2f), Math.Min(w, h));
            path.AddArc(x, y, d, d, 180f, 90f);
            path.AddArc(x + w - d, y, d, d, 270f, 90f);
            path.AddArc(x + w - d, y + h - d, d, d, 0f, 90f);
            path.AddArc(x, y + h - d, d, d, 90f, 90f);
            path.CloseFigure();
            return path;
        }
        public static bool Night=false;
        public static float Scale=1;
        public static int Px(int units) { return (int)Math.Round(units*Scale); }
        public static Font Face(int size,bool strong=false)
        { return AppFonts.Create(Math.Max(1,Px(size)),strong?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel); }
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
            using (var p=Ink.RoundRectPath(box.X,box.Y,box.Width-1,box.Height-1,Px(radius)))
            {
                using (var b=new SolidBrush(color)) g.FillPath(b,p);
                if (stroke!=Color.Empty) using (var pen=new Pen(stroke)) g.DrawPath(pen,p);
            }
        }
    }

    internal static class WindowStyle
    {
        [DllImport("dwmapi.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);

        internal static void Apply(Form form)
        {
            form.HandleCreated+=(s,e)=>Refresh(form);
            if(form.IsHandleCreated) Refresh(form);
        }
        internal static void Refresh(Form form)
        {
            if(!form.IsHandleCreated || !form.TopLevel || form.FormBorderStyle==FormBorderStyle.None) return;
            int dark=Ink.Night?1:0,rounded=2;
            DwmSetWindowAttribute(form.Handle,20,ref dark,4);
            DwmSetWindowAttribute(form.Handle,33,ref rounded,4);
        }

        internal static Font Symbol(int size)
        {
            return new Font("Segoe MDL2 Assets",Math.Max(1,Ink.Px(size)),FontStyle.Regular,GraphicsUnit.Pixel);
        }
        internal static void RoundClip(Control control,int radius)
        {
            var r=control.ClientRectangle;
            if(r.Width<3 || r.Height<3) return;
            using(var path=Ink.RoundRectPath(0,0,r.Width,r.Height,Ink.Px(radius)))
                control.Region=new Region(path);
        }

        internal static void Tooltips(ToolTip tips)
        {
            tips.OwnerDraw=true;
            tips.Popup+=(s,e)=>{
                if(e.AssociatedControl==null) return;
                using(var font=Ink.Face(12))
                {
                    var sz=TextRenderer.MeasureText(tips.GetToolTip(e.AssociatedControl),font);
                    e.ToolTipSize=new Size(sz.Width+Ink.Px(16),sz.Height+Ink.Px(12));
                }
            };
            tips.Draw+=(s,e)=>{
                e.Graphics.Clear(Ink.Sheet);
                Ink.Round(e.Graphics,e.Bounds,5,Ink.Sheet,Ink.Line);
                using(var font=Ink.Face(12))
                    TextRenderer.DrawText(e.Graphics,e.ToolTipText,font,e.Bounds,Ink.Text,
                        TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.NoPrefix);
            };
        }
    }

    // Retain the native check state, keyboard and accessibility semantics.
    internal sealed class RoundedCheck : CheckBox
    {
        public bool SwitchStyle {get;set;}
        bool hover;
        public RoundedCheck()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|
                ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw|ControlStyles.SupportsTransparentBackColor,true);
            AutoSize=false;Cursor=Cursors.Hand;FlatStyle=FlatStyle.Flat;
            BackColor=Color.Transparent;ForeColor=Ink.Text;
            MouseEnter+=(s,e)=>{hover=true;Invalidate();};
            MouseLeave+=(s,e)=>{hover=false;Invalidate();};
            CheckedChanged+=(s,e)=>Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            int h=Ink.Px(SwitchStyle?20:18),w=SwitchStyle?Ink.Px(35):h;
            var box=new Rectangle(Ink.Px(2),(Height-h)/2,w,h);
            var accent=Ink.Pick(0x1e61e6,0x477fee);
            var fill=Checked?accent:SwitchStyle?Ink.Pick(0xd2ddec,0x41516c):Ink.Sheet;
            var line=hover && Enabled?Ink.Blue:SwitchStyle || Checked?Color.Empty:Ink.Pick(0x9dabbe,0x687c99);
            if(!Enabled) fill=Checked?Ink.Muted:Ink.Line;
            Ink.Round(g,box,SwitchStyle?10:5,fill,line);
            if(SwitchStyle)
            {
                int gap=Ink.Px(3),d=h-2*gap;
                g.FillEllipse(Brushes.White,box.Left+(Checked?w-d-gap:gap),box.Top+gap,d,d);
            }
            else if(Checked)
            {
                using(var pen=new Pen(Color.White,Math.Max(1.5f,2*Ink.Scale)))
                {
                    pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    g.DrawLines(pen,new[]{new PointF(box.X+.24f*h,box.Y+.5f*h),
                        new PointF(box.X+.43f*h,box.Y+.7f*h),new PointF(box.X+.76f*h,box.Y+.31f*h)});
                }
            }
            if(ShowFocusCues && Focused)
            {
                box.Inflate(Ink.Px(2),Ink.Px(2));
                Ink.Round(g,box,SwitchStyle?12:7,Color.Empty,Ink.Blue);
            }
            int x=w+Ink.Px(12);
            TextRenderer.DrawText(g,Text.TrimStart(),Font,new Rectangle(x,0,Math.Max(1,Width-x),Height),
                Enabled?Ink.Text:Ink.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|
                TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
        }
    }

}
