using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    // A non-editable choice. The button and the popup share the workbench
    // palette, and the original objects stay associated with each row.
    sealed class LanChoice : Control
    {
        internal readonly List<object> Items=new List<object>();
        PopupMenu popup;
        ToolTip fullName;
        bool hover;
        int selected=-1;
        internal object SelectedItem {get{return selected<0?null:Items[selected];}}
        internal int SelectedIndex
        {
            get {return selected;}
            set
            {
                if(value< -1 || value>=Items.Count) throw new ArgumentOutOfRangeException("value");
                if(value==selected) return;
                selected=value;
                Text=Convert.ToString(SelectedItem);
                bool clipped=TextRenderer.MeasureText(Text,Font).Width>Width-Ink.Px(45);
                if(clipped && fullName==null)
                {
                    fullName=new ToolTip();
                    WindowStyle.Tooltips(fullName);
                }
                if(fullName!=null) fullName.SetToolTip(this,clipped?Text:"");
                Invalidate();
                if(IsHandleCreated) AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
            }
        }
        internal LanChoice(string caption)
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|
                ControlStyles.UserPaint|ControlStyles.ResizeRedraw|ControlStyles.Selectable,true);
            AccessibleName=caption;
            AccessibleRole=AccessibleRole.ComboBox;
            Font=Ink.Face(14);
            BackColor=Ink.Sheet;
            TabStop=true;
            Cursor=Cursors.Hand;
            MouseEnter+=(s,e)=>{hover=true;Invalidate();};
            MouseLeave+=(s,e)=>{hover=false;Invalidate();};
            MouseClick+=(s,e)=>{if(e.Button==MouseButtons.Left) Open();};
            GotFocus+=(s,e)=>Invalidate();
            LostFocus+=(s,e)=>Invalidate();
            Disposed+=(s,e)=>{if(fullName!=null) fullName.Dispose();};
        }
        sealed class ChoiceAccessibility : ControlAccessibleObject
        {
            readonly LanChoice field;
            internal ChoiceAccessibility(LanChoice field):base(field) {this.field=field;}
            public override string Value {get{return field.Text;}}
            public override string DefaultAction {get{return "展开选项";}}
            public override AccessibleStates State
            {
                get {return base.State|(field.popup==null?AccessibleStates.Collapsed:AccessibleStates.Expanded);}
            }
            public override void DoDefaultAction() {field.Open();}
        }
        protected override AccessibleObject CreateAccessibilityInstance() {return new ChoiceAccessibility(this);}

        internal PopupMenu Options()
        {
            var menu=new PopupMenu {MinimumRowWidth=(int)Math.Round(Width/Ink.Scale)};
            for(int i=0;i<Items.Count;i++)
            {
                int index=i;
                menu.AddOption(Items[i].ToString(),()=>SelectedIndex=index,i==selected);
            }
            return menu;
        }
        void Open()
        {
            if(popup!=null || !CanFocus || Items.Count==0) return;
            Focus();
            popup=Options();
            popup.Closed+=(s,e)=>{popup=null;Invalidate();};
            Invalidate();
            popup.Show(this,0,Height+Ink.Px(4));
            if(popup!=null && selected>=0) popup.Items[selected].Select();
        }
        protected override void OnHandleDestroyed(EventArgs e)
        {
            if(popup!=null) popup.Close();
            base.OnHandleDestroyed(e);
        }
        protected override bool ProcessCmdKey(ref Message msg,Keys key)
        {
            if(Items.Count==0) return base.ProcessCmdKey(ref msg,key);
            switch(key)
            {
                case Keys.Space: case Keys.Enter: case Keys.F4: case Keys.Alt|Keys.Down:
                    Open();return true;
                case Keys.Home: SelectedIndex=0;return true;
                case Keys.End: SelectedIndex=Items.Count-1;return true;
                case Keys.Up: case Keys.Left: SelectedIndex=Math.Max(0,selected-1);return true;
                case Keys.Down: case Keys.Right: SelectedIndex=Math.Min(Items.Count-1,selected+1);return true;
            }
            return base.ProcessCmdKey(ref msg,key);
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if(Focused && Items.Count>0)
                SelectedIndex=Math.Max(0,Math.Min(Items.Count-1,selected-Math.Sign(e.Delta)));
            base.OnMouseWheel(e);
        }
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if(e.Handled || Char.IsControl(e.KeyChar)) return;
            for(int i=1;i<=Items.Count;i++)
            {
                int next=(selected+i)%Items.Count;
                if(!Items[next].ToString().StartsWith(e.KeyChar.ToString(),StringComparison.CurrentCultureIgnoreCase)) continue;
                SelectedIndex=next;e.Handled=true;return;
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            bool active=popup!=null || Focused;
            Color edge=active?Ink.Blue:hover?Ink.Pick(0x93b7ea,0x6086bf):Ink.Line;
            Ink.Round(g,ClientRectangle,9,active?Ink.Soft:hover?Ink.Canvas:Ink.Pick(0xf9fbff,0x121c2d),edge);
            var area=new Rectangle(Ink.Px(12),0,Width-Ink.Px(45),Height);
            TextRenderer.DrawText(g,selected<0?"暂无可用选项":Text,Font,area,selected<0?Ink.Muted:Ink.Text,
                TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|
                TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
            float cx=Width-Ink.Px(18),cy=Height*.5f,dx=Ink.Scale*4.3f,dy=Ink.Scale*(popup==null?2:-2);
            using(var pen=new Pen(active || hover?Ink.Blue:Ink.Muted,1.6f*Ink.Scale))
            {
                pen.StartCap=pen.EndCap=LineCap.Round;
                pen.LineJoin=LineJoin.Round;
                g.DrawLines(pen,new[]{new PointF(cx-dx,cy-dy),new PointF(cx,cy+dy),new PointF(cx+dx,cy-dy)});
            }
        }
    }
}
