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
            var menu=new PopupMenu {Font=_main.Font};
            menu.Items.Add(new ToolStripMenuItem(_viewOnly?"仅查看，键盘不可用":"实体键盘已启用") {Enabled=false});
            if (!_viewOnly)
            {
                menu.Items.Add("输入中文或粘贴文本…",null,(s,e)=>TextEditor());
                menu.Items.Add("电脑快捷键…",null,(s,e)=>ShortcutPanel());
                menu.Items.Add(new ToolStripSeparator());
                menu.Items.Add("显示桌面     Win+D",null,(s,e)=>Shortcut(91,68));
                menu.Items.Add("切换窗口     Alt+Tab",null,(s,e)=>Shortcut(18,9));
                menu.Items.Add("任务视图     Win+Tab",null,(s,e)=>Shortcut(91,9));
                menu.Items.Add("全选           Ctrl+A",null,(s,e)=>Shortcut(17,65));
                menu.Items.Add("复制           Ctrl+C",null,(s,e)=>Shortcut(17,67));
                menu.Items.Add("粘贴           Ctrl+V",null,(s,e)=>Shortcut(17,86));
                menu.Items.Add("松开所有远端按键",null,(s,e)=>{if(!_isDemo)_main.SendSessionInput(_sessionId,new Packet{{"type","releaseAll"}});});
            }
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("水管命令行     Ctrl+Shift+K",null,(s,e)=>_main.OpenConsole());
            menu.Show(anchor,0,anchor.Height);
        }

        void TextEditor()
        {
            if (_viewOnly) return;
            using(var dialog=new Form { Text="发送到对方当前输入位置",Font=Ink.Face(14),BackColor=Ink.Sheet,ForeColor=Ink.Text,
                StartPosition=FormStartPosition.CenterParent,FormBorderStyle=FormBorderStyle.FixedDialog,
                MinimizeBox=false,MaximizeBox=false,ClientSize=new Size(Ink.Px(484),Ink.Px(246))})
            {
                var editor=new TextBox {Multiline=true,MaxLength=500,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,
                    BackColor=Ink.Canvas,ForeColor=Ink.Text,Bounds=new Rectangle(Ink.Px(20),Ink.Px(20),Ink.Px(444),Ink.Px(145))};
                var counter=new Label {Text="0 / 500",Bounds=new Rectangle(Ink.Px(20),Ink.Px(190),Ink.Px(135),Ink.Px(28)),ForeColor=Ink.Muted};
                editor.TextChanged+=(s,e)=>counter.Text=editor.Text.Length+" / 500";
                var send=new ActionButton { Text="发送文字",Mode="primary",Bounds=new Rectangle(Ink.Px(306),Ink.Px(182),Ink.Px(158),Ink.Px(44)) };
                send.Click+=(s,e)=>
                {
                    string text=editor.Text.Replace("\r\n","\n").Replace("\r","\n");
                    if(NativeHostEngine.TextInput(text).Length==0){counter.Text="请输入有效文字";return;}
                    if(!_isDemo && !_viewOnly) _main.SendSessionInput(_sessionId,new Packet{{"type","text"},{"text",text}});
                    dialog.Close();
                };
                dialog.Controls.AddRange(new Control[]{editor,counter,send});
                dialog.ShowDialog(this);
            }
        }

        void ShortcutPanel()
        {
            using(var dialog=new Form {Text="电脑快捷键",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(Ink.Px(532),Ink.Px(304)),
                BackColor=Ink.Canvas,FormBorderStyle=FormBorderStyle.FixedDialog,MinimizeBox=false,MaximizeBox=false})
            {
                string[] labels={"全选","复制","粘贴","剪切","撤销","重做","保存","查找","新建标签","关闭标签","上个标签","下个标签","显示桌面","切换窗口","任务视图","资源管理器","Esc","Tab","Enter","Delete"};
                int[][] codes={new[]{17,65},new[]{17,67},new[]{17,86},new[]{17,88},new[]{17,90},new[]{17,89},new[]{17,83},new[]{17,70},
                    new[]{17,84},new[]{17,87},new[]{17,16,9},new[]{17,9},new[]{91,68},new[]{18,9},new[]{91,9},new[]{91,69},new[]{27},new[]{9},new[]{13},new[]{46}};
                for(int i=0;i<labels.Length;i++)
                {
                    int[] keys=codes[i];
                    var button=new ActionButton {Text=labels[i],Mode="subtle",Bounds=new Rectangle(Ink.Px(18+(i%4)*126),Ink.Px(16+(i/4)*56),Ink.Px(117),Ink.Px(46))};
                    button.Click+=(s,e)=>Shortcut(keys);
                    dialog.Controls.Add(button);
                }
                dialog.ShowDialog(this);
            }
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
