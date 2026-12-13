using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace WaterTubeDesktop
{
    // Keep WinForms' keyboard navigation, accessibility and popup placement.
    // Paint the whole row ourselves so the system gutter and border never leak through.
    internal sealed class PopupMenu : ContextMenuStrip
    {
        readonly bool persistent;
        readonly Font symbol=WindowStyle.Symbol(16), small=Ink.Face(12), strong=Ink.Face(14,true);
        internal int MinimumRowWidth=186;
        int rowWidth;
        bool reserveCheck;
        protected override Padding DefaultPadding {get{return new Padding(0,P(6),0,P(6));}}
        public override Size GetPreferredSize(Size proposed)
        {
            Size size=base.GetPreferredSize(proposed);
            if(rowWidth>0) size.Width=rowWidth;
            return size;
        }
        static int P(int value) {return Ink.Px(value);}
        const TextFormatFlags Line=TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|
            TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding;

        internal PopupMenu(bool keep=false)
        {
            persistent=keep;
            ShowImageMargin=ShowCheckMargin=ShowItemToolTips=false;
            Font=Ink.Face(14);
            Renderer=new Frame();
            BackColor=Ink.Sheet;
            Padding=DefaultPadding;
            DropShadowEnabled=true;
        }

        sealed class Frame : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
            {
                e.Graphics.Clear(Ink.Sheet);
            }
            protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
            {
                Ink.Round(e.Graphics,e.ToolStrip.ClientRectangle,13,Color.Transparent,Ink.Line);
            }
            protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
            {
                int y=e.Item.Height/2;
                using(var pen=new Pen(Ink.Line)) e.Graphics.DrawLine(pen,P(10),y,e.Item.Width-P(10),y);
            }
        }
        sealed class Row : ToolStripMenuItem
        {
            internal string Glyph, Hint, Detail;
            internal bool Header, Danger;
            internal Row(string title,string glyph,string hint,string detail):base(title)
            {
                Glyph=glyph;Hint=hint;Detail=detail;
                AccessibleName=title;
                AccessibleDescription=detail!=""?detail:hint;
                AutoSize=false;
                Margin=Padding=Padding.Empty;
            }
            internal int Measure(PopupMenu menu)
            {
                Font font=Header?menu.small:menu.strong;
                int width=MeasureText(Text,font);
                if(Hint!="") width+=P(23)+MeasureText(Hint,menu.small);
                width=Math.Max(width,MeasureText(Detail,menu.small));
                return width+P((Glyph==""?38:67)+(HasDropDownItems || Checked || menu.reserveCheck && Hint!=""?26:0));
            }
            static int MeasureText(string text,Font font)
            {
                return text==""?0:TextRenderer.MeasureText(text,font,new Size(32767,32767),Line).Width;
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                var menu=Owner as PopupMenu;
                if(menu==null) {base.OnPaint(e);return;}
                var g=e.Graphics;
                bool active=Enabled && (Selected || Pressed);
                Color fg=Header || !Enabled?Ink.Muted:Danger?Ink.Pick(0xbe2e4b,0xff95a7):Checked?Ink.Blue:Ink.Text;
                Color bg=active?(Danger?Ink.Pick(0xffecf0,0x502936):Ink.Soft):
                    Checked?Ink.Pick(0xeff5ff,0x233755):Color.Empty;
                if(bg!=Color.Empty) Ink.Round(g,new Rectangle(P(6),P(1),Width-2*P(6),Height-2*P(1)),8,bg,Color.Empty);
                int left=P(17),right=Width-P(17);
                if(Glyph!="")
                {
                    TextRenderer.DrawText(g,Glyph,menu.symbol,new Rectangle(left,0,P(19),Height),
                        Enabled?(Danger?fg:Ink.Blue):Ink.Muted,Line|TextFormatFlags.HorizontalCenter);
                    left+=P(29);
                }
                if(Checked || HasDropDownItems)
                {
                    right-=P(17);
                    TextRenderer.DrawText(g,Checked?"\uE73E":"\uE76C",menu.symbol,
                        new Rectangle(right,0,P(18),Height),Checked?Ink.Blue:Ink.Muted,Line|TextFormatFlags.HorizontalCenter);
                    right-=P(7);
                }
                else if(menu.reserveCheck && Hint!="") right-=P(24);
                if(Hint!="")
                {
                    int w=Math.Min(MeasureText(Hint,menu.small)+P(2),Math.Max(0,(right-left)*2/3));
                    TextRenderer.DrawText(g,Hint,menu.small,new Rectangle(right-w,0,w,Height),
                        Ink.Muted,Line|TextFormatFlags.Right);
                    right-=w+P(16);
                }
                int width=Math.Max(1,right-left);
                var rect=new Rectangle(left,Detail==""?0:P(5),width,Detail==""?Height:P(22));
                TextRenderer.DrawText(g,Text,Header?menu.small:Checked?menu.strong:menu.Font,rect,fg,Line);
                if(Detail!="") TextRenderer.DrawText(g,Detail,menu.small,
                    new Rectangle(left,P(26),width,P(20)),Ink.Muted,Line);
            }
        }

        internal ToolStripMenuItem AddOption(string text,Action click,bool check=false,string glyph="",
            string hint="",bool danger=false,string detail="")
        {
            var row=new Row(text,glyph,hint,detail) {Checked=check,Danger=danger};
            if(click!=null) row.Click+=(s,e)=>click();
            Items.Add(row);
            return row;
        }
        internal static void UpdateItem(ToolStripItem item,string text,string glyph)
        {
            var row=(Row)item;
            row.Glyph=glyph;
            row.AccessibleName=row.Text=text;
            row.Invalidate();
        }
        internal ToolStripMenuItem AddHeader(string title,string glyph="")
        {
            var row=new Row(title,glyph,"","") {Header=true,Enabled=false};
            Items.Add(row);return row;
        }
        internal PopupMenu AddSubmenu(string text,string glyph="",string hint="")
        {
            var submenu=new PopupMenu(true) {MinimumRowWidth=134};
            var row=new Row(text,glyph,hint,"") {DropDown=submenu};
            row.Disposed+=(s,e)=>submenu.Dispose();
            Items.Add(row);return submenu;
        }
        internal void Arrange()
        {
            SuspendLayout();
            try
            {
                BackColor=Ink.Sheet;
                // Compact long menus only when the active monitor needs it.
                int normal=0,fixedHeight=DefaultPadding.Vertical;
                reserveCheck=false;
                foreach(ToolStripItem item in Items)
                {
                    if(!item.Available) continue;
                    var row=item as Row;
                    if(row!=null && row.Checked && row.Hint!="") reserveCheck=true;
                    if(row==null || row.Header || row.Detail!="")
                        fixedHeight+=P(row==null?9:row.Header?32:53);
                    else normal++;
                }
                var anchor=SourceControl ?? (OwnerItem==null?null:OwnerItem.Owner);
                var screen=anchor==null?Screen.FromPoint(Control.MousePosition):Screen.FromControl(anchor);
                int room=screen.WorkingArea.Height-fixedHeight-P(6);
                int rowHeight=Math.Max(P(30),Math.Min(P(37),room/Math.Max(1,normal)));
                int width=P(MinimumRowWidth);
                foreach(ToolStripItem item in Items)
                {
                    var row=item as Row;
                    if(row!=null && row.Available) width=Math.Max(width,row.Measure(this));
                }
                rowWidth=width=Math.Min(width,Math.Min(P(490),screen.WorkingArea.Width-P(8)));
                MinimumSize=new Size(rowWidth,0);
                foreach(ToolStripItem item in Items)
                {
                    var row=item as Row;
                    item.AutoSize=false;
                    item.Size=new Size(width,row==null?P(9):row.Header?P(32):row.Detail==""?rowHeight:P(53));
                    item.AccessibleName=item.Text;
                }
            }
            finally {ResumeLayout(true);}
        }
        protected override void OnOpening(CancelEventArgs e)
        {
            base.OnOpening(e);
            if(!e.Cancel) Arrange();
        }
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            if(Width>0 && Height>0) WindowStyle.RoundClip(this,13);
        }
        protected override void OnClosed(ToolStripDropDownClosedEventArgs e)
        {
            // A click can close the dropdown before its event reaches the item.
            base.OnClosed(e);
            if(!persistent && IsHandleCreated && !Disposing && !IsDisposed)
                BeginInvoke(new MethodInvoker(Dispose));
        }
        protected override void Dispose(bool disposing)
        {
            if(disposing && !IsDisposed)
            {
                symbol.Dispose();small.Dispose();strong.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    internal static class EditMenu
    {
        internal static void Attach(TextBox field)
        {
            var menu=new PopupMenu(true) {MinimumRowWidth=194};
            var undo=menu.AddOption("撤销",field.Undo,false,"\uE7A7","Ctrl+Z");
            var cut=menu.AddOption("剪切",field.Cut,false,"\uE8C6","Ctrl+X");
            var copy=menu.AddOption("复制",field.Copy,false,"\uE8C8","Ctrl+C");
            var paste=menu.AddOption("粘贴",field.Paste,false,"\uE77F","Ctrl+V");
            var line=new ToolStripSeparator();menu.Items.Add(line);
            var all=menu.AddOption("全选",field.SelectAll,false,"\uE8B3","Ctrl+A");
            menu.Opening+=(s,e)=>{
                bool edit=!field.ReadOnly,secret=field.UseSystemPasswordChar || field.PasswordChar!='\0';
                undo.Available=edit;undo.Enabled=edit && field.CanUndo;
                cut.Available=edit && !secret;copy.Available=!secret;
                cut.Enabled=copy.Enabled=field.SelectionLength>0 && !secret;
                paste.Available=edit;
                try {paste.Enabled=edit && System.Windows.Forms.Clipboard.ContainsText();}
                catch(System.Runtime.InteropServices.ExternalException) {paste.Enabled=edit;}
                line.Available=edit;
                all.Enabled=field.TextLength>0;
            };
            field.ContextMenuStrip=menu;
            field.Disposed+=(s,e)=>menu.Dispose();
        }
    }
}
