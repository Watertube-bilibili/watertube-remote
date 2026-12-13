using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Packet = System.Collections.Generic.Dictionary<string,object>;

namespace WaterTubeDesktop
{
    partial class RemoteViewerForm
    {
        string _routeName="协商中", _qualityName="native";
        int _targetFps=60;
        Point _pan, _panStart;
        bool _panning;

        void ChangeScreen(int index)
        {
            if (index<0 || index>=Math.Max(1,_monitors.Count)) return;
            if(index!=_monitorIdx)
            {
                ReleaseViewerInput();
                _monitorIdx=index;
                if (SupportsMonitorRevision) displayRevision=displayRevision==Int32.MaxValue?1:displayRevision+1;
                // Prevent input over an old monitor while waiting for a fresh image.
                if(!_isDemo) lock(_frameLock)
                {
                    if(_currentFrame!=null) _currentFrame.Dispose();
                    _currentFrame=null;
                }
            }
            ZoomAt(1,Point.Empty);
            if (!_isDemo)
            {
                var message=new Packet {{"type","monitor"},{"monitor",index}};
                if (displayRevision>0) message["revision"]=displayRevision;
                _main.SendSessionInput(_sessionId,message);
            }
        }

        void ClampPan()
        {
            if(_currentFrame==null || ClientSize.Width<=0 || ClientSize.Height<=0) return;
            var rect=GetDrawRect(_currentFrame.Width,_currentFrame.Height);
            _pan=new Point(rect.Left-(ClientSize.Width-rect.Width)/2,
                           rect.Top-(ClientSize.Height-rect.Height)/2);
        }

        void PanTo(Point location)
        {
            lock(_frameLock)
            {
                _pan.Offset(location.X-_panStart.X,location.Y-_panStart.Y);
                _panStart=location;
                // Store the clamped position too, so reversing at an edge is immediate.
                ClampPan();
            }
            Invalidate();
        }

        void ZoomAt(float requested, Point anchor)
        {
            lock(_frameLock)
            {
                if (requested<=1 || _currentFrame==null)
                {
                    _zoom=1; _pan=Point.Empty; _panning=false;
                }
                else
                {
                    var prior=GetDrawRect(_currentFrame.Width,_currentFrame.Height);
                    _zoom=Math.Min(4,requested);
                    var current=GetDrawRect(_currentFrame.Width,_currentFrame.Height);
                    if(prior.Width>0 && prior.Height>0)
                    {
                        int x=anchor.X-(int)((anchor.X-prior.X)*(double)current.Width/prior.Width);
                        int y=anchor.Y-(int)((anchor.Y-prior.Y)*(double)current.Height/prior.Height);
                        _pan=new Point(x-(ClientSize.Width-current.Width)/2,y-(ClientSize.Height-current.Height)/2);
                        ClampPan();
                    }
                }
            }
            Invalidate();
        }

        void Shortcut(params int[] codes)
        {
            if (_isDemo || _viewOnly || IsDisposed) return;
            for (int i=0;i<codes.Length;i++) _main.SendSessionInput(_sessionId,new Packet{{"type","key"},{"vk",codes[i]},{"action","down"}});
            for (int i=codes.Length-1;i>=0;i--) _main.SendSessionInput(_sessionId,new Packet{{"type","key"},{"vk",codes[i]},{"action","up"}});
        }

        public void KeyboardMenu(Control anchor)
        {
            BuildKeyboardMenu().Show(anchor,0,anchor.Height);
        }

        internal PopupMenu BuildKeyboardMenu()
        {
            var menu=new PopupMenu();
            menu.AddHeader(_viewOnly?"仅查看，键盘不可用":"实体键盘已启用","\uE765");
            if(!_viewOnly)
            {
                menu.AddOption("发送文字",TextEditor,false,"\uE70F","支持中文粘贴");
                menu.AddOption("电脑快捷键",ShortcutPanel,false,"\uE765","20 个常用操作");
                menu.Items.Add(new ToolStripSeparator());
                menu.AddOption("显示桌面",()=>Shortcut(91,68),false,"\uE7F8","Win+D");
                menu.AddOption("切换窗口",()=>Shortcut(18,9),false,"\uE8C4","Alt+Tab");
                menu.AddOption("任务视图",()=>Shortcut(91,9),false,"\uE7C4","Win+Tab");
                menu.AddOption("全选",()=>Shortcut(17,65),false,"\uE8B3","Ctrl+A");
                menu.AddOption("复制",()=>Shortcut(17,67),false,"\uE8C8","Ctrl+C");
                menu.AddOption("粘贴",()=>Shortcut(17,86),false,"\uE77F","Ctrl+V");
                menu.AddOption("松开所有远端按键",ReleaseViewerInput,false,"\uE72C");
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.AddOption("水管命令行",_main.OpenConsole,false,"\uE756","Ctrl+Shift+K");
            return menu;
        }

        static Rectangle Box(int x,int y,int w,int h)
        {
            return new Rectangle(Ink.Px(x),Ink.Px(y),Ink.Px(w),Ink.Px(h));
        }

        static Label Line(SheetDialog dialog,string text,int x,int y,int w,int h,bool strong=false)
        {
            var label=new Label {Text=text,Font=Ink.Face(13,strong),ForeColor=strong?Ink.Text:Ink.Muted,
                UseMnemonic=false,AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft,Bounds=Box(x,y,w,h)};
            dialog.Body.Controls.Add(label);
            return label;
        }

        static ActionButton PanelButton(SheetDialog dialog,string text,int x,int y,int w,int h,string mode,Action run)
        {
            var button=new ActionButton {Text=text,AccessibleName=text,Mode=mode,Bounds=Box(x,y,w,h)};
            button.Click+=(s,e)=>run();
            dialog.Body.Controls.Add(button);
            return button;
        }

        void TextEditor()
        {
            if(_viewOnly) return;
            using(var dialog=BuildTextEditor()) dialog.ShowDialog(this);
        }

        internal SheetDialog BuildTextEditor()
        {
            var dialog=new SheetDialog("发送文字",484,266,"\uE70F");
            Line(dialog,"文字将输入到对方当前光标所在的位置。",22,0,440,28);
            var memo=new MemoBox(500) {Bounds=Box(22,38,440,144)};
            memo.Editor.AccessibleName="发送文字";
            dialog.Body.Controls.Add(memo);
            var counter=Line(dialog,"0 / 500",22,202,172,42);
            memo.Editor.TextChanged+=(s,e)=>counter.Text=memo.Value.Length+" / 500";
            PanelButton(dialog,"取消",232,202,92,42,"subtle",dialog.Close);
            var send=PanelButton(dialog,"发送文字",334,202,128,42,"primary",()=>{
                string text=memo.Value.Replace("\r\n","\n").Replace("\r","\n");
                if(NativeHostEngine.TextInput(text).Length==0)
                {
                    counter.Text="请输入有效文字";memo.Editor.Focus();return;
                }
                if(!_isDemo && !_viewOnly) _main.SendSessionInput(_sessionId,new Packet{{"type","text"},{"text",text}});
                dialog.Close();
            });
            send.Glyph="\uE72A";
            dialog.Shown+=(s,e)=>memo.Editor.Focus();
            return dialog;
        }

        void ShortcutPanel()
        {
            if(_viewOnly) return;
            using(var dialog=BuildShortcutPanel()) dialog.ShowDialog(this);
        }

        sealed class KeyCap : ActionButton
        {
            readonly string name,hint;
            public KeyCap(string label,int[] keys)
            {
                name=label;
                hint=keys.Length==1?"":String.Join("+",Array.ConvertAll(keys,n=>
                    n==17?"Ctrl":n==16?"Shift":n==18?"Alt":n==91?"Win":((Keys)n).ToString()));
                AccessibleName=(label+" "+hint).Trim();
                Mode="subtle";
            }
            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                const TextFormatFlags flags=TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|
                    TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix;
                var rect=ClientRectangle;
                if(hint!="") rect.Offset(0,-Ink.Px(8));
                TextRenderer.DrawText(e.Graphics,name,Font,rect,Ink.Text,flags);
                if(hint=="") return;
                rect.Offset(0,Ink.Px(17));
                using(var font=Ink.Face(11))
                    TextRenderer.DrawText(e.Graphics,hint,font,rect,Ink.Muted,flags);
            }
        }

        internal SheetDialog BuildShortcutPanel()
        {
            var dialog=new SheetDialog("电脑快捷键",532,310,"\uE765");
            Line(dialog,"点击按键发送到远程电脑，组合键会自动松开。",22,0,488,28);
            string[] labels={"全选","复制","粘贴","剪切","撤销","重做","保存","查找",
                "新建标签","关闭标签","上个标签","下个标签","显示桌面","切换窗口","任务视图","资源管理器","Esc","Tab","Enter","Delete"};
            int[][] codes={new[]{17,65},new[]{17,67},new[]{17,86},new[]{17,88},new[]{17,90},new[]{17,89},new[]{17,83},new[]{17,70},
                new[]{17,84},new[]{17,87},new[]{17,16,9},new[]{17,9},new[]{91,68},new[]{18,9},new[]{91,9},new[]{91,69},
                new[]{27},new[]{9},new[]{13},new[]{46}};
            for(int i=0;i<labels.Length;i++)
            {
                int[] keys=codes[i];
                var button=new KeyCap(labels[i],keys)
                    {Bounds=Box(22+i%4*124,32+i/4*54,116,i<16?48:42)};
                button.Click+=(s,e)=>Shortcut(keys);
                dialog.Body.Controls.Add(button);
            }
            return dialog;
        }

        public string RunViewerCommand(string[] words)
        {
            string arg=words.Length>1?words[1]:"";
            int n;
            switch(words[0])
            {
                case "stats":
                    return _routeName+"  ·  "+(_main.LastRttMs<0?"未测延迟":_main.LastRttMs+" ms")+"  ·  "+_qualityName+"  ·  目标 "+_targetFps+" FPS  ·  屏幕 "+(_monitorIdx+1)+(_viewOnly?"  ·  仅查看":"");
                case "quality":
                    if(!_hud.ChooseQuality(arg)) return "可选 native / 1080p / 720p / 540p / unlimited";
                    return "画质已设置为 "+arg;
                case "fps":
                    if(!Int32.TryParse(arg,out n) || n<15 || n>144) return "帧率范围为 15 到 144";
                    SendStreamConfig(_qualityName,n);return "目标帧率已设置为 "+n;
                case "screen":
                    if(!Int32.TryParse(arg,out n) || n<1 || n>Math.Max(1,_monitors.Count)) return "屏幕编号范围为 1 到 "+Math.Max(1,_monitors.Count);
                    ChangeScreen(n-1); return "已切换到屏幕 "+n;
                case "zoom":
                    if(!Int32.TryParse(arg,out n) || n<100 || n>400) return "缩放范围为 100 到 400";
                    ZoomAt(n/100f,new Point(ClientSize.Width/2,ClientSize.Height/2));return "显示比例 "+Math.Round(_zoom*100)+"%";
                case "fit": ZoomAt(1,Point.Empty);return "已适应窗口";
                case "top": TopMost=!TopMost;return TopMost?"已置顶":"已取消置顶";
                case "fullscreen": ToggleFullscreen();return _fullscreen?"已进入全屏":"已退出全屏";
                case "view":
                    if(arg!="on" && arg!="off") return "用 view on 开启仅查看，用 view off 退出";
                    if(_viewOnly!=(arg=="on")) ToggleViewOnly();
                    return _forceViewOnly?"对方仅允许查看":_viewOnly?"已开启仅查看":"已恢复控制";
                default:return "找不到该命令，输入 help 查看列表。";
            }
        }
    }
}
